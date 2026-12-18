using Agent.Core.Models;
using System.Collections.Generic;

namespace Agent.View.Models
{
    public class AiSetting
    {
        public string BaseUrl { get; set; } = string.Empty;
        public string ApiKey { get; set; } = string.Empty;
        public string ModelId { get; set; } = string.Empty;
        public List<string> SelectedModels { get; set; } = new List<string>();
        public string ReasoningEffort { get; set; } = string.Empty;
        public int TimeOutSeconds { get; set; } = 120;

        public LlmOptions ToLlmOptions()
        {
            return new LlmOptions
            {
                BaseUrl = BaseUrl,
                ApiKey = ApiKey,
                ModelId = ModelId,
                ReasoningEffort = ReasoningEffort,
                TimeoutSeconds = TimeOutSeconds
            };
        }
    }
}
