using Agent.Core.LLM;
using Agent.Core.Models;
using Agent.Core.Tools;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace Agent.Core.Agent
{
    /// <summary>
    /// Agent 核心执行引擎（ReAct 循环状态机）。
    /// 驱动“思考 -> 调用工具 -> 观察结果 -> 再思考”的闭环，直到模型输出最终回答或达到最大步数。
    /// </summary>
    public class AgentRunner
    {
        private readonly ILlmClient _llm;
        private readonly ToolRegistry _tools;
        private readonly IToolApprovalService _toolApprovalService;

        public int MaxSteps { get; set; } = 50;
        public ContextManager ContextManager { get; } = new ContextManager();
        public ToolRegistry Tools => _tools;
        public AgentRunner(ILlmClient llm, ToolRegistry tools, IToolApprovalService toolApprovalService = null)
        {
            _llm = llm ?? throw new ArgumentNullException(nameof(llm));
            _tools = tools ?? throw new ArgumentNullException(nameof(tools));
            _toolApprovalService = toolApprovalService;
        }

        public async Task RunAsync(
            LlmOptions options,
            ChatSession session,
            IProgress<AgentEvent> progress,
            CancellationToken cancellationToken = default(CancellationToken),
            FileCheckpointTracker checkpointTracker = null)
        {
            if (options == null)
                throw new ArgumentNullException(nameof(options));
            if (session == null)
                throw new ArgumentNullException(nameof(session));

            string sessionId;
            string sessionTitle;
            string workspacePath;
            lock (session.SyncRoot)
            {
                sessionId = session.Id;
                sessionTitle = session.Title;
                workspacePath = session.WorkspacePath;
            }

            var toolDefinitions = _tools.GetDefinitions();
            var autoCompactCount = 0;
            var pruningExhaustedForRun = false;
            var toolFailureCounts = new Dictionary<string, int>(StringComparer.Ordinal);
            const int maxConsecutiveSameFailure = 3;

            var execContext = new ToolExecutionContext(
                sessionId,
                workspacePath,
                steps =>
                {
                    lock (session.SyncRoot)
                    {
                        session.CurrentPlan = new List<PlanStep>(steps);
                    }
                    progress?.Report(AgentEvent.FromPlanUpdated(steps));
                },
                checkpointTracker);

            using (ToolExecutionContext.BeginScope(execContext))
            {
                for (var step = 0; step < MaxSteps; step++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                autoCompactCount = await MaintainContextIfNeededAsync(
                    options,
                    session,
                    toolDefinitions,
                    autoCompactCount,
                    () => pruningExhaustedForRun = true,
                    () => pruningExhaustedForRun,
                    progress,
                    cancellationToken).ConfigureAwait(false);
                // 1. 组装本轮请求：系统提示词 + 裁剪后的上下文窗口 + 工具说明书
                var request = new LlmRequest
                {
                    SystemPrompt = ContextManager.BuildEffectiveSystemPrompt(session),
                    Messages = ContextManager.BuildRequestMessage(session),
                    Tools = toolDefinitions
                };

                // 2. 收集本轮流式输出（文本 + 分片到达的 tool_calls）
                var textBuilder = new StringBuilder();
                var toolCallBuilders = new SortedDictionary<int, ToolCallBuilder>();

                // 注意：这里用同步 SyncProgress，确保 StreamChatAsync 返回时数据已经 100% 收集完毕
                var streamCollector = new SyncProgress<LlmStreamEvent>(ev =>
                {
                    if (ev.Type == LlmStreamEventType.ReasoningDelta && !string.IsNullOrEmpty(ev.ReasoningDelta))
                    {
                        progress?.Report(AgentEvent.FromReasoning(ev.ReasoningDelta));
                    }
                    else if (ev.Type == LlmStreamEventType.TextDelta && !string.IsNullOrEmpty(ev.TextDelta))
                    {
                        textBuilder.Append(ev.TextDelta);
                        progress?.Report(AgentEvent.FromText(ev.TextDelta));
                    }
                    else if (ev.Type == LlmStreamEventType.ToolCallDelta)
                    {
                        if (!toolCallBuilders.TryGetValue(ev.ToolCallIndex, out var builder))
                        {
                            builder = new ToolCallBuilder();
                            toolCallBuilders[ev.ToolCallIndex] = builder;
                        }
                        builder.Append(ev.ToolCallId, ev.ToolNameDelta, ev.ToolArgumentsDelta);
                    }
                    else if (ev.Type == LlmStreamEventType.Usage && (ev.PromptTokens > 0 || ev.CompletionTokens > 0))
                    {
                        RecordWorkUsage(session, options.ModelId, ev);
                        progress?.Report(AgentEvent.FromUsage(
                            ev.PromptTokens,
                            ev.CompletionTokens,
                            ev.CacheReadTokens,
                            ev.CacheWriteTokens,
                            ev.ReasoningTokens));
                    }
                });

                try
                {
                    await _llm.StreamChatAsync(options, request, streamCollector, cancellationToken)
                        .ConfigureAwait(false);
                }
                catch
                {
                    // 中途超时/停止/断流时，保留已输出的纯文本回答，避免重启后丢失（不保存残缺 tool_call）
                    if (toolCallBuilders.Count == 0 && textBuilder.Length > 0)
                    {
                        var partialText = textBuilder.ToString();
                        if (!string.IsNullOrWhiteSpace(partialText))
                        {
                            lock (session.SyncRoot)
                            {
                                session.Messages.Add(AgentMessage.Assistant(partialText));
                                session.LastPromptTokens = 0;
                                session.LastCompletionTokens = 0;
                            }
                        }
                    }
                    throw;
                }

                var assistantText = textBuilder.ToString();
                var toolCalls = toolCallBuilders.Values
                    .Select(b => b.Build())
                    .Where(tc => !string.IsNullOrWhiteSpace(tc.Name))
                    .ToList();

                // 3. 情况 A：模型没有请求调用工具 -> 本轮任务完成，保存最终回答并退出循环
                if (toolCalls.Count == 0)
                {
                    if (!string.IsNullOrWhiteSpace(assistantText))
                    {
                        lock (session.SyncRoot)
                        {
                            session.Messages.Add(AgentMessage.Assistant(assistantText));
                        }
                    }
                    return;
                }

                // 4. 情况 B：模型请求调用工具 -> 先暂存本轮消息，全部工具执行完再一并提交到会话历史
                //    （防止中途被用户取消后，历史里残留“有 tool_call 却没 tool_result”的非法记录）
                var assistantToolMessage = AgentMessage.Assistant(assistantText);
                assistantToolMessage.ToolCalls = toolCalls;

                var toolResultMessages = new List<AgentMessage>();
                foreach (var tc in toolCalls)
                {
                    cancellationToken.ThrowIfCancellationRequested();

                    progress?.Report(AgentEvent.ToolStarted(tc.Name, tc.ArgumentsJson));
                    var currentApprovalMode = options.ApprovalMode;
                    lock (session.SyncRoot)
                    {
                        if (!string.IsNullOrWhiteSpace(session.ApprovalMode) &&
                            Enum.TryParse(session.ApprovalMode, true, out ToolApprovalMode sessionMode))
                        {
                            currentApprovalMode = sessionMode;
                        }
                    }

                    if (_tools.TryGet(tc.Name, out var tool)
                        && tool.RiskLevel != ToolRiskLevel.ReadOnly
                        && currentApprovalMode != ToolApprovalMode.FullAuto
                        && _toolApprovalService != null)
                    {
                        var approvalRequest = ApprovalPreviewBuilder.Build(sessionId, workspacePath, tc, tool.RiskLevel, sessionTitle);

                        bool alreadyApproved;
                        lock (session.SyncRoot)
                        {
                            alreadyApproved = tool.RiskLevel == ToolRiskLevel.Write &&
                                              !approvalRequest.IsOutsideWorkspace &&
                                              session.ApprovedToolsInSession.Contains(tc.Name);
                        }

                        if (!alreadyApproved)
                        {
                            progress?.Report(AgentEvent.FromApprovalWaiting(tc.Name));
                            ToolApprovalDecision decision;
                            try
                            {
                                decision = await _toolApprovalService
                                    .ApproveAsync(approvalRequest, cancellationToken).ConfigureAwait(false);
                            }
                            finally
                            {
                                progress?.Report(AgentEvent.FromApprovalResolved(tc.Name));
                            }
                            if (decision == null || decision.Action == ToolApprovalAction.Deny)
                            {
                                var feedback = decision?.Feedback?.Trim();
                                var deniedMsg = string.IsNullOrWhiteSpace(feedback)
                                    ? "错误：用户拒绝了本次工具调用，请勿强制重试，请向用户确认或改用其他方案。"
                                    : $"错误：用户拒绝了本次工具调用，并给出反馈：「{feedback}」。请严格按用户反馈调整方案。";
                                progress?.Report(AgentEvent.ToolCompleted(tc.Name,
                                    string.IsNullOrWhiteSpace(feedback) ? "[用户已拒绝执行]" : $"[用户已拒绝：{feedback}]"));
                                toolResultMessages.Add(AgentMessage.ToolResult(tc.Id, deniedMsg));
                                continue;
                            }

                            if (decision.Action == ToolApprovalAction.AllowForSession &&
                                tool.RiskLevel == ToolRiskLevel.Write &&
                                !approvalRequest.IsOutsideWorkspace)
                            {
                                lock (session.SyncRoot)
                                {
                                    session.ApprovedToolsInSession.Add(tc.Name);
                                }
                            }
                        }
                    }
                    execContext.OnToolOutputDelta = chunk =>
                    {
                        if (!string.IsNullOrEmpty(chunk))
                        {
                            progress?.Report(AgentEvent.FromToolOutputDelta(tc.Name, chunk));
                        }
                    };
                    string result;
                    try
                    {
                        result = await _tools.ExecuteAsync(tc.Name, tc.ArgumentsJson, cancellationToken)
                            .ConfigureAwait(false);
                    }
                    finally
                    {
                        execContext.OnToolOutputDelta = null;
                    }

                    var normalizedArgs = (tc.ArgumentsJson ?? string.Empty).Trim();
                    var callKey = tc.Name + "|" + normalizedArgs;
                    var isToolError = !string.IsNullOrEmpty(result) &&
                                      result.StartsWith("错误", StringComparison.Ordinal);
                    if (isToolError)
                    {
                        int count;
                        toolFailureCounts.TryGetValue(callKey, out count);
                        count++;
                        toolFailureCounts[callKey] = count;

                        if (count >= maxConsecutiveSameFailure)
                        {
                            result += "\n[系统提示：检测到你已连续 3 次用相同参数调用该工具均失败。" +
                                      "请勿继续原样重试！请先换一种方法排查、修正参数，或直接向用户说明遇到的障碍。]";
                        }
                    }
                    else
                    {
                        toolFailureCounts.Remove(callKey);
                    }

                    progress?.Report(AgentEvent.ToolCompleted(tc.Name, result));

                    toolResultMessages.Add(AgentMessage.ToolResult(tc.Id, result));
                }

                lock (session.SyncRoot)
                {
                    session.Messages.Add(assistantToolMessage);
                    session.Messages.AddRange(toolResultMessages);
                }
            }

                // 防止模型死循环调用工具：达到上限后禁用工具再做一次收尾总结
                await RunFinalSummaryAsync(options, session, progress, cancellationToken)
                    .ConfigureAwait(false);
            }
        }

        private async Task RunFinalSummaryAsync(
            LlmOptions options,
            ChatSession session,
            IProgress<AgentEvent> progress,
            CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();

            string systemPrompt;
            lock (session.SyncRoot)
            {
                systemPrompt = session.SystemPrompt ?? string.Empty;
            }
            var summaryPrompt = systemPrompt +
                "\n[系统提示：已达到本轮最大工具调用步数上限，请勿再调用工具，直接基于已有工具结果向用户汇报已完成的工作与当前进度。]";

            var summaryRequest = new LlmRequest
            {
                SystemPrompt = summaryPrompt,
                Messages = ContextManager.BuildRequestMessage(session),
                Tools = new List<ToolDefinition>()
            };

            var summaryBuilder = new StringBuilder();
            var summaryCollector = new SyncProgress<LlmStreamEvent>(ev =>
            {
                if (ev.Type == LlmStreamEventType.ReasoningDelta && !string.IsNullOrEmpty(ev.ReasoningDelta))
                {
                    progress?.Report(AgentEvent.FromReasoning(ev.ReasoningDelta));
                }
                else if (ev.Type == LlmStreamEventType.TextDelta && !string.IsNullOrEmpty(ev.TextDelta))
                {
                    summaryBuilder.Append(ev.TextDelta);
                    progress?.Report(AgentEvent.FromText(ev.TextDelta));
                }
                else if (ev.Type == LlmStreamEventType.Usage && (ev.PromptTokens > 0 || ev.CompletionTokens > 0))
                {
                    RecordWorkUsage(session, options.ModelId, ev);
                    progress?.Report(AgentEvent.FromUsage(
                        ev.PromptTokens,
                        ev.CompletionTokens,
                        ev.CacheReadTokens,
                        ev.CacheWriteTokens,
                        ev.ReasoningTokens));
                }
            });

            await _llm.StreamChatAsync(options, summaryRequest, summaryCollector, cancellationToken)
                .ConfigureAwait(false);

            var summaryText = summaryBuilder.ToString();
            if (!string.IsNullOrWhiteSpace(summaryText))
            {
                lock (session.SyncRoot)
                {
                    session.Messages.Add(AgentMessage.Assistant(summaryText));
                }
            }
            else
            {
                var limitNote = $"\n[已达到最大工具调用步数（{MaxSteps} 步），自动停止执行]";
                progress?.Report(AgentEvent.FromText(limitNote));
                lock (session.SyncRoot)
                {
                    session.Messages.Add(AgentMessage.Assistant(limitNote));
                }
            }
        }

        private static void RecordWorkUsage(ChatSession session, string modelId, LlmStreamEvent ev)
        {
            lock (session.SyncRoot)
            {
                session.TotalInputTokens += ev.PromptTokens;
                session.TotalOutputTokens += ev.CompletionTokens;
                session.TotalCacheReadTokens += ev.CacheReadTokens;
                session.TotalCacheWriteTokens += ev.CacheWriteTokens;
                session.TotalReasoningTokens += ev.ReasoningTokens;
                session.TotalTokensConsumed += ev.PromptTokens + ev.CompletionTokens;
                if (ev.PromptTokens > 0)
                {
                    session.LastPromptTokens = ev.PromptTokens;
                    session.LastCompletionTokens = ev.CompletionTokens;
                    session.LastCacheReadTokens = ev.CacheReadTokens;
                    session.LastCacheWriteTokens = ev.CacheWriteTokens;
                    session.LastReasoningTokens = ev.ReasoningTokens;
                    session.LastMeasuredModelId = modelId ?? string.Empty;
                    session.LastMeasuredCheckpointId = session.CheckpointId ?? string.Empty;
                    session.LastMeasuredMessageCount = session.Messages.Count;
                    session.IsUsageStaleAfterMaintenance = false;
                }
            }
        }

        private static void RecordMaintenanceUsage(ChatSession session, LlmStreamEvent ev)
        {
            lock (session.SyncRoot)
            {
                session.TotalInputTokens += ev.PromptTokens;
                session.TotalOutputTokens += ev.CompletionTokens;
                session.TotalCacheReadTokens += ev.CacheReadTokens;
                session.TotalCacheWriteTokens += ev.CacheWriteTokens;
                session.TotalReasoningTokens += ev.ReasoningTokens;
                session.TotalTokensConsumed += ev.PromptTokens + ev.CompletionTokens;
            }
        }

        /// <summary>
        /// 两阶段上下文自动维护（参考 Asterism）：
        /// 1) 若尚未在当前检查点后裁剪过且未超窗，先执行智能工具裁剪（Context Pruning）；
        /// 2) 裁剪后仍受压力，则执行结构化检查点压缩（必要时分段压缩）。
        /// </summary>
        private async Task<int> MaintainContextIfNeededAsync(
            LlmOptions options,
            ChatSession session,
            IReadOnlyList<ToolDefinition> toolDefinitions,
            int autoCompactCount,
            Action markPruningExhausted,
            Func<bool> isPruningExhausted,
            IProgress<AgentEvent> progress,
            CancellationToken cancellationToken)
        {
            bool unusedAnchored;
            var estimated = ContextManager.EstimateAnchoredContextTokens(session, toolDefinitions, options.ModelId, out unusedAnchored);
            if (!ContextBudget.IsUnderContextPressure(estimated, ContextManager.MaxContextTokens))
                return autoCompactCount;

            // Stage 1: Context Pruning
            bool hasPrunedSinceCheckpoint;
            int markerTokens;
            lock (session.SyncRoot)
            {
                hasPrunedSinceCheckpoint = session.HasPrunedSinceCheckpoint;
                Dictionary<string, string> tagMap;
                ContextManager.ProjectActiveMessages(session, true, out tagMap);
                var seqs = new List<int>();
                foreach (var k in tagMap.Keys)
                {
                    int seq;
                    if (k.StartsWith("T", StringComparison.Ordinal) && int.TryParse(k.Substring(1), out seq))
                        seqs.Add(seq);
                }
                markerTokens = ContextPruning.EstimatePruningMarkerTokens(seqs);
            }

            var pruningPromptTokens = ContextManager.EstimateTokens(ContextPruning.PruningPrompt);
            var pruningFitsWindow = ContextManager.MaxContextTokens <= 0 ||
                                    (estimated + markerTokens + pruningPromptTokens < ContextManager.MaxContextTokens);

            if (!hasPrunedSinceCheckpoint && !isPruningExhausted() && markerTokens > 0 && pruningFitsWindow)
            {
                progress?.Report(AgentEvent.FromMaintenance("正在智能审视冗余工具调用..."));
                try
                {
                    var prunedCount = await PruneToolCallsAsync(options, session, cancellationToken).ConfigureAwait(false);
                    if (prunedCount >= 0)
                    {
                        progress?.Report(AgentEvent.FromMaintenance(
                            prunedCount > 0
                                ? $"[上下文智能裁剪：已移除 {prunedCount} 个冗余工具调用]"
                                : "[上下文智能裁剪：全部工具调用仍需保留]"));
                    }
                }
                catch (OperationCanceledException)
                {
                    throw;
                }
                catch (Exception)
                {
                    // 裁剪是优化尝试：失败后立刻跳过并进入压缩，不中断主流程
                    markPruningExhausted();
                    progress?.Report(AgentEvent.FromMaintenance("[上下文裁剪未生效，转入检查点压缩...]"));
                }

                // 裁剪后重新检查压力；若已解除压力则延迟压缩
                estimated = ContextManager.EstimateAnchoredContextTokens(session, toolDefinitions, options.ModelId, out unusedAnchored);
                if (!ContextBudget.IsUnderContextPressure(estimated, ContextManager.MaxContextTokens))
                    return autoCompactCount;
            }

            // Stage 2: Structured Checkpoint Compaction (with segmented fallback)
            const int maxSegments = 3;
            while (autoCompactCount < maxSegments)
            {
                estimated = ContextManager.EstimateAnchoredContextTokens(session, toolDefinitions, options.ModelId, out unusedAnchored);
                if (!ContextBudget.IsUnderContextPressure(estimated, ContextManager.MaxContextTokens))
                    break;

                progress?.Report(AgentEvent.FromMaintenance("正在生成结构化上下文检查点..."));
                var compacted = await CompactAsync(options, session, cancellationToken, manual: false).ConfigureAwait(false);
                if (!compacted)
                    break;

                autoCompactCount++;
                int summarizedCount;
                lock (session.SyncRoot)
                {
                    summarizedCount = session.SummarizedMessageCount;
                }
                progress?.Report(AgentEvent.FromMaintenance($"[已自动压缩早期上下文，当前已归档 {summarizedCount} 条消息]"));
            }

            return autoCompactCount;
        }

        /// <summary>
        /// 执行一轮上下文工具调用智能裁剪（Context Pruning）：
        /// 仅标记并替换冗余工具调用为 &lt;removed-tool-call&gt; 标注，绝不删除原始聊天记录。
        /// </summary>
        public async Task<int> PruneToolCallsAsync(
            LlmOptions options,
            ChatSession session,
            CancellationToken cancellationToken = default(CancellationToken))
        {
            if (options == null)
                throw new ArgumentNullException(nameof(options));
            if (session == null)
                throw new ArgumentNullException(nameof(session));

            Dictionary<string, string> tagToToolCallId;
            List<AgentMessage> taggedMessages;
            var metaByCallId = new Dictionary<string, PrunedToolRecord>(StringComparer.Ordinal);
            string systemPrompt;

            lock (session.SyncRoot)
            {
                var projected = ContextManager.ProjectActiveMessages(session, true, out tagToToolCallId);
                if (tagToToolCallId.Count == 0)
                    return 0;

                taggedMessages = new List<AgentMessage>(projected.Count + 1);
                foreach (var item in projected)
                {
                    taggedMessages.Add(item.Message);
                    if (item.Message.Role == AgentRole.Assistant && item.Message.ToolCalls != null)
                    {
                        foreach (var tc in item.Message.ToolCalls)
                        {
                            if (tc != null && !string.IsNullOrEmpty(tc.Id))
                            {
                                metaByCallId[tc.Id] = new PrunedToolRecord
                                {
                                    ToolCallId = tc.Id,
                                    ToolName = tc.Name ?? string.Empty,
                                    MessageIndex = item.OriginalIndex,
                                    Outcome = "ok"
                                };
                            }
                        }
                    }
                    else if (item.Message.Role == AgentRole.Tool && !string.IsNullOrEmpty(item.Message.ToolCallId))
                    {
                        PrunedToolRecord existing;
                        if (metaByCallId.TryGetValue(item.Message.ToolCallId, out existing))
                        {
                            var content = item.Message.Content ?? string.Empty;
                            // 跳过第一行 <tool-record id="T..." /> 后判断是否为错误结果
                            var nl = content.IndexOf('\n');
                            var body = nl >= 0 ? content.Substring(nl + 1) : content;
                            if (body.StartsWith("错误", StringComparison.Ordinal) ||
                                body.StartsWith("Error", StringComparison.OrdinalIgnoreCase))
                            {
                                existing.Outcome = "error";
                            }
                        }
                    }
                }

                taggedMessages.Add(AgentMessage.User(ContextPruning.PruningPrompt));
                systemPrompt = ContextManager.BuildEffectiveSystemPrompt(session);
            }

            var pruneRequest = new LlmRequest
            {
                SystemPrompt = systemPrompt,
                Messages = taggedMessages,
                Tools = new List<ToolDefinition>()
            };

            var responseBuilder = new StringBuilder();
            var collector = new SyncProgress<LlmStreamEvent>(ev =>
            {
                if (ev.Type == LlmStreamEventType.TextDelta && !string.IsNullOrEmpty(ev.TextDelta))
                {
                    responseBuilder.Append(ev.TextDelta);
                }
                else if (ev.Type == LlmStreamEventType.Usage && (ev.PromptTokens > 0 || ev.CompletionTokens > 0))
                {
                    RecordMaintenanceUsage(session, ev);
                }
            });

            await _llm.StreamChatAsync(options, pruneRequest, collector, cancellationToken)
                .ConfigureAwait(false);

            var decisions = ContextPruning.ParsePruningJson(responseBuilder.ToString(), tagToToolCallId);

            lock (session.SyncRoot)
            {
                if (session.PrunedTools == null)
                    session.PrunedTools = new Dictionary<string, PrunedToolRecord>(StringComparer.Ordinal);

                var added = 0;
                foreach (var kv in decisions)
                {
                    PrunedToolRecord meta;
                    if (!metaByCallId.TryGetValue(kv.Key, out meta))
                    {
                        meta = new PrunedToolRecord { ToolCallId = kv.Key };
                    }
                    meta.Reason = kv.Value;
                    meta.CheckpointId = session.CheckpointId ?? string.Empty;
                    session.PrunedTools[kv.Key] = meta;
                    added++;
                }

                session.HasPrunedSinceCheckpoint = true;
                session.IsUsageStaleAfterMaintenance = true;
                return added;
            }
        }

        public async Task<bool> CompactAsync(
            LlmOptions options,
            ChatSession session,
            CancellationToken cancellationToken = default(CancellationToken),
            bool manual = false)
        {
            if (options == null)
                throw new ArgumentNullException(nameof(options));
            if (session == null)
                throw new ArgumentNullException(nameof(session));

            int splitIndex;
            string transcript;
            lock (session.SyncRoot)
            {
                var startIndex = ContextManager.GetStartIndex(session);
                var fixedTokens = ContextManager.EstimateFixedPromptTokens(session, null);
                splitIndex = ContextManager.FindCompactSplitIndex(session, manual, fixedTokens);

                // 如果自动压缩下活跃历史已超过单次窗口容量，改用分段前缀切分
                if (splitIndex <= startIndex && !manual && ContextManager.MaxContextTokens > 0)
                {
                    var segmentBudget = ContextManager.MaxContextTokens - ContextBudget.CalculateMaintenanceReserve(ContextManager.MaxContextTokens);
                    splitIndex = ContextManager.FindSegmentedSplitIndex(session, segmentBudget, fixedTokens);
                }

                if (splitIndex <= startIndex)
                    return false;

                // 使用已应用 PrunedTools 裁剪投影后的内容构建摘要剧本
                transcript = BuildTranscriptForCompaction(session, startIndex, splitIndex);
            }

            // 构造无工具的单轮结构化检查点压缩请求
            var compactRequest = new LlmRequest
            {
                SystemPrompt = ContextPruning.StructuredSummaryPrompt,
                Messages = new List<AgentMessage> { AgentMessage.User(transcript) },
                Tools = new List<ToolDefinition>()
            };

            var summaryBuilder = new StringBuilder();
            var collector = new SyncProgress<LlmStreamEvent>(ev =>
            {
                if (ev.Type == LlmStreamEventType.TextDelta && !string.IsNullOrEmpty(ev.TextDelta))
                {
                    summaryBuilder.Append(ev.TextDelta);
                }
                else if (ev.Type == LlmStreamEventType.Usage && (ev.PromptTokens > 0 || ev.CompletionTokens > 0))
                {
                    RecordMaintenanceUsage(session, ev);
                }
            });

            await _llm.StreamChatAsync(options, compactRequest, collector, cancellationToken)
                .ConfigureAwait(false);

            var newSummary = summaryBuilder.ToString().Trim();
            if (string.IsNullOrWhiteSpace(newSummary))
                return false;

            // 只更新摘要、检查点与游标，绝不删除 session.Messages（保留完整聊天记录）
            lock (session.SyncRoot)
            {
                session.Summary = newSummary;
                session.SummarizedMessageCount = splitIndex;
                session.CompactionCount++;
                session.CheckpointId = Guid.NewGuid().ToString("N");
                session.HasPrunedSinceCheckpoint = false;
                session.IsUsageStaleAfterMaintenance = true;
                session.LastPromptTokens = 0;
                session.LastCompletionTokens = 0;
                session.LastCacheReadTokens = 0;
                session.LastCacheWriteTokens = 0;
                session.LastReasoningTokens = 0;
            }
            return true;
        }

        private string BuildTranscriptForCompaction(ChatSession session, int startIndex, int splitIndex)
        {
            var sb = new StringBuilder();

            if (!string.IsNullOrWhiteSpace(session.Summary))
            {
                sb.AppendLine("【既有早期摘要】");
                sb.AppendLine(session.Summary.Trim());
                sb.AppendLine();
            }

            sb.AppendLine("【新增待压缩对话】");
            Dictionary<string, string> unused;
            var projected = ContextManager.ProjectActiveMessages(session, false, out unused, splitIndex);
            foreach (var item in projected)
            {
                var msg = item.Message;
                if (msg == null) continue;

                if (msg.Role == AgentRole.User)
                {
                    var imgNote = msg.Images != null && msg.Images.Count > 0
                        ? $" [附带 {msg.Images.Count} 张图片]"
                        : string.Empty;
                    sb.AppendLine("[用户]: " + TruncateForCompact(msg.Content, 1000) + imgNote);
                }
                else if (msg.Role == AgentRole.Assistant)
                {
                    if (!string.IsNullOrWhiteSpace(msg.Content))
                        sb.AppendLine("[助手]: " + TruncateForCompact(msg.Content, 1000));

                    if (msg.ToolCalls != null)
                    {
                        foreach (var tc in msg.ToolCalls)
                        {
                            sb.AppendLine($"[调用工具 {tc.Name}]: {TruncateForCompact(tc.ArgumentsJson, 300)}");
                        }
                    }
                }
                else if (msg.Role == AgentRole.Tool)
                {
                    sb.AppendLine("[工具返回]: " + TruncateForCompact(msg.Content, 600));
                }
            }

            return sb.ToString();
        }

        private static string TruncateForCompact(string text, int maxChars)
        {
            if (string.IsNullOrEmpty(text))
                return string.Empty;
            return text.Length <= maxChars
                ? text
                : text.Substring(0, maxChars) + "...(已截断)";
        }


        private sealed class ToolCallBuilder
        {
            private string _id = string.Empty;
            private readonly StringBuilder _name = new StringBuilder();
            private readonly StringBuilder _arguments = new StringBuilder();

            public void Append(string id, string nameDelta, string argsDelta)
            {
                if (!string.IsNullOrEmpty(id))
                    _id = id;
                if (!string.IsNullOrEmpty(nameDelta))
                    _name.Append(nameDelta);
                if (!string.IsNullOrEmpty(argsDelta))
                    _arguments.Append(argsDelta);
            }

            public ToolCall Build()
            {
                return new ToolCall
                {
                    Id = string.IsNullOrEmpty(_id)
                        ? "call_" + Guid.NewGuid().ToString("N").Substring(0, 8)
                        : _id,
                    Name = _name.ToString(),
                    ArgumentsJson = _arguments.ToString()
                };
            }
        }

        private sealed class SyncProgress<T> : IProgress<T>
        {
            private readonly Action<T> _handler;

            public SyncProgress(Action<T> handler)
            {
                _handler = handler;
            }

            public void Report(T value)
            {
                _handler(value);
            }
        }
    }
}
