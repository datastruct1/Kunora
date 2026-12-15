using Newtonsoft.Json.Linq;
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace Agent.Core.Tools
{
    public class ReadFileTool : IAgentTool
    {
        public string Name => "read_file";
        public string Description => "读取该路径下的指定文件";

        public ToolRiskLevel RiskLevel => ToolRiskLevel.ReadOnly;

        public JObject ParametersSchema => new JObject
        {
            ["type"] = "object",
            ["properties"] = new JObject
            {
                ["path"] = new JObject
                {
                    ["type"] = "string",
                    ["description"] = "要读取的文件绝对路径"
                }
            },
            ["required"] = new JArray("path")
        };

        public Task<string> ExecuteAsync(JObject arguments, CancellationToken cancellationToken = default)
        {
            var path = (string)arguments?["path"];
            if (string.IsNullOrWhiteSpace(path))
                return Task.FromResult("缺少目录路径 path");
            if (!File.Exists(path))
                return Task.FromResult($"文件不存在{path}");
            var fileLength = new FileInfo(path).Length;
            if (fileLength > 1024 * 1024)
                return Task.FromResult("文件过大，无法读取");
            var content = File.ReadAllText(path);
            if (string.IsNullOrEmpty(content))
                return Task.FromResult("文件内容为空");
            const int maxChars = 8000;
            if (content.Length > maxChars)
                content = content.Substring(0, maxChars) + "\n...[内容过长，已截断]";
            return Task.FromResult(content);
        }
    }
}
