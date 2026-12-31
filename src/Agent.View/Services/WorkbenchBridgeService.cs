using Agent.View.UserControls;
using Agent.View.ViewModels;
using System;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Threading;

namespace Agent.View.Services
{
    /// <summary>
    /// 桥接 Agent 工具与 Kunora 桌面工作台（右侧集成终端与内置浏览器），
    /// 自动把后台工具调用切回 UI Dispatcher，并按需在右侧边栏展开对应面板。
    /// </summary>
    public sealed class WorkbenchBridgeService
    {
        private Dispatcher _dispatcher;
        private MainViewModel _viewModel;
        private TerminalWebView _terminal;
        private BrowserWebView _browser;

        public void Attach(
            Dispatcher dispatcher,
            MainViewModel viewModel,
            TerminalWebView terminal,
            BrowserWebView browser)
        {
            _dispatcher = dispatcher;
            _viewModel = viewModel;
            _terminal = terminal;
            _browser = browser;
        }

        public async Task<string> RunInTerminalAsync(string command, int timeoutMs, CancellationToken ct)
        {
            var dispatcher = _dispatcher ?? Application.Current?.Dispatcher;
            if (dispatcher == null || _terminal == null || _viewModel == null)
                return "错误：工作台终端尚未挂载。";

            var op = dispatcher.InvokeAsync(async () =>
            {
                _viewModel.OpenInspectorTabCommand.Execute("3");
                return await _terminal.RunCommandFromAgentAsync(command, timeoutMs, ct);
            });
            var innerTask = await op.Task;
            return await innerTask;
        }

        public async Task<string> ReadTerminalOutputAsync(int maxChars, CancellationToken ct)
        {
            var dispatcher = _dispatcher ?? Application.Current?.Dispatcher;
            if (dispatcher == null || _terminal == null)
                return "错误：工作台终端尚未挂载。";

            return await dispatcher.InvokeAsync(() =>
            {
                var text = _terminal.GetRecentOutput(maxChars <= 0 ? 4000 : maxChars);
                return string.IsNullOrWhiteSpace(text)
                    ? "集成终端当前暂无输出记录（可能尚未启动或刚清屏）。"
                    : text;
            });
        }

        public async Task<string> NavigateBrowserAsync(string url, CancellationToken ct)
        {
            var dispatcher = _dispatcher ?? Application.Current?.Dispatcher;
            if (dispatcher == null || _browser == null || _viewModel == null)
                return "错误：工作台内置浏览器尚未挂载。";

            var op = dispatcher.InvokeAsync(async () =>
            {
                _viewModel.OpenInspectorTabCommand.Execute("4");
                return await _browser.NavigateAndReadAsync(url, ct);
            });
            var innerTask = await op.Task;
            return await innerTask;
        }

        public async Task<string> ReadBrowserContentAsync(int maxChars, CancellationToken ct)
        {
            var dispatcher = _dispatcher ?? Application.Current?.Dispatcher;
            if (dispatcher == null || _browser == null)
                return "错误：工作台内置浏览器尚未挂载。";

            var op = dispatcher.InvokeAsync(async () =>
            {
                return await _browser.ReadCurrentPageAsync(maxChars, ct);
            });
            var innerTask = await op.Task;
            return await innerTask;
        }

        public async Task<string> EvalBrowserScriptAsync(string script, CancellationToken ct)
        {
            var dispatcher = _dispatcher ?? Application.Current?.Dispatcher;
            if (dispatcher == null || _browser == null || _viewModel == null)
                return "错误：工作台内置浏览器尚未挂载。";

            var op = dispatcher.InvokeAsync(async () =>
            {
                _viewModel.OpenInspectorTabCommand.Execute("4");
                return await _browser.EvalScriptAsync(script, ct);
            });
            var innerTask = await op.Task;
            return await innerTask;
        }
    }
}
