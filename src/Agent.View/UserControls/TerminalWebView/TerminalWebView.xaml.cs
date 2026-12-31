using Agent.View.Services;
using Agent.View.ViewModels;
using Microsoft.Web.WebView2.Core;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using System;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace Agent.View.UserControls
{
    /// <summary>
    /// 基于 Windows ConPTY + WebView2 xterm.js 的交互式集成终端控件。
    /// 仅在终端页签首次可见时延迟初始化，零启动开销；关闭窗口时自动清理子进程。
    /// </summary>
    public partial class TerminalWebView : UserControl
    {
        private const string VirtualHost = "portalagent.local";

        private ConPtyTerminalSession _pty;
        private bool _isInitializing;
        private bool _isWebViewReady;
        private bool _isPageReady;
        private short _cols = 90;
        private short _rows = 28;
        private string _currentShellCmd = "powershell.exe -NoLogo";
        private bool _exitHooked;
        private static readonly Regex AgentAnsiRegex = new Regex(
            @"\x1B(?:\][^\x07\x1B]*(?:\x07|\x1B\\)|\[[0-?]*[ -/]*[@-~]|[@-Z\\-_])",
            RegexOptions.Compiled);

        public string GetRecentOutput(int maxChars = 4000)
        {
            return _pty != null ? _pty.GetRecentPlainOutput(maxChars) : string.Empty;
        }

        public async Task<string> RunCommandFromAgentAsync(string command, int timeoutMs, CancellationToken ct)
        {
            if (string.IsNullOrWhiteSpace(command))
                return "错误：command 不能为空。";

            var safeTimeout = Math.Max(1500, Math.Min(30000, timeoutMs <= 0 ? 5000 : timeoutMs));

            // 等待 WebView 与 ConPTY 就绪（最多 6 秒）
            if (!_isWebViewReady && !_isInitializing)
            {
                EnsureInitializedAsync();
            }

            var waitReadyStart = Environment.TickCount;
            while ((_pty == null || !_pty.IsRunning) && Environment.TickCount - waitReadyStart < 6000)
            {
                ct.ThrowIfCancellationRequested();
                await Task.Delay(120, ct);
            }

            var pty = _pty;
            if (pty == null || !pty.IsRunning)
                return "错误：集成终端尚未就绪或启动失败，请检查右侧终端面板。";

            var captured = new StringBuilder();
            var lastChunkTicks = Environment.TickCount;
            var gotAnyOutput = false;
            var captureLock = new object();

            Action<string> handler = chunk =>
            {
                if (string.IsNullOrEmpty(chunk))
                    return;
                var clean = AgentAnsiRegex.Replace(chunk, string.Empty)
                    .Replace("\r\n", "\n")
                    .Replace('\r', '\n');
                lock (captureLock)
                {
                    captured.Append(clean);
                    lastChunkTicks = Environment.TickCount;
                    gotAnyOutput = true;
                }
            };

            pty.OutputReceived += handler;
            try
            {
                // 稍等初始提示符落定后发送命令
                await Task.Delay(150, ct);
                lock (captureLock)
                {
                    captured.Clear();
                    gotAnyOutput = false;
                    lastChunkTicks = Environment.TickCount;
                }

                pty.Write(command.TrimEnd('\r', '\n') + "\r");

                var startTicks = Environment.TickCount;
                while (Environment.TickCount - startTicks < safeTimeout)
                {
                    ct.ThrowIfCancellationRequested();
                    await Task.Delay(150, ct);

                    bool settled;
                    lock (captureLock)
                    {
                        settled = gotAnyOutput && (Environment.TickCount - lastChunkTicks >= 900);
                    }
                    if (settled)
                        break;
                }

                string output;
                lock (captureLock)
                {
                    output = captured.ToString().Trim();
                }

                if (string.IsNullOrWhiteSpace(output))
                    return "命令已发送到右侧集成终端执行（当前等待窗口内无新增文本输出，可用 terminal_read 继续读取）。";

                if (output.Length > 6000)
                {
                    output = output.Substring(output.Length - 6000);
                }
                return output;
            }
            finally
            {
                pty.OutputReceived -= handler;
            }
        }

        public TerminalWebView()
        {
            InitializeComponent();
            IsVisibleChanged += OnIsVisibleChanged;
            Loaded += OnLoaded;
            Unloaded += OnUnloaded;
        }

        private void OnLoaded(object sender, RoutedEventArgs e)
        {
            AppearanceTheme.ThemeChanged += OnThemeChanged;
            if (!_exitHooked)
            {
                _exitHooked = true;
                var win = Window.GetWindow(this);
                if (win != null)
                {
                    win.Closed += (s, args) => DisposePty();
                }
                if (Application.Current != null)
                {
                    Application.Current.Exit += (s, args) => DisposePty();
                }
            }

            if (IsVisible)
            {
                EnsureInitializedAsync();
            }
        }

        private void OnUnloaded(object sender, RoutedEventArgs e)
        {
            AppearanceTheme.ThemeChanged -= OnThemeChanged;
        }

        private void OnIsVisibleChanged(object sender, DependencyPropertyChangedEventArgs e)
        {
            if (IsVisible)
            {
                if (!_isWebViewReady && !_isInitializing)
                {
                    EnsureInitializedAsync();
                }
                else if (_isPageReady)
                {
                    if (_pty == null || !_pty.IsRunning)
                    {
                        StartOrRestartPty();
                    }
                    PostToWeb(new { type = "fit" });
                    PostToWeb(new { type = "focus" });
                }
            }
        }

        private async void EnsureInitializedAsync()
        {
            if (_isWebViewReady || _isInitializing)
                return;

            _isInitializing = true;
            SetStatus("初始化中...");
            try
            {
                ApplyHostBackground();

                var userDataDir = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    "PortalAgent",
                    "WebView2Data");
                Directory.CreateDirectory(userDataDir);

                var env = await CoreWebView2Environment.CreateAsync(null, userDataDir);
                await Browser.EnsureCoreWebView2Async(env);

                var core = Browser.CoreWebView2;
                core.Settings.AreDefaultContextMenusEnabled = false;
                core.Settings.IsStatusBarEnabled = false;
                core.Settings.IsZoomControlEnabled = false;
#if DEBUG
                core.Settings.AreDevToolsEnabled = true;
#else
                core.Settings.AreDevToolsEnabled = false;
#endif
                core.WebMessageReceived += OnWebMessageReceived;

                var distDir = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "WebAssets", "chat");
                var terminalHtml = Path.Combine(distDir, "terminal.html");
                if (File.Exists(terminalHtml))
                {
                    core.SetVirtualHostNameToFolderMapping(
                        VirtualHost,
                        distDir,
                        CoreWebView2HostResourceAccessKind.Allow);
                    core.Navigate($"https://{VirtualHost}/terminal.html");
                }
                else
                {
                    core.NavigateToString(
                        "<html><body style='font-family:Segoe UI,Microsoft YaHei UI;padding:20px;color:#666;'>" +
                        "<h4>未找到终端前端资源</h4>" +
                        "<p>请在 <code>src/Agent.View/UserControls/ChatWebView/Web</code> 执行 <code>npm run build</code>。</p>" +
                        "</body></html>");
                }

                _isWebViewReady = true;
            }
            catch (Exception ex)
            {
                SetStatus("初始化失败");
                System.Diagnostics.Debug.WriteLine("TerminalWebView 初始化失败：" + ex);
            }
            finally
            {
                _isInitializing = false;
            }
        }

        private void OnWebMessageReceived(object sender, CoreWebView2WebMessageReceivedEventArgs e)
        {
            try
            {
                var json = e.WebMessageAsJson;
                if (string.IsNullOrWhiteSpace(json))
                    return;

                var obj = JObject.Parse(json);
                var type = obj["type"]?.ToString();

                if (string.Equals(type, "ready", StringComparison.Ordinal))
                {
                    _isPageReady = true;
                    _cols = (short)Math.Max(20, obj["cols"]?.Value<int>() ?? 90);
                    _rows = (short)Math.Max(5, obj["rows"]?.Value<int>() ?? 28);
                    PushTheme();
                    StartOrRestartPty();
                }
                else if (string.Equals(type, "input", StringComparison.Ordinal))
                {
                    var data = obj["data"]?.ToString();
                    if (!string.IsNullOrEmpty(data))
                    {
                        _pty?.Write(data);
                    }
                }
                else if (string.Equals(type, "resize", StringComparison.Ordinal))
                {
                    var cols = (short)Math.Max(20, obj["cols"]?.Value<int>() ?? _cols);
                    var rows = (short)Math.Max(5, obj["rows"]?.Value<int>() ?? _rows);
                    _cols = cols;
                    _rows = rows;
                    _pty?.Resize(cols, rows);
                }
                else if (string.Equals(type, "selectionResult", StringComparison.Ordinal))
                {
                    var selected = obj["text"]?.ToString() ?? string.Empty;
                    ForwardTextToChat(selected);
                }
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine("TerminalWebView 消息处理异常：" + ex);
            }
        }

        private void StartOrRestartPty()
        {
            DisposePty();

            var workingDir = ResolveWorkspaceDirectory();
            var session = new ConPtyTerminalSession();
            session.OutputReceived += chunk =>
            {
                if (string.IsNullOrEmpty(chunk))
                    return;
                Dispatcher.BeginInvoke(new Action(() =>
                {
                    if (_isPageReady)
                    {
                        PostToWeb(new { type = "output", data = chunk });
                    }
                }));
            };
            session.Exited += exitCode =>
            {
                Dispatcher.BeginInvoke(new Action(() =>
                {
                    SetStatus($"已退出 ({exitCode})");
                    if (_isPageReady)
                    {
                        PostToWeb(new
                        {
                            type = "output",
                            data = $"\r\n\x1b[33m[终端进程已退出，退出码 {exitCode}，点击上方「重启」可重新启动]\x1b[0m\r\n"
                        });
                    }
                }));
            };

            try
            {
                session.Start(_currentShellCmd, workingDir, _cols, _rows);
                _pty = session;
                var dirName = Path.GetFileName(workingDir.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
                SetStatus(string.IsNullOrWhiteSpace(dirName) ? workingDir : dirName);
                PostToWeb(new { type = "focus" });
            }
            catch (Exception ex)
            {
                session.Dispose();
                SetStatus("启动失败");
                PostToWeb(new
                {
                    type = "output",
                    data = $"\r\n\x1b[31m[启动终端失败：{ex.Message}]\x1b[0m\r\n"
                });
            }
        }

        public void ShutdownSession()
        {
            DisposePty();
            SetStatus("已关闭");
            if (_isPageReady)
            {
                PostToWeb(new { type = "clear" });
            }
        }

        private void DisposePty()
        {
            var old = _pty;
            _pty = null;
            if (old != null)
            {
                try { old.Dispose(); } catch { }
            }
        }

        private string ResolveWorkspaceDirectory()
        {
            var vm = DataContext as MainViewModel;
            var ws = vm?.GetCurrentWorkspacePath();
            if (!string.IsNullOrWhiteSpace(ws) && Directory.Exists(ws))
                return ws;

            var docs = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            return Directory.Exists(docs) ? docs : Environment.CurrentDirectory;
        }

        private void ShellSelector_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (ShellSelector?.SelectedItem is ComboBoxItem item && item.Tag is string cmd && !string.IsNullOrWhiteSpace(cmd))
            {
                if (string.Equals(_currentShellCmd, cmd, StringComparison.OrdinalIgnoreCase))
                    return;

                _currentShellCmd = cmd;
                if (_isPageReady)
                {
                    PostToWeb(new { type = "clear" });
                    StartOrRestartPty();
                }
            }
        }

        private void SyncWorkspaceButton_Click(object sender, RoutedEventArgs e)
        {
            var dir = ResolveWorkspaceDirectory();
            if (string.IsNullOrWhiteSpace(dir) || !Directory.Exists(dir))
                return;

            if (_pty == null || !_pty.IsRunning)
            {
                StartOrRestartPty();
                return;
            }

            var isCmd = _currentShellCmd.IndexOf("cmd", StringComparison.OrdinalIgnoreCase) >= 0;
            var cdCmd = isCmd
                ? $"cd /d \"{dir}\"\r"
                : $"Set-Location -LiteralPath '{dir.Replace("'", "''")}'\r";
            _pty.Write(cdCmd);
            var dirName = Path.GetFileName(dir.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
            SetStatus(string.IsNullOrWhiteSpace(dirName) ? dir : dirName);
            PostToWeb(new { type = "focus" });
        }

        private void SendToChatButton_Click(object sender, RoutedEventArgs e)
        {
            if (!_isPageReady)
                return;

            PostToWeb(new { type = "requestSelection" });
        }

        private void ForwardTextToChat(string selectedText)
        {
            var content = !string.IsNullOrWhiteSpace(selectedText)
                ? selectedText.Trim()
                : (_pty != null ? _pty.GetRecentPlainOutput(3500) : string.Empty);

            if (string.IsNullOrWhiteSpace(content))
                return;

            var vm = DataContext as MainViewModel;
            vm?.AppendTerminalSnippetToInput(content);
        }

        private void ClearButton_Click(object sender, RoutedEventArgs e)
        {
            _pty?.ClearRecentOutput();
            if (_isPageReady)
            {
                PostToWeb(new { type = "clear" });
                PostToWeb(new { type = "focus" });
            }
        }

        private void RestartButton_Click(object sender, RoutedEventArgs e)
        {
            if (!_isPageReady)
                return;

            PostToWeb(new { type = "clear" });
            StartOrRestartPty();
        }

        private void OnThemeChanged(object sender, EventArgs e)
        {
            Dispatcher.BeginInvoke(new Action(() =>
            {
                ApplyHostBackground();
                if (_isPageReady)
                {
                    PushTheme();
                }
            }));
        }

        private void ApplyHostBackground()
        {
            try
            {
                var bg = TryGetBrushColor("SurfacePrimaryBrush", "#FFFFFF");
                var color = (Color)ColorConverter.ConvertFromString(bg);
                Browser.DefaultBackgroundColor = System.Drawing.Color.FromArgb(color.A, color.R, color.G, color.B);
            }
            catch
            {
                // 忽略背景同步异常
            }
        }

        private void PushTheme()
        {
            var isDark = AppearanceTheme.IsDarkEffective;
            var bg = TryGetBrushColor("SurfacePrimaryBrush", isDark ? "#18181B" : "#FFFFFF");
            var fg = TryGetBrushColor("TextPrimaryBrush", isDark ? "#E4E4E7" : "#18181B");
            var accent = TryGetBrushColor("AccentBrush", isDark ? "#38BDF8" : "#0F766E");
            var selBg = isDark ? "rgba(56, 189, 248, 0.28)" : "rgba(15, 118, 110, 0.20)";

            PostToWeb(new
            {
                type = "theme",
                theme = new
                {
                    isDark,
                    background = bg,
                    foreground = fg,
                    cursor = accent,
                    selectionBackground = selBg,
                    fontFamily = "\"Cascadia Mono\", \"Consolas\", \"Microsoft YaHei UI\", monospace"
                }
            });
        }

        private string TryGetBrushColor(string resourceKey, string fallback)
        {
            try
            {
                var res = TryFindResource(resourceKey) ?? Application.Current?.TryFindResource(resourceKey);
                if (res is SolidColorBrush brush)
                {
                    var c = brush.Color;
                    return $"#{c.R:X2}{c.G:X2}{c.B:X2}";
                }
            }
            catch
            {
                // 忽略资源读取异常
            }
            return fallback;
        }

        private void SetStatus(string text)
        {
            if (StatusTextBlock != null)
            {
                StatusTextBlock.Text = text ?? string.Empty;
            }
        }

        private void PostToWeb(object payload)
        {
            if (!_isWebViewReady || Browser?.CoreWebView2 == null)
                return;

            try
            {
                var json = JsonConvert.SerializeObject(payload);
                Browser.CoreWebView2.PostWebMessageAsJson(json);
            }
            catch
            {
                // 忽略 WebView 关闭后的消息异常
            }
        }
    }
}
