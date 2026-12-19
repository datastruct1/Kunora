using System;
using System.Collections.Generic;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace Agent.View.Controls
{
    /// <summary>
    /// 将 AI 回复的 Markdown 文本与工具状态行解析为结构化的 WPF FlowDocument。
    /// </summary>
    internal static class MarkdownDocumentBuilder
    {
        public static FlowDocument Build(string markdown, FrameworkElement resourceOwner)
        {
            var theme = ThemePalette.Resolve(resourceOwner);
            var doc = new FlowDocument
            {
                PagePadding = new Thickness(0),
                FontFamily = theme.BaseFont,
                FontSize = theme.BodyFontSize,
                Foreground = theme.TextPrimary,
                TextAlignment = TextAlignment.Left
            };

            if (string.IsNullOrEmpty(markdown))
                return doc;

            var normalized = markdown.Replace("\r\n", "\n").Replace('\r', '\n');
            var lines = normalized.Split('\n');
            var paragraphLines = new List<string>();
            var i = 0;

            while (i < lines.Length)
            {
                var line = lines[i];
                var trimmed = line.Trim();

                // 1. 围栏代码块 ```lang
                if (trimmed.StartsWith("```", StringComparison.Ordinal))
                {
                    FlushParagraph(doc, paragraphLines, theme);
                    var lang = trimmed.Substring(3).Trim();
                    var codeLines = new List<string>();
                    i++;
                    while (i < lines.Length)
                    {
                        if (lines[i].Trim().StartsWith("```", StringComparison.Ordinal))
                        {
                            i++;
                            break;
                        }
                        codeLines.Add(lines[i]);
                        i++;
                    }
                    doc.Blocks.Add(CreateCodeBlock(lang, string.Join("\n", codeLines), theme, resourceOwner));
                    continue;
                }

                // 2. 工具执行状态行 [调用工具: xxx] / [工具完成: xxx]
                if (IsToolStatusLine(trimmed, out var isCompleted, out var statusText))
                {
                    FlushParagraph(doc, paragraphLines, theme);
                    doc.Blocks.Add(CreateToolStatusPill(isCompleted, statusText, theme));
                    i++;
                    continue;
                }

                // 3. 空行分隔段落
                if (string.IsNullOrWhiteSpace(trimmed))
                {
                    FlushParagraph(doc, paragraphLines, theme);
                    i++;
                    continue;
                }

                // 4. 水平分割线
                if (IsHorizontalRule(trimmed))
                {
                    FlushParagraph(doc, paragraphLines, theme);
                    doc.Blocks.Add(CreateHorizontalRule(theme));
                    i++;
                    continue;
                }

                // 5. 标题 (# / ## / ### / ####)
                if (TryParseHeading(trimmed, out var level, out var headingText))
                {
                    FlushParagraph(doc, paragraphLines, theme);
                    doc.Blocks.Add(CreateHeading(level, headingText, theme));
                    i++;
                    continue;
                }

                // 6. 引用块 (> ...)
                if (trimmed.StartsWith(">", StringComparison.Ordinal))
                {
                    FlushParagraph(doc, paragraphLines, theme);
                    var quoteLines = new List<string>();
                    while (i < lines.Length)
                    {
                        var qTrim = lines[i].Trim();
                        if (!qTrim.StartsWith(">", StringComparison.Ordinal))
                            break;
                        var content = qTrim.Substring(1);
                        if (content.StartsWith(" ", StringComparison.Ordinal))
                            content = content.Substring(1);
                        quoteLines.Add(content);
                        i++;
                    }
                    doc.Blocks.Add(CreateBlockquote(quoteLines, theme));
                    continue;
                }

                // 7. Markdown 表格 (| col1 | col2 | + | --- | --- |)
                if (i + 1 < lines.Length &&
                    trimmed.Contains("|") &&
                    TryParseTableAlignments(lines[i + 1], out var alignments))
                {
                    FlushParagraph(doc, paragraphLines, theme);
                    var headerCells = SplitTableCells(lines[i]);
                    var dataRows = new List<string[]>();
                    i += 2;
                    while (i < lines.Length)
                    {
                        var rowTrim = lines[i].Trim();
                        if (string.IsNullOrWhiteSpace(rowTrim) || !rowTrim.Contains("|"))
                            break;
                        dataRows.Add(SplitTableCells(lines[i]));
                        i++;
                    }
                    doc.Blocks.Add(CreateTable(headerCells, alignments, dataRows, theme));
                    continue;
                }

                // 8. 无序 / 有序列表项
                if (TryParseListItem(line, out var prefix, out var itemText))
                {
                    FlushParagraph(doc, paragraphLines, theme);
                    doc.Blocks.Add(CreateListItem(prefix, itemText, theme));
                    i++;
                    continue;
                }

                // 9. 普通段落行
                paragraphLines.Add(line);
                i++;
            }

            FlushParagraph(doc, paragraphLines, theme);
            return doc;
        }

        private static void FlushParagraph(FlowDocument doc, List<string> lines, ThemePalette theme)
        {
            if (lines.Count == 0)
                return;

            var p = new Paragraph
            {
                Margin = new Thickness(0, 0, 0, 8),
                LineHeight = 23
            };

            for (var idx = 0; idx < lines.Count; idx++)
            {
                if (idx > 0)
                    p.Inlines.Add(new LineBreak());
                AppendInlines(p.Inlines, lines[idx], theme);
            }

            doc.Blocks.Add(p);
            lines.Clear();
        }

        private static Block CreateHeading(int level, string text, ThemePalette theme)
        {
            double fontSize;
            Thickness margin;
            switch (level)
            {
                case 1:
                    fontSize = 18;
                    margin = new Thickness(0, 10, 0, 8);
                    break;
                case 2:
                    fontSize = 16;
                    margin = new Thickness(0, 10, 0, 6);
                    break;
                case 3:
                    fontSize = 14.5;
                    margin = new Thickness(0, 8, 0, 4);
                    break;
                default:
                    fontSize = 14;
                    margin = new Thickness(0, 6, 0, 4);
                    break;
            }

            var p = new Paragraph
            {
                FontSize = fontSize,
                FontWeight = FontWeights.SemiBold,
                Foreground = theme.TextPrimary,
                Margin = margin,
                LineHeight = fontSize + 7
            };

            if (level <= 2)
            {
                p.BorderBrush = theme.BorderSubtle;
                p.BorderThickness = new Thickness(0, 0, 0, 1);
                p.Padding = new Thickness(0, 0, 0, 4);
            }

            AppendInlines(p.Inlines, text, theme);
            return p;
        }

        private static Block CreateBlockquote(List<string> quoteLines, ThemePalette theme)
        {
            var p = new Paragraph
            {
                BorderBrush = theme.Accent,
                BorderThickness = new Thickness(3, 0, 0, 0),
                Background = theme.SurfaceSecondary,
                Foreground = theme.TextSecondary,
                Padding = new Thickness(10, 5, 8, 5),
                Margin = new Thickness(0, 4, 0, 8),
                LineHeight = 22
            };

            for (var idx = 0; idx < quoteLines.Count; idx++)
            {
                if (idx > 0)
                    p.Inlines.Add(new LineBreak());
                AppendInlines(p.Inlines, quoteLines[idx], theme);
            }

            return p;
        }

        private static Block CreateListItem(string prefix, string itemText, ThemePalette theme)
        {
            var p = new Paragraph
            {
                Margin = new Thickness(0, 2, 0, 4),
                Padding = new Thickness(18, 0, 0, 0),
                TextIndent = -14,
                LineHeight = 23
            };

            p.Inlines.Add(new Run(prefix + " ")
            {
                Foreground = theme.AccentText,
                FontWeight = FontWeights.SemiBold
            });
            AppendInlines(p.Inlines, itemText, theme);
            return p;
        }

        private static Block CreateHorizontalRule(ThemePalette theme)
        {
            var line = new Border
            {
                Height = 1,
                Background = theme.BorderSubtle,
                Margin = new Thickness(0, 8, 0, 8),
                SnapsToDevicePixels = true
            };
            return new BlockUIContainer(line)
            {
                Margin = new Thickness(0)
            };
        }

        private static Block CreateToolStatusPill(bool isCompleted, string text, ThemePalette theme)
        {
            var dot = new Border
            {
                Width = 6,
                Height = 6,
                CornerRadius = new CornerRadius(3),
                Background = isCompleted ? theme.StatusSuccess : theme.Accent,
                Margin = new Thickness(0, 0, 7, 0),
                VerticalAlignment = VerticalAlignment.Center
            };

            var label = new TextBlock
            {
                Text = text,
                FontFamily = theme.MonoFont,
                FontSize = 11.5,
                Foreground = isCompleted ? theme.TextSecondary : theme.AccentText,
                VerticalAlignment = VerticalAlignment.Center
            };

            var row = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                VerticalAlignment = VerticalAlignment.Center
            };
            row.Children.Add(dot);
            row.Children.Add(label);

            var pill = new Border
            {
                HorizontalAlignment = HorizontalAlignment.Left,
                Background = isCompleted ? theme.SurfaceSecondary : theme.AccentSoft,
                BorderBrush = isCompleted ? theme.BorderSubtle : theme.AccentBorder,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(3),
                Padding = new Thickness(8, 3, 8, 3),
                Margin = new Thickness(0, 3, 0, 5),
                Child = row
            };

            return new BlockUIContainer(pill)
            {
                Margin = new Thickness(0)
            };
        }

        private static Block CreateCodeBlock(string language, string code, ThemePalette theme, FrameworkElement resourceOwner)
        {
            var langText = string.IsNullOrWhiteSpace(language) ? "CODE" : language.ToUpperInvariant();
            var normalizedCode = (code ?? string.Empty).Replace("\r\n", "\n").Replace('\r', '\n');
            var lineCount = string.IsNullOrEmpty(normalizedCode) ? 0 : normalizedCode.Split('\n').Length;
            var headerText = lineCount > 0 ? $"{langText} · {lineCount} 行" : langText;

            var headerGrid = new Grid();
            headerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            headerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var langLabel = new TextBlock
            {
                Text = headerText,
                FontFamily = theme.MonoFont,
                FontSize = 11,
                FontWeight = FontWeights.SemiBold,
                Foreground = theme.TextSecondary,
                VerticalAlignment = VerticalAlignment.Center
            };
            Grid.SetColumn(langLabel, 0);
            headerGrid.Children.Add(langLabel);

            var copyButton = new Button
            {
                Content = "复制",
                FontFamily = theme.BaseFont,
                FontSize = 11,
                Foreground = theme.TextSecondary,
                Background = Brushes.Transparent,
                BorderThickness = new Thickness(0),
                Padding = new Thickness(8, 2, 8, 2),
                Cursor = Cursors.Hand,
                Focusable = false,
                VerticalAlignment = VerticalAlignment.Center
            };
            copyButton.MouseEnter += (s, e) =>
            {
                if (Equals(copyButton.Content, "复制"))
                    copyButton.Foreground = theme.TextPrimary;
            };
            copyButton.MouseLeave += (s, e) =>
            {
                if (Equals(copyButton.Content, "复制"))
                    copyButton.Foreground = theme.TextSecondary;
            };
            copyButton.Click += (s, e) =>
            {
                try
                {
                    Clipboard.SetText(normalizedCode);
                    copyButton.Content = "已复制 ✓";
                    copyButton.Foreground = theme.StatusSuccess;

                    var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(1500) };
                    timer.Tick += (ts, te) =>
                    {
                        timer.Stop();
                        copyButton.Content = "复制";
                        copyButton.Foreground = theme.TextSecondary;
                    };
                    timer.Start();
                }
                catch
                {
                    // 剪贴板偶尔被其他进程占用时静默忽略
                }
            };
            Grid.SetColumn(copyButton, 1);
            headerGrid.Children.Add(copyButton);

            var headerBorder = new Border
            {
                Background = theme.CodeHeader,
                BorderBrush = theme.CodeBorder,
                BorderThickness = new Thickness(0, 0, 0, 1),
                Padding = new Thickness(10, 5, 8, 5),
                Child = headerGrid
            };

            var dpi = resourceOwner != null ? VisualTreeHelper.GetDpi(resourceOwner).PixelsPerDip : 1.0;
            var codeDoc = CodeSyntaxHighlighter.BuildDocument(
                language,
                normalizedCode,
                theme.MonoFont,
                12.5,
                theme.SyntaxColors,
                dpi);

            var codeBox = new RichTextBox
            {
                Document = codeDoc,
                IsReadOnly = true,
                IsDocumentEnabled = true,
                IsTabStop = false,
                FocusVisualStyle = null,
                BorderThickness = new Thickness(0),
                Background = Brushes.Transparent,
                Padding = new Thickness(12, 10, 12, 10),
                HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
                VerticalScrollBarVisibility = ScrollBarVisibility.Disabled,
                SelectionBrush = theme.Accent,
                SelectionOpacity = 0.25,
                Cursor = Cursors.IBeam
            };
            TextOptions.SetTextFormattingMode(codeBox, TextFormattingMode.Display);
            TextOptions.SetTextRenderingMode(codeBox, TextRenderingMode.ClearType);
            codeBox.PreviewMouseWheel += (s, e) =>
            {
                if (e.Handled || resourceOwner == null)
                    return;
                if ((Keyboard.Modifiers & ModifierKeys.Shift) == ModifierKeys.Shift)
                    return;

                e.Handled = true;
                var forwarded = new MouseWheelEventArgs(e.MouseDevice, e.Timestamp, e.Delta)
                {
                    RoutedEvent = UIElement.MouseWheelEvent,
                    Source = s
                };
                resourceOwner.RaiseEvent(forwarded);
            };

            var stack = new StackPanel();
            stack.Children.Add(headerBorder);
            stack.Children.Add(codeBox);

            var container = new Border
            {
                Background = theme.CodeBackground,
                BorderBrush = theme.CodeBorder,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(4),
                Margin = new Thickness(0, 4, 0, 10),
                SnapsToDevicePixels = true,
                Child = stack
            };

            return new BlockUIContainer(container)
            {
                Margin = new Thickness(0)
            };
        }

        private static Block CreateTable(
            string[] headerCells,
            List<TextAlignment> alignments,
            List<string[]> dataRows,
            ThemePalette theme)
        {
            var colCount = Math.Max(headerCells.Length, alignments.Count);
            for (var r = 0; r < dataRows.Count; r++)
            {
                if (dataRows[r].Length > colCount)
                    colCount = dataRows[r].Length;
            }

            var table = new Table
            {
                CellSpacing = 0,
                BorderBrush = theme.BorderSubtle,
                BorderThickness = new Thickness(1),
                Margin = new Thickness(0, 6, 0, 10)
            };

            for (var c = 0; c < colCount; c++)
            {
                table.Columns.Add(new TableColumn());
            }

            var headerGroup = new TableRowGroup();
            var headerRow = new TableRow { Background = theme.TableHeaderBackground };
            for (var c = 0; c < colCount; c++)
            {
                var cellText = c < headerCells.Length ? headerCells[c] : string.Empty;
                var align = c < alignments.Count ? alignments[c] : TextAlignment.Left;
                var p = new Paragraph
                {
                    Margin = new Thickness(0),
                    FontWeight = FontWeights.SemiBold,
                    TextAlignment = align,
                    LineHeight = 20
                };
                AppendInlines(p.Inlines, cellText, theme);

                var cell = new TableCell(p)
                {
                    Padding = new Thickness(9, 6, 9, 6),
                    BorderBrush = theme.BorderSubtle,
                    BorderThickness = new Thickness(0, 0, c == colCount - 1 ? 0 : 1, 1)
                };
                headerRow.Cells.Add(cell);
            }
            headerGroup.Rows.Add(headerRow);
            table.RowGroups.Add(headerGroup);

            if (dataRows.Count > 0)
            {
                var bodyGroup = new TableRowGroup();
                for (var r = 0; r < dataRows.Count; r++)
                {
                    var isLastRow = r == dataRows.Count - 1;
                    var row = new TableRow();
                    if (r % 2 == 1)
                        row.Background = theme.TableStripeBackground;

                    var cells = dataRows[r];
                    for (var c = 0; c < colCount; c++)
                    {
                        var cellText = c < cells.Length ? cells[c] : string.Empty;
                        var align = c < alignments.Count ? alignments[c] : TextAlignment.Left;
                        var p = new Paragraph
                        {
                            Margin = new Thickness(0),
                            TextAlignment = align,
                            LineHeight = 20
                        };
                        AppendInlines(p.Inlines, cellText, theme);

                        var cell = new TableCell(p)
                        {
                            Padding = new Thickness(9, 6, 9, 6),
                            BorderBrush = theme.BorderSubtle,
                            BorderThickness = new Thickness(0, 0, c == colCount - 1 ? 0 : 1, isLastRow ? 0 : 1)
                        };
                        row.Cells.Add(cell);
                    }
                    bodyGroup.Rows.Add(row);
                }
                table.RowGroups.Add(bodyGroup);
            }

            return table;
        }

        private static bool TryParseTableAlignments(string line, out List<TextAlignment> alignments)
        {
            alignments = null;
            if (string.IsNullOrWhiteSpace(line) || !line.Contains("-"))
                return false;

            var cells = SplitTableCells(line);
            if (cells.Length == 0)
                return false;

            var result = new List<TextAlignment>(cells.Length);
            for (var i = 0; i < cells.Length; i++)
            {
                var spec = cells[i].Trim();
                if (spec.Length < 3)
                    return false;

                var leftColon = spec.StartsWith(":", StringComparison.Ordinal);
                var rightColon = spec.EndsWith(":", StringComparison.Ordinal);
                var inner = spec.Trim(':');
                if (inner.Length < 1)
                    return false;

                for (var j = 0; j < inner.Length; j++)
                {
                    if (inner[j] != '-')
                        return false;
                }

                if (leftColon && rightColon)
                    result.Add(TextAlignment.Center);
                else if (rightColon)
                    result.Add(TextAlignment.Right);
                else
                    result.Add(TextAlignment.Left);
            }

            alignments = result;
            return true;
        }

        private static string[] SplitTableCells(string line)
        {
            var trimmed = (line ?? string.Empty).Trim();
            if (trimmed.StartsWith("|", StringComparison.Ordinal))
                trimmed = trimmed.Substring(1);
            if (trimmed.EndsWith("|", StringComparison.Ordinal))
                trimmed = trimmed.Substring(0, trimmed.Length - 1);

            var raw = trimmed.Split('|');
            for (var i = 0; i < raw.Length; i++)
                raw[i] = raw[i].Trim();
            return raw;
        }

        private static void AppendInlines(InlineCollection inlines, string text, ThemePalette theme)
        {
            if (string.IsNullOrEmpty(text))
                return;

            var plain = new StringBuilder();
            var i = 0;

            while (i < text.Length)
            {
                // 1. 行内代码 `code`
                if (text[i] == '`')
                {
                    var end = text.IndexOf('`', i + 1);
                    if (end > i + 1)
                    {
                        FlushPlain(inlines, plain);
                        var codeText = text.Substring(i + 1, end - i - 1);
                        inlines.Add(new Run(" " + codeText + " ")
                        {
                            FontFamily = theme.MonoFont,
                            FontSize = 13,
                            Background = theme.InlineCodeBackground,
                            Foreground = theme.InlineCodeForeground
                        });
                        i = end + 1;
                        continue;
                    }
                }

                // 2. 粗体 **text** 或 __text__
                if (i + 1 < text.Length &&
                    ((text[i] == '*' && text[i + 1] == '*') || (text[i] == '_' && text[i + 1] == '_')))
                {
                    var marker = text.Substring(i, 2);
                    var end = text.IndexOf(marker, i + 2, StringComparison.Ordinal);
                    if (end > i + 2)
                    {
                        FlushPlain(inlines, plain);
                        var boldText = text.Substring(i + 2, end - i - 2);
                        var boldSpan = new Bold();
                        boldSpan.FontWeight = FontWeights.SemiBold;
                        AppendInlines(boldSpan.Inlines, boldText, theme);
                        inlines.Add(boldSpan);
                        i = end + 2;
                        continue;
                    }
                }

                // 3. 删除线 ~~text~~
                if (i + 1 < text.Length && text[i] == '~' && text[i + 1] == '~')
                {
                    var end = text.IndexOf("~~", i + 2, StringComparison.Ordinal);
                    if (end > i + 2)
                    {
                        FlushPlain(inlines, plain);
                        var strikeText = text.Substring(i + 2, end - i - 2);
                        var run = new Run(strikeText)
                        {
                            TextDecorations = TextDecorations.Strikethrough,
                            Foreground = theme.TextMuted
                        };
                        inlines.Add(run);
                        i = end + 2;
                        continue;
                    }
                }

                // 4. 斜体 *text*（排除前后带空格的乘号场景）
                if (text[i] == '*' && (i + 1 < text.Length && text[i + 1] != ' '))
                {
                    var end = text.IndexOf('*', i + 1);
                    if (end > i + 1 && text[end - 1] != ' ')
                    {
                        FlushPlain(inlines, plain);
                        var italicText = text.Substring(i + 1, end - i - 1);
                        var italicSpan = new Italic();
                        AppendInlines(italicSpan.Inlines, italicText, theme);
                        inlines.Add(italicSpan);
                        i = end + 1;
                        continue;
                    }
                }

                // 5. Markdown 链接 [label](url)
                if (text[i] == '[')
                {
                    var closeBracket = text.IndexOf(']', i + 1);
                    if (closeBracket > i + 1 &&
                        closeBracket + 1 < text.Length &&
                        text[closeBracket + 1] == '(')
                    {
                        var closeParen = text.IndexOf(')', closeBracket + 2);
                        if (closeParen > closeBracket + 2)
                        {
                            FlushPlain(inlines, plain);
                            var label = text.Substring(i + 1, closeBracket - i - 1);
                            var url = text.Substring(closeBracket + 2, closeParen - closeBracket - 2);
                            inlines.Add(new Run(label)
                            {
                                Foreground = theme.AccentText,
                                TextDecorations = TextDecorations.Underline,
                                ToolTip = url
                            });
                            i = closeParen + 1;
                            continue;
                        }
                    }
                }

                plain.Append(text[i]);
                i++;
            }

            FlushPlain(inlines, plain);
        }

        private static void FlushPlain(InlineCollection inlines, StringBuilder plain)
        {
            if (plain.Length == 0)
                return;
            inlines.Add(new Run(plain.ToString()));
            plain.Clear();
        }

        private static bool IsToolStatusLine(string trimmed, out bool isCompleted, out string statusText)
        {
            isCompleted = false;
            statusText = null;

            if (trimmed.StartsWith("[调用工具:", StringComparison.Ordinal) && trimmed.EndsWith("]", StringComparison.Ordinal))
            {
                isCompleted = false;
                statusText = trimmed.Substring(1, trimmed.Length - 2).Trim();
                return true;
            }

            if (trimmed.StartsWith("[工具完成:", StringComparison.Ordinal) && trimmed.EndsWith("]", StringComparison.Ordinal))
            {
                isCompleted = true;
                statusText = trimmed.Substring(1, trimmed.Length - 2).Trim();
                return true;
            }

            return false;
        }

        private static bool IsHorizontalRule(string trimmed)
        {
            if (trimmed.Length < 3)
                return false;

            var marker = trimmed[0];
            if (marker != '-' && marker != '*' && marker != '_')
                return false;

            var count = 0;
            for (var i = 0; i < trimmed.Length; i++)
            {
                if (trimmed[i] == ' ')
                    continue;
                if (trimmed[i] != marker)
                    return false;
                count++;
            }
            return count >= 3;
        }

        private static bool TryParseHeading(string trimmed, out int level, out string text)
        {
            level = 0;
            text = null;

            var count = 0;
            while (count < trimmed.Length && count < 6 && trimmed[count] == '#')
                count++;

            if (count == 0 || count >= trimmed.Length || trimmed[count] != ' ')
                return false;

            level = count;
            text = trimmed.Substring(count + 1).Trim();
            return text.Length > 0;
        }

        private static bool TryParseListItem(string line, out string prefix, out string itemText)
        {
            prefix = null;
            itemText = null;

            var trimmed = line.TrimStart();
            if (trimmed.Length < 3)
                return false;

            // 无序列表: - item / * item / + item
            if ((trimmed[0] == '-' || trimmed[0] == '*' || trimmed[0] == '+') && trimmed[1] == ' ')
            {
                prefix = "•";
                itemText = trimmed.Substring(2).TrimStart();
                return true;
            }

            // 有序列表: 1. item / 12. item
            var dotIdx = trimmed.IndexOf('.');
            if (dotIdx > 0 && dotIdx <= 3 && dotIdx + 1 < trimmed.Length && trimmed[dotIdx + 1] == ' ')
            {
                for (var i = 0; i < dotIdx; i++)
                {
                    if (!char.IsDigit(trimmed[i]))
                        return false;
                }
                prefix = trimmed.Substring(0, dotIdx + 1);
                itemText = trimmed.Substring(dotIdx + 2).TrimStart();
                return true;
            }

            return false;
        }

        private sealed class ThemePalette
        {
            public FontFamily BaseFont { get; private set; }
            public FontFamily MonoFont { get; private set; }
            public double BodyFontSize { get; private set; }
            public Brush TextPrimary { get; private set; }
            public Brush TextSecondary { get; private set; }
            public Brush TextMuted { get; private set; }
            public Brush Accent { get; private set; }
            public Brush AccentText { get; private set; }
            public Brush AccentSoft { get; private set; }
            public Brush AccentBorder { get; private set; }
            public Brush BorderSubtle { get; private set; }
            public Brush SurfaceSecondary { get; private set; }
            public Brush StatusSuccess { get; private set; }
            public Brush CodeBackground { get; private set; }
            public Brush CodeHeader { get; private set; }
            public Brush CodeBorder { get; private set; }
            public Brush InlineCodeBackground { get; private set; }
            public Brush InlineCodeForeground { get; private set; }
            public Brush TableHeaderBackground { get; private set; }
            public Brush TableStripeBackground { get; private set; }
            public CodeSyntaxHighlighter.SyntaxColors SyntaxColors { get; private set; }

            public static ThemePalette Resolve(FrameworkElement owner)
            {
                var textPrimary = FindBrush(owner, "TextPrimaryBrush", "#1B222A");
                return new ThemePalette
                {
                    BaseFont = Find(owner, "FontFamilyBase", new FontFamily("Segoe UI, Microsoft YaHei UI")),
                    MonoFont = Find(owner, "FontFamilyMono", new FontFamily("Cascadia Mono, Consolas, Microsoft YaHei UI")),
                    BodyFontSize = FindDouble(owner, "FontSizeBody", 14),
                    TextPrimary = textPrimary,
                    TextSecondary = FindBrush(owner, "TextSecondaryBrush", "#4B5766"),
                    TextMuted = FindBrush(owner, "TextMutedBrush", "#7B8796"),
                    Accent = FindBrush(owner, "AccentBrush", "#008787"),
                    AccentText = FindBrush(owner, "AccentTextBrush", "#006666"),
                    AccentSoft = FindBrush(owner, "AccentSoftBrush", "#E6F4F4"),
                    AccentBorder = FindBrush(owner, "AccentBorderBrush", "#8FCBCB"),
                    BorderSubtle = FindBrush(owner, "BorderSubtleBrush", "#DCE1E7"),
                    SurfaceSecondary = FindBrush(owner, "SurfaceSecondaryBrush", "#F5F7F9"),
                    StatusSuccess = FindBrush(owner, "StatusSuccessBrush", "#1D8A56"),
                    CodeBackground = FindBrush(owner, "CodeBlockBackgroundBrush", "#F5F7FA"),
                    CodeHeader = FindBrush(owner, "CodeBlockHeaderBrush", "#E9EEF3"),
                    CodeBorder = FindBrush(owner, "CodeBlockBorderBrush", "#D3DCE5"),
                    InlineCodeBackground = FindBrush(owner, "InlineCodeBackgroundBrush", "#ECF1F5"),
                    InlineCodeForeground = FindBrush(owner, "InlineCodeForegroundBrush", "#005F5F"),
                    TableHeaderBackground = FindBrush(owner, "TableHeaderBackgroundBrush", "#EDF2F6"),
                    TableStripeBackground = FindBrush(owner, "TableStripeBackgroundBrush", "#F8FAFC"),
                    SyntaxColors = new CodeSyntaxHighlighter.SyntaxColors
                    {
                        Default = textPrimary,
                        Keyword = FindBrush(owner, "SyntaxKeywordBrush", "#005CC5"),
                        Type = FindBrush(owner, "SyntaxTypeBrush", "#007777"),
                        String = FindBrush(owner, "SyntaxStringBrush", "#A31515"),
                        Comment = FindBrush(owner, "SyntaxCommentBrush", "#5E7A62"),
                        Number = FindBrush(owner, "SyntaxNumberBrush", "#B45309")
                    }
                };
            }

            private static T Find<T>(FrameworkElement owner, string key, T fallback) where T : class
            {
                var found = owner != null ? owner.TryFindResource(key) as T : Application.Current?.TryFindResource(key) as T;
                return found ?? fallback;
            }

            private static double FindDouble(FrameworkElement owner, string key, double fallback)
            {
                var raw = owner != null ? owner.TryFindResource(key) : Application.Current?.TryFindResource(key);
                return raw is double d ? d : fallback;
            }

            private static Brush FindBrush(FrameworkElement owner, string key, string fallbackHex)
            {
                var found = owner != null ? owner.TryFindResource(key) as Brush : Application.Current?.TryFindResource(key) as Brush;
                if (found != null)
                    return found;
                var color = (Color)ColorConverter.ConvertFromString(fallbackHex);
                var brush = new SolidColorBrush(color);
                brush.Freeze();
                return brush;
            }
        }
    }
}
