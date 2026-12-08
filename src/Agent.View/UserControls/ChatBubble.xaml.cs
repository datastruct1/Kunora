using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace Agent.View.UserControls
{
    /// <summary>
    /// ChatBubble.xaml 的交互逻辑
    /// </summary>
    public partial class ChatBubble : UserControl
    {
        public ChatBubble()
        {
            InitializeComponent();
        }

        /// <summary>
        /// 只读 TextBox 内部 ScrollViewer 会拦截鼠标滚轮，转发给外层消息列表 ScrollViewer 保证顺滑滚动。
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
