namespace Agent.Core.Models
{
    /// <summary>
    /// 复杂任务的单个计划步骤（供 update_plan 工具与界面进度条共用）。
    /// </summary>
    public class PlanStep
    {
        public string Title { get; set; } = string.Empty;

        /// <summary>pending / in_progress / completed / skipped</summary>
        public string Status { get; set; } = "pending";
    }
}
