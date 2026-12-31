using Agent.View.Services;
using Agent.View.ViewModels;
using Microsoft.Web.WebView2.Core;
using Newtonsoft.Json.Linq;
using System;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace Agent.View.UserControls
{
    /// <summary>
    /// 基于 WebView2 的轻量内置浏览器控件（延迟初始化，按需加载，支持地址栏、导航与一键引用到对话）。
    /// </summary>
    public partial class BrowserWebView : UserControl
    {
        private const string DefaultHomeUrl = "https://cn.bing.com";

        private bool _isInitializing;
        private bool _isInitialized;
        private bool _isNavigating;
        private string _pendingUrl;
        private TaskCompletionSource<bool> _readyTcs = new TaskCompletionSource<bool>();
        private TaskCompletionSource<bool> _navCompletedTcs;

        public async Task<string> NavigateAndReadAsync(string url, CancellationToken ct)
        {
            var normalized = NormalizeAddress(url);
            if (!_isInitialized && !_isInitializing)
            {
                _pendingUrl = normalized;
                EnsureInitializedAsync();
            }

            // 等待 WebView2 初始化完成
            await WaitWithTimeoutAsync(_readyTcs.Task, 8000, ct);
            if (!_isInitialized || Browser?.CoreWebView2 == null)
                return "错误：内置浏览器初始化失败或尚未就绪。";

            var navTcs = new TaskCompletionSource<bool>();
            _navCompletedTcs = navTcs;

            AddressBox.Text = normalized;
            Browser.CoreWebView2.Navigate(normalized);

            await WaitWithTimeoutAsync(navTcs.Task, 15000, ct);
            await Task.Delay(250, ct);
            return await ReadCurrentPageAsync(8000, ct);
        }

        public async Task<string> ReadCurrentPageAsync(int maxChars, CancellationToken ct)
        {
            if (!_isInitialized || Browser?.CoreWebView2 == null)
                return "内置浏览器尚未打开任何页面。请先调用 browser_navigate 打开网址。";

            var core = Browser.CoreWebView2;
            var url = core.Source ?? string.Empty;
            var title = core.DocumentTitle ?? string.Empty;
            var limit = Math.Max(500, Math.Min(16000, maxChars <= 0 ? 8000 : maxChars));

            var raw = await core.ExecuteScriptAsync("(function(){ return (document.body && document.body.innerText) ? document.body.innerText : ''; })()");
            var text = UnwrapJsonString(raw).Trim();
            if (text.Length > limit)
            {
                text = text.Substring(0, limit) + "\n...[已截断]";
            }

            return $"标题：{title}\n地址：{url}\n\n正文内容：\n{(string.IsNullOrWhiteSpace(text) ? "（页面暂无可见文本）" : text)}";
        }

        public async Task<string> EvalScriptAsync(string script, CancellationToken ct)
        {
            if (string.IsNullOrWhiteSpace(script))
                return "错误：script 不能为空。";

            if (!_isInitialized || Browser?.CoreWebView2 == null)
                return "错误：内置浏览器尚未打开页面，请先调用 browser_navigate。";

            var result = await Browser.CoreWebView2.ExecuteScriptAsync(script);
            if (string.IsNullOrEmpty(result))
                return "null";

            var text = UnwrapJsonString(result);
            if (text.Length > 6000)
                text = text.Substring(0, 6000) + "...[已截断]";
            return text;
        }

        private static string UnwrapJsonString(string rawJson)
        {
            if (string.IsNullOrWhiteSpace(rawJson))
                return string.Empty;
            try
            {
                var token = JToken.Parse(rawJson);
                if (token.Type == JTokenType.String)
                    return token.Value<string>() ?? string.Empty;
                return token.ToString();
            }
            catch
            {
                return rawJson;
            }
        }

        private static async Task WaitWithTimeoutAsync(Task task, int timeoutMs, CancellationToken ct)
        {
            using (var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct))
            {
                timeoutCts.CancelAfter(timeoutMs);
                var delayTask = Task.Delay(Timeout.Infinite, timeoutCts.Token);
                var completed = await Task.WhenAny(task, delayTask);
                if (completed != task)
                {
                    ct.ThrowIfCancellationRequested();
                }
            }
        }

        public BrowserWebView()
        {
            InitializeComponent();
            IsVisibleChanged += OnIsVisibleChanged;
            Loaded += OnLoaded;
            Unloaded += OnUnloaded;
        }

        public void NavigateTo(string url)
        {
            var normalized = NormalizeAddress(url);
            if (_isInitialized && Browser?.CoreWebView2 != null)
            {
                Browser.CoreWebView2.Navigate(normalized);
            }
            else
            {
                _pendingUrl = normalized;
                if (IsVisible && !_isInitializing)
                {
                    EnsureInitializedAsync();
                }
            }
        }

        private void OnLoaded(object sender, RoutedEventArgs e)
        {
            AppearanceTheme.ThemeChanged += OnThemeChanged;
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
            if (IsVisible && !_isInitialized && !_isInitializing)
            {
                EnsureInitializedAsync();
            }
        }

        private async void EnsureInitializedAsync()
        {
            if (_isInitialized || _isInitializing)
                return;

            _isInitializing = true;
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
                core.Settings.AreDefaultContextMenusEnabled = true;
                core.Settings.IsStatusBarEnabled = false;
                core.Settings.IsZoomControlEnabled = true;

                core.NavigationStarting += (s, args) =>
                {
                    Dispatcher.BeginInvoke(new Action(() =>
                    {
                        _isNavigating = true;
                        LoadingBar.Visibility = Visibility.Visible;
                        if (!AddressBox.IsKeyboardFocusWithin && !string.IsNullOrWhiteSpace(args.Uri))
                        {
                            AddressBox.Text = args.Uri;
                        }
                    }));
                };

                core.NavigationCompleted += (s, args) =>
                {
                    Dispatcher.BeginInvoke(new Action(() =>
                    {
                        _isNavigating = false;
                        LoadingBar.Visibility = Visibility.Collapsed;
                        SyncNavigationState();
                        var tcs = _navCompletedTcs;
                        _navCompletedTcs = null;
                        tcs?.TrySetResult(args.IsSuccess);
                    }));
                };

                core.SourceChanged += (s, args) =>
                {
                    Dispatcher.BeginInvoke(new Action(() =>
                    {
                        SyncNavigationState();
                    }));
                };

                // 将 target="_blank" 新窗口链接在当前浏览器标签内打开，避免弹出一堆独立小窗
                core.NewWindowRequested += (s, args) =>
                {
                    if (!string.IsNullOrWhiteSpace(args.Uri))
                    {
                        args.Handled = true;
                        core.Navigate(args.Uri);
                    }
                };

                _isInitialized = true;
                _readyTcs.TrySetResult(true);
                var startUrl = !string.IsNullOrWhiteSpace(_pendingUrl) ? _pendingUrl : DefaultHomeUrl;
                _pendingUrl = null;
                AddressBox.Text = startUrl;
                core.Navigate(startUrl);
            }
            catch (Exception ex)
            {
                Debug.WriteLine("BrowserWebView 初始化失败：" + ex);
            }
            finally
            {
                _isInitializing = false;
            }
        }

        private void SyncNavigationState()
        {
            if (!_isInitialized || Browser?.CoreWebView2 == null)
                return;

            var core = Browser.CoreWebView2;
            BackButton.IsEnabled = core.CanGoBack;
            ForwardButton.IsEnabled = core.CanGoForward;
            if (!AddressBox.IsKeyboardFocusWithin && !string.IsNullOrWhiteSpace(core.Source))
            {
                AddressBox.Text = core.Source;
            }
        }

        private void BackButton_Click(object sender, RoutedEventArgs e)
        {
            if (_isInitialized && Browser?.CoreWebView2 != null && Browser.CoreWebView2.CanGoBack)
            {
                Browser.CoreWebView2.GoBack();
            }
        }

        private void ForwardButton_Click(object sender, RoutedEventArgs e)
        {
            if (_isInitialized && Browser?.CoreWebView2 != null && Browser.CoreWebView2.CanGoForward)
            {
                Browser.CoreWebView2.GoForward();
            }
        }

        private void RefreshButton_Click(object sender, RoutedEventArgs e)
        {
            if (!_isInitialized || Browser?.CoreWebView2 == null)
                return;

            if (_isNavigating)
                Browser.CoreWebView2.Stop();
            else
                Browser.CoreWebView2.Reload();
        }

        private void AddressBox_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key != Key.Enter)
                return;

            e.Handled = true;
            var target = NormalizeAddress(AddressBox.Text);
            AddressBox.Text = target;
            NavigateTo(target);
            Browser.Focus();
        }

        private void AddressBox_GotKeyboardFocus(object sender, KeyboardFocusChangedEventArgs e)
        {
            AddressBox.SelectAll();
        }

        private void OpenExternalButton_Click(object sender, RoutedEventArgs e)
        {
            var url = (_isInitialized && Browser?.CoreWebView2 != null && !string.IsNullOrWhiteSpace(Browser.CoreWebView2.Source))
                ? Browser.CoreWebView2.Source
                : AddressBox.Text;
            if (string.IsNullOrWhiteSpace(url))
                return;

            try
            {
                Process.Start(new ProcessStartInfo(NormalizeAddress(url)) { UseShellExecute = true });
            }
            catch
            {
                // 忽略打开外部浏览器失败
            }
        }

        private void SendUrlToChatButton_Click(object sender, RoutedEventArgs e)
        {
            if (!_isInitialized || Browser?.CoreWebView2 == null)
                return;

            var url = Browser.CoreWebView2.Source ?? string.Empty;
            var title = Browser.CoreWebView2.DocumentTitle ?? string.Empty;
            if (string.IsNullOrWhiteSpace(url))
                return;

            var vm = DataContext as MainViewModel;
            vm?.AppendBrowserReferenceToInput(title, url);
        }

        private static string NormalizeAddress(string raw)
        {
            var text = (raw ?? string.Empty).Trim();
            if (string.IsNullOrWhiteSpace(text))
                return DefaultHomeUrl;

            if (text.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ||
                text.StartsWith("https://", StringComparison.OrdinalIgnoreCase) ||
                text.StartsWith("file://", StringComparison.OrdinalIgnoreCase))
            {
                return text;
            }

            // 本机端口或域名样式直接补全协议，否则作为搜索词
            if (!text.Contains(" ") &&
                (text.StartsWith("localhost", StringComparison.OrdinalIgnoreCase) ||
                 text.StartsWith("127.0.0.1", StringComparison.Ordinal) ||
                 text.Contains(".")))
            {
                var scheme = text.StartsWith("localhost", StringComparison.OrdinalIgnoreCase) ||
                             text.StartsWith("127.0.0.1", StringComparison.Ordinal)
                    ? "http://"
                    : "https://";
                return scheme + text;
            }

            return "https://cn.bing.com/search?q=" + Uri.EscapeDataString(text);
        }

        private void OnThemeChanged(object sender, EventArgs e)
        {
            Dispatcher.BeginInvoke(new Action(ApplyHostBackground));
        }

        private void ApplyHostBackground()
        {
            try
            {
                var res = TryFindResource("SurfacePrimaryBrush") ?? Application.Current?.TryFindResource("SurfacePrimaryBrush");
                if (res is SolidColorBrush brush)
                {
                    var c = brush.Color;
                    Browser.DefaultBackgroundColor = System.Drawing.Color.FromArgb(c.A, c.R, c.G, c.B);
                }
            }
            catch
            {
                // 忽略背景同步异常
            }
        }
    }
}
