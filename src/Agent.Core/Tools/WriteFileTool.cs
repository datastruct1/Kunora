using Newtonsoft.Json.Linq;
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace Agent.Core.Tools
{
    public class WriteFileTool : IAgentTool
    {
        private static readonly Encoding Utf8NoBom = new UTF8Encoding(false);

        public string Name => "write_file";

        public string Description => "将完整文本内容写入指定本地文件。支持自动创建不存在的父目录；当目标文件已存在时默认拒绝覆盖，除非显式传入 overwrite=true。";

        public ToolRiskLevel RiskLevel => ToolRiskLevel.Write;

        public JObject ParametersSchema => new JObject()
        {
            ["type"] = "object",
            ["properties"] = new JObject()
            {
                ["path"] = new JObject()
                {
                    ["type"] = "string",
                    ["description"] = "要写入的目标文件路径（支持相对当前工作区的路径）"
                },
                ["content"] = new JObject
                {
                    ["type"] = "string",
                    ["description"] = "要写入的目标文件的完整文本内容"
                },
                ["overwrite"] = new JObject
                {
                    ["type"] = "boolean",
                    ["description"] = "目标文件已存在时，是否允许覆盖，默认为false"
                }
            },
            ["required"] = new JArray("path", "content")
        };
        public Task<string> ExecuteAsync(JObject arguments, CancellationToken cancellationToken = default)
        {
            if (!WorkspacePathResolver.TryResolvePath((string)arguments?["path"], out var path, out var pathError))
            {
                return Task.FromResult(pathError);
            }
            if (Directory.Exists(path))
            {
                return Task.FromResult($"错误：目标路径是文件夹而非文件：{path}");
            }
            var contentToken = arguments?["content"];
            if (contentToken == null || contentToken.Type == JTokenType.Null)
            {
                return Task.FromResult("错误：缺少参数 content。");
            }
            var content = (string)arguments?["content"] ?? string.Empty;
            var overwrite = arguments?["overwrite"]?.Value<bool>() ?? false;
            var existed = File.Exists(path);
            if (existed && !overwrite)
            {
                return Task.FromResult($"错误：目标文件已存在，为防误覆盖已中止；若确认覆盖请将 overwrite 设为 true。");
            }
            var dir = Path.GetDirectoryName(path);
            try
            {
                if (!string.IsNullOrWhiteSpace(dir))
                    Directory.CreateDirectory(dir);
                ToolExecutionContext.Current?.CheckpointTracker?.RecordBeforeChange(path);
                File.WriteAllText(path, content, Utf8NoBom);
                var lineCount = content.Length == 0 ? 0 : content.Split('\n').Length;
                var action = existed ? "覆盖" : "新建";
                return Task.FromResult($"写入成功（{action}）：{path}，共 {lineCount} 行，{content.Length} 字符。");
            }
            catch (UnauthorizedAccessException ex)
            {
                return Task.FromResult($"错误：没有写入权限或文件为只读：{ex.Message}");
            }
            catch (IOException ex)
            {
                return Task.FromResult($"错误：写入失败，文件可能正在被占用：{ex.Message}");
            }
            catch (Exception ex)
            {
                return Task.FromResult($"错误：写入文件时发生异常：{ex.Message}");
            }
        }
    }
}
