using Agent.Core.Models;
using Newtonsoft.Json.Linq;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace Agent.Core.Tools
{
    public sealed class RegisteredToolInfo
    {
        public string Name { get; set; } = string.Empty;
        public string Description { get; set; } = string.Empty;
        public ToolRiskLevel RiskLevel { get; set; }
        public string Source { get; set; } = "内置";
        public bool IsMcp { get; set; }
        public bool IsEnabled { get; set; } = true;
    }

    /// <summary>
    /// 工具注册表（工具箱）：统一管理工具注册、来源分类、开关控制、说明书导出与安全执行。
    /// </summary>
    public class ToolRegistry
    {
        private sealed class ToolEntry
        {
            public IAgentTool Tool { get; set; }
            public string Source { get; set; } = "内置";
            public bool IsMcp { get; set; }
        }

        private readonly Dictionary<string, ToolEntry> _tools =
            new Dictionary<string, ToolEntry>(StringComparer.Ordinal);
        private readonly HashSet<string> _disabledTools =
            new HashSet<string>(StringComparer.Ordinal);

        public event EventHandler ToolsChanged;

        public void Register(IAgentTool tool, string source = "内置", bool isMcp = false)
        {
            if (tool == null)
                throw new ArgumentNullException(nameof(tool));
            if (string.IsNullOrWhiteSpace(tool.Name))
                throw new ArgumentException("工具名称不能为空。", nameof(tool));

            lock (_tools)
            {
                _tools[tool.Name] = new ToolEntry
                {
                    Tool = tool,
                    Source = string.IsNullOrWhiteSpace(source) ? "内置" : source.Trim(),
                    IsMcp = isMcp
                };
            }
            ToolsChanged?.Invoke(this, EventArgs.Empty);
        }

        public bool Unregister(string name)
        {
            if (string.IsNullOrWhiteSpace(name))
                return false;

            bool removed;
            lock (_tools)
            {
                removed = _tools.Remove(name);
            }
            if (removed)
                ToolsChanged?.Invoke(this, EventArgs.Empty);
            return removed;
        }

        public int UnregisterBySource(string source)
        {
            if (string.IsNullOrWhiteSpace(source))
                return 0;

            var removedCount = 0;
            lock (_tools)
            {
                var keys = _tools
                    .Where(kv => string.Equals(kv.Value.Source, source, StringComparison.OrdinalIgnoreCase))
                    .Select(kv => kv.Key)
                    .ToList();
                foreach (var k in keys)
                {
                    if (_tools.Remove(k))
                        removedCount++;
                }
            }
            if (removedCount > 0)
                ToolsChanged?.Invoke(this, EventArgs.Empty);
            return removedCount;
        }

        public void SetDisabledTools(IEnumerable<string> disabledToolNames)
        {
            lock (_tools)
            {
                _disabledTools.Clear();
                if (disabledToolNames != null)
                {
                    foreach (var name in disabledToolNames)
                    {
                        if (!string.IsNullOrWhiteSpace(name))
                            _disabledTools.Add(name.Trim());
                    }
                }
            }
            ToolsChanged?.Invoke(this, EventArgs.Empty);
        }

        public bool SetEnabled(string name, bool enabled)
        {
            if (string.IsNullOrWhiteSpace(name))
                return false;

            bool changed;
            lock (_tools)
            {
                changed = enabled ? _disabledTools.Remove(name) : _disabledTools.Add(name);
            }
            if (changed)
                ToolsChanged?.Invoke(this, EventArgs.Empty);
            return changed;
        }

        public bool IsEnabled(string name)
        {
            if (string.IsNullOrWhiteSpace(name))
                return false;

            lock (_tools)
            {
                return !_disabledTools.Contains(name);
            }
        }

        public IReadOnlyList<string> GetDisabledToolNames()
        {
            lock (_tools)
            {
                return _disabledTools.OrderBy(n => n, StringComparer.OrdinalIgnoreCase).ToList();
            }
        }

        public IReadOnlyList<RegisteredToolInfo> GetAllTools()
        {
            lock (_tools)
            {
                return _tools.Values
                    .OrderBy(e => e.IsMcp ? 1 : 0)
                    .ThenBy(e => e.Source, StringComparer.OrdinalIgnoreCase)
                    .ThenBy(e => e.Tool.Name, StringComparer.OrdinalIgnoreCase)
                    .Select(e => new RegisteredToolInfo
                    {
                        Name = e.Tool.Name,
                        Description = e.Tool.Description ?? string.Empty,
                        RiskLevel = e.Tool.RiskLevel,
                        Source = e.Source,
                        IsMcp = e.IsMcp,
                        IsEnabled = !_disabledTools.Contains(e.Tool.Name)
                    })
                    .ToList();
            }
        }

        public bool TryGet(string name, out IAgentTool tool)
        {
            if (string.IsNullOrWhiteSpace(name))
            {
                tool = null;
                return false;
            }
            lock (_tools)
            {
                if (_tools.TryGetValue(name, out var entry) && !_disabledTools.Contains(name))
                {
                    tool = entry.Tool;
                    return true;
                }
                tool = null;
                return false;
            }
        }

        /// <summary>
        /// 导出所有已启用工具的 Schema 说明书，放进 LlmRequest.Tools 发给大模型。
        /// </summary>
        public IReadOnlyList<ToolDefinition> GetDefinitions()
        {
            lock (_tools)
            {
                return _tools.Values
                    .Where(e => !_disabledTools.Contains(e.Tool.Name))
                    .Select(e => new ToolDefinition
                    {
                        Name = e.Tool.Name,
                        Description = e.Tool.Description,
                        ParametersSchema = e.Tool.ParametersSchema
                    })
                    .ToList();
            }
        }

        /// <summary>
        /// 按工具名查找并执行工具；参数解析失败或工具报错时返回可读错误文本（不崩溃），让模型自行修正。
        /// </summary>
        public async Task<string> ExecuteAsync(
            string toolName,
            string argumentsJson,
            CancellationToken cancellationToken = default(CancellationToken))
        {
            if (!TryGet(toolName, out var tool))
                return $"错误：未找到名为 \"{toolName}\" 的工具。";

            JObject args;
            try
            {
                args = string.IsNullOrWhiteSpace(argumentsJson)
                    ? new JObject()
                    : JObject.Parse(argumentsJson);
            }
            catch (Exception ex)
            {
                return $"错误：工具 \"{toolName}\" 的参数 JSON 解析失败：{ex.Message}";
            }

            try
            {
                var result = await tool.ExecuteAsync(args, cancellationToken).ConfigureAwait(false);
                return result ?? string.Empty;
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex)
            {
                return $"错误：工具 \"{toolName}\" 执行失败：{ex.Message}";
            }
        }
    }
}
