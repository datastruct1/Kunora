using System;
using System.IO;

namespace Agent.Core.Tools
{
    /// <summary>
    /// 统一解析相对路径 / 绝对路径，并判断目标路径是否位于当前工作区内部。
    /// </summary>
    public static class WorkspacePathResolver
    {
        public static string GetCurrentWorkspace()
        {
            return ToolExecutionContext.Current?.WorkspacePath ?? string.Empty;
        }

        public static bool TryResolvePath(string rawPath, out string fullPath, out string error)
        {
            fullPath = string.Empty;
            error = string.Empty;

            if (string.IsNullOrWhiteSpace(rawPath))
            {
                error = "错误：路径不能为空。";
                return false;
            }

            var trimmed = rawPath.Trim();
            try
            {
                if (Path.IsPathRooted(trimmed))
                {
                    fullPath = Path.GetFullPath(trimmed);
                    return true;
                }

                var workspace = GetCurrentWorkspace();
                if (string.IsNullOrWhiteSpace(workspace))
                {
                    error = "错误：当前对话未绑定工作区，请提供绝对路径，或在界面顶部先选择工作区目录。";
                    return false;
                }

                fullPath = Path.GetFullPath(Path.Combine(workspace, trimmed));
                return true;
            }
            catch (Exception ex)
            {
                error = $"错误：路径格式无效（{trimmed}）：{ex.Message}";
                return false;
            }
        }

        public static bool IsInsideWorkspace(string fullPath, string workspacePath)
        {
            if (string.IsNullOrWhiteSpace(fullPath) || string.IsNullOrWhiteSpace(workspacePath))
                return false;

            try
            {
                var target = Path.GetFullPath(fullPath)
                    .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                var root = Path.GetFullPath(workspacePath)
                    .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);

                if (string.Equals(target, root, StringComparison.OrdinalIgnoreCase))
                    return true;

                var rootWithSep = root + Path.DirectorySeparatorChar;
                return target.StartsWith(rootWithSep, StringComparison.OrdinalIgnoreCase);
            }
            catch
            {
                return false;
            }
        }
    }
}
