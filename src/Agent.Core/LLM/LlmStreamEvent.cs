using System;
using System.Collections.Generic;
using System.Text;

namespace Agent.Core.LLM
{
    public enum LlmStreamEventType
    {
        TextDelta,
        ReasoningDelta,
        ToolCallDelta,
        Finished,
        Usage
    }
    public class LlmStreamEvent
    {
        public LlmStreamEventType Type { get; set; }
        // Type == TextDelta
        public string TextDelta { get; set; }

        // Type == ReasoningDelta
        public string ReasoningDelta { get; set; }

        // Type == ToolCallDelta（流式下参数 JSON 是分片到达的，靠 ToolCallIndex 拼接）
        public int ToolCallIndex { get; set; }
        public string ToolCallId { get; set; }
        public string ToolNameDelta { get; set; }
        public string ToolArgumentsDelta { get; set; }
        public int PromptTokens { get; set; }
        public int CompletionTokens { get; set; }
        public int TotalTokens { get; set; }
        public int CacheReadTokens { get; set; }
        public int CacheWriteTokens { get; set; }
        public int ReasoningTokens { get; set; }

        // Type == Finished（如 "stop"、"tool_calls"、"length"）
        public string FinishReason { get; set; }
        public static LlmStreamEvent FromText(string text)
        {
            return new LlmStreamEvent
            {
                Type = LlmStreamEventType.TextDelta,
                TextDelta = text,
            };
        }

        public static LlmStreamEvent FromReasoning(string reasoning)
        {
            return new LlmStreamEvent
            {
                Type = LlmStreamEventType.ReasoningDelta,
                ReasoningDelta = reasoning
            };
        }
        public static LlmStreamEvent FromToolCallDelta(int index, string id, string nameDelta, string argsDelta)
        {
            return new LlmStreamEvent
            {
                Type = LlmStreamEventType.ToolCallDelta,
                ToolCallIndex = index,
                ToolCallId = id,
                ToolNameDelta = nameDelta,
                ToolArgumentsDelta = argsDelta
            };
        }
        public static LlmStreamEvent FromFinished(string finished)
        {
            return new LlmStreamEvent
            {
                Type = LlmStreamEventType.Finished,
                FinishReason = finished
            };
        }
        public static LlmStreamEvent FromUsage(
            int promptTokens,
            int completionTokens,
            int totalTokens,
            int cacheReadTokens = 0,
            int cacheWriteTokens = 0,
            int reasoningTokens = 0)
        {
            return new LlmStreamEvent
            {
                Type = LlmStreamEventType.Usage,
                PromptTokens = promptTokens,
                CompletionTokens = completionTokens,
                TotalTokens = totalTokens,
                CacheReadTokens = cacheReadTokens,
                CacheWriteTokens = cacheWriteTokens,
                ReasoningTokens = reasoningTokens
            };
        }
    }
}
