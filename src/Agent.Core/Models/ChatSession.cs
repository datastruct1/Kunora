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
    /// 会话内的独立时间线分支（回溯重发时无损保留原分支，支持随时切换对比）。
    /// </summary>
    public sealed class ChatBranch
    {
        public string Id { get; set; } = Guid.NewGuid().ToString("N");
        public string Name { get; set; } = "主线";
        public string ParentBranchId { get; set; } = string.Empty;
        /// <summary>从父分支分叉时的用户轮次号（0 表示根主线）。</summary>
        public int ForkTurnNumber { get; set; }
        public DateTime CreatedAt { get; set; } = DateTime.Now;
        public DateTime UpdatedAt { get; set; } = DateTime.Now;

        public List<AgentMessage> Messages { get; set; } = new List<AgentMessage>();
        public string Summary { get; set; } = string.Empty;
        public int SummarizedMessageCount { get; set; }
        public int CompactionCount { get; set; }
        public string CheckpointId { get; set; } = string.Empty;
        public bool HasPrunedSinceCheckpoint { get; set; }
        public Dictionary<string, PrunedToolRecord> PrunedTools { get; set; } =
            new Dictionary<string, PrunedToolRecord>(StringComparer.Ordinal);
        public int LastPromptTokens { get; set; }
        public int LastCompletionTokens { get; set; }
        public int LastCacheReadTokens { get; set; }
        public int LastCacheWriteTokens { get; set; }
        public int LastReasoningTokens { get; set; }
        public string LastMeasuredModelId { get; set; } = string.Empty;
        public string LastMeasuredCheckpointId { get; set; } = string.Empty;
        public int LastMeasuredMessageCount { get; set; }
        public bool IsUsageStaleAfterMaintenance { get; set; }
        public List<PlanStep> CurrentPlan { get; set; } = new List<PlanStep>();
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
        /// <summary>当前激活分支 ID（为空表示尚未分叉的线性主线）。</summary>
        public string ActiveBranchId { get; set; } = string.Empty;
        /// <summary>会话内的全部分支快照列表（仅在发生回溯分叉后按需启用）。</summary>
        public List<ChatBranch> Branches { get; set; } = new List<ChatBranch>();

        [JsonIgnore]
        public object SyncRoot { get; } = new object();

        [JsonIgnore]
        public HashSet<string> ApprovedToolsInSession { get; } =
            new HashSet<string>(StringComparer.Ordinal);

        /// <summary>
        /// 将当前激活时间线及其上下文维护状态写回对应的分支快照（需在 SyncRoot 锁内调用）。
        /// </summary>
        public void SyncActiveBranchSnapshot()
        {
            if (Branches == null || Branches.Count == 0)
                return;

            var active = FindBranch(ActiveBranchId) ?? Branches[0];
            if (active == null)
                return;

            ActiveBranchId = active.Id;
            CopyActiveStateToBranch(active);
        }

        /// <summary>
        /// 在指定消息下标处无损分叉：先完整保留当前分支，再创建仅含前缀消息的新分支并切换过去（需在 SyncRoot 锁内调用）。
        /// </summary>
        public ChatBranch ForkBranchAt(int messageIndex, int forkTurnNumber)
        {
            if (Branches == null)
                Branches = new List<ChatBranch>();

            if (Branches.Count == 0)
            {
                var mainBranch = new ChatBranch
                {
                    Id = "main",
                    Name = "主线",
                    ParentBranchId = string.Empty,
                    ForkTurnNumber = 0,
                    CreatedAt = CreatedAt,
                    UpdatedAt = DateTime.Now
                };
                CopyActiveStateToBranch(mainBranch);
                Branches.Add(mainBranch);
                ActiveBranchId = mainBranch.Id;
            }
            else
            {
                SyncActiveBranchSnapshot();
            }

            var safeIdx = Math.Max(0, Math.Min(messageIndex, Messages != null ? Messages.Count : 0));
            var prefixMessages = new List<AgentMessage>();
            if (Messages != null)
            {
                for (int i = 0; i < safeIdx; i++)
                {
                    prefixMessages.Add(Messages[i]);
                }
            }

            var keepSummary = SummarizedMessageCount > 0 && SummarizedMessageCount <= safeIdx;
            var filteredPruned = new Dictionary<string, PrunedToolRecord>(StringComparer.Ordinal);
            if (PrunedTools != null)
            {
                foreach (var kv in PrunedTools)
                {
                    if (kv.Value != null && kv.Value.MessageIndex < safeIdx)
                    {
                        filteredPruned[kv.Key] = kv.Value;
                    }
                }
            }

            var nextIndex = Branches.Count;
            var newBranch = new ChatBranch
            {
                Id = Guid.NewGuid().ToString("N"),
                Name = $"分支 {nextIndex}",
                ParentBranchId = ActiveBranchId ?? string.Empty,
                ForkTurnNumber = Math.Max(1, forkTurnNumber),
                CreatedAt = DateTime.Now,
                UpdatedAt = DateTime.Now,
                Messages = prefixMessages,
                Summary = keepSummary ? (Summary ?? string.Empty) : string.Empty,
                SummarizedMessageCount = keepSummary ? SummarizedMessageCount : 0,
                CompactionCount = keepSummary ? CompactionCount : 0,
                CheckpointId = keepSummary ? (CheckpointId ?? string.Empty) : string.Empty,
                HasPrunedSinceCheckpoint = keepSummary && HasPrunedSinceCheckpoint && filteredPruned.Count > 0,
                PrunedTools = filteredPruned,
                LastPromptTokens = 0,
                LastCompletionTokens = 0,
                LastCacheReadTokens = 0,
                LastCacheWriteTokens = 0,
                LastReasoningTokens = 0,
                LastMeasuredModelId = string.Empty,
                LastMeasuredCheckpointId = string.Empty,
                LastMeasuredMessageCount = 0,
                IsUsageStaleAfterMaintenance = false,
                CurrentPlan = new List<PlanStep>()
            };

            Branches.Add(newBranch);
            ActiveBranchId = newBranch.Id;
            LoadBranchIntoActive(newBranch);
            UpdatedAt = DateTime.Now;
            return newBranch;
        }

        /// <summary>
        /// 切换到指定分支（需在 SyncRoot 锁内调用）。
        /// </summary>
        public bool SwitchToBranch(string branchId)
        {
            if (string.IsNullOrWhiteSpace(branchId) || Branches == null || Branches.Count == 0)
                return false;

            var target = FindBranch(branchId);
            if (target == null)
                return false;

            if (string.Equals(ActiveBranchId, target.Id, StringComparison.Ordinal))
                return false;

            SyncActiveBranchSnapshot();
            ActiveBranchId = target.Id;
            LoadBranchIntoActive(target);
            UpdatedAt = DateTime.Now;
            return true;
        }

        /// <summary>
        /// 删除指定分支（至少保留 1 条分支；若删除当前激活分支则自动切回剩余分支，需在 SyncRoot 锁内调用）。
        /// </summary>
        public bool DeleteBranch(string branchId)
        {
            if (string.IsNullOrWhiteSpace(branchId) || Branches == null || Branches.Count <= 1)
                return false;

            var idx = -1;
            for (int i = 0; i < Branches.Count; i++)
            {
                if (Branches[i] != null && string.Equals(Branches[i].Id, branchId, StringComparison.Ordinal))
                {
                    idx = i;
                    break;
                }
            }
            if (idx < 0)
                return false;

            var deletingActive = string.Equals(ActiveBranchId, branchId, StringComparison.Ordinal);
            if (!deletingActive)
            {
                SyncActiveBranchSnapshot();
            }

            Branches.RemoveAt(idx);

            if (deletingActive)
            {
                var fallback = FindBranch("main") ?? Branches[0];
                ActiveBranchId = fallback.Id;
                LoadBranchIntoActive(fallback);
            }

            UpdatedAt = DateTime.Now;
            return true;
        }

        private ChatBranch FindBranch(string branchId)
        {
            if (string.IsNullOrWhiteSpace(branchId) || Branches == null)
                return null;

            for (int i = 0; i < Branches.Count; i++)
            {
                var b = Branches[i];
                if (b != null && string.Equals(b.Id, branchId, StringComparison.Ordinal))
                    return b;
            }
            return null;
        }

        private void CopyActiveStateToBranch(ChatBranch branch)
        {
            branch.Messages = Messages != null ? new List<AgentMessage>(Messages) : new List<AgentMessage>();
            branch.Summary = Summary ?? string.Empty;
            branch.SummarizedMessageCount = SummarizedMessageCount;
            branch.CompactionCount = CompactionCount;
            branch.CheckpointId = CheckpointId ?? string.Empty;
            branch.HasPrunedSinceCheckpoint = HasPrunedSinceCheckpoint;
            branch.PrunedTools = PrunedTools != null
                ? new Dictionary<string, PrunedToolRecord>(PrunedTools, StringComparer.Ordinal)
                : new Dictionary<string, PrunedToolRecord>(StringComparer.Ordinal);
            branch.LastPromptTokens = LastPromptTokens;
            branch.LastCompletionTokens = LastCompletionTokens;
            branch.LastCacheReadTokens = LastCacheReadTokens;
            branch.LastCacheWriteTokens = LastCacheWriteTokens;
            branch.LastReasoningTokens = LastReasoningTokens;
            branch.LastMeasuredModelId = LastMeasuredModelId ?? string.Empty;
            branch.LastMeasuredCheckpointId = LastMeasuredCheckpointId ?? string.Empty;
            branch.LastMeasuredMessageCount = LastMeasuredMessageCount;
            branch.IsUsageStaleAfterMaintenance = IsUsageStaleAfterMaintenance;
            branch.CurrentPlan = CurrentPlan != null ? new List<PlanStep>(CurrentPlan) : new List<PlanStep>();
            branch.UpdatedAt = DateTime.Now;
        }

        private void LoadBranchIntoActive(ChatBranch branch)
        {
            Messages = branch.Messages != null ? new List<AgentMessage>(branch.Messages) : new List<AgentMessage>();
            Summary = branch.Summary ?? string.Empty;
            SummarizedMessageCount = branch.SummarizedMessageCount;
            CompactionCount = branch.CompactionCount;
            CheckpointId = branch.CheckpointId ?? string.Empty;
            HasPrunedSinceCheckpoint = branch.HasPrunedSinceCheckpoint;
            PrunedTools = branch.PrunedTools != null
                ? new Dictionary<string, PrunedToolRecord>(branch.PrunedTools, StringComparer.Ordinal)
                : new Dictionary<string, PrunedToolRecord>(StringComparer.Ordinal);
            LastPromptTokens = branch.LastPromptTokens;
            LastCompletionTokens = branch.LastCompletionTokens;
            LastCacheReadTokens = branch.LastCacheReadTokens;
            LastCacheWriteTokens = branch.LastCacheWriteTokens;
            LastReasoningTokens = branch.LastReasoningTokens;
            LastMeasuredModelId = branch.LastMeasuredModelId ?? string.Empty;
            LastMeasuredCheckpointId = branch.LastMeasuredCheckpointId ?? string.Empty;
            LastMeasuredMessageCount = branch.LastMeasuredMessageCount;
            IsUsageStaleAfterMaintenance = branch.IsUsageStaleAfterMaintenance;
            CurrentPlan = branch.CurrentPlan != null ? new List<PlanStep>(branch.CurrentPlan) : new List<PlanStep>();
        }



      
    }
}
