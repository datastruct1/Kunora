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
        public string Description => "分页读取本地文本文件内容（带行号）。支持相对工作区路径，可通过 start_line 与 line_count 分段读取大文件。";
        public ToolRiskLevel RiskLevel => ToolRiskLevel.ReadOnly;

        public JObject ParametersSchema => new JObject
        {
            ["type"] = "object",
            ["properties"] = new JObject
            {
                ["path"] = new JObject
                {
                    ["type"] = "string",
                    ["description"] = "要读取的文件路径（支持相对当前工作区路径或绝对路径）"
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
            var rawPath = (string)arguments?["path"];
            if (!WorkspacePathResolver.TryResolvePath(rawPath, out var path, out var pathError))
                return Task.FromResult(pathError);

            if (!File.Exists(path))
                return Task.FromResult($"错误：文件不存在：{path}");

            var fileLength = new FileInfo(path).Length;
            const long maxFileBytes = 2L * 1024 * 1024;
            if (fileLength > maxFileBytes)
                return Task.FromResult("错误：文件过大（超过 2MB），请改用 search_file 按关键词检索。");

            var startLine = Math.Max(1, TryGetInt(arguments?["start_line"], 1));
            var lineCount = Math.Max(1, Math.Min(500, TryGetInt(arguments?["line_count"], 200)));
            const int maxChars = 8000;

            return Task.Run(() => ReadPaged(path, startLine, lineCount, maxChars, cancellationToken), cancellationToken);
        }

        private static string ReadPaged(
            string path,
            int startLine,
            int lineCount,
            int maxChars,
            CancellationToken cancellationToken)
        {
            var body = new StringBuilder();
            var totalLines = 0;
            var endLineIncluded = startLine - 1;
            var shownLines = 0;
            var truncatedByChars = false;

            using (var reader = new StreamReader(path, Encoding.UTF8, true))
            {
                string line;
                while ((line = reader.ReadLine()) != null)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    totalLines++;

                    if (totalLines < startLine || shownLines >= lineCount || truncatedByChars)
                        continue;

                    var formatted = $"{totalLines}: {line}";
                    if (body.Length > 0 && body.Length + formatted.Length + 2 > maxChars)
                    {
                        truncatedByChars = true;
                        continue;
                    }

                    if (formatted.Length > maxChars)
                    {
                        body.AppendLine(formatted.Substring(0, maxChars) + "...[单行过长，已截断]");
                        endLineIncluded = totalLines;
                        shownLines++;
                        truncatedByChars = true;
                        continue;
                    }

                    body.AppendLine(formatted);
                    endLineIncluded = totalLines;
                    shownLines++;
                }
            }

            if (totalLines == 0)
                return "文件内容为空";

            if (startLine > totalLines)
                return $"错误：起始行号 {startLine} 超出文件总行数（共 {totalLines} 行）。";

            var result = new StringBuilder();
            result.AppendLine($"[文件: {path} | 显示第 {startLine}-{endLineIncluded} 行 / 共 {totalLines} 行]");
            result.Append(body.ToString().TrimEnd());

            if (endLineIncluded < totalLines)
            {
                var remaining = totalLines - endLineIncluded;
                result.Append($"\n...[剩余 {remaining} 行未显示，可传入 start_line={endLineIncluded + 1} 继续读取]");
            }

            return result.ToString();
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
