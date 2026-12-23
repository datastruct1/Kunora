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
                },
                ["start_line"] = new JObject
                {
                    ["type"] = "integer",
                    ["description"] = "起始行号（从 1 开始），默认 1"
                },
                ["line_count"] = new JObject
                {
                    ["type"] = "integer",
                    ["description"] = "最多读取行数，默认 200，范围 1~500"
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
            var startLine = Math.Max(1, TryGetInt(arguments["start_line"], 1));
            var lineCount = Math.Max(1, Math.Min(500, TryGetInt(arguments?["line_count"], 200)));
            const int maxChars = 8000;
            try
            {
                var sb = new StringBuilder();
                var totalLines = 0;
                var endLineIncluded = startLine - 1;
                var shownLines = 0;
                var truncatedByChars = false;

                using (var reader = new StreamReader(path, Encoding.UTF8, true))
                {
                    var line = reader.ReadLine();
                    while (line != null)
                    {
                        cancellationToken.ThrowIfCancellationRequested();
                        totalLines++;
                        if (totalLines < startLine) continue;
                        if (shownLines >= lineCount || truncatedByChars) continue;
                        var formatted = $"{totalLines}：{line}";
                        if (sb.Length > 0 && sb.Length + formatted.Length + 2 > maxChars)
                        {
                            truncatedByChars = true;
                            continue;
                        }
                        if (formatted.Length > maxChars)
                        {
                            sb.AppendLine(formatted.Substring(0, maxChars) + "...[单行过长，已截断]");
                            endLineIncluded = totalLines;
                            shownLines++;
                            truncatedByChars = true;
                            continue;
                        }
                    }
                }
            }
            catch (Exception)
            {

                throw;
            }

            var fileLength = new FileInfo(path).Length;
            if (fileLength > 1024 * 1024)
                return Task.FromResult("文件过大，无法读取");
            var content = File.ReadAllText(path);
            if (string.IsNullOrEmpty(content))
                return Task.FromResult("文件内容为空");
            
            if (content.Length > maxChars)
                content = content.Substring(0, maxChars) + "\n...[内容过长，已截断]";
            return Task.FromResult(content);
        }
        private static int TryGetInt(JToken token, int defaultValue)
        {
            if (token == null || token.Type == JTokenType.Null)
                return defaultValue;

            if (token.Type == JTokenType.Integer)
                return token.Value<int>();

            if (token.Type == JTokenType.String && int.TryParse((string)token, out var parsed))
                return parsed;
            return defaultValue;
        }
    }
}
