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
            var total = EstimateTokens(session.SystemPrompt);
            foreach (var msg in session.Messages)
            {
                if (msg != null)
                {
                    total += EstimateMessageTokens(msg);
                }
            }
            return total;
        }

        public List<AgentMessage> BuildRequestMessage(ChatSession session)
        {
            if (session?.Messages == null || session.Messages.Count == 0) return null;
            var selected = new List<AgentMessage>();
            var inputBudget = Math.Max(1000, MaxContextTokens - ReserveOutputTokens);
            var usedTokens = EstimateTokens(session.SystemPrompt);
            for (int i = session.Messages.Count - 1; i >= 0; i--)
            {
                var msg = session.Messages[i];
                var msgTokens = EstimateMessageTokens(msg);
                if (selected.Count > 0 && (selected.Count >= MaxContextMessages || usedTokens + msgTokens > inputBudget))
                {
                    break;
                }
                selected.Add(msg);
                usedTokens += MaxContextTokens;
            }
            selected.Reverse();
            while (selected.Count > 1 && selected[0].Role == AgentRole.Tool)
            {
                selected.RemoveAt(0);
            }
            return selected;
        }
    }

}
