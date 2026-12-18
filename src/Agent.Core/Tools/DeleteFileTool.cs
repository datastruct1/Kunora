using Newtonsoft.Json.Linq;
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace Agent.Core.Tools
{
    public class DeleteFileTool : IAgentTool
    {
        public string Name => "delete_file";

        public string Description => "永久删除本地磁盘上的单个文件（不支持删除文件夹）。此操作不可撤销，必须填写明确的删除原因。";

        public ToolRiskLevel RiskLevel => ToolRiskLevel.Dangerous;

        public JObject ParametersSchema => new JObject
        {
            ["type"] = "object",
            ["properties"] = new JObject
            {
                ["path"] = new JObject
                {
                    ["type"] = "string",
                    ["description"] = "要删除的文件绝对路径"
                },
                ["reason"] = new JObject
                {
                    ["type"] = "string",
                    ["description"] = "删除该文件的简短原因（将展示给用户审批确认）"
                },
            },
            ["required"] = new JArray("path", "reason"),
        };

        public Task<string> ExecuteAsync(JObject arguments, CancellationToken cancellationToken = default)
        {
            var path = ((string)arguments?["path"])?.Trim();
            if (string.IsNullOrWhiteSpace(path))
            {
                return Task.FromResult("错误：path不存在");
            }
            var reason = (string)arguments?["reason"];
            if (string.IsNullOrWhiteSpace(reason))
            {
                return Task.FromResult("错误：缺少错误原因reason");
            }
            if (Directory.Exists(path))
            {
                return Task.FromResult($"{path}不能是目录");
            }
            if (!Path.IsPathRooted(path))
            {
                return Task.FromResult($"错误：请提供绝对路径：{path}");
            }
            if (!File.Exists(path))
            {
                return Task.FromResult($"{path}文件不存在");
            }
            try
            {
                File.Delete(path);
                return Task.FromResult($"{path}文件删除成功");
            }
            catch (Exception)
            {
                throw;
            }
        }
    }
}
