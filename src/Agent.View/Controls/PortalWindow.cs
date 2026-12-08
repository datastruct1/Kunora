using System.Windows;
using System.Windows.Controls;

namespace Agent.View.Controls
{
    /// <summary>
    /// PortalAgent 统一桌面窗口基类。
    /// 封装无边框窗口样式、标题栏扩展区、状态栏与标准最小化/最大化/关闭行为。
    /// </summary>
    public class PortalWindow : Window
    {
        public static readonly DependencyProperty SubtitleProperty =
            DependencyProperty.Register(
                nameof(Subtitle),
                typeof(string),
                typeof(PortalWindow),
                new PropertyMetadata(string.Empty));

        public static readonly DependencyProperty TitleBarContentProperty =
            DependencyProperty.Register(
                nameof(TitleBarContent),
                typeof(object),
                typeof(PortalWindow),
                new PropertyMetadata(null));

        public static readonly DependencyProperty StatusBarContentProperty =
            DependencyProperty.Register(
                nameof(StatusBarContent),
                typeof(object),
                typeof(PortalWindow),
                new PropertyMetadata(null));

        public static readonly DependencyProperty ShowMinimizeButtonProperty =
            DependencyProperty.Register(
                nameof(ShowMinimizeButton),
                typeof(bool),
                typeof(PortalWindow),
                new PropertyMetadata(true));

        public static readonly DependencyProperty ShowMaximizeButtonProperty =
            DependencyProperty.Register(
                nameof(ShowMaximizeButton),
                typeof(bool),
                typeof(PortalWindow),
                new PropertyMetadata(true));

        private Button _minimizeButton;
        private Button _maximizeRestoreButton;
        private Button _closeButton;

        public PortalWindow()
        {
            // 确保继承自 PortalWindow 的所有子窗口（如 MainView / SettingView）自动应用统一样式模板。
            SetResourceReference(StyleProperty, typeof(PortalWindow));
        }

        public string Subtitle
        {
            get => (string)GetValue(SubtitleProperty);
            set => SetValue(SubtitleProperty, value);
        }

        public object TitleBarContent
        {
            get => GetValue(TitleBarContentProperty);
            set => SetValue(TitleBarContentProperty, value);
        }

        public object StatusBarContent
        {
            get => GetValue(StatusBarContentProperty);
            set => SetValue(StatusBarContentProperty, value);
        }

        public bool ShowMinimizeButton
        {
            get => (bool)GetValue(ShowMinimizeButtonProperty);
            set => SetValue(ShowMinimizeButtonProperty, value);
        }

        public bool ShowMaximizeButton
        {
            get => (bool)GetValue(ShowMaximizeButtonProperty);
            set => SetValue(ShowMaximizeButtonProperty, value);
        }

        public override void OnApplyTemplate()
        {
            base.OnApplyTemplate();

            if (_minimizeButton != null)
                _minimizeButton.Click -= OnMinimizeClick;
            if (_maximizeRestoreButton != null)
                _maximizeRestoreButton.Click -= OnMaximizeRestoreClick;
            if (_closeButton != null)
                _closeButton.Click -= OnCloseClick;

            _minimizeButton = GetTemplateChild("PART_MinimizeButton") as Button;
            _maximizeRestoreButton = GetTemplateChild("PART_MaximizeRestoreButton") as Button;
            _closeButton = GetTemplateChild("PART_CloseButton") as Button;

            if (_minimizeButton != null)
                _minimizeButton.Click += OnMinimizeClick;
            if (_maximizeRestoreButton != null)
                _maximizeRestoreButton.Click += OnMaximizeRestoreClick;
            if (_closeButton != null)
                _closeButton.Click += OnCloseClick;
        }

        private void OnMinimizeClick(object sender, RoutedEventArgs e)
        {
            WindowState = WindowState.Minimized;
        }

        private void OnMaximizeRestoreClick(object sender, RoutedEventArgs e)
        {
            WindowState = WindowState == WindowState.Maximized
                ? WindowState.Normal
                : WindowState.Maximized;
        }

        private void OnCloseClick(object sender, RoutedEventArgs e)
        {
            Close();
        }
    }
}
