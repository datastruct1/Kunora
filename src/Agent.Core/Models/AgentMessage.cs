using System;
using System.Collections.Generic;
using System.Text;

namespace Agent.Core.Models
{ 
    /// <summary>
    /// 标准对话与智能体消息，包括回复与工具调用消息
    /// </summary>
    public class AgentMessage
    {
        public string Id { get; set; } = Guid.NewGuid().ToString("N");
        public AgentRole Role;
        public string Content { get; set; } = string.Empty;
        public DateTime TimeStamp = DateTime.Now;
        public List<ToolCall> ToolCalls = new List<ToolCall>();
        //当role为tool时，关联自身的ToolCall.Id
        public string ToolCallId { get; set; } = string.Empty;

        public static AgentMessage System(string content)
        {
            return new AgentMessage { Role = AgentRole.System, Content = content ?? string.Empty };
        }
        public static AgentMessage User(string content)
        {
            return new AgentMessage { Role = AgentRole.User, Content = content ?? string.Empty };
        }
        public static AgentMessage Assistant(string content)
        {
            return new AgentMessage { Role = AgentRole.Assistant, Content = content ?? string.Empty };
        }
        public static AgentMessage ToolResult(string toolCallId,string content)
        {
            return new AgentMessage {Id = toolCallId, Role = AgentRole.Tool, Content = content ?? string.Empty };
        }
    }
}
