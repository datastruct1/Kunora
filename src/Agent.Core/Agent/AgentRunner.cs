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
        public int MaxContextMessages { get; set; } = 60;
        public int MaxContextChars { get; set; } = 60000;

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
            CancellationToken cancellationToken = default(CancellationToken))
        {
            if (options == null)
                throw new ArgumentNullException(nameof(options));
            if (session == null)
                throw new ArgumentNullException(nameof(session));

            var toolDefinitions = _tools.GetDefinitions();

            for (var step = 0; step < MaxSteps; step++)
            {
                cancellationToken.ThrowIfCancellationRequested();

                // 1. 组装本轮请求：系统提示词 + 裁剪后的上下文窗口 + 工具说明书
                var request = new LlmRequest
                {
                    SystemPrompt = session.SystemPrompt,
                    Messages = BuildContextWindow(session.Messages),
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
                });

                await _llm.StreamChatAsync(options, request, streamCollector, cancellationToken)
                    .ConfigureAwait(false);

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
                        session.Messages.Add(AgentMessage.Assistant(assistantText));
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
                    if (_tools.TryGet(tc.Name, out var tool)
                        && tool.RiskLevel != ToolRiskLevel.ReadOnly
                        && _toolApprovalService != null)
                    {
                        var approvaled = await _toolApprovalService
                            .ApprovalAsync(tc, tool.RiskLevel, cancellationToken).ConfigureAwait(false);
                        if (!approvaled)
                        {
                            const string deniedMsg = "错误：用户拒绝了本次工具调用，请勿强制重试，请向用户确认或改用其他方案。";
                            progress?.Report(AgentEvent.ToolCompleted(tc.Name, "[用户已拒绝执行]"));
                            toolResultMessages.Add(AgentMessage.ToolResult(tc.Id, deniedMsg));
                            continue;
                        }
                    }
                    var result = await _tools.ExecuteAsync(tc.Name, tc.ArgumentsJson, cancellationToken)
                        .ConfigureAwait(false);
                    progress?.Report(AgentEvent.ToolCompleted(tc.Name, result));

                    toolResultMessages.Add(AgentMessage.ToolResult(tc.Id, result));
                }

                session.Messages.Add(assistantToolMessage);
                session.Messages.AddRange(toolResultMessages);
            }

            // 防止模型死循环调用工具：达到上限后禁用工具再做一次收尾总结
            await RunFinalSummaryAsync(options, session, progress, cancellationToken)
                .ConfigureAwait(false);
        }

        private async Task RunFinalSummaryAsync(
            LlmOptions options,
            ChatSession session,
            IProgress<AgentEvent> progress,
            CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var summaryPrompt = (session.SystemPrompt ?? string.Empty) +
                "\n[系统提示：已达到本轮最大工具调用步数上限，请勿再调用工具，直接基于已有工具结果向用户汇报已完成的工作与当前进度。]";

            var summaryRequest = new LlmRequest
            {
                SystemPrompt = summaryPrompt,
                Messages = BuildContextWindow(session.Messages),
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
            });

            await _llm.StreamChatAsync(options, summaryRequest, summaryCollector, cancellationToken)
                .ConfigureAwait(false);

            var summaryText = summaryBuilder.ToString();
            if (!string.IsNullOrWhiteSpace(summaryText))
            {
                session.Messages.Add(AgentMessage.Assistant(summaryText));
            }
            else
            {
                var limitNote = $"\n[已达到最大工具调用步数（{MaxSteps} 步），自动停止执行]";
                progress?.Report(AgentEvent.FromText(limitNote));
                session.Messages.Add(AgentMessage.Assistant(limitNote));
            }
        }

        private List<AgentMessage> BuildContextWindow(IReadOnlyList<AgentMessage> allMessages)
        {
            if (allMessages == null || allMessages.Count == 0)
                return new List<AgentMessage>();

            var selected = new List<AgentMessage>();
            var totalChars = 0;

            for (var i = allMessages.Count - 1; i >= 0; i--)
            {
                var msg = allMessages[i];
                var msgChars = msg.Content?.Length ?? 0;

                if (selected.Count > 0 &&
                    (selected.Count >= MaxContextMessages || totalChars + msgChars > MaxContextChars))
                {
                    break;
                }

                selected.Add(msg);
                totalChars += msgChars;
            }

            selected.Reverse();

            // 协议保护：裁剪后的窗口不能以孤立的 Tool 消息开头，否则模型接口会报 400
            while (selected.Count > 1 && selected[0].Role == AgentRole.Tool)
            {
                selected.RemoveAt(0);
            }

            return selected;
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
