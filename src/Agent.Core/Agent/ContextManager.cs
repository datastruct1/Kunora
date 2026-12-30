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
        public int CompactionCount { get; set; }
        public int SummarizedMessageCount { get; set; }
        public int ActiveMessageCount { get; set; }
        public int ToolCount { get; set; }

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

        public int EstimateSessionTokens(ChatSession session)
        {
            if (session is null) return 0;
            lock (session.SyncRoot)
            {
                var startIndex = GetStartIndex(session);
                var total = EstimateTokens(BuildSystemPromptWithoutSummary(session)) + EstimateTokens(session.Summary);
                var totalCount = session.Messages.Count;
                for (int i = startIndex; i < totalCount; i++)
                {
                    var msg = PrepareMessageForRequest(session.Messages[i], i, totalCount);
                    if (msg != null)
                    {
                        total += EstimateMessageTokens(msg);
                    }
                }

                return total;
            }
        }

        public ContextBreakdown AnalyzeBreakdown(ChatSession session, IReadOnlyList<ToolDefinition> tools)
        {
            var breakdown = new ContextBreakdown
            {
                MaxTokens = Math.Max(1, MaxContextTokens)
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

                var sysPrompt = BuildSystemPromptWithoutSummary(session);
                breakdown.SystemAndRulesTokens = EstimateTokens(sysPrompt);
                breakdown.SystemAndRulesBytes = MeasureUtf8Bytes(sysPrompt);
                breakdown.SummaryTokens = EstimateTokens(session.Summary);
                breakdown.SummaryBytes = MeasureUtf8Bytes(session.Summary);

                for (int i = startIndex; i < totalCount; i++)
                {
                    var msg = PrepareMessageForRequest(session.Messages[i], i, totalCount);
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

                var estimatedTotal = breakdown.SystemAndRulesTokens +
                                     breakdown.SummaryTokens +
                                     breakdown.ToolsTokens +
                                     breakdown.UserMessageTokens +
                                     breakdown.AssistantMessageTokens +
                                     breakdown.ToolResultTokens;

                breakdown.UsedTokens = session.LastPromptTokens > 0
                    ? session.LastPromptTokens
                    : estimatedTotal;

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
                var startIndex = GetStartIndex(session);
                var selected = new List<AgentMessage>();
                var inputBudget = Math.Max(1000, MaxContextTokens - ReserveOutputTokens);
                var usedTokens = EstimateTokens(BuildSystemPromptWithoutSummary(session)) + EstimateTokens(session.Summary);
                var totalCount = session.Messages.Count;
                for (int i = totalCount - 1; i >= startIndex; i--)
                {
                    var msg = PrepareMessageForRequest(session.Messages[i], i, totalCount);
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

        public int FindCompactSplitIndex(ChatSession session)
        {
            if (session == null) return -1;
            lock (session.SyncRoot)
            {
                var startIndex = GetStartIndex(session);
                var endIndex = session.Messages.Count;
                if (endIndex - startIndex <= KeepRecentMessages + 1) return -1;
                var split = endIndex - KeepRecentMessages;
                for (int i = split; i >= startIndex + 1; i--)
                {
                    if (session.Messages[i]?.Role == AgentRole.User)
                    {
                        return i;
                    }
                }
                for (int i = split + 1; i < endIndex - 1; i++)
                {
                    if (session.Messages[i]?.Role == AgentRole.User)
                    {
                        return i;
                    }
                }
                return -1;
            }
        }
        public bool ShouldAutoCompact(ChatSession session)
        {
            if (session == null)
                return false;
            lock (session.SyncRoot)
            {
                if (FindCompactSplitIndex(session) < 0)
                    return false;

                var threshold = (int)(MaxContextTokens * AutoCompactRatio);
                return EstimateSessionTokens(session) >= threshold;
            }
        }
    }

}
