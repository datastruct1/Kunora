using Agent.Core.Models;
using Newtonsoft.Json.Linq;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace Agent.Core.Tools
{
    /// <summary>
    /// 工具注册表（工具箱）：统一管理工具注册、说明书导出与安全执行。
    /// </summary>
    public class ToolRegistry
    {
        private readonly Dictionary<string, IAgentTool> _tools =
            new Dictionary<string, IAgentTool>(StringComparer.Ordinal);

        public void Register(IAgentTool tool)
        {
            if (tool == null)
                throw new ArgumentNullException(nameof(tool));
            if (string.IsNullOrWhiteSpace(tool.Name))
                throw new ArgumentException("工具名称不能为空。", nameof(tool));

            lock (_tools)
            {
                _tools[tool.Name] = tool;
            }
        }

        public bool Unregister(string name)
        {
            if (string.IsNullOrWhiteSpace(name))
                return false;

            lock (_tools)
            {
                return _tools.Remove(name);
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
                return _tools.TryGetValue(name, out tool);
            }
        }

        /// <summary>
        /// 导出所有工具的 Schema 说明书，放进 LlmRequest.Tools 发给大模型。
        /// </summary>
        public IReadOnlyList<ToolDefinition> GetDefinitions()
        {
            lock (_tools)
            {
                return _tools.Values
                    .Select(t => new ToolDefinition
                    {
                        Name = t.Name,
                        Description = t.Description,
                        ParametersSchema = t.ParametersSchema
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
