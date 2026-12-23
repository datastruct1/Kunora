using Agent.Core.Tools;
using System;
using System.Collections.Generic;
using System.Text;

namespace Agent.Core.Models
{
    /// <summary>
    /// Core 层使用的模型连接配置（与 View 层的 AiSetting 解耦）。
    /// </summary>
    public class LlmOptions
    {
        public string BaseUrl { get; set; } = string.Empty;
        public string ApiKey { get; set; } = string.Empty;
        public string ModelId { get; set; } = string.Empty;
        public string ReasoningEffort { get; set; } = string.Empty;
        public bool IncludeUsage { get; set; } = true;
        public int TimeoutSeconds { get; set; } = 120;
        public ToolApprovalMode ApprovalMode { get; set; } = ToolApprovalMode.AskEveryTime;
    }
}
