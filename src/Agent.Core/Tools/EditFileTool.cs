using Newtonsoft.Json.Linq;
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace Agent.Core.Tools
{
    public class EditFileTool : IAgentTool
    {
        private static readonly Encoding Utf8NoBom = new UTF8Encoding(false);

        public string Name => "edit_file";

        public string Description => "精确替换本地文件中的指定文本片段。比 write_file 更安全，适合局部修改已有代码或配置；调用前应先用 read_file 确认上下文。";

        public ToolRiskLevel RiskLevel => ToolRiskLevel.Write;

        public JObject ParametersSchema => new JObject
        {
            ["type"] = "object",
            ["properties"] = new JObject
            {
                ["path"] = new JObject
                {
                    ["type"] = "string",
                    ["description"] = "要修改的文件路径（支持相对当前工作区的路径）",
                },
                ["old_text"] = new JObject
                {
                    ["type"] = "string",
                    ["description"] = "文件中需要被替换的原文本片段（需包含足够上下文以保证唯一匹配）"
                },
                ["new_text"] = new JObject
                {
                    ["type"] = "string",
                    ["description"] = "替换后的新文本内容（传空字符串表示删除 old_text）"
                },
                ["replace_all"] = new JObject
                {
                    ["type"] = "boolean",
                    ["description"] = "当 old_text 在文件中出现多次时，是否全部替换，默认 false"
                },
            },
            ["required"] = new JArray("path", "old_text", "new_text"),
        };

        public Task<string> ExecuteAsync(JObject arguments, CancellationToken cancellationToken = default)
        {
            if (!WorkspacePathResolver.TryResolvePath((string)arguments?["path"], out var path, out var pathError))
            {
                return Task.FromResult(pathError);
            }
            var oldText = (string)arguments?["old_text"];
            if (string.IsNullOrEmpty(oldText))
            {
                return Task.FromResult("错误：old_text 不能为空。");
            }
            var newTextToken = arguments?["new_text"];
            if (newTextToken == null || newTextToken.Type == JTokenType.Null)
            {
                return Task.FromResult("错误：缺少参数 new_text。");
            }
            var newText = (string)newTextToken ?? string.Empty;
            var replaceAll = arguments?["replace_all"]?.Value<bool>() ?? false;
            if (!File.Exists(path))
            {
                return Task.FromResult($"错误：文件不存在：{path}");
            }

            try
            {
                var content = File.ReadAllText(path, Encoding.UTF8);
                var targetOld = oldText;
                var targetNew = newText;

                var count = CountOccurrences(content, targetOld);
                if (count == 0 &&
                    content.IndexOf("\r\n", StringComparison.Ordinal) >= 0 &&
                    targetOld.IndexOf("\r\n", StringComparison.Ordinal) < 0)
                {
                    var crlfOld = targetOld.Replace("\n", "\r\n");
                    var crlfCount = CountOccurrences(content, crlfOld);
                    if (crlfCount > 0)
                    {
                        targetOld = crlfOld;
                        targetNew = targetNew.Replace("\r\n", "\n").Replace("\n", "\r\n");
                        count = crlfCount;
                    }
                }

                if (count == 0)
                {
                    return Task.FromResult("错误：在文件中未找到指定的 old_text，请先用 read_file 核对原文。");
                }
                if (count > 1 && !replaceAll)
                {
                    return Task.FromResult($"错误：old_text 在文件中出现了 {count} 次，请补充更多上下文使其唯一，或将 replace_all 设为 true。");
                }

                string updated;
                if (replaceAll)
                {
                    updated = content.Replace(targetOld, targetNew);
                }
                else
                {
                    var firstIndex = content.IndexOf(targetOld, StringComparison.Ordinal);
                    updated = content.Substring(0, firstIndex) + targetNew +
                        content.Substring(firstIndex + targetOld.Length);
                }

                ToolExecutionContext.Current?.CheckpointTracker?.RecordBeforeChange(path);
                File.WriteAllText(path, updated, Utf8NoBom);
                return Task.FromResult($"修改成功：{path}，共替换 {count} 处。");
            }
            catch (Exception ex)
            {
                return Task.FromResult($"错误：修改文件失败：{ex.Message}");
            }
        }

        private static int CountOccurrences(string text, string value)
        {
            if (string.IsNullOrEmpty(text) || string.IsNullOrEmpty(value))
                return 0;

            var count = 0;
            var index = 0;
            while ((index = text.IndexOf(value, index, StringComparison.Ordinal)) >= 0)
            {
                count++;
                index += value.Length;
            }
            return count;
        }
    }
}
