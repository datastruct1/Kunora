using Agent.Core.Models;

namespace Agent.View.Models
{
    public class AiSetting
    {
        public string BaseUrl { get; set; } = string.Empty;
        public string ApiKey { get; set; } = string.Empty;
        public string ModelId { get; set; } = string.Empty;
        public int TimeOutSeconds { get; set; } = 120;

        public LlmOptions ToLlmOptions()
        {
            return new LlmOptions
            {
                BaseUrl = BaseUrl,
                ApiKey = ApiKey,
                ModelId = ModelId,
                TimeoutSeconds = TimeOutSeconds
            };
        }
    }
}
