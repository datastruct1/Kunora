using Agent.Core.Tools;
using Newtonsoft.Json.Linq;
using System;
using System.Threading;
using System.Threading.Tasks;

namespace Agent.View.Services
{
    /// <summary>
    /// 让 Agent 直接驱动右侧集成终端（ConPTY）的交互式命令执行工具。
    /// </summary>
    public sealed class TerminalRunTool : IAgentTool
    {
        private readonly WorkbenchBridgeService _bridge;

        public TerminalRunTool(WorkbenchBridgeService bridge)
        {
            _bridge = bridge ?? throw new ArgumentNullException(nameof(bridge));
        }

        public string Name => "terminal_run";
        public string Description => "在 Kunora 右侧可视化集成终端（ConPTY PowerShell/CMD）中执行命令并返回新增输出。会自动展开右侧终端面板，适合需要用户实时观察、交互或启动本地开发服务的命令。";
        public ToolRiskLevel RiskLevel => ToolRiskLevel.Dangerous;

        public JObject ParametersSchema => new JObject
        {
            ["type"] = "object",
            ["properties"] = new JObject
            {
                ["command"] = new JObject
                {
                    ["type"] = "string",
                    ["description"] = "要在右侧集成终端中执行的命令文本。"
                },
                ["wait_ms"] = new JObject
                {
                    ["type"] = "integer",
                    ["description"] = "最长等待输出稳定的毫秒数（默认 5000，范围 1500~30000）。"
                }
            },
            ["required"] = new JArray("command")
        };

        public Task<string> ExecuteAsync(JObject arguments, CancellationToken cancellationToken = default(CancellationToken))
        {
            var cmd = arguments?["command"]?.Value<string>() ?? string.Empty;
            var waitMs = arguments?["wait_ms"]?.Value<int?>() ?? 5000;
            return _bridge.RunInTerminalAsync(cmd, waitMs, cancellationToken);
        }
    }

    /// <summary>
    /// 读取右侧集成终端最近的纯文本输出（适合排查用户刚在终端里跑出的报错）。
    /// </summary>
    public sealed class TerminalReadTool : IAgentTool
    {
        private readonly WorkbenchBridgeService _bridge;

        public TerminalReadTool(WorkbenchBridgeService bridge)
        {
            _bridge = bridge ?? throw new ArgumentNullException(nameof(bridge));
        }

        public string Name => "terminal_read";
        public string Description => "读取 Kunora 右侧集成终端最近的纯文本输出内容（已去除 ANSI 颜色码），用于查看用户或之前命令在终端中产生的日志与报错。";
        public ToolRiskLevel RiskLevel => ToolRiskLevel.ReadOnly;

        public JObject ParametersSchema => new JObject
        {
            ["type"] = "object",
            ["properties"] = new JObject
            {
                ["max_chars"] = new JObject
                {
                    ["type"] = "integer",
                    ["description"] = "最多返回的字符数（默认 4000）。"
                }
            }
        };

        public Task<string> ExecuteAsync(JObject arguments, CancellationToken cancellationToken = default(CancellationToken))
        {
            var maxChars = arguments?["max_chars"]?.Value<int?>() ?? 4000;
            return _bridge.ReadTerminalOutputAsync(maxChars, cancellationToken);
        }
    }

    /// <summary>
    /// 在右侧内置浏览器中打开指定网址并读取页面标题、URL 与可见正文。
    /// </summary>
    public sealed class BrowserNavigateTool : IAgentTool
    {
        private readonly WorkbenchBridgeService _bridge;

        public BrowserNavigateTool(WorkbenchBridgeService bridge)
        {
            _bridge = bridge ?? throw new ArgumentNullException(nameof(bridge));
        }

        public string Name => "browser_navigate";
        public string Description => "在 Kunora 右侧内置浏览器（WebView2）中打开指定网址或本机端口（如 http://localhost:3000），等待加载完成并返回页面标题、最终地址与可见正文摘要。";
        public ToolRiskLevel RiskLevel => ToolRiskLevel.ReadOnly;

        public JObject ParametersSchema => new JObject
        {
            ["type"] = "object",
            ["properties"] = new JObject
            {
                ["url"] = new JObject
                {
                    ["type"] = "string",
                    ["description"] = "要打开的完整 URL、本机地址（如 localhost:5173）或搜索关键词。"
                }
            },
            ["required"] = new JArray("url")
        };

        public Task<string> ExecuteAsync(JObject arguments, CancellationToken cancellationToken = default(CancellationToken))
        {
            var url = arguments?["url"]?.Value<string>() ?? string.Empty;
            return _bridge.NavigateBrowserAsync(url, cancellationToken);
        }
    }

    /// <summary>
    /// 读取右侧内置浏览器当前页面的标题、地址与可见正文。
    /// </summary>
    public sealed class BrowserReadTool : IAgentTool
    {
        private readonly WorkbenchBridgeService _bridge;

        public BrowserReadTool(WorkbenchBridgeService bridge)
        {
            _bridge = bridge ?? throw new ArgumentNullException(nameof(bridge));
        }

        public string Name => "browser_read";
        public string Description => "读取 Kunora 右侧内置浏览器当前打开页面的标题、URL 与可见正文内容（不重新导航）。";
        public ToolRiskLevel RiskLevel => ToolRiskLevel.ReadOnly;

        public JObject ParametersSchema => new JObject
        {
            ["type"] = "object",
            ["properties"] = new JObject
            {
                ["max_chars"] = new JObject
                {
                    ["type"] = "integer",
                    ["description"] = "最多返回的正文字符数（默认 8000）。"
                }
            }
        };

        public Task<string> ExecuteAsync(JObject arguments, CancellationToken cancellationToken = default(CancellationToken))
        {
            var maxChars = arguments?["max_chars"]?.Value<int?>() ?? 8000;
            return _bridge.ReadBrowserContentAsync(maxChars, cancellationToken);
        }
    }

    /// <summary>
    /// 在右侧内置浏览器当前页面执行 JavaScript（点击按钮、填表、提取 DOM 数据）。
    /// </summary>
    public sealed class BrowserEvalTool : IAgentTool
    {
        private readonly WorkbenchBridgeService _bridge;

        public BrowserEvalTool(WorkbenchBridgeService bridge)
        {
            _bridge = bridge ?? throw new ArgumentNullException(nameof(bridge));
        }

        public string Name => "browser_eval";
        public string Description => "在 Kunora 右侧内置浏览器当前页面中执行一段 JavaScript 脚本并返回执行结果，可用于点击页面按钮、填写输入框或提取结构化 DOM 信息。";
        public ToolRiskLevel RiskLevel => ToolRiskLevel.Write;

        public JObject ParametersSchema => new JObject
        {
            ["type"] = "object",
            ["properties"] = new JObject
            {
                ["script"] = new JObject
                {
                    ["type"] = "string",
                    ["description"] = "要在当前网页上下文中执行的 JavaScript 表达式或 IIFE。"
                }
            },
            ["required"] = new JArray("script")
        };

        public Task<string> ExecuteAsync(JObject arguments, CancellationToken cancellationToken = default(CancellationToken))
        {
            var script = arguments?["script"]?.Value<string>() ?? string.Empty;
            return _bridge.EvalBrowserScriptAsync(script, cancellationToken);
        }
    }
}
