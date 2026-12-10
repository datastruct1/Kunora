using Agent.Core.Models;
using System;
using System.Collections.Generic;
using System.Text;

namespace Agent.Core.LLM
{
    public class LlmRequest
    {
        public string SystemPrompt { get;set;  }
        public IReadOnlyList<AgentMessage> Messages { get; set; }= new List<AgentMessage>();
        public IReadOnlyList<ToolDefinition> Tools { get; set; } = new List<ToolDefinition>();
    }
}
