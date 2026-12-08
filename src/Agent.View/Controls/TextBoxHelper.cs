using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace Agent.View.Controls
{
    /// <summary>
    /// 桌面输入框辅助附加属性：
    /// 1. Placeholder：空值占位提示文本
    /// 2. EnterCommand：按 Enter 触发命令（Shift+Enter 保留换行）
    /// </summary>
    public static class TextBoxHelper
    {
        public static readonly DependencyProperty PlaceholderProperty =
            DependencyProperty.RegisterAttached(
                "Placeholder",
                typeof(string),
                typeof(TextBoxHelper),
                new FrameworkPropertyMetadata(string.Empty));

        public static string GetPlaceholder(DependencyObject obj)
            => (string)obj.GetValue(PlaceholderProperty);

        public static void SetPlaceholder(DependencyObject obj, string value)
            => obj.SetValue(PlaceholderProperty, value);

        public static readonly DependencyProperty EnterCommandProperty =
            DependencyProperty.RegisterAttached(
                "EnterCommand",
                typeof(ICommand),
                typeof(TextBoxHelper),
                new PropertyMetadata(null, OnEnterCommandChanged));

        public static ICommand GetEnterCommand(DependencyObject obj)
            => (ICommand)obj.GetValue(EnterCommandProperty);

        public static void SetEnterCommand(DependencyObject obj, ICommand value)
            => obj.SetValue(EnterCommandProperty, value);

        private static void OnEnterCommandChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
        {
            if (!(d is TextBox textBox))
                return;

            textBox.PreviewKeyDown -= OnTextBoxPreviewKeyDown;
            if (e.NewValue is ICommand)
            {
                textBox.PreviewKeyDown += OnTextBoxPreviewKeyDown;
            }
        }

        private static void OnTextBoxPreviewKeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key != Key.Enter || (Keyboard.Modifiers & ModifierKeys.Shift) == ModifierKeys.Shift)
                return;

            if (!(sender is TextBox textBox))
                return;

            var command = GetEnterCommand(textBox);
            if (command != null && command.CanExecute(null))
            {
                e.Handled = true;
                command.Execute(null);
            }
        }
    }
}
