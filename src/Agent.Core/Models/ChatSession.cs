using Newtonsoft.Json;
using System;
using System.Collections.Generic;
using System.Text;

namespace Agent.Core.Models
{
    /// <summary>
    /// 完整会话：包含系统提示词与多轮消息历史。
    /// </summary>
    public class ChatSession
    {
        public const string DefaultSystemPrompt =
            "你是 Portal Agent，一位专注西门子工业自动化（TIA Portal / S7 / SCL）与软件工程的桌面智能助手。" +
            "回答请准确、结构清晰、简洁务实。";

        public string Id { get; set; } = Guid.NewGuid().ToString("N");
        public string Title { get; set; } = "新对话";
        public string SystemPrompt { get; set; } = DefaultSystemPrompt;
        public DateTime CreatedAt { get; set; } = DateTime.Now;
        public DateTime UpdatedAt { get; set; } = DateTime.Now;
        /// <summary>早期对话压缩后生成的结构化摘要。</summary>
        public string Summary { get; set; } = string.Empty;
        /// <summary>已经被纳入 Summary 的历史消息条数（游标位置）。</summary>
        public int SummarizedMessageCount { get; set; }
        public int LastPromptTokens { get; set; }
        public int LastCompletionTokens { get; set; }
        public List<AgentMessage> Messages { get; set; } = new List<AgentMessage>();

        [JsonIgnore]
        public object SyncRoot { get; } = new object();



      
    }
}
