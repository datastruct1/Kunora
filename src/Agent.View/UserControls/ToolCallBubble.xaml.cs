using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace Agent.View.UserControls
{
    public partial class ToolCallBubble : UserControl
    {
        public ToolCallBubble()
        {
            InitializeComponent();
        }

        private void ContentBox_PreviewMouseWheel(object sender, MouseWheelEventArgs e)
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
