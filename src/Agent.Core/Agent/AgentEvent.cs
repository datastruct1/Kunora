using Agent.Core.Models;
using System.Collections.Generic;

namespace Agent.Core.Agent
{
    public enum AgentEventType
    {
        TextDelta,
        ReasoningDelta,
        ToolCallStarted,
        ToolCallCompleted,
        ToolOutputDelta,
        UsageReported,
        PlanUpdated,
        ApprovalWaiting,
        ApprovalResolved,
        MaintenanceStatus
    }

    /// <summary>
    /// AgentRunner 向 UI 层汇报执行进度的结构化事件。
    /// </summary>
    public class AgentEvent
    {
        public AgentEventType Type { get; set; }
        public string TextDelta { get; set; }
        public string ReasoningDelta { get; set; }
        public string ToolName { get; set; }
        public string ToolArgumentsJson { get; set; }
        public string ToolResult { get; set; }
        public int PromptTokens { get; set; }
        public int CompletionTokens { get; set; }
        public int CacheReadTokens { get; set; }
        public int CacheWriteTokens { get; set; }
        public int ReasoningTokens { get; set; }
        public string MaintenanceMessage { get; set; }
        public IReadOnlyList<PlanStep> PlanSteps { get; set; }

        public static AgentEvent FromText(string text)
        {
            return new AgentEvent
            {
                Type = AgentEventType.TextDelta,
                TextDelta = text
            };
        }

        public static AgentEvent FromReasoning(string reasoning)
        {
            return new AgentEvent
            {
                Type = AgentEventType.ReasoningDelta,
                ReasoningDelta = reasoning
            };
        }

        public static AgentEvent ToolStarted(string toolName, string argumentsJson)
        {
            return new AgentEvent
            {
                Type = AgentEventType.ToolCallStarted,
                ToolName = toolName,
                ToolArgumentsJson = argumentsJson
            };
        }

        public static AgentEvent ToolCompleted(string toolName, string result)
        {
            return new AgentEvent
            {
                Type = AgentEventType.ToolCallCompleted,
                ToolName = toolName,
                ToolResult = result
            };
        }

        public static AgentEvent FromToolOutputDelta(string toolName, string chunk)
        {
            return new AgentEvent
            {
                Type = AgentEventType.ToolOutputDelta,
                ToolName = toolName,
                ToolResult = chunk
            };
        }

        public static AgentEvent FromUsage(
            int promptTokens,
            int completionTokens,
            int cacheReadTokens = 0,
            int cacheWriteTokens = 0,
            int reasoningTokens = 0)
        {
            return new AgentEvent
            {
                Type = AgentEventType.UsageReported,
                PromptTokens = promptTokens,
                CompletionTokens = completionTokens,
                CacheReadTokens = cacheReadTokens,
                CacheWriteTokens = cacheWriteTokens,
                ReasoningTokens = reasoningTokens
            };
        }

        public static AgentEvent FromMaintenance(string message)
        {
            return new AgentEvent
            {
                Type = AgentEventType.MaintenanceStatus,
                MaintenanceMessage = message ?? string.Empty
            };
        }

        public static AgentEvent FromPlanUpdated(IReadOnlyList<PlanStep> steps)
        {
            return new AgentEvent
            {
                Type = AgentEventType.PlanUpdated,
                PlanSteps = steps
            };
        }

        public static AgentEvent FromApprovalWaiting(string toolName)
        {
            return new AgentEvent
            {
                Type = AgentEventType.ApprovalWaiting,
                ToolName = toolName
            };
        }

        public static AgentEvent FromApprovalResolved(string toolName)
        {
            return new AgentEvent
            {
                Type = AgentEventType.ApprovalResolved,
                ToolName = toolName
            };
        }
    }
}
