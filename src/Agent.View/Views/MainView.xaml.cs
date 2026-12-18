using Agent.View.Controls;
using Agent.View.ViewModels;
using System;
using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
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

        private void AnimatePageTransition(bool showSettings)
        {
            var ease = new CubicEase { EasingMode = EasingMode.EaseOut };

            if (showSettings)
            {
                SettingsPage.Visibility = Visibility.Visible;
                SettingsPage.IsHitTestVisible = true;
                ChatPage.IsHitTestVisible = false;

                var chatSlideOut = new DoubleAnimation(0, -28, TimeSpan.FromMilliseconds(180)) { EasingFunction = ease };
                var chatFadeOut = new DoubleAnimation(1, 0, TimeSpan.FromMilliseconds(160)) { EasingFunction = ease };
                chatFadeOut.Completed += (s, e) =>
                {
                    if (_attachedVm != null && _attachedVm.IsSettingsOpen)
                        ChatPage.Visibility = Visibility.Collapsed;
                };

                var settingsSlideIn = new DoubleAnimation(36, 0, TimeSpan.FromMilliseconds(220)) { EasingFunction = ease };
                var settingsFadeIn = new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(210)) { EasingFunction = ease };

                ChatPageTransform.BeginAnimation(System.Windows.Media.TranslateTransform.XProperty, chatSlideOut);
                ChatPage.BeginAnimation(OpacityProperty, chatFadeOut);
                SettingsPageTransform.BeginAnimation(System.Windows.Media.TranslateTransform.XProperty, settingsSlideIn);
                SettingsPage.BeginAnimation(OpacityProperty, settingsFadeIn);
            }
            else
            {
                ChatPage.Visibility = Visibility.Visible;
                ChatPage.IsHitTestVisible = true;
                SettingsPage.IsHitTestVisible = false;

                var settingsSlideOut = new DoubleAnimation(0, 36, TimeSpan.FromMilliseconds(170)) { EasingFunction = ease };
                var settingsFadeOut = new DoubleAnimation(1, 0, TimeSpan.FromMilliseconds(160)) { EasingFunction = ease };
                settingsFadeOut.Completed += (s, e) =>
                {
                    if (_attachedVm == null || !_attachedVm.IsSettingsOpen)
                        SettingsPage.Visibility = Visibility.Collapsed;
                };

                var chatSlideIn = new DoubleAnimation(-28, 0, TimeSpan.FromMilliseconds(210)) { EasingFunction = ease };
                var chatFadeIn = new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(200)) { EasingFunction = ease };

                SettingsPageTransform.BeginAnimation(System.Windows.Media.TranslateTransform.XProperty, settingsSlideOut);
                SettingsPage.BeginAnimation(OpacityProperty, settingsFadeOut);
                ChatPageTransform.BeginAnimation(System.Windows.Media.TranslateTransform.XProperty, chatSlideIn);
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
