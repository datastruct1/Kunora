using Agent.View.Services;
using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;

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

        public static readonly DependencyProperty TitleBarLeftContentProperty =
            DependencyProperty.Register(
                nameof(TitleBarLeftContent),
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
            SourceInitialized += OnPortalSourceInitialized;
            Closed += OnPortalClosed;
        }

        private void OnPortalSourceInitialized(object sender, EventArgs e)
        {
            AppearanceTheme.ThemeChanged += OnAppearanceThemeChanged;
            ApplyDwmWindowAttributes();

            var source = HwndSource.FromHwnd(new WindowInteropHelper(this).Handle);
            source?.AddHook(WndProc);
        }

        private void OnPortalClosed(object sender, EventArgs e)
        {
            AppearanceTheme.ThemeChanged -= OnAppearanceThemeChanged;
        }

        private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            if (msg == WmGetMinMaxInfo)
            {
                WmGetMinMaxInfoHandler(hwnd, lParam);
                handled = true;
            }
            return IntPtr.Zero;
        }

        private static void WmGetMinMaxInfoHandler(IntPtr hwnd, IntPtr lParam)
        {
            var mmi = (MinMaxInfo)Marshal.PtrToStructure(lParam, typeof(MinMaxInfo));
            var monitor = MonitorFromWindow(hwnd, MonitorDefaultToNearest);
            if (monitor != IntPtr.Zero)
            {
                var monitorInfo = new MonitorInfo();
                monitorInfo.cbSize = Marshal.SizeOf(typeof(MonitorInfo));
                if (GetMonitorInfo(monitor, monitorInfo))
                {
                    var rcWork = monitorInfo.rcWork;
                    var rcMonitor = monitorInfo.rcMonitor;
                    mmi.ptMaxPosition.x = Math.Abs(rcWork.left - rcMonitor.left);
                    mmi.ptMaxPosition.y = Math.Abs(rcWork.top - rcMonitor.top);
                    mmi.ptMaxSize.x = Math.Abs(rcWork.right - rcWork.left);
                    mmi.ptMaxSize.y = Math.Abs(rcWork.bottom - rcWork.top);
                }
            }
            Marshal.StructureToPtr(mmi, lParam, true);
        }

        private void OnAppearanceThemeChanged(object sender, EventArgs e)
        {
            ApplyDwmWindowAttributes();
        }

        private void ApplyDwmWindowAttributes()
        {
            try
            {
                var hwnd = new WindowInteropHelper(this).Handle;
                if (hwnd == IntPtr.Zero)
                    return;

                var useDark = AppearanceTheme.IsDarkEffective ? 1 : 0;
                DwmSetWindowAttribute(hwnd, DwmwaUseImmersiveDarkMode, ref useDark, sizeof(int));

                var cornerPref = DwmwcpRound;
                DwmSetWindowAttribute(hwnd, DwmwaWindowCornerPreference, ref cornerPref, sizeof(int));
            }
            catch
            {
                // 旧版 Windows 不支持相关 DWM 属性时静默忽略
            }
        }

        private const int WmGetMinMaxInfo = 0x0024;
        private const int MonitorDefaultToNearest = 0x00000002;
        private const int DwmwaUseImmersiveDarkMode = 20;
        private const int DwmwaWindowCornerPreference = 33;
        private const int DwmwcpRound = 2;

        [DllImport("dwmapi.dll", PreserveSig = true)]
        private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int valueSize);

        [DllImport("user32.dll")]
        private static extern IntPtr MonitorFromWindow(IntPtr handle, int flags);

        [DllImport("user32.dll")]
        private static extern bool GetMonitorInfo(IntPtr hMonitor, MonitorInfo lpmi);

        [StructLayout(LayoutKind.Sequential)]
        private struct Win32Point
        {
            public int x;
            public int y;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct MinMaxInfo
        {
            public Win32Point ptReserved;
            public Win32Point ptMaxSize;
            public Win32Point ptMaxPosition;
            public Win32Point ptMinTrackSize;
            public Win32Point ptMaxTrackSize;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct Win32Rect
        {
            public int left;
            public int top;
            public int right;
            public int bottom;
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Auto)]
        private class MonitorInfo
        {
            public int cbSize = Marshal.SizeOf(typeof(MonitorInfo));
            public Win32Rect rcMonitor = new Win32Rect();
            public Win32Rect rcWork = new Win32Rect();
            public int dwFlags = 0;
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

        public object TitleBarLeftContent
        {
            get => GetValue(TitleBarLeftContentProperty);
            set => SetValue(TitleBarLeftContentProperty, value);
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
