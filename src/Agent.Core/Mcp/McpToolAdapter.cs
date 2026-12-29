using Agent.Core.Tools;
using Newtonsoft.Json.Linq;
using System;
using System.Threading;
using System.Threading.Tasks;

namespace Agent.Core.Mcp
{
    /// <summary>
    /// 将外部 MCP 工具适配为 KAgent 标准的 IAgentTool。
    /// </summary>
    public sealed class McpToolAdapter : IAgentTool
    {
        private readonly McpStdioClient _client;

        public McpToolAdapter(McpStdioClient client, McpToolInfo info, string serverName = "MCP")
        {
            _client = client ?? throw new ArgumentNullException(nameof(client));
            if (info == null)
                throw new ArgumentNullException(nameof(info));

            ServerName = string.IsNullOrWhiteSpace(serverName) ? "MCP" : serverName.Trim();
            Name = info.Name;
            Description = info.Description ?? string.Empty;
            ParametersSchema = info.InputSchema ?? new JObject
            {
                ["type"] = "object",
                ["properties"] = new JObject()
            };
            RiskLevel = GuessRiskLevel(info.Name);
        }

        public string ServerName { get; }

        public string Name { get; }
        public string Description { get; }
        public JObject ParametersSchema { get; }
        public ToolRiskLevel RiskLevel { get; }

        public Task<string> ExecuteAsync(
            JObject arguments,
            CancellationToken cancellationToken = default(CancellationToken))
        {
            return _client.CallToolAsync(Name, arguments ?? new JObject(), cancellationToken);
        }

        private static ToolRiskLevel GuessRiskLevel(string toolName)
        {
            var lower = (toolName ?? string.Empty).ToLowerInvariant();
            if (lower.Contains("download") || lower.Contains("delete") || lower.Contains("compile"))
                return ToolRiskLevel.Dangerous;
            if (lower.Contains("import") || lower.Contains("write") || lower.Contains("create") || lower.Contains("update") || lower.Contains("save"))
                return ToolRiskLevel.Write;
            return ToolRiskLevel.ReadOnly;
        }
    }
}
