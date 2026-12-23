using Agent.Core.Models;
using Newtonsoft.Json.Linq;
using System.Collections.Generic;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace Agent.Core.Tools
{
    /// <summary>
    /// 维护当前复杂任务的步骤清单，通过 AsyncLocal 回调推送给发起会话。
    /// </summary>
    public class UpdatePlanTool : IAgentTool
    {
        public string Name => "update_plan";

        public string Description =>
            "维护当前复杂任务的执行步骤清单（3 步及以上任务建议先创建计划，每完成一步更新状态）。传入完整有序步骤列表。";

        public ToolRiskLevel RiskLevel => ToolRiskLevel.ReadOnly;

        public JObject ParametersSchema => new JObject
        {
            ["type"] = "object",
            ["properties"] = new JObject
            {
                ["steps"] = new JObject
                {
                    ["type"] = "array",
                    ["description"] = "完整有序的步骤列表",
                    ["items"] = new JObject
                    {
                        ["type"] = "object",
                        ["properties"] = new JObject
                        {
                            ["title"] = new JObject
                            {
                                ["type"] = "string",
                                ["description"] = "简短步骤名称"
                            },
                            ["status"] = new JObject
                            {
                                ["type"] = "string",
                                ["description"] = "状态：pending / in_progress / completed / skipped"
                            }
                        },
                        ["required"] = new JArray("title", "status")
                    }
                }
            },
            ["required"] = new JArray("steps")
        };

        public Task<string> ExecuteAsync(JObject arguments, CancellationToken cancellationToken = default(CancellationToken))
        {
            var stepsArray = arguments?["steps"] as JArray;
            if (stepsArray == null)
                return Task.FromResult("错误：缺少参数 steps 数组。");

            var steps = new List<PlanStep>();
            var sb = new StringBuilder("已更新计划：");
            sb.AppendLine();

            foreach (var item in stepsArray)
            {
                var obj = item as JObject;
                if (obj == null) continue;

                var title = ((string)obj["title"])?.Trim();
                if (string.IsNullOrEmpty(title)) continue;

                var status = (((string)obj["status"]) ?? "pending").Trim().ToLowerInvariant();
                if (status != "pending" && status != "in_progress" && status != "completed" && status != "skipped")
                    status = "pending";

                steps.Add(new PlanStep { Title = title, Status = status });
                sb.AppendLine($"- [{status}] {title}");
            }

            var ctx = ToolExecutionContext.Current;
            ctx?.OnPlanUpdated?.Invoke(steps);

            return Task.FromResult(sb.ToString().TrimEnd());
        }
    }
}
