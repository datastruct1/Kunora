namespace Agent.Core.Agent
{
    public enum AgentEventType
    {
        TextDelta,
        ReasoningDelta,
        ToolCallStarted,
        ToolCallCompleted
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
    }
}
