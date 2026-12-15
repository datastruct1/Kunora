using Newtonsoft.Json.Linq;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace Agent.Core.Tools
{
    /// <summary>
    /// 列出指定本地目录下的子文件夹与文件名称。
    /// </summary>
    public class ListDirectoryTool : IAgentTool
    {
        public string Name => "list_directory";

        public string Description => "列出指定目录下一级的子文件夹与文件名称（不递归）";

        public ToolRiskLevel RiskLevel => ToolRiskLevel.ReadOnly;

        public JObject ParametersSchema => new JObject
        {
            ["type"] = "object",
            ["properties"] = new JObject
            {
                ["path"] = new JObject
                {
                    ["type"] = "string",
                    ["description"] = "要查看的本地文件夹绝对路径"
                }
            },
            ["required"] = new JArray("path")
        };

        public Task<string> ExecuteAsync(
            JObject arguments,
            CancellationToken cancellationToken = default(CancellationToken))
        {
            var path = (string)arguments?["path"];
            if (string.IsNullOrWhiteSpace(path))
                return Task.FromResult($"错误：缺少目录路径");

            if (!Directory.Exists(path))
                return Task.FromResult($"错误：目录不存在{path}");

            var count = 0;
            var sb = new StringBuilder();
            const int maxItems = 100;

            foreach (var dir in Directory.GetDirectories(path))
            {
                if (count >= maxItems)
                {
                    sb.Append("...结果过多，已被截断");
                    break;
                }

                sb.AppendLine("[DIR]" + Path.GetFileName(dir));
                count++;
            }

            foreach (var file in Directory.GetFiles(path))
            {
                if (count > maxItems)
                {
                    sb.Append("...结果过多，已被截断");
                    break;
                }

                sb.AppendLine("[FILE]" + Path.GetFileName(file));
                count++;
            }

            if (count == 0)
                return Task.FromResult("目录为空");

            return Task.FromResult(sb.ToString());
        }
    }
}
