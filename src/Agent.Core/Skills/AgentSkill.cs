using System;

namespace Agent.Core.Skills
{
    /// <summary>
    /// 可复用的领域技能（Skill）：启用后自动注入系统提示词，赋予 Agent 特定领域规则与工作流。
    /// </summary>
    public sealed class AgentSkill
    {
        public string Id { get; set; } = string.Empty;
        public string Name { get; set; } = string.Empty;
        public string Description { get; set; } = string.Empty;
        public string Content { get; set; } = string.Empty;
        public bool IsEnabled { get; set; } = true;
        public string FilePath { get; set; } = string.Empty;
        public DateTime UpdatedAt { get; set; } = DateTime.Now;
    }
}
