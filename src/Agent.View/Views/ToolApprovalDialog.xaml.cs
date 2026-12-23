using Agent.Core.Tools;
using Agent.View.Services;
using System;
using System.Windows;
using System.Windows.Documents;
using System.Windows.Media;

namespace Agent.View.Views
{
    public partial class ToolApprovalDialog : Window
    {
        public ToolApprovalDecision Decision { get; private set; } = ToolApprovalDecision.Deny();

        public ToolApprovalDialog(ToolApprovalRequest request)
        {
            InitializeComponent();

            var isDangerous = request.RiskLevel == ToolRiskLevel.Dangerous;
            Title = isDangerous ? "高危操作确认" : "确认写入操作";
            RiskBadgeText.Text = isDangerous ? "高危操作" : "写入操作";
            RiskBadge.SetResourceReference(
                System.Windows.Controls.Border.BackgroundProperty,
                isDangerous ? "StatusDangerBrush" : "AccentBrush");

            ToolTitleText.Text = string.IsNullOrWhiteSpace(request.PreviewTitle)
                ? (request.ToolCall?.Name ?? "unknown_tool")
                : request.PreviewTitle;

            if (!string.IsNullOrWhiteSpace(request.SessionTitle))
            {
                SessionBadgeText.Text = $"来源：{request.SessionTitle}";
                SessionBadge.ToolTip = $"发起审批的对话：{request.SessionTitle}";
                SessionBadge.Visibility = Visibility.Visible;
            }

            PreviewRichTextBox.Document = BuildDiffDocument(request.PreviewContent ?? string.Empty);

            if (request.IsOutsideWorkspace)
            {
                OutsideWarningBar.Visibility = Visibility.Visible;
            }

            if (request.RiskLevel == ToolRiskLevel.Write && !request.IsOutsideWorkspace)
            {
                AllowSessionButton.Content = $"本会话允许 {ToolTitleText.Text}";
                AllowSessionButton.Visibility = Visibility.Visible;
            }
        }

        private FlowDocument BuildDiffDocument(string content)
        {
            var isDark = AppearanceTheme.IsDarkEffective;
            var doc = new FlowDocument
            {
                PagePadding = new Thickness(2),
                LineHeight = 18,
                PageWidth = 2400
            };

            var normalBrush = TryFindResource("TextPrimaryBrush") as Brush ?? Brushes.Black;
            var mutedBrush = TryFindResource("TextMutedBrush") as Brush ?? Brushes.Gray;
            var removeFg = TryFindResource("StatusDangerBrush") as Brush ?? Brushes.DarkRed;
            var addFg = TryFindResource("StatusSuccessBrush") as Brush ?? Brushes.DarkGreen;

            var removeBg = new SolidColorBrush(isDark
                ? Color.FromArgb(65, 224, 93, 82)
                : Color.FromArgb(38, 196, 43, 28));
            var addBg = new SolidColorBrush(isDark
                ? Color.FromArgb(65, 54, 179, 126)
                : Color.FromArgb(38, 29, 138, 86));
            removeBg.Freeze();
            addBg.Freeze();

            var lines = content.Replace("\r\n", "\n").Split('\n');
            foreach (var line in lines)
            {
                var p = new Paragraph(new Run(line))
                {
                    Margin = new Thickness(0, 0, 0, 1),
                    Padding = new Thickness(4, 1, 4, 1)
                };

                if (line.StartsWith("--- ", StringComparison.Ordinal) ||
                    line.StartsWith("+++ ", StringComparison.Ordinal))
                {
                    p.Foreground = mutedBrush;
                    p.FontWeight = FontWeights.SemiBold;
                }
                else if (line.StartsWith("- ", StringComparison.Ordinal))
                {
                    p.Foreground = removeFg;
                    p.Background = removeBg;
                }
                else if (line.StartsWith("+ ", StringComparison.Ordinal))
                {
                    p.Foreground = addFg;
                    p.Background = addBg;
                }
                else
                {
                    p.Foreground = normalBrush;
                }

                doc.Blocks.Add(p);
            }

            return doc;
        }

        private void AllowOnceButton_Click(object sender, RoutedEventArgs e)
        {
            Decision = ToolApprovalDecision.AllowOnce();
            DialogResult = true;
            Close();
        }

        private void AllowSessionButton_Click(object sender, RoutedEventArgs e)
        {
            Decision = ToolApprovalDecision.AllowForSession();
            DialogResult = true;
            Close();
        }

        private void DenyButton_Click(object sender, RoutedEventArgs e)
        {
            Decision = ToolApprovalDecision.Deny(FeedbackTextBox.Text);
            DialogResult = false;
            Close();
        }
    }
}
