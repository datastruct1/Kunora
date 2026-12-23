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
                    ["description"] = "要删除的文件路径（支持相对当前工作区的路径）"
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
            if (!WorkspacePathResolver.TryResolvePath((string)arguments?["path"], out var path, out var pathError))
            {
                return Task.FromResult(pathError);
            }
            var reason = (string)arguments?["reason"];
            if (string.IsNullOrWhiteSpace(reason))
            {
                return Task.FromResult("错误：缺少删除原因 reason。");
            }
            if (Directory.Exists(path))
            {
                return Task.FromResult($"错误：delete_file 仅支持删除单个文件，不允许删除目录：{path}");
            }
            if (!File.Exists(path))
            {
                return Task.FromResult($"错误：文件不存在：{path}");
            }
            try
            {
                ToolExecutionContext.Current?.CheckpointTracker?.RecordBeforeChange(path);
                File.Delete(path);
                return Task.FromResult($"已删除文件：{path}");
            }
            catch (Exception ex)
            {
                return Task.FromResult($"错误：删除文件失败：{ex.Message}");
            }
        }
    }
}
