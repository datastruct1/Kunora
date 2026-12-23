using Agent.Core.Models;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using System.IO;
using System.Text;

namespace Agent.Core.Tools
{
    /// <summary>
    /// 为人工审批弹窗构建可读的参数 / Diff 预览与工作区越界标记。
    /// </summary>
    public static class ApprovalPreviewBuilder
    {
        public static ToolApprovalRequest Build(
            string sessionId,
            string workspacePath,
            ToolCall toolCall,
            ToolRiskLevel riskLevel,
            string sessionTitle = null)
        {
            var req = new ToolApprovalRequest
            {
                SessionId = sessionId ?? string.Empty,
                SessionTitle = sessionTitle ?? string.Empty,
                ToolCall = toolCall,
                RiskLevel = riskLevel,
                PreviewTitle = toolCall?.Name ?? string.Empty
            };

            JObject args = null;
            try
            {
                if (!string.IsNullOrWhiteSpace(toolCall?.ArgumentsJson))
                    args = JObject.Parse(toolCall.ArgumentsJson);
            }
            catch
            {
                req.PreviewContent = toolCall?.ArgumentsJson ?? "(无参数)";
                return req;
            }

            if (args == null)
            {
                req.PreviewContent = "(无参数)";
                return req;
            }

            var rawPath = (string)(args["path"] ?? args["working_directory"]);
            if (!string.IsNullOrWhiteSpace(rawPath) &&
                WorkspacePathResolver.TryResolvePath(rawPath, out var fullPath, out _))
            {
                req.TargetPath = fullPath;
                if (!string.IsNullOrWhiteSpace(workspacePath))
                    req.IsOutsideWorkspace = !WorkspacePathResolver.IsInsideWorkspace(fullPath, workspacePath);
            }

            if (toolCall.Name == "edit_file")
            {
                var oldText = (string)args["old_text"] ?? string.Empty;
                var newText = (string)args["new_text"] ?? string.Empty;
                var replaceAll = args["replace_all"]?.Value<bool>() ?? false;
                var sb = new StringBuilder();
                sb.AppendLine($"目标文件：{req.TargetPath}");
                sb.AppendLine($"全部替换：{(replaceAll ? "是" : "否")}");
                sb.AppendLine();
                sb.AppendLine("--- 原文本（将被替换）---");
                sb.AppendLine(Truncate(PrefixLines(oldText, "- "), 1400));
                sb.AppendLine();
                sb.AppendLine("+++ 新文本（替换后）+++");
                sb.AppendLine(Truncate(PrefixLines(newText, "+ "), 1400));
                req.PreviewContent = sb.ToString();
            }
            else if (toolCall.Name == "write_file")
            {
                var content = (string)args["content"] ?? string.Empty;
                var existed = !string.IsNullOrEmpty(req.TargetPath) && File.Exists(req.TargetPath);
                var sb = new StringBuilder();
                sb.AppendLine($"目标文件：{req.TargetPath}（{(existed ? "覆盖已有文件" : "新建文件")}）");
                sb.AppendLine($"内容长度：{content.Length} 字符");
                sb.AppendLine();
                sb.AppendLine(Truncate(content, 2000));
                req.PreviewContent = sb.ToString();
            }
            else if (toolCall.Name == "delete_file")
            {
                req.PreviewContent =
                    $"目标文件：{req.TargetPath}\n" +
                    $"删除原因：{(string)args["reason"]}";
            }
            else if (toolCall.Name == "run_command")
            {
                var workDir = string.IsNullOrEmpty(req.TargetPath)
                    ? (string.IsNullOrWhiteSpace(workspacePath) ? "(当前目录)" : workspacePath)
                    : req.TargetPath;
                req.PreviewContent =
                    $"工作目录：{workDir}\n" +
                    $"执行命令：\n{(string)args["command"]}";
            }
            else
            {
                req.PreviewContent = Truncate(args.ToString(Formatting.Indented), 2000);
            }

            return req;
        }

        private static string PrefixLines(string text, string prefix)
        {
            if (string.IsNullOrEmpty(text)) return "(空)";
            var lines = text.Replace("\r\n", "\n").Split('\n');
            var sb = new StringBuilder();
            for (int i = 0; i < lines.Length; i++)
            {
                sb.Append(prefix).AppendLine(lines[i]);
            }
            return sb.ToString().TrimEnd();
        }

        private static string Truncate(string text, int maxChars)
        {
            if (string.IsNullOrEmpty(text)) return string.Empty;
            return text.Length <= maxChars
                ? text
                : text.Substring(0, maxChars) + $"\n...(内容过长，已截断，原 {text.Length} 字符)";
        }
    }
}
