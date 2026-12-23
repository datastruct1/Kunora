using Newtonsoft.Json.Linq;
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace Agent.Core.Tools
{
    public class SearchFileTool : IAgentTool
    {
        public string Name => "search_file";

        public string Description => "递归搜索指定本地目录下的文件。支持按文件名通配符（pattern）查找，也支持按文件内容关键字（keyword）搜索匹配行。";

        public ToolRiskLevel RiskLevel => ToolRiskLevel.ReadOnly;

        public JObject ParametersSchema => new JObject
        {
            ["type"] = "object",
            ["properties"] = new JObject()
            {
                ["path"] = new JObject()
                {
                    ["type"] = "string",
                    ["description"] = "要搜索的根目录路径（支持相对当前工作区路径；若已绑定工作区可留空表示根目录）"
                },
                ["pattern"] = new JObject()
                {
                    ["type"] = "string",
                    ["description"] = "文件名通配符,如*.cs，*scl，默认 *"
                },
                ["keyword"] = new JObject()
                {
                    ["type"] = "string",
                    ["description"] = "可选，要搜索的文件内容关键字（不区分大小写）"
                }
            },
            ["required"] = new JArray("path")
        };
        public Task<string> ExecuteAsync(JObject arguments, CancellationToken cancellationToken = default)
        {
            var rawPath = ((string)arguments?["path"])?.Trim();
            if (string.IsNullOrWhiteSpace(rawPath))
                rawPath = WorkspacePathResolver.GetCurrentWorkspace();

            if (!WorkspacePathResolver.TryResolvePath(rawPath, out var path, out var pathError))
                return Task.FromResult(pathError);

            var pattern = ((string)arguments?["pattern"])?.Trim();
            if (string.IsNullOrWhiteSpace(pattern))
                pattern = "*";
            var keyword = (string)arguments?["keyword"];
            if (!Directory.Exists(path))
                return Task.FromResult($"错误：目录不存在：{path}");
            return Task.Run(() => Search(path, pattern, keyword, cancellationToken), cancellationToken);
        }
        private string Search(string path, string pattern, string keyword, CancellationToken cancellation)
        {
            int maxMatches = 50;
            int maxScannedFiles = 2000;
            int maxFileBytes = 1024 * 512;
            var stack = new Stack<string>();
            stack.Push(path);
            var sb = new StringBuilder();
            var searchContent = !string.IsNullOrWhiteSpace(keyword);
            int matchCount = 0, scannedFiles = 0;
            bool truncated = false;

            string[] files = new string[maxScannedFiles];
            string[] subDirs = new string[maxMatches];
            while (stack.Count > 0 && !truncated)
            {
                cancellation.ThrowIfCancellationRequested();
                var currentDir = stack.Pop();
                try
                {
                    files = Directory.GetFiles(currentDir, pattern);
                }
                catch (Exception)
                {
                    continue;
                }
                foreach (var f in files)
                {
                    if (scannedFiles >= maxScannedFiles)
                    {
                        truncated = true;
                        break;
                    }
                    scannedFiles++;
                    if (!searchContent)
                    {
                        sb.AppendLine(f);
                        matchCount++;
                        if (matchCount >= maxMatches)
                        {
                            truncated = true;
                            break;
                        }
                    }
                    else
                    {
                        SearchInFile(f, keyword, sb, ref matchCount, maxMatches, maxFileBytes, cancellation);
                        if (matchCount >= maxMatches)
                        {
                            truncated = true;
                            break;
                        }
                    }
                }
                if (!truncated)
                {
                    try
                    {
                        subDirs = Directory.GetDirectories(currentDir);
                    }
                    catch (Exception)
                    {
                        continue;
                    }
                    foreach (var sub in subDirs)
                    {
                        var dirName = Path.GetFileName(sub);
                        if (!IgnoredDirs.Contains(dirName))
                        {
                            stack.Push(sub);
                        }
                    }
                }
            }
            if (matchCount == 0)
            {
                return truncated
                ? "未找到匹配的文件或内容（扫描文件数已达上限，请缩小搜索目录）。"
                : "未找到匹配的文件或内容。";
            }
            if (truncated)
                sb.Append("\n...[结果已截断，请缩小搜索目录或提供更精确的关键词]");

            return sb.ToString();
        }
        private void SearchInFile(string file, string keyword, StringBuilder sb,
            ref int matchCount, int maxMatches, int maxFileBytes, CancellationToken cancellationToken)
        {
            var extension = Path.GetExtension(file);
            if (BinaryExtensions.Contains(extension)) return;
            try
            {
                if (new FileInfo(file).Length > maxFileBytes) return;
                var lineNo = 0;
                foreach (var line in File.ReadLines(file, Encoding.UTF8))
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    lineNo++;
                    if (line.IndexOf(keyword, StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        var snippet = line.Trim();
                        if (snippet.Length > 200)
                            snippet = snippet.Substring(0, 200) + "...";
                        sb.AppendLine($"{file}:{lineNo}:{snippet}");
                        matchCount++;
                        if (matchCount >= maxMatches)
                            return;
                    }
                }
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception) { }

        }
        private static readonly HashSet<string> IgnoredDirs = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
             ".git", ".vs", "bin", "obj", "packages", "node_modules"
        };
        private static readonly HashSet<string> BinaryExtensions = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
             ".dll", ".exe", ".pdb", ".png", ".jpg", ".jpeg", ".gif",
             ".ico", ".zip", ".7z", ".rar", ".pdf", ".cache"
        };

    }
}
