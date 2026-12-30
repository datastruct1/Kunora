using Agent.View.Services;
using Agent.View.ViewModels;
using Microsoft.Web.WebView2.Core;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace Agent.View.UserControls
{
    /// <summary>
    /// 使用单个 WebView2 实例承载 React + TypeScript 聊天渲染器，
    /// 解决 WPF 原生 RichTextBox / FlowDocument 流式输出与复杂 Markdown 渲染卡顿问题。
    /// </summary>
    public partial class ChatWebView : UserControl
    {
        private const string VirtualHost = "portalagent.local";

        private MainViewModel _attachedVm;
        private bool _isInitializing;
        private bool _isInitialized;
        private bool _isPageReady;

        public ChatWebView()
        {
            InitializeComponent();
            Loaded += OnLoaded;
            Unloaded += OnUnloaded;
            DataContextChanged += OnDataContextChanged;
        }

        private async void OnLoaded(object sender, RoutedEventArgs e)
        {
            AppearanceTheme.ThemeChanged += OnThemeChanged;
            AttachViewModel(DataContext as MainViewModel);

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
                core.Settings.IsZoomControlEnabled = false;
#if DEBUG
                core.Settings.AreDevToolsEnabled = true;
#else
                core.Settings.AreDevToolsEnabled = false;
#endif
                core.WebMessageReceived += OnWebMessageReceived;

                var distDir = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "WebAssets", "chat");
                if (Directory.Exists(distDir))
                {
                    core.SetVirtualHostNameToFolderMapping(
                        VirtualHost,
                        distDir,
                        CoreWebView2HostResourceAccessKind.Allow);
                    core.Navigate($"https://{VirtualHost}/index.html");
                }
                else
                {
                    core.NavigateToString(
                        "<html><body style='font-family:Segoe UI,Microsoft YaHei UI;padding:24px;color:#555;'>" +
                        "<h3>未找到聊天前端资源</h3>" +
                        "<p>请在 <code>src/Agent.View/UserControls/ChatWebView/Web</code> 目录执行 <code>npm run build</code> 后重新启动。</p>" +
                        "</body></html>");
                }

                _isInitialized = true;
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine("WebView2 初始化失败：" + ex);
            }
            finally
            {
                _isInitializing = false;
            }
        }

        private void OnUnloaded(object sender, RoutedEventArgs e)
        {
            AppearanceTheme.ThemeChanged -= OnThemeChanged;
            AttachViewModel(null);
        }

        private void OnDataContextChanged(object sender, DependencyPropertyChangedEventArgs e)
        {
            AttachViewModel(e.NewValue as MainViewModel);
            if (_isPageReady)
            {
                PushFullState();
            }
        }

        private void AttachViewModel(MainViewModel vm)
        {
            if (ReferenceEquals(_attachedVm, vm))
                return;

            if (_attachedVm != null)
            {
                _attachedVm.SessionRendered -= OnSessionRendered;
                _attachedVm.ItemUpserted -= OnItemUpserted;
                _attachedVm.ItemDeltaAppended -= OnItemDeltaAppended;
                _attachedVm.ItemRemoved -= OnItemRemoved;
                _attachedVm.ScrollToItemRequested -= OnScrollToItemRequested;
                _attachedVm.PendingRewindChanged -= OnPendingRewindChanged;
                _attachedVm.RetryableItemChanged -= OnRetryableItemChanged;
                _attachedVm.PropertyChanged -= OnViewModelPropertyChanged;
            }

            _attachedVm = vm;

            if (_attachedVm != null)
            {
                _attachedVm.SessionRendered += OnSessionRendered;
                _attachedVm.ItemUpserted += OnItemUpserted;
                _attachedVm.ItemDeltaAppended += OnItemDeltaAppended;
                _attachedVm.ItemRemoved += OnItemRemoved;
                _attachedVm.ScrollToItemRequested += OnScrollToItemRequested;
                _attachedVm.PendingRewindChanged += OnPendingRewindChanged;
                _attachedVm.RetryableItemChanged += OnRetryableItemChanged;
                _attachedVm.PropertyChanged += OnViewModelPropertyChanged;
            }
        }

        private void OnThemeChanged(object sender, EventArgs e)
        {
            Dispatcher.BeginInvoke(new Action(() =>
            {
                ApplyHostBackground();
                PushTheme();
            }));
        }

        private void OnViewModelPropertyChanged(object sender, PropertyChangedEventArgs e)
        {
            if (e.PropertyName == nameof(MainViewModel.ModelName))
            {
                PushModelName();
            }
            else if (e.PropertyName == nameof(MainViewModel.IsSending))
            {
                PushRunningState();
            }
        }

        private void OnSessionRendered(string sessionId, IReadOnlyList<ChatItemViewModel> items)
        {
            PushItems(sessionId, items);
        }

        private void OnItemUpserted(string sessionId, ChatItemViewModel item)
        {
            if (!_isPageReady || item == null)
                return;

            PostJson(new
            {
                type = "upsertItem",
                sessionId = sessionId ?? string.Empty,
                item = MapItem(item)
            });
        }

        private void OnItemDeltaAppended(string sessionId, string id, string field, string delta)
        {
            if (!_isPageReady || string.IsNullOrEmpty(id) || string.IsNullOrEmpty(delta))
                return;

            PostJson(new
            {
                type = "appendDelta",
                sessionId = sessionId ?? string.Empty,
                id,
                field,
                delta
            });
        }

        private void OnItemRemoved(string sessionId, string id)
        {
            if (!_isPageReady || string.IsNullOrEmpty(id))
                return;

            PostJson(new
            {
                type = "removeItem",
                sessionId = sessionId ?? string.Empty,
                id
            });
        }

        private void OnScrollToItemRequested(string sessionId, string itemId)
        {
            if (!_isPageReady || string.IsNullOrEmpty(itemId))
                return;

            PostJson(new
            {
                type = "scrollToItem",
                sessionId = sessionId ?? string.Empty,
                id = itemId
            });
        }

        private void OnPendingRewindChanged(string sessionId, string itemId)
        {
            if (!_isPageReady)
                return;

            PostJson(new
            {
                type = "setPendingRewind",
                sessionId = sessionId ?? string.Empty,
                itemId = itemId ?? string.Empty
            });
        }

        private void OnRetryableItemChanged(string sessionId, string itemId)
        {
            if (!_isPageReady)
                return;

            PostJson(new
            {
                type = "setRetryableItem",
                sessionId = sessionId ?? string.Empty,
                itemId = itemId ?? string.Empty
            });
        }

        private void OnWebMessageReceived(object sender, CoreWebView2WebMessageReceivedEventArgs e)
        {
            try
            {
                var json = e.WebMessageAsJson;
                var obj = JObject.Parse(json);
                var type = (string)obj["type"];

                if (type == "ready")
                {
                    _isPageReady = true;
                    PushFullState();
                }
                else if (type == "copy")
                {
                    var text = (string)obj["text"] ?? string.Empty;
                    Dispatcher.BeginInvoke(new Action(() =>
                    {
                        try
                        {
                            Clipboard.SetText(text);
                        }
                        catch
                        {
                            // 剪贴板偶尔被其他进程占用时静默忽略
                        }
                    }));
                }
                else if (type == "rewind")
                {
                    var sessionId = (string)obj["sessionId"] ?? string.Empty;
                    var itemId = (string)obj["itemId"] ?? string.Empty;
                    Dispatcher.BeginInvoke(new Action(() =>
                    {
                        _attachedVm?.StageRewindToUserMessage(sessionId, itemId);
                    }));
                }
                else if (type == "cancelRewind")
                {
                    var sessionId = (string)obj["sessionId"] ?? string.Empty;
                    Dispatcher.BeginInvoke(new Action(() =>
                    {
                        _attachedVm?.CancelPendingRewind(sessionId);
                    }));
                }
                else if (type == "retry")
                {
                    var sessionId = (string)obj["sessionId"] ?? string.Empty;
                    Dispatcher.BeginInvoke(new Action(() =>
                    {
                        _attachedVm?.TriggerRetryFromMessage(sessionId);
                    }));
                }
                else if (type == "editResend")
                {
                    var sessionId = (string)obj["sessionId"] ?? string.Empty;
                    var itemId = (string)obj["itemId"] ?? string.Empty;
                    Dispatcher.BeginInvoke(new Action(() =>
                    {
                        _attachedVm?.EditAndResendFromMessage(sessionId, itemId);
                    }));
                }
            }
            catch
            {
                // 忽略异常前端消息
            }
        }

        private void PushFullState()
        {
            PushTheme();
            PushModelName();
            if (_attachedVm != null)
            {
                PushItems(_attachedVm.CurrentSessionId, _attachedVm.ChatMessages);
                PushRunningState();
                PushPendingRewindState();
                PushRetryableState();
            }
        }

        private void PushRetryableState()
        {
            if (!_isPageReady || _attachedVm == null)
                return;

            PostJson(new
            {
                type = "setRetryableItem",
                sessionId = _attachedVm.CurrentSessionId ?? string.Empty,
                itemId = _attachedVm.CurrentRetryableUserItemId ?? string.Empty
            });
        }

        private void PushPendingRewindState()
        {
            if (!_isPageReady || _attachedVm == null)
                return;

            PostJson(new
            {
                type = "setPendingRewind",
                sessionId = _attachedVm.CurrentSessionId ?? string.Empty,
                itemId = _attachedVm.CurrentPendingRewindItemId ?? string.Empty
            });
        }

        private void PushRunningState()
        {
            if (!_isPageReady || _attachedVm == null)
                return;

            PostJson(new
            {
                type = "setRunning",
                sessionId = _attachedVm.CurrentSessionId ?? string.Empty,
                isRunning = _attachedVm.IsSending
            });
        }

        private void PushTheme()
        {
            if (!_isPageReady)
                return;

            PostJson(new
            {
                type = "theme",
                theme = new
                {
                    isDark = AppearanceTheme.IsDarkEffective,
                    bgCanvas = GetHex("ChatCanvasBrush", "#F3F6F8"),
                    bgSurface = GetHex("AssistantMessageBackgroundBrush", "#FFFFFF"),
                    bgSecondary = GetHex("SurfaceSecondaryBrush", "#F5F7F9"),
                    textPrimary = GetHex("TextPrimaryBrush", "#1B222A"),
                    textSecondary = GetHex("TextSecondaryBrush", "#4B5766"),
                    textMuted = GetHex("TextMutedBrush", "#7B8796"),
                    accent = GetHex("AccentBrush", "#008787"),
                    accentSoft = GetHex("AccentSoftBrush", "#E6F4F4"),
                    accentBorder = GetHex("AccentBorderBrush", "#8FCBCB"),
                    accentText = GetHex("AccentTextBrush", "#006666"),
                    border = GetHex("BorderSubtleBrush", "#DCE1E7"),
                    borderDefault = GetHex("BorderDefaultBrush", "#C3CCD6"),
                    userBg = GetHex("UserMessageBackgroundBrush", "#E5F3F3"),
                    userBorder = GetHex("UserMessageBorderBrush", "#B8DDDD"),
                    codeBg = GetHex("CodeBlockBackgroundBrush", "#F5F7FA"),
                    codeHeader = GetHex("CodeBlockHeaderBrush", "#E9EEF3"),
                    codeBorder = GetHex("CodeBlockBorderBrush", "#D3DCE5"),
                    inlineCodeBg = GetHex("InlineCodeBackgroundBrush", "#ECF1F5"),
                    inlineCodeText = GetHex("InlineCodeForegroundBrush", "#005F5F"),
                    success = GetHex("StatusSuccessBrush", "#1D8A56"),
                    warning = GetHex("StatusWarningBrush", "#C67B17"),
                    danger = GetHex("StatusDangerBrush", "#C42B1C"),
                    fontBase = GetFontCss("FontFamilyBase", "'Inter', 'Segoe UI Variable Text', 'Segoe UI', 'Microsoft YaHei UI', sans-serif"),
                    fontMono = GetFontCss("FontFamilyMono", "'JetBrains Mono', 'Cascadia Code', 'Cascadia Mono', 'Fira Code', Consolas, 'Microsoft YaHei UI', monospace"),
                    radiusSm = GetRadiusCss("RadiusSm", "4px"),
                    radiusMd = GetRadiusCss("RadiusMd", "6px")
                }
            });
        }

        private void PushModelName()
        {
            if (!_isPageReady)
                return;

            PostJson(new
            {
                type = "setModel",
                modelName = _attachedVm?.ModelName ?? "未选择模型"
            });
        }

        private void PushItems(string sessionId, IReadOnlyList<ChatItemViewModel> items)
        {
            if (!_isPageReady)
                return;

            var mapped = new List<object>();
            if (items != null)
            {
                foreach (var item in items)
                {
                    if (item != null)
                        mapped.Add(MapItem(item));
                }
            }

            PostJson(new
            {
                type = "setItems",
                sessionId = sessionId ?? string.Empty,
                items = mapped
            });
            PushRunningState();
            PushPendingRewindState();
            PushRetryableState();
        }

        private static object MapItem(ChatItemViewModel item)
        {
            if (item is ChatMessageViewModel msg)
            {
                var images = new List<object>();
                if (msg.Model?.Images != null)
                {
                    foreach (var img in msg.Model.Images)
                    {
                        if (img != null && !string.IsNullOrWhiteSpace(img.Base64Data))
                        {
                            images.Add(new
                            {
                                fileName = img.FileName ?? string.Empty,
                                dataUrl = img.ToDataUrl()
                            });
                        }
                    }
                }

                return new
                {
                    id = msg.Id,
                    kind = msg.IsUser ? "user" : "assistant",
                    time = msg.SendAt.ToString("HH:mm:ss"),
                    content = msg.Message ?? string.Empty,
                    isStreaming = msg.IsStreaming,
                    images = images.Count > 0 ? images : null,
                    durationSeconds = msg.DurationSeconds,
                    tokensPerSecond = msg.TokensPerSecond,
                    cacheHitPercent = msg.CacheHitPercent
                };
            }

            if (item is ThinkingItemViewModel thinking)
            {
                return new
                {
                    id = thinking.Id,
                    kind = "thinking",
                    time = thinking.SendAt.ToString("HH:mm:ss"),
                    content = thinking.Content ?? string.Empty,
                    isThinking = thinking.IsThinking
                };
            }

            if (item is ToolCallItemViewModel tool)
            {
                return new
                {
                    id = tool.Id,
                    kind = "tool",
                    time = tool.SendAt.ToString("HH:mm:ss"),
                    toolName = tool.ToolName,
                    argumentsJson = tool.ArgumentsJson,
                    result = tool.Result ?? string.Empty,
                    isRunning = tool.IsRunning,
                    isError = tool.IsError
                };
            }

            return new
            {
                id = item.Id,
                kind = "assistant",
                time = item.SendAt.ToString("HH:mm:ss"),
                content = string.Empty,
                isStreaming = false
            };
        }

        private void PostJson(object payload)
        {
            if (!Dispatcher.CheckAccess())
            {
                Dispatcher.BeginInvoke(new Action(() => PostJson(payload)));
                return;
            }

            var core = Browser?.CoreWebView2;
            if (core == null)
                return;

            var json = JsonConvert.SerializeObject(payload);
            core.PostWebMessageAsJson(json);
        }

        private void ApplyHostBackground()
        {
            if (Browser == null)
                return;

            var brush = TryFindResource("ChatCanvasBrush") as SolidColorBrush;
            if (brush != null)
            {
                var c = brush.Color;
                Browser.DefaultBackgroundColor = System.Drawing.Color.FromArgb(c.A, c.R, c.G, c.B);
            }
        }

        private string GetHex(string key, string fallback)
        {
            var brush = TryFindResource(key) as SolidColorBrush;
            if (brush == null)
                return fallback;

            var c = brush.Color;
            return $"#{c.R:X2}{c.G:X2}{c.B:X2}";
        }

        private string GetFontCss(string key, string fallback)
        {
            var family = TryFindResource(key) as FontFamily;
            if (family == null || string.IsNullOrWhiteSpace(family.Source))
                return fallback;

            var parts = family.Source.Split(',');
            var quoted = new List<string>();
            foreach (var raw in parts)
            {
                var name = raw.Trim();
                if (!string.IsNullOrEmpty(name))
                    quoted.Add($"'{name}'");
            }
            return quoted.Count > 0 ? string.Join(", ", quoted) : fallback;
        }

        private string GetRadiusCss(string key, string fallback)
        {
            var raw = TryFindResource(key);
            if (raw is CornerRadius cr)
                return $"{Math.Round(cr.TopLeft)}px";
            return fallback;
        }
    }
}
