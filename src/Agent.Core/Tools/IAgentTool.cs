using Newtonsoft.Json.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace Agent.Core.Tools
{
    /// <summary>
    /// 所有 Agent 工具（包括后续的西门子 TIA/S7 工具）统一实现的插座接口。
    /// </summary>
    public interface IAgentTool
    {
        /// <summary>工具唯一名称（仅限英文、数字、下划线，如 get_current_time）。</summary>
        string Name { get; }

        /// <summary>给大模型看的用途说明：写得越清晰，模型调用越准确。</summary>
        string Description { get; }

        /// <summary>工具风险等级。</summary>
        ToolRiskLevel RiskLevel { get; }

        /// <summary>参数的 JSON Schema 定义，告诉大模型应该传哪些字段。</summary>
        JObject ParametersSchema { get; }

        /// <summary>执行工具逻辑，返回给大模型阅读的文本结果。</summary>
        Task<string> ExecuteAsync(JObject arguments, CancellationToken cancellationToken = default(CancellationToken));
    }
}
