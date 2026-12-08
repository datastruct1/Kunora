using Agent.View.Controls;
using System.Windows.Controls;

namespace Agent.View.Views
{
    /// <summary>
    /// MainView.xaml 的交互逻辑
    /// </summary>
    public partial class MainView : PortalWindow
    {
        private bool _autoScrollToBottom = true;

        public MainView()
        {
            InitializeComponent();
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
