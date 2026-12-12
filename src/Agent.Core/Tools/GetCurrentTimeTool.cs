using Newtonsoft.Json.Linq;
using System;
using System.Threading;
using System.Threading.Tasks;

namespace Agent.Core.Tools
{
    /// <summary>
    /// 示例工具 1：获取当前本机系统时间（最简无参工具，供你仿写其他工具时参考）。
    /// </summary>
    public class GetCurrentTimeTool : IAgentTool
    {
        public string Name => "get_current_time";

        public string Description => "获取当前本机的准确日期、时间与星期。当用户询问现在几点、今天日期或需要时间戳时调用。";

        public ToolRiskLevel RiskLevel => ToolRiskLevel.ReadOnly;

        public JObject ParametersSchema => new JObject
        {
            ["type"] = "object",
            ["properties"] = new JObject(),
            ["required"] = new JArray()
        };

        public Task<string> ExecuteAsync(
            JObject arguments,
            CancellationToken cancellationToken = default(CancellationToken))
        {
            var now = DateTime.Now;
            var result = $"{now:yyyy-MM-dd HH:mm:ss} ({now.DayOfWeek})";
            return Task.FromResult(result);
        }
    }
}
