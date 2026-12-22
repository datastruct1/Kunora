using Agent.Core.Models;
using System;
using System.Collections.Generic;
using System.Text;

namespace Agent.Core.Agent
{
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
                var total = EstimateTokens(session.SystemPrompt) + EstimateTokens(session.Summary);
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

        public List<AgentMessage> BuildRequestMessage(ChatSession session)
        {
            if (session == null) return null;
            lock (session.SyncRoot)
            {
                if (session.Messages == null || session.Messages.Count == 0) return null;
                var startIndex = GetStartIndex(session);
                var selected = new List<AgentMessage>();
                var inputBudget = Math.Max(1000, MaxContextTokens - ReserveOutputTokens);
                var usedTokens = EstimateTokens(session.SystemPrompt) + EstimateTokens(session.Summary);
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
                if (string.IsNullOrWhiteSpace(session.Summary)) return session.SystemPrompt;
                return (session.SystemPrompt ?? string.Empty) + "\n[早期对话摘要（系统自动压缩，供继续参考）：]\n" + session.Summary;
            }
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
