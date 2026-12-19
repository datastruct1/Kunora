using Agent.View.Controls;
using Agent.View.Services;
using Agent.View.ViewModels;
using System;
using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;

namespace Agent.View.UserControls
{
    /// <summary>
    /// ChatBubble.xaml 的交互逻辑
    /// </summary>
    public partial class ChatBubble : UserControl
    {
        private ChatMessageViewModel _currentVm;
        private readonly DispatcherTimer _renderTimer;
        private bool _pendingRender;

        public ChatBubble()
        {
            InitializeComponent();

            _renderTimer = new DispatcherTimer
            {
                Interval = TimeSpan.FromMilliseconds(45)
            };
            _renderTimer.Tick += OnRenderTimerTick;

            DataContextChanged += OnDataContextChanged;
            Loaded += OnLoaded;
            Unloaded += OnUnloaded;
        }

        private void OnLoaded(object sender, RoutedEventArgs e)
        {
            AppearanceTheme.ThemeChanged += OnThemeChanged;
            AttachViewModel(DataContext as ChatMessageViewModel);
            RenderMarkdownNow();
        }

        private void OnUnloaded(object sender, RoutedEventArgs e)
        {
            AppearanceTheme.ThemeChanged -= OnThemeChanged;
            _renderTimer.Stop();
            _pendingRender = false;
            AttachViewModel(null);
        }

        private void OnThemeChanged(object sender, EventArgs e)
        {
            Dispatcher.BeginInvoke(new Action(RenderMarkdownNow));
        }

        private void OnDataContextChanged(object sender, DependencyPropertyChangedEventArgs e)
        {
            AttachViewModel(e.NewValue as ChatMessageViewModel);
            RenderMarkdownNow();
        }

        private void AttachViewModel(ChatMessageViewModel vm)
        {
            if (ReferenceEquals(_currentVm, vm))
                return;

            if (_currentVm != null)
                _currentVm.PropertyChanged -= OnViewModelPropertyChanged;

            _currentVm = vm;

            if (_currentVm != null)
                _currentVm.PropertyChanged += OnViewModelPropertyChanged;
        }

        private void OnViewModelPropertyChanged(object sender, PropertyChangedEventArgs e)
        {
            if (e.PropertyName != nameof(ChatMessageViewModel.Message))
                return;

            if (_currentVm == null || _currentVm.IsUser)
                return;

            _pendingRender = true;
            if (!_renderTimer.IsEnabled)
                _renderTimer.Start();
        }

        private void OnRenderTimerTick(object sender, EventArgs e)
        {
            _renderTimer.Stop();
            if (!_pendingRender)
                return;

            _pendingRender = false;
            RenderMarkdownNow();
        }

        private void RenderMarkdownNow()
        {
            if (_currentVm == null || _currentVm.IsUser)
                return;

            _pendingRender = false;
            _renderTimer.Stop();
            MarkdownContentBox.Document = MarkdownDocumentBuilder.Build(_currentVm.Message, this);
        }

        /// <summary>
        /// 只读文本控件内部 ScrollViewer 会拦截鼠标滚轮，转发给外层消息列表 ScrollViewer 保证顺滑滚动。
        /// </summary>
        private void MessageContentBox_PreviewMouseWheel(object sender, MouseWheelEventArgs e)
        {
            if (e.Handled)
                return;

            e.Handled = true;
            var forwarded = new MouseWheelEventArgs(e.MouseDevice, e.Timestamp, e.Delta)
            {
                RoutedEvent = UIElement.MouseWheelEvent,
                Source = sender
            };
            RaiseEvent(forwarded);
        }
    }
}
