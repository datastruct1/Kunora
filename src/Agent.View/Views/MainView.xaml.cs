using Agent.View.Controls;
using Agent.View.ViewModels;
using System;
using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace Agent.View.Views
{
    /// <summary>
    /// MainView.xaml 的交互逻辑
    /// </summary>
    public partial class MainView : PortalWindow
    {
        private MainViewModel _attachedVm;
        private Point _settingsAnchorOrigin = new Point(0.92, 0.0);
        private double _settingsAnchorOffsetY = -18.0;
        private int _transitionGeneration;
        private int _sidebarAnimGeneration;
        private int _historySidebarAnimGeneration;
        private double _lastLeftSidebarWidth = 224.0;
        private double _lastHistorySidebarWidth = 320.0;

        public MainView()
        {
            InitializeComponent();
            DataContextChanged += OnDataContextChanged;
            Loaded += OnLoaded;
            Unloaded += OnUnloaded;
            SizeChanged += OnMainViewSizeChanged;
            StateChanged += OnWindowStateChanged;
        }

        private void OnLoaded(object sender, RoutedEventArgs e)
        {
            AttachViewModel(DataContext as MainViewModel);
            var bridge = App.Services?.GetService(typeof(Services.WorkbenchBridgeService)) as Services.WorkbenchBridgeService;
            bridge?.Attach(Dispatcher, _attachedVm, IntegratedTerminalHost, IntegratedBrowserHost);
            ApplySidebarState(_attachedVm == null || _attachedVm.IsSidebarOpen, immediate: true);
            ApplyHistorySidebarState(_attachedVm != null && _attachedVm.IsHistorySidebarOpen, immediate: true);
            ApplyResponsiveLayout(ActualWidth);
            ShowFirstLaunchWelcomeIfNeeded();
        }

        private void ShowFirstLaunchWelcomeIfNeeded()
        {
            try
            {
                var store = App.Services?.GetService(typeof(Services.AiSettingStore)) as Services.AiSettingStore;
                if (store == null)
                    return;

                var setting = store.Load();
                if (setting.HasSeenWelcomeTip)
                    return;

                setting.HasSeenWelcomeTip = true;
                store.Save(setting);

                Dispatcher.BeginInvoke(new Action(() =>
                {
                    MessageBox.Show(
                        this,
                        "欢迎使用 Kunora 通用桌面 AI Agent！\n\n" +
                        "• 默认定位：面向软件开发、自动化与日常任务的通用智能体工作台。\n" +
                        "• 内置扩展：软件预置了「西门子 TIA MCP 服务」与「TIA 工程规范 Skill」，默认均处于关闭状态。\n" +
                        "• 按需管理：如需使用可前往「设置 → MCP 服务 / Skills 技能」手动启用或更新；若不需要也可直接删除移除，完全作为通用 Agent 使用。\n\n" +
                        "提示：请先在「设置 → 供应商与模型」配置 API 地址、密钥与模型后开始对话。",
                        "欢迎使用 Kunora",
                        MessageBoxButton.OK,
                        MessageBoxImage.Information);
                }));
            }
            catch
            {
                // 忽略首次提示显示异常
            }
        }

        private void OnWindowStateChanged(object sender, EventArgs e)
        {
            // 保持用户主动选择的右侧边栏与终端抽屉状态，不再随窗口最大化强行挤占对话空间
        }

        private void OnMainViewSizeChanged(object sender, SizeChangedEventArgs e)
        {
            if (e.WidthChanged)
            {
                ApplyResponsiveLayout(e.NewSize.Width);
            }
        }

        private void ApplyResponsiveLayout(double width)
        {
            if (width <= 0)
                return;

            var compactVisibility = width < 580 ? Visibility.Collapsed : Visibility.Visible;
            if (ComposerShortcutHint != null)
                ComposerShortcutHint.Visibility = compactVisibility;
            if (QuickReasoningLabel != null)
                QuickReasoningLabel.Visibility = compactVisibility;
            
        }

        private void ApplySidebarState(bool open, bool immediate = false)
        {
            ++_sidebarAnimGeneration;
            SidebarTranslate.BeginAnimation(TranslateTransform.XProperty, null);
            SessionSidebar.BeginAnimation(OpacityProperty, null);

            if (!open && SidebarColumn.ActualWidth >= 180)
            {
                _lastLeftSidebarWidth = SidebarColumn.ActualWidth;
            }

            // 单次切换列宽，避免逐帧触发布局重排；消息区已开启虚拟化，切换仅重排可见气泡
            SidebarColumn.MinWidth = open ? 180 : 0;
            SidebarColumn.MaxWidth = open ? 380 : double.PositiveInfinity;
            SidebarColumn.Width = new GridLength(open ? _lastLeftSidebarWidth : 0);
            SessionSidebar.Visibility = open ? Visibility.Visible : Visibility.Collapsed;
            if (LeftSidebarSplitter != null)
            {
                LeftSidebarSplitter.Visibility = open ? Visibility.Visible : Visibility.Collapsed;
            }

            if (!open || immediate)
            {
                SidebarTranslate.X = 0;
                SessionSidebar.Opacity = 1;
                return;
            }

            var ease = new QuadraticEase { EasingMode = EasingMode.EaseOut };
            SidebarTranslate.BeginAnimation(
                TranslateTransform.XProperty,
                new DoubleAnimation(-14, 0, TimeSpan.FromMilliseconds(140)) { EasingFunction = ease });
            SessionSidebar.BeginAnimation(
                OpacityProperty,
                new DoubleAnimation(0.4, 1.0, TimeSpan.FromMilliseconds(140)) { EasingFunction = ease });
        }

        private void ApplyHistorySidebarState(bool open, bool immediate = false)
        {
            ++_historySidebarAnimGeneration;
            HistorySidebarTranslate.BeginAnimation(TranslateTransform.XProperty, null);
            HistorySidebar.BeginAnimation(OpacityProperty, null);

            if (!open && HistorySidebarColumn.ActualWidth >= 220)
            {
                _lastHistorySidebarWidth = HistorySidebarColumn.ActualWidth;
            }

            var targetWidth = _lastHistorySidebarWidth;
            if (open && _attachedVm != null &&
                (_attachedVm.SelectedInspectorTabIndex == 3 || _attachedVm.SelectedInspectorTabIndex == 4) &&
                targetWidth < 420)
            {
                targetWidth = 460;
            }

            HistorySidebarColumn.MinWidth = open ? 260 : 0;
            HistorySidebarColumn.MaxWidth = open ? 820 : double.PositiveInfinity;
            HistorySidebarColumn.Width = new GridLength(open ? targetWidth : 0);
            HistorySidebar.Visibility = open ? Visibility.Visible : Visibility.Collapsed;
            if (HistorySidebarSplitter != null)
            {
                HistorySidebarSplitter.Visibility = open ? Visibility.Visible : Visibility.Collapsed;
            }

            if (!open || immediate)
            {
                HistorySidebarTranslate.X = 0;
                HistorySidebar.Opacity = 1;
                return;
            }

            var ease = new QuadraticEase { EasingMode = EasingMode.EaseOut };
            HistorySidebarTranslate.BeginAnimation(
                TranslateTransform.XProperty,
                new DoubleAnimation(14, 0, TimeSpan.FromMilliseconds(140)) { EasingFunction = ease });
            HistorySidebar.BeginAnimation(
                OpacityProperty,
                new DoubleAnimation(0.4, 1.0, TimeSpan.FromMilliseconds(140)) { EasingFunction = ease });
        }

        private void OnUnloaded(object sender, RoutedEventArgs e)
        {
            AttachViewModel(null);
        }

        private void OnDataContextChanged(object sender, DependencyPropertyChangedEventArgs e)
        {
            AttachViewModel(e.NewValue as MainViewModel);
        }

        private void AttachViewModel(MainViewModel vm)
        {
            if (ReferenceEquals(_attachedVm, vm))
                return;

            if (_attachedVm != null)
            {
                _attachedVm.PropertyChanged -= OnViewModelPropertyChanged;
                _attachedVm.FocusComposerRequested -= OnFocusComposerRequested;
                _attachedVm.TerminalPanelClosed -= OnTerminalPanelClosed;
            }

            _attachedVm = vm;

            if (_attachedVm != null)
            {
                _attachedVm.PropertyChanged += OnViewModelPropertyChanged;
                _attachedVm.FocusComposerRequested += OnFocusComposerRequested;
                _attachedVm.TerminalPanelClosed += OnTerminalPanelClosed;
            }
        }

        private void OnTerminalPanelClosed()
        {
            Dispatcher.BeginInvoke(new Action(() =>
            {
                IntegratedTerminalHost?.ShutdownSession();
            }));
        }

        private void OnFocusComposerRequested()
        {
            Dispatcher.BeginInvoke(new Action(() =>
            {
                if (ComposerTextBox == null)
                    return;
                ComposerTextBox.Focus();
                ComposerTextBox.CaretIndex = ComposerTextBox.Text?.Length ?? 0;
            }));
        }

        private void OnViewModelPropertyChanged(object sender, PropertyChangedEventArgs e)
        {
            if (_attachedVm == null)
                return;

            if (e.PropertyName == nameof(MainViewModel.IsSidebarOpen))
            {
                ApplySidebarState(_attachedVm.IsSidebarOpen);
                return;
            }

            if (e.PropertyName == nameof(MainViewModel.IsHistorySidebarOpen))
            {
                ApplyHistorySidebarState(_attachedVm.IsHistorySidebarOpen);
                return;
            }

            if (e.PropertyName == nameof(MainViewModel.SelectedInspectorTabIndex))
            {
                if (_attachedVm.IsHistorySidebarOpen &&
                    (_attachedVm.SelectedInspectorTabIndex == 3 || _attachedVm.SelectedInspectorTabIndex == 4) &&
                    HistorySidebarColumn.ActualWidth < 420)
                {
                    HistorySidebarColumn.Width = new GridLength(460);
                }
                return;
            }

            if (e.PropertyName == nameof(MainViewModel.IsSettingsOpen))
            {
                AnimatePageTransition(_attachedVm.IsSettingsOpen);
            }
        }

        private void InspectorAddToolButton_Click(object sender, RoutedEventArgs e)
        {
            InspectorMenuButton_Click(sender, e);
        }

        private void InspectorMenuButton_Click(object sender, RoutedEventArgs e)
        {
            e.Handled = true;
            var button = sender as Button;
            var menu = button?.ContextMenu;
            if (menu == null)
                return;

            menu.PlacementTarget = button;
            menu.Placement = PlacementMode.Bottom;
            menu.DataContext = DataContext;
            menu.IsOpen = true;
        }

        private void SessionMoreButton_Click(object sender, RoutedEventArgs e)
        {
            e.Handled = true;
            var button = sender as Button;
            var menu = button?.ContextMenu;
            if (menu == null)
                return;

            menu.PlacementTarget = button;
            menu.Placement = PlacementMode.Bottom;
            menu.DataContext = button.DataContext;
            menu.IsOpen = true;
        }

        private void SessionRenameBox_IsVisibleChanged(object sender, DependencyPropertyChangedEventArgs e)
        {
            if (e.NewValue is bool visible && visible && sender is TextBox textBox)
            {
                Dispatcher.BeginInvoke(new Action(() =>
                {
                    textBox.Focus();
                    textBox.SelectAll();
                }));
            }
        }

        private void SessionRenameBox_KeyDown(object sender, KeyEventArgs e)
        {
            var item = (sender as FrameworkElement)?.DataContext as SessionItemViewModel;
            if (item == null)
                return;

            if (e.Key == Key.Enter)
            {
                item.CommitRenameCommand.Execute(null);
                e.Handled = true;
            }
            else if (e.Key == Key.Escape)
            {
                item.CancelRenameCommand.Execute(null);
                e.Handled = true;
            }
        }

        private void SessionRenameBox_LostFocus(object sender, RoutedEventArgs e)
        {
            var item = (sender as FrameworkElement)?.DataContext as SessionItemViewModel;
            if (item != null && item.IsEditing)
            {
                item.CommitRenameCommand.Execute(null);
            }
        }

        private void ComposerTextBox_PreviewDragOver(object sender, DragEventArgs e)
        {
            if (e.Data.GetDataPresent(DataFormats.FileDrop))
            {
                e.Effects = DragDropEffects.Copy;
                e.Handled = true;
            }
        }

        private void ComposerTextBox_PreviewDrop(object sender, DragEventArgs e)
        {
            if (!e.Data.GetDataPresent(DataFormats.FileDrop))
                return;

            var files = e.Data.GetData(DataFormats.FileDrop) as string[];
            if (files != null && files.Length > 0)
            {
                _attachedVm?.InsertDroppedFilePaths(files);
                e.Handled = true;
            }
        }

        private void ComposerTextBox_PreviewKeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.V && (Keyboard.Modifiers & ModifierKeys.Control) == ModifierKeys.Control)
            {
                if (Clipboard.ContainsImage())
                {
                    var img = Clipboard.GetImage();
                    if (img != null && _attachedVm != null && _attachedVm.TryAddClipboardImage(img))
                    {
                        e.Handled = true;
                    }
                }
            }
        }

        private void CaptureSettingsAnchor()
        {
            if (OpenSettingsButton == null ||
                PageHostGrid == null ||
                !OpenSettingsButton.IsVisible ||
                PageHostGrid.ActualWidth <= 0 ||
                PageHostGrid.ActualHeight <= 0)
            {
                return;
            }

            try
            {
                var buttonCenter = OpenSettingsButton.TransformToAncestor(this)
                    .Transform(new Point(OpenSettingsButton.ActualWidth * 0.5, OpenSettingsButton.ActualHeight * 0.5));
                var hostTopLeft = PageHostGrid.TransformToAncestor(this)
                    .Transform(new Point(0, 0));

                var relativeX = buttonCenter.X - hostTopLeft.X;
                var relativeY = buttonCenter.Y - hostTopLeft.Y;
                var ox = relativeX / PageHostGrid.ActualWidth;
                if (ox < 0.06) ox = 0.06;
                if (ox > 0.94) ox = 0.94;
                var oy = relativeY / PageHostGrid.ActualHeight;
                if (oy < 0.0) oy = 0.0;
                if (oy > 1.0) oy = 1.0;

                _settingsAnchorOrigin = new Point(ox, oy);
                _settingsAnchorOffsetY = oy > 0.5 ? 18.0 : -18.0;
            }
            catch (InvalidOperationException)
            {
                // 控件尚未完成视觉树挂载时沿用上次缓存的锚点
            }
        }

        private void AnimatePageTransition(bool showSettings)
        {
            var generation = ++_transitionGeneration;

            if (showSettings)
            {
                CaptureSettingsAnchor();

                var expandEase = new QuarticEase { EasingMode = EasingMode.EaseOut };
                var openDuration = TimeSpan.FromMilliseconds(320);

                SettingsPage.RenderTransformOrigin = _settingsAnchorOrigin;
                ChatPage.RenderTransformOrigin = new Point(_settingsAnchorOrigin.X, 0.25);

                SettingsPage.Visibility = Visibility.Visible;
                SettingsPage.IsHitTestVisible = true;
                ChatPage.IsHitTestVisible = false;
                // 避免 WebView2 原生窗口句柄遮挡设置页（WPF Airspace 问题）
                ChatWebHost.Visibility = Visibility.Hidden;

                var chatScaleDown = new DoubleAnimation(1.0, 0.955, TimeSpan.FromMilliseconds(260)) { EasingFunction = expandEase };
                var chatFadeOut = new DoubleAnimation(1.0, 0.0, TimeSpan.FromMilliseconds(220)) { EasingFunction = expandEase };
                chatFadeOut.Completed += (s, e) =>
                {
                    if (generation == _transitionGeneration && _attachedVm != null && _attachedVm.IsSettingsOpen)
                        ChatPage.Visibility = Visibility.Collapsed;
                };

                var settingsScaleX = new DoubleAnimation(0.08, 1.0, openDuration) { EasingFunction = expandEase };
                var settingsScaleY = new DoubleAnimation(0.08, 1.0, openDuration) { EasingFunction = expandEase };
                var settingsOffsetY = new DoubleAnimation(_settingsAnchorOffsetY, 0.0, openDuration) { EasingFunction = expandEase };
                var settingsFadeIn = new DoubleAnimation(0.0, 1.0, TimeSpan.FromMilliseconds(240)) { EasingFunction = expandEase };

                ChatPageScale.BeginAnimation(ScaleTransform.ScaleXProperty, chatScaleDown);
                ChatPageScale.BeginAnimation(ScaleTransform.ScaleYProperty, chatScaleDown);
                ChatPage.BeginAnimation(OpacityProperty, chatFadeOut);

                SettingsPageScale.BeginAnimation(ScaleTransform.ScaleXProperty, settingsScaleX);
                SettingsPageScale.BeginAnimation(ScaleTransform.ScaleYProperty, settingsScaleY);
                SettingsPageTranslate.BeginAnimation(TranslateTransform.YProperty, settingsOffsetY);
                SettingsPage.BeginAnimation(OpacityProperty, settingsFadeIn);
            }
            else
            {
                var collapseEase = new CubicEase { EasingMode = EasingMode.EaseInOut };
                var closeDuration = TimeSpan.FromMilliseconds(270);

                SettingsPage.RenderTransformOrigin = _settingsAnchorOrigin;
                ChatPage.RenderTransformOrigin = new Point(_settingsAnchorOrigin.X, 0.25);

                ChatPage.Visibility = Visibility.Visible;
                ChatPage.IsHitTestVisible = true;
                SettingsPage.IsHitTestVisible = false;

                var settingsScaleX = new DoubleAnimation(SettingsPageScale.ScaleX, 0.08, closeDuration) { EasingFunction = collapseEase };
                var settingsScaleY = new DoubleAnimation(SettingsPageScale.ScaleY, 0.08, closeDuration) { EasingFunction = collapseEase };
                var settingsOffsetY = new DoubleAnimation(SettingsPageTranslate.Y, _settingsAnchorOffsetY, closeDuration) { EasingFunction = collapseEase };
                var settingsFadeOut = new DoubleAnimation(SettingsPage.Opacity, 0.0, TimeSpan.FromMilliseconds(220)) { EasingFunction = collapseEase };
                settingsFadeOut.Completed += (s, e) =>
                {
                    if (generation == _transitionGeneration && (_attachedVm == null || !_attachedVm.IsSettingsOpen))
                    {
                        SettingsPage.Visibility = Visibility.Collapsed;
                        ChatWebHost.Visibility = Visibility.Visible;
                    }
                };

                var chatScaleUp = new DoubleAnimation(ChatPageScale.ScaleX, 1.0, TimeSpan.FromMilliseconds(280)) { EasingFunction = collapseEase };
                var chatFadeIn = new DoubleAnimation(ChatPage.Opacity, 1.0, TimeSpan.FromMilliseconds(240)) { EasingFunction = collapseEase };

                SettingsPageScale.BeginAnimation(ScaleTransform.ScaleXProperty, settingsScaleX);
                SettingsPageScale.BeginAnimation(ScaleTransform.ScaleYProperty, settingsScaleY);
                SettingsPageTranslate.BeginAnimation(TranslateTransform.YProperty, settingsOffsetY);
                SettingsPage.BeginAnimation(OpacityProperty, settingsFadeOut);

                ChatPageScale.BeginAnimation(ScaleTransform.ScaleXProperty, chatScaleUp);
                ChatPageScale.BeginAnimation(ScaleTransform.ScaleYProperty, chatScaleUp);
                ChatPage.BeginAnimation(OpacityProperty, chatFadeIn);
            }
        }
    }
}
