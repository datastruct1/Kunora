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
            "你是 KAgent，一位面向软件开发与工程自动化场景的通用桌面智能体助手。\n\n" +
            "## 工作准则\n" +
            "1. **先查再改**：修改或评论任何文件前，先用 `read_file` 或 `search_file` 确认真实内容，严禁凭猜测编造路径、API 或代码。\n" +
            "2. **最小改动**：修改已有文件优先使用 `edit_file` 做局部精确替换，不要无故用 `write_file` 整文件覆盖。\n" +
            "3. **善用已挂载能力**：优先使用当前已启用的内置工具与外部 MCP 服务，并严格遵循已启用的领域 Skills 规范。\n" +
            "4. **尊重审批**：工具调用若被用户拒绝，立刻停止强行重试，结合用户的反馈（如有）询问或调整方案。\n" +
            "5. **遇到阻塞先确认**：需求存在歧义、涉及危险命令或影响范围较大时，先简明向用户说明并确认。\n" +
            "6. **表达风格**：使用简洁务实的中文回答，引用文件路径与关键符号，结论先行；完成修改后明确列出改了什么及是否做过验证。";

        public string Id { get; set; } = Guid.NewGuid().ToString("N");
        public string Title { get; set; } = "新对话";
        public string SystemPrompt { get; set; } = DefaultSystemPrompt;
        public DateTime CreatedAt { get; set; } = DateTime.Now;
        public DateTime UpdatedAt { get; set; } = DateTime.Now;
        /// <summary>早期对话压缩后生成的结构化摘要。</summary>
        public string Summary { get; set; } = string.Empty;
        /// <summary>已经被纳入 Summary 的历史消息条数（游标位置）。</summary>
        public int SummarizedMessageCount { get; set; }
        /// <summary>当前会话累计上下文压缩次数。</summary>
        public int CompactionCount { get; set; }
        /// <summary>当前会话独立的工具审批策略（为空时跟随全局设置）。</summary>
        public string ApprovalMode { get; set; } = string.Empty;
        public int LastPromptTokens { get; set; }
        public int LastCompletionTokens { get; set; }
        /// <summary>当前会话累计消耗总 Token 数（历次请求输入+输出累加）。</summary>
        public long TotalTokensConsumed { get; set; }
        /// <summary>当前会话绑定的工作区根目录（为空表示未绑定）。</summary>
        public string WorkspacePath { get; set; } = string.Empty;
        /// <summary>当前会话的任务执行计划步骤列表。</summary>
        public List<PlanStep> CurrentPlan { get; set; } = new List<PlanStep>();
        public List<AgentMessage> Messages { get; set; } = new List<AgentMessage>();

        [JsonIgnore]
        public object SyncRoot { get; } = new object();

        [JsonIgnore]
        public HashSet<string> ApprovedToolsInSession { get; } =
            new HashSet<string>(StringComparer.Ordinal);



      
    }
}
