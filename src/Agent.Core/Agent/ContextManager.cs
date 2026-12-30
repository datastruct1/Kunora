using Agent.Core.Models;
using Newtonsoft.Json;
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace Agent.Core.Agent
{
    public sealed class ContextBreakdown
    {
        public int MaxTokens { get; set; }
        public int UsedTokens { get; set; }
        public int ReserveTokens { get; set; }
        public int FreeTokens { get; set; }
        public int CompactionCount { get; set; }
        public int SummarizedMessageCount { get; set; }
        public int ActiveMessageCount { get; set; }
        public int PrunedToolCount { get; set; }
        public int ToolCount { get; set; }
        public bool IsAnchoredToProvider { get; set; }
        public bool IsStaleAfterMaintenance { get; set; }
        public int LastCacheReadTokens { get; set; }
        public int LastCacheWriteTokens { get; set; }
        public int LastReasoningTokens { get; set; }

        // 模型用量估算（tokens）
        public int SystemAndRulesTokens { get; set; }
        public int SummaryTokens { get; set; }
        public int ToolsTokens { get; set; }
        public int UserMessageTokens { get; set; }
        public int AssistantMessageTokens { get; set; }
        public int ToolResultTokens { get; set; }

        // 上下文实际数据体积（字节，展示单位 B / KB / MB）
        public long TotalContextBytes { get; set; }
        public long SystemAndRulesBytes { get; set; }
        public long SummaryBytes { get; set; }
        public long ToolsBytes { get; set; }
        public long UserMessageBytes { get; set; }
        public long AssistantMessageBytes { get; set; }
        public long ToolResultBytes { get; set; }
    }

    public sealed class ProjectedMessageItem
    {
        public int OriginalIndex { get; set; }
        public AgentMessage Message { get; set; }
    }

    public class ContextManager
    {
        public int MaxContextTokens { get; set; } = 64000;      // 统一上限（后续可接入设置页）
        public int ReserveOutputTokens { get; set; } = 8000;    // 给模型本轮回复预留的输出空间
        public int MaxContextMessages { get; set; } = 60;       // 单次请求最大消息条数保护
        public double AutoCompactRatio { get; set; } = 0.75;    // 达到 75% 时触发自动压缩（任务 2 使用）
        public int KeepRecentMessages { get; set; } = 10;       // 压缩时至少保留最近 N 条（任务 2 使用）
        public int KeepFullToolResultRecentMessages { get; set; } = 6; // 最近 N 条消息里的工具结果保持原文
        public int FoldToolResultThresholdChars { get; set; } = 1200;  // 旧工具结果超过多少字符才折叠
        public int FoldToolResultPreviewChars { get; set; } = 300;     // 折叠后保留开头多少字符

        /// <summary>可选：动态附加系统提示词提供器（例如已启用的 Skills 技能）。</summary>
        public Func<string> AdditionalSystemPromptProvider { get; set; }

        private AgentMessage PrepareMessageForRequest(AgentMessage msg, int index, int totalCount)
        {
            if (msg == null || msg.Role != AgentRole.Tool)
                return msg;

            // 距离末尾的步数：最后一条是 0，倒数第 2 条是 1 ...
            var distanceFromEnd = totalCount - 1 - index;
            if (distanceFromEnd < KeepFullToolResultRecentMessages)
                return msg;

            if (string.IsNullOrEmpty(msg.Content) || msg.Content.Length <= FoldToolResultThresholdChars)
                return msg;

            var previewLen = Math.Min(FoldToolResultPreviewChars, msg.Content.Length);
            var foldedContent = msg.Content.Substring(0, previewLen) +
                $"\n...[历史工具输出过长（原 {msg.Content.Length} 字符），已自动折叠；如需原文请重新调用工具]";

            return new AgentMessage
            {
                Id = msg.Id,
                Role = AgentRole.Tool,
                ToolCallId = msg.ToolCallId,   // 必须原样保留，否则接口会报 HTTP 400
                Timestamp = msg.Timestamp,
                Content = foldedContent
            };
        }
        public int GetStartIndex(ChatSession session)
        {
            if (session == null) return 0;
            lock (session.SyncRoot)
            {
                return session.SummarizedMessageCount = Math.Max(0, Math.Min(session.SummarizedMessageCount, session.Messages.Count));
            }
        }

        public int EstimateTokens(string text)
        {
            var sum = 0.0;
            if (string.IsNullOrEmpty(text))
                return 0;
            foreach (var ch in text)
            {
                if (ch < 128)
                {
                    sum += 0.28;
                }
                else if (ch >= 128)
                {
                    sum += 0.7;
                }
            }
            return (int)Math.Ceiling(sum);
        }

        public int EstimateMessageTokens(AgentMessage message)
        {
            if (message is null) return 0;
            var tokens = 4;
            tokens += EstimateTokens(message.Content);
            if (message.Images != null && message.Images.Count > 0)
            {
                tokens += message.Images.Count * 350;
            }
            if (message.ToolCalls != null)
            {
                foreach (var tc in message.ToolCalls)
                {
                    tokens += 8 + EstimateTokens(tc.Name) + EstimateTokens(tc.ArgumentsJson);
                }
            }
            if (!string.IsNullOrEmpty(message.ToolCallId))
                tokens += 6;
            return tokens;
        }

        /// <summary>
        /// 将活跃区间 [startIndex, endIndex) 投影为发送给模型的消息列表（不修改原始 session.Messages）。
        /// 自动应用 PrunedTools 裁剪决策，并在需要时为工具返回加上 &lt;tool-record id="T..." /&gt; 标签。
        /// </summary>
        public List<ProjectedMessageItem> ProjectActiveMessages(
            ChatSession session,
            bool includePruningTags,
            out Dictionary<string, string> tagToToolCallId,
            int? endIndexOverride = null)
        {
            tagToToolCallId = new Dictionary<string, string>(StringComparer.Ordinal);
            var projected = new List<ProjectedMessageItem>();
            if (session == null || session.Messages == null || session.Messages.Count == 0)
                return projected;

            var startIndex = GetStartIndex(session);
            var totalCount = session.Messages.Count;
            var endIndex = endIndexOverride.HasValue
                ? Math.Max(startIndex, Math.Min(endIndexOverride.Value, totalCount))
                : totalCount;
            var pruned = session.PrunedTools;

            for (int i = startIndex; i < endIndex; i++)
            {
                var raw = session.Messages[i];
                if (raw == null)
                    continue;

                if (raw.Role == AgentRole.Tool)
                {
                    if (pruned != null && !string.IsNullOrEmpty(raw.ToolCallId) && pruned.ContainsKey(raw.ToolCallId))
                        continue;

                    var prepared = PrepareMessageForRequest(raw, i, totalCount);
                    if (includePruningTags && !string.IsNullOrEmpty(prepared.ToolCallId))
                    {
                        var tag = "T" + i;
                        tagToToolCallId[tag] = prepared.ToolCallId;
                        prepared = new AgentMessage
                        {
                            Id = prepared.Id,
                            Role = AgentRole.Tool,
                            ToolCallId = prepared.ToolCallId,
                            Timestamp = prepared.Timestamp,
                            Content = ContextPruning.FormatToolRecordMarker(i) + "\n" + (prepared.Content ?? string.Empty)
                        };
                    }

                    projected.Add(new ProjectedMessageItem { OriginalIndex = i, Message = prepared });
                    continue;
                }

                if (raw.Role == AgentRole.Assistant &&
                    raw.ToolCalls != null &&
                    raw.ToolCalls.Count > 0 &&
                    pruned != null &&
                    pruned.Count > 0)
                {
                    var keptCalls = new List<ToolCall>();
                    var removedAnnotations = new StringBuilder();
                    var anyRemoved = false;

                    foreach (var tc in raw.ToolCalls)
                    {
                        if (tc == null)
                            continue;

                        PrunedToolRecord rec;
                        if (!string.IsNullOrEmpty(tc.Id) && pruned.TryGetValue(tc.Id, out rec))
                        {
                            anyRemoved = true;
                            if (removedAnnotations.Length > 0)
                                removedAnnotations.AppendLine();
                            removedAnnotations.Append(ContextPruning.FormatRemovedToolCall(
                                string.IsNullOrWhiteSpace(rec.ToolName) ? tc.Name : rec.ToolName,
                                rec.Outcome,
                                rec.Reason));
                        }
                        else
                        {
                            keptCalls.Add(tc);
                        }
                    }

                    if (anyRemoved)
                    {
                        var newContent = string.IsNullOrWhiteSpace(raw.Content)
                            ? removedAnnotations.ToString()
                            : raw.Content + "\n" + removedAnnotations.ToString();

                        projected.Add(new ProjectedMessageItem
                        {
                            OriginalIndex = i,
                            Message = new AgentMessage
                            {
                                Id = raw.Id,
                                Role = AgentRole.Assistant,
                                Content = newContent,
                                ToolCalls = keptCalls,
                                Timestamp = raw.Timestamp,
                                DurationSeconds = raw.DurationSeconds,
                                TokensPerSecond = raw.TokensPerSecond,
                                CacheHitPercent = raw.CacheHitPercent
                            }
                        });
                        continue;
                    }
                }

                projected.Add(new ProjectedMessageItem { OriginalIndex = i, Message = raw });
            }

            return projected;
        }

        public int EstimateToolsTokens(IReadOnlyList<ToolDefinition> tools)
        {
            if (tools == null || tools.Count == 0)
                return 0;

            var toolTokens = 0;
            foreach (var tool in tools)
            {
                if (tool == null)
                    continue;
                toolTokens += 12;
                toolTokens += EstimateTokens(tool.Name);
                toolTokens += EstimateTokens(tool.Description);
                if (tool.ParametersSchema != null)
                {
                    toolTokens += EstimateTokens(tool.ParametersSchema.ToString(Formatting.None));
                }
            }
            return toolTokens;
        }

        public int EstimateFixedPromptTokens(ChatSession session, IReadOnlyList<ToolDefinition> tools)
        {
            if (session == null)
                return EstimateToolsTokens(tools);

            lock (session.SyncRoot)
            {
                return EstimateTokens(BuildSystemPromptWithoutSummary(session)) +
                       EstimateTokens(session.Summary) +
                       EstimateToolsTokens(tools);
            }
        }

        /// <summary>
        /// 参考 Asterism estimateContext：
        /// 优先以最近一次同模型、同检查点的服务商实测 input 为锚点，
        /// 扣减锚点内被裁剪工具的估算差值，再叠加锚点之后新增的投影消息。
        /// </summary>
        public int EstimateAnchoredContextTokens(
            ChatSession session,
            IReadOnlyList<ToolDefinition> tools,
            string currentModelId,
            out bool isAnchored)
        {
            isAnchored = false;
            if (session == null)
                return EstimateToolsTokens(tools);

            lock (session.SyncRoot)
            {
                var fixedTokens = EstimateTokens(BuildSystemPromptWithoutSummary(session)) +
                                  EstimateTokens(session.Summary) +
                                  EstimateToolsTokens(tools);
                Dictionary<string, string> unused;
                var projected = ProjectActiveMessages(session, false, out unused);

                var modelMatches = string.IsNullOrWhiteSpace(currentModelId) ||
                                   string.Equals(session.LastMeasuredModelId ?? string.Empty, currentModelId, StringComparison.Ordinal);
                var checkpointMatches = string.Equals(session.LastMeasuredCheckpointId ?? string.Empty, session.CheckpointId ?? string.Empty, StringComparison.Ordinal);
                var anchorValid = session.LastPromptTokens > 0 &&
                                  !session.IsUsageStaleAfterMaintenance &&
                                  modelMatches &&
                                  checkpointMatches &&
                                  session.LastMeasuredMessageCount > 0 &&
                                  session.LastMeasuredMessageCount <= session.Messages.Count;

                if (anchorValid)
                {
                    isAnchored = true;
                    var delta = 0;
                    if (session.PrunedTools != null && session.PrunedTools.Count > 0)
                    {
                        var toolResultById = new Dictionary<string, string>(StringComparer.Ordinal);
                        var toolArgsById = new Dictionary<string, string>(StringComparer.Ordinal);
                        var limit = Math.Min(session.LastMeasuredMessageCount, session.Messages.Count);
                        for (int i = GetStartIndex(session); i < limit; i++)
                        {
                            var m = session.Messages[i];
                            if (m == null) continue;
                            if (m.Role == AgentRole.Tool && !string.IsNullOrEmpty(m.ToolCallId))
                                toolResultById[m.ToolCallId] = m.Content ?? string.Empty;
                            else if (m.Role == AgentRole.Assistant && m.ToolCalls != null)
                            {
                                foreach (var tc in m.ToolCalls)
                                {
                                    if (tc != null && !string.IsNullOrEmpty(tc.Id))
                                        toolArgsById[tc.Id] = tc.ArgumentsJson ?? string.Empty;
                                }
                            }
                        }

                        foreach (var rec in session.PrunedTools.Values)
                        {
                            if (rec == null || rec.MessageIndex >= session.LastMeasuredMessageCount)
                                continue;
                            string args;
                            string res;
                            toolArgsById.TryGetValue(rec.ToolCallId, out args);
                            toolResultById.TryGetValue(rec.ToolCallId, out res);
                            var annotation = ContextPruning.FormatRemovedToolCall(rec.ToolName, rec.Outcome, rec.Reason);
                            delta += ContextBudget.CalculatePruningDelta(args, res, annotation);
                        }
                    }

                    var prefix = delta < 0
                        ? Math.Max(fixedTokens, session.LastPromptTokens + delta)
                        : session.LastPromptTokens + delta;

                    var additions = 0;
                    foreach (var item in projected)
                    {
                        if (item.OriginalIndex >= session.LastMeasuredMessageCount)
                        {
                            additions += EstimateMessageTokens(item.Message);
                        }
                    }
                    return prefix + additions;
                }

                var total = fixedTokens;
                foreach (var item in projected)
                {
                    total += EstimateMessageTokens(item.Message);
                }
                return total;
            }
        }

        public int EstimateSessionTokens(ChatSession session)
        {
            if (session is null) return 0;
            bool unused;
            return EstimateAnchoredContextTokens(session, null, null, out unused);
        }

        public ContextBreakdown AnalyzeBreakdown(
            ChatSession session,
            IReadOnlyList<ToolDefinition> tools,
            string currentModelId = null)
        {
            var maxTokens = Math.Max(1, MaxContextTokens);
            var reserve = ContextBudget.CalculateMaintenanceReserve(maxTokens);
            var breakdown = new ContextBreakdown
            {
                MaxTokens = maxTokens,
                ReserveTokens = reserve
            };

            if (tools != null)
            {
                breakdown.ToolCount = tools.Count;
                var toolTokens = 0;
                long toolBytes = 0;
                foreach (var tool in tools)
                {
                    if (tool == null)
                        continue;
                    toolTokens += 12;
                    toolTokens += EstimateTokens(tool.Name);
                    toolTokens += EstimateTokens(tool.Description);
                    toolBytes += MeasureUtf8Bytes(tool.Name) + MeasureUtf8Bytes(tool.Description);
                    if (tool.ParametersSchema != null)
                    {
                        var schemaJson = tool.ParametersSchema.ToString(Formatting.None);
                        toolTokens += EstimateTokens(schemaJson);
                        toolBytes += MeasureUtf8Bytes(schemaJson);
                    }
                }
                breakdown.ToolsTokens = toolTokens;
                breakdown.ToolsBytes = toolBytes;
            }

            if (session == null)
            {
                breakdown.UsedTokens = breakdown.ToolsTokens;
                breakdown.FreeTokens = Math.Max(0, maxTokens - reserve - breakdown.UsedTokens);
                breakdown.TotalContextBytes = breakdown.ToolsBytes;
                return breakdown;
            }

            lock (session.SyncRoot)
            {
                var startIndex = GetStartIndex(session);
                var totalCount = session.Messages.Count;
                breakdown.CompactionCount = session.CompactionCount;
                breakdown.SummarizedMessageCount = startIndex;
                breakdown.ActiveMessageCount = Math.Max(0, totalCount - startIndex);
                breakdown.PrunedToolCount = session.PrunedTools != null ? session.PrunedTools.Count : 0;
                breakdown.IsStaleAfterMaintenance = session.IsUsageStaleAfterMaintenance;
                breakdown.LastCacheReadTokens = session.LastCacheReadTokens;
                breakdown.LastCacheWriteTokens = session.LastCacheWriteTokens;
                breakdown.LastReasoningTokens = session.LastReasoningTokens;

                var sysPrompt = BuildSystemPromptWithoutSummary(session);
                breakdown.SystemAndRulesTokens = EstimateTokens(sysPrompt);
                breakdown.SystemAndRulesBytes = MeasureUtf8Bytes(sysPrompt);
                breakdown.SummaryTokens = EstimateTokens(session.Summary);
                breakdown.SummaryBytes = MeasureUtf8Bytes(session.Summary);

                Dictionary<string, string> unused;
                var projected = ProjectActiveMessages(session, false, out unused);
                foreach (var item in projected)
                {
                    var msg = item.Message;
                    if (msg == null)
                        continue;

                    var tokens = EstimateMessageTokens(msg);
                    var bytes = EstimateMessageBytes(msg);
                    if (msg.Role == AgentRole.User)
                    {
                        breakdown.UserMessageTokens += tokens;
                        breakdown.UserMessageBytes += bytes;
                    }
                    else if (msg.Role == AgentRole.Assistant)
                    {
                        breakdown.AssistantMessageTokens += tokens;
                        breakdown.AssistantMessageBytes += bytes;
                    }
                    else if (msg.Role == AgentRole.Tool)
                    {
                        breakdown.ToolResultTokens += tokens;
                        breakdown.ToolResultBytes += bytes;
                    }
                }

                bool anchored;
                var anchoredTokens = EstimateAnchoredContextTokens(session, tools, currentModelId, out anchored);
                breakdown.IsAnchoredToProvider = anchored;
                breakdown.UsedTokens = anchoredTokens;
                breakdown.FreeTokens = Math.Max(0, maxTokens - reserve - breakdown.UsedTokens);

                breakdown.TotalContextBytes = breakdown.SystemAndRulesBytes +
                                              breakdown.SummaryBytes +
                                              breakdown.ToolsBytes +
                                              breakdown.UserMessageBytes +
                                              breakdown.AssistantMessageBytes +
                                              breakdown.ToolResultBytes;
            }

            return breakdown;
        }

        private static long MeasureUtf8Bytes(string text)
        {
            if (string.IsNullOrEmpty(text))
                return 0;
            return Encoding.UTF8.GetByteCount(text);
        }

        private static long EstimateMessageBytes(AgentMessage message)
        {
            if (message == null)
                return 0;
            long bytes = MeasureUtf8Bytes(message.Content);
            if (message.Images != null)
            {
                foreach (var img in message.Images)
                {
                    if (img != null && !string.IsNullOrEmpty(img.Base64Data))
                        bytes += img.Base64Data.Length * 3L / 4L;
                }
            }
            if (message.ToolCalls != null)
            {
                foreach (var tc in message.ToolCalls)
                {
                    bytes += MeasureUtf8Bytes(tc.Name) + MeasureUtf8Bytes(tc.ArgumentsJson);
                }
            }
            return bytes;
        }

        public List<AgentMessage> BuildRequestMessage(ChatSession session)
        {
            if (session == null) return null;
            lock (session.SyncRoot)
            {
                if (session.Messages == null || session.Messages.Count == 0) return null;
                Dictionary<string, string> unused;
                var projected = ProjectActiveMessages(session, false, out unused);
                if (projected.Count == 0)
                    return new List<AgentMessage>();

                var selected = new List<AgentMessage>();
                var reserve = ContextBudget.CalculateMaintenanceReserve(MaxContextTokens);
                var inputBudget = Math.Max(1000, MaxContextTokens - Math.Min(ReserveOutputTokens, reserve));
                var usedTokens = EstimateTokens(BuildSystemPromptWithoutSummary(session)) + EstimateTokens(session.Summary);
                for (int i = projected.Count - 1; i >= 0; i--)
                {
                    var msg = projected[i].Message;
                    if (msg == null) continue;
                    var msgTokens = EstimateMessageTokens(msg);
                    if (selected.Count > 0 && (selected.Count >= MaxContextMessages || usedTokens + msgTokens > inputBudget))
                    {
                        break;
                    }
                    selected.Add(msg);
                    usedTokens += msgTokens;
                }
                selected.Reverse();
                while (selected.Count > 1 && selected[0].Role == AgentRole.Tool)
                {
                    selected.RemoveAt(0);
                }
                return selected;
            }
        }
        public string BuildEffectiveSystemPrompt(ChatSession session)
        {
            if (session == null) return string.Empty;
            lock (session.SyncRoot)
            {
                var prompt = BuildSystemPromptWithoutSummary(session);
                if (string.IsNullOrWhiteSpace(session.Summary))
                    return prompt;

                return prompt + "\n\n[早期对话摘要（系统自动压缩，供继续参考）：]\n" + session.Summary;
            }
        }

        private string BuildSystemPromptWithoutSummary(ChatSession session)
        {
            string basePrompt;
            string workspacePath;
            List<PlanStep> planSnapshot;
            lock (session.SyncRoot)
            {
                basePrompt = session.SystemPrompt ?? string.Empty;
                workspacePath = session.WorkspacePath;
                planSnapshot = session.CurrentPlan != null && session.CurrentPlan.Count > 0
                    ? new List<PlanStep>(session.CurrentPlan)
                    : null;
            }

            var sb = new StringBuilder(basePrompt);
            sb.AppendLine();
            sb.AppendLine();
            sb.AppendLine("## 运行环境");
            sb.AppendLine($"- 当前日期：{DateTime.Now:yyyy-MM-dd}");
            sb.AppendLine($"- 操作系统：{Environment.OSVersion}");

            if (!string.IsNullOrWhiteSpace(workspacePath) && Directory.Exists(workspacePath))
            {
                sb.AppendLine($"- 当前工作区：{workspacePath}（工具支持相对该目录的路径）");
                AppendTopLevelOverview(sb, workspacePath);

                var rules = TryLoadWorkspaceRules(workspacePath);
                if (!string.IsNullOrWhiteSpace(rules))
                {
                    sb.AppendLine();
                    sb.AppendLine("## 项目规则（自动加载自工作区）");
                    sb.AppendLine(rules);
                }
            }
            else
            {
                sb.AppendLine("- 当前工作区：未绑定（调用文件工具请使用绝对路径）");
            }

            try
            {
                var extra = AdditionalSystemPromptProvider?.Invoke();
                if (!string.IsNullOrWhiteSpace(extra))
                {
                    sb.AppendLine();
                    sb.AppendLine(extra.Trim());
                }
            }
            catch
            {
                // 忽略附加提示词加载失败
            }

            // 常驻锚定当前子任务清单，防止长对话或上下文折叠后遗忘用户的原始多条需求
            if (planSnapshot != null && planSnapshot.Count > 0)
            {
                sb.AppendLine();
                sb.AppendLine("## 当前会话子任务清单（常驻锚定，每完成一项请调用 update_plan 更新状态）");
                foreach (var step in planSnapshot)
                {
                    if (step == null || string.IsNullOrWhiteSpace(step.Title))
                        continue;
                    sb.Append("- [").Append(step.Status ?? "pending").Append("] ").AppendLine(step.Title);
                }
            }

            return sb.ToString();
        }

        private static void AppendTopLevelOverview(StringBuilder sb, string workspacePath)
        {
            try
            {
                var entries = new List<string>();
                foreach (var dir in Directory.GetDirectories(workspacePath))
                {
                    var name = Path.GetFileName(dir);
                    if (name == ".git" || name == "bin" || name == "obj" || name == "node_modules")
                        continue;
                    entries.Add(name + "/");
                    if (entries.Count >= 20) break;
                }
                if (entries.Count < 20)
                {
                    foreach (var file in Directory.GetFiles(workspacePath))
                    {
                        entries.Add(Path.GetFileName(file));
                        if (entries.Count >= 20) break;
                    }
                }
                if (entries.Count > 0)
                    sb.AppendLine("- 工作区顶层：" + string.Join(", ", entries));
            }
            catch
            {
                // 目录权限受限时静默跳过概览
            }
        }

        private static string TryLoadWorkspaceRules(string workspacePath)
        {
            string[] candidates = { "PORTAL_AGENT.md", "AGENTS.md", ".portalagent.md" };
            const int maxRuleChars = 4000;

            foreach (var fileName in candidates)
            {
                var fullPath = Path.Combine(workspacePath, fileName);
                if (!File.Exists(fullPath)) continue;

                try
                {
                    var text = File.ReadAllText(fullPath, Encoding.UTF8).Trim();
                    if (string.IsNullOrEmpty(text)) continue;

                    return text.Length > maxRuleChars
                        ? text.Substring(0, maxRuleChars) + "\n...[规则文件过长，已截断]"
                        : text;
                }
                catch
                {
                    return string.Empty;
                }
            }
            return string.Empty;
        }

        /// <summary>
        /// 按 Token 预算寻找合法的压缩切分边界（保证绝不拆开 Assistant(ToolCalls) 与其 Tool 结果）。
        /// manual=true 时目标 keep=0（支持单轮完整对话也手动压缩）。
        /// </summary>
        public int FindCompactSplitIndex(ChatSession session, bool manual = false, int fixedTokens = 0)
        {
            if (session == null || session.Messages == null) return -1;
            lock (session.SyncRoot)
            {
                var startIndex = GetStartIndex(session);
                var endIndex = session.Messages.Count;
                if (endIndex <= startIndex)
                    return -1;

                if (manual)
                {
                    // 手动压缩：允许归档至最近一个合法边界（包括末尾完整轮次）
                    for (int i = endIndex - 1; i > startIndex; i--)
                    {
                        if (IsLegalCutBoundary(session.Messages, i))
                            return i;
                    }
                    // 若只有一整轮已闭合的 User -> ... -> Assistant/Tool，允许全部归档进检查点
                    return IsLegalCutBoundary(session.Messages, endIndex) ? endIndex : -1;
                }

                // 自动压缩：优先按 Token 预算保留最近历史（上限 20k，不超过可用容量一半）
                var keepBudget = ContextBudget.CalculateKeepRecentBudget(MaxContextTokens, fixedTokens);
                Dictionary<string, string> unused;
                var projected = ProjectActiveMessages(session, false, out unused);
                if (projected.Count <= 2)
                    return -1;

                var retainedTokens = 0;
                var candidateOriginalIndex = -1;
                for (int i = projected.Count - 1; i >= 0; i--)
                {
                    var item = projected[i];
                    retainedTokens += EstimateMessageTokens(item.Message);
                    if (retainedTokens >= keepBudget)
                    {
                        candidateOriginalIndex = item.OriginalIndex;
                        break;
                    }
                }

                if (candidateOriginalIndex <= startIndex)
                {
                    // 回退到按消息条数寻找（兼容小窗口短对话）
                    if (endIndex - startIndex <= KeepRecentMessages + 1)
                        return -1;
                    candidateOriginalIndex = endIndex - KeepRecentMessages;
                }

                // 向前寻找最近的 User 合法边界
                for (int i = candidateOriginalIndex; i > startIndex; i--)
                {
                    if (session.Messages[i]?.Role == AgentRole.User && IsLegalCutBoundary(session.Messages, i))
                        return i;
                }
                // 向前找不到再向后寻找最近的 User 边界
                for (int i = candidateOriginalIndex + 1; i < endIndex - 1; i++)
                {
                    if (session.Messages[i]?.Role == AgentRole.User && IsLegalCutBoundary(session.Messages, i))
                        return i;
                }
                return -1;
            }
        }

        /// <summary>
        /// 分段压缩：当活跃历史本身超过单次模型窗口预算时，截取能放进 segmentTokenBudget 的最大合法前缀。
        /// </summary>
        public int FindSegmentedSplitIndex(ChatSession session, int segmentTokenBudget, int fixedTokens = 0)
        {
            if (session == null || session.Messages == null || segmentTokenBudget <= 0)
                return -1;

            lock (session.SyncRoot)
            {
                var startIndex = GetStartIndex(session);
                Dictionary<string, string> unused;
                var projected = ProjectActiveMessages(session, false, out unused);
                if (projected.Count == 0)
                    return -1;

                var available = segmentTokenBudget - Math.Max(0, fixedTokens);
                if (available <= 500)
                    return -1;

                var used = 0;
                var lastFitEndIndex = -1;
                foreach (var item in projected)
                {
                    var t = EstimateMessageTokens(item.Message);
                    if (used + t > available)
                        break;
                    used += t;
                    var candidateEnd = item.OriginalIndex + 1;
                    if (candidateEnd > startIndex && IsLegalCutBoundary(session.Messages, candidateEnd))
                    {
                        lastFitEndIndex = candidateEnd;
                    }
                }

                return lastFitEndIndex > startIndex ? lastFitEndIndex : -1;
            }
        }

        private static bool IsLegalCutBoundary(IList<AgentMessage> messages, int cutIndex)
        {
            if (cutIndex <= 0)
                return false;
            if (cutIndex >= messages.Count)
            {
                var last = messages[messages.Count - 1];
                return last != null && !(last.Role == AgentRole.Assistant && last.ToolCalls != null && last.ToolCalls.Count > 0);
            }

            var next = messages[cutIndex];
            if (next != null && next.Role == AgentRole.Tool)
                return false;

            var prev = messages[cutIndex - 1];
            if (prev != null && prev.Role == AgentRole.Assistant && prev.ToolCalls != null && prev.ToolCalls.Count > 0)
                return false;

            return true;
        }

        public bool ShouldAutoCompact(
            ChatSession session,
            IReadOnlyList<ToolDefinition> tools = null,
            string currentModelId = null)
        {
            if (session == null)
                return false;
            lock (session.SyncRoot)
            {
                bool unused;
                var estimated = EstimateAnchoredContextTokens(session, tools, currentModelId, out unused);
                return ContextBudget.IsUnderContextPressure(estimated, MaxContextTokens);
            }
        }
    }

}
