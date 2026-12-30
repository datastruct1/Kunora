using Agent.Core.Models;
using Agent.Core.Tools;
using System;
using System.Collections.Generic;

namespace Agent.View.Models
{
    public sealed class AiProviderProfileSetting
    {
        public string Id { get; set; } = string.Empty;
        public string Name { get; set; } = string.Empty;
        public string BaseUrl { get; set; } = string.Empty;
        public string ApiKey { get; set; } = string.Empty;
        public string ModelId { get; set; } = string.Empty;
        public List<string> SelectedModels { get; set; } = new List<string>();
        public Dictionary<string, int> ModelContextLengths { get; set; } =
            new Dictionary<string, int>(StringComparer.Ordinal);
        public string ReasoningEffort { get; set; } = string.Empty;
    }

    public class AiSetting
    {
        public string BaseUrl { get; set; } = string.Empty;
        public string ApiKey { get; set; } = string.Empty;
        public string ModelId { get; set; } = string.Empty;
        public List<string> SelectedModels { get; set; } = new List<string>();
        public Dictionary<string, int> ModelContextLengths { get; set; } =
            new Dictionary<string, int>(StringComparer.Ordinal);
        public string ReasoningEffort { get; set; } = string.Empty;
        public int TimeOutSeconds { get; set; } = 120;

        /// <summary>当前启用的供应商配置 ID。</summary>
        public string ActiveProviderId { get; set; } = string.Empty;

        /// <summary>全部已保存的供应商配置列表（重启后不丢失）。</summary>
        public List<AiProviderProfileSetting> Providers { get; set; } = new List<AiProviderProfileSetting>();

        /// <summary>工具审批策略：AskEveryTime（本次授权）或 FullAuto（完全授权）。</summary>
        public string ApprovalMode { get; set; } = nameof(ToolApprovalMode.AskEveryTime);

        /// <summary>可选：GitHub 更新包下载加速镜像前缀（留空直连 GitHub，例如 https://gh-proxy.com/）。</summary>
        public string UpdateMirrorUrl { get; set; } = string.Empty;

        /// <summary>用户手动禁用的工具名称列表（支持内置工具与 MCP 工具）。</summary>
        public List<string> DisabledTools { get; set; } = new List<string>();

        /// <summary>是否已展示首次启动说明提示。</summary>
        public bool HasSeenWelcomeTip { get; set; }

        public LlmOptions ToLlmOptions()
        {
            ToolApprovalMode parsedMode;
            if (!Enum.TryParse(ApprovalMode, true, out parsedMode))
            {
                parsedMode = ToolApprovalMode.AskEveryTime;
            }

            return new LlmOptions
            {
                BaseUrl = BaseUrl,
                ApiKey = ApiKey,
                ModelId = ModelId,
                ReasoningEffort = ReasoningEffort,
                TimeoutSeconds = TimeOutSeconds,
                ApprovalMode = parsedMode
            };
        }
    }
}
