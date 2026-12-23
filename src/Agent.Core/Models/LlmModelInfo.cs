using System;

namespace Agent.Core.Models
{
    /// <summary>
    /// 供应商 /models 接口返回的模型元数据。
    /// </summary>
    public sealed class LlmModelInfo
    {
        public string Id { get; set; } = string.Empty;
        public int ContextLength { get; set; }
        public int MaxOutputTokens { get; set; }
    }

    /// <summary>
    /// 上下文窗口解析器：优先使用供应商接口返回的真实值，仅在接口未提供时按模型家族回退默认值。
    /// </summary>
    public static class ModelContextCatalog
    {
        public const int DefaultContextLength = 64000;

        public static int ResolveContextLength(string modelId, int providerReported, out bool fromProvider)
        {
            if (providerReported > 0)
            {
                fromProvider = true;
                return providerReported;
            }

            fromProvider = false;
            if (string.IsNullOrWhiteSpace(modelId))
                return DefaultContextLength;

            var name = modelId.Trim().ToLowerInvariant();

            if (name.Contains("gpt-4.1") || name.Contains("gemini-2") || name.Contains("gemini-1.5"))
                return 1048576;
            if (name.Contains("o1") || name.Contains("o3") || name.Contains("o4") || name.Contains("claude"))
                return 200000;
            if (name.Contains("grok"))
                return 131072;
            if (name.Contains("gpt-4o") ||
                name.Contains("gpt-4-turbo") ||
                name.Contains("deepseek") ||
                name.Contains("qwen") ||
                name.Contains("glm-4") ||
                name.Contains("kimi") ||
                name.Contains("moonshot") ||
                name.Contains("llama-3.1") ||
                name.Contains("llama-3.2") ||
                name.Contains("llama-3.3") ||
                name.Contains("llama-4") ||
                name.Contains("mistral") ||
                name.Contains("codestral"))
            {
                return 128000;
            }

            return DefaultContextLength;
        }
    }
}
