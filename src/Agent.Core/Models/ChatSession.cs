using Newtonsoft.Json;
using System;
using System.Collections.Generic;
using System.Text;

namespace Agent.Core.Models
{
    /// <summary>
    /// 已通过上下文智能裁剪移除的工具调用记录（仅在请求投影时生效，保留原始聊天记录）。
    /// </summary>
    public sealed class PrunedToolRecord
    {
        public string ToolCallId { get; set; } = string.Empty;
        public string ToolName { get; set; } = string.Empty;
        public string Outcome { get; set; } = "ok";
        public string Reason { get; set; } = string.Empty;
        public int MessageIndex { get; set; }
        public string CheckpointId { get; set; } = string.Empty;
    }

    /// <summary>
    /// 完整会话：包含系统提示词与多轮消息历史。
    /// </summary>
    public class ChatSession
    {
        public const string DefaultSystemPrompt =
            "你是 Kunora，一位面向软件开发、自动化与日常工程任务的通用桌面智能体助手。\n\n" +
            "## 工作准则\n" +
            "1. **主动拆分子任务**：当用户提出包含 2 个及以上目标或步骤的任务时，**第一步先调用 `update_plan`** 将需求拆分为清晰有序的子任务列表（将当前项标为 `in_progress`），每完成一项及时调用 `update_plan` 标为 `completed`，确保右侧「任务进度」实时同步且不遗漏任何需求。\n" +
            "2. **先查再改**：修改或评论任何文件前，先用 `read_file` 或 `search_file` 确认真实内容，严禁凭猜测编造路径、API 或代码。\n" +
            "3. **最小改动**：修改已有文件优先使用 `edit_file` 做局部精确替换，不要无故用 `write_file` 整文件覆盖。\n" +
            "4. **善用已挂载能力**：优先使用当前已启用的内置工具与外部 MCP 服务，并严格遵循已启用的领域 Skills 规范。\n" +
            "5. **尊重审批**：工具调用若被用户拒绝，立刻停止强行重试，结合用户的反馈（如有）询问或调整方案。\n" +
            "6. **遇到阻塞先确认**：需求存在歧义、涉及危险命令或影响范围较大时，先简明向用户说明并确认。\n" +
            "7. **表达风格**：使用简洁务实的中文回答，引用文件路径与关键符号，结论先行；完成修改后对照子任务清单逐项汇报结果及验证情况。";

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
        /// <summary>当前生效的上下文检查点 ID（每次压缩更新）。</summary>
        public string CheckpointId { get; set; } = string.Empty;
        /// <summary>当前检查点之后是否已执行过工具调用智能裁剪（每轮压缩后重置）。</summary>
        public bool HasPrunedSinceCheckpoint { get; set; }
        /// <summary>已裁剪的工具调用映射（ToolCallId -> 裁剪记录），仅影响请求投影不删历史。</summary>
        public Dictionary<string, PrunedToolRecord> PrunedTools { get; set; } =
            new Dictionary<string, PrunedToolRecord>(StringComparer.Ordinal);
        /// <summary>当前会话独立的工具审批策略（为空时跟随全局设置）。</summary>
        public string ApprovalMode { get; set; } = string.Empty;
        public int LastPromptTokens { get; set; }
        public int LastCompletionTokens { get; set; }
        public int LastCacheReadTokens { get; set; }
        public int LastCacheWriteTokens { get; set; }
        public int LastReasoningTokens { get; set; }
        /// <summary>上次真实测量用量对应的模型 ID、检查点 ID 与消息条数锚点。</summary>
        public string LastMeasuredModelId { get; set; } = string.Empty;
        public string LastMeasuredCheckpointId { get; set; } = string.Empty;
        public int LastMeasuredMessageCount { get; set; }
        /// <summary>执行裁剪/压缩后标记旧用量已过期，直到下次模型响应刷新。</summary>
        public bool IsUsageStaleAfterMaintenance { get; set; }
        /// <summary>当前会话累计消耗总 Token 数（历次请求输入+输出累加）。</summary>
        public long TotalTokensConsumed { get; set; }
        public long TotalInputTokens { get; set; }
        public long TotalOutputTokens { get; set; }
        public long TotalCacheReadTokens { get; set; }
        public long TotalCacheWriteTokens { get; set; }
        public long TotalReasoningTokens { get; set; }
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
