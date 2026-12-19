using Agent.View.Controls;
using Agent.View.ViewModels;
using System;
using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace Agent.View.Views
{
    /// <summary>
    /// MainView.xaml 的交互逻辑
    /// </summary>
    public partial class MainView : PortalWindow
    {
        private bool _autoScrollToBottom = true;
        private MainViewModel _attachedVm;
        private Point _settingsAnchorOrigin = new Point(0.92, 0.0);
        private double _settingsAnchorOffsetY = -18.0;
        private int _transitionGeneration;

        public MainView()
        {
            InitializeComponent();
            DataContextChanged += OnDataContextChanged;
            Loaded += OnLoaded;
            Unloaded += OnUnloaded;
            SizeChanged += OnMainViewSizeChanged;
        }

        private void OnLoaded(object sender, RoutedEventArgs e)
        {
            AttachViewModel(DataContext as MainViewModel);
            ApplyResponsiveLayout(ActualWidth);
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
            StatusShortcutHint.Visibility = compactVisibility;
            ContextLabelText.Visibility = compactVisibility;
            ContextProgressBar.Visibility = compactVisibility;
            QuickReasoningLabel.Visibility = compactVisibility;
            QuickModelLabel.Visibility = width < 500 ? Visibility.Collapsed : Visibility.Visible;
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
                _attachedVm.PropertyChanged -= OnViewModelPropertyChanged;

            _attachedVm = vm;

            if (_attachedVm != null)
                _attachedVm.PropertyChanged += OnViewModelPropertyChanged;
        }

        private void OnViewModelPropertyChanged(object sender, PropertyChangedEventArgs e)
        {
            if (e.PropertyName != nameof(MainViewModel.IsSettingsOpen) || _attachedVm == null)
                return;

            AnimatePageTransition(_attachedVm.IsSettingsOpen);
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

                _settingsAnchorOrigin = new Point(ox, 0.0);
                _settingsAnchorOffsetY = Math.Max(-48.0, Math.Min(0.0, relativeY));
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
                        SettingsPage.Visibility = Visibility.Collapsed;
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

        private void ChatScrollViewer_ScrollChanged(object sender, ScrollChangedEventArgs e)
        {
            if (!(sender is ScrollViewer scrollViewer))
                return;

            // 用户手动滚动时，判断是否仍停留在底部附近
            if (e.ExtentHeightChange == 0)
            {
                _autoScrollToBottom = scrollViewer.VerticalOffset >= scrollViewer.ScrollableHeight - 24;
            }
            // 内容流式增长且未手动向上翻阅时，自动贴底跟随
            else if (_autoScrollToBottom)
            {
                scrollViewer.ScrollToEnd();
            }
        }
    }
}
