using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using System.Windows;
using System.Windows.Documents;
using System.Windows.Media;

namespace Agent.View.Controls
{
    /// <summary>
    /// 零第三方依赖的轻量级多语言代码语法着色器。
    /// 支持西门子 SCL/ST、C#、JSON、XML/XAML、PowerShell/Shell 及通用代码兜底高亮。
    /// </summary>
    internal static class CodeSyntaxHighlighter
    {
        internal sealed class SyntaxColors
        {
            public Brush Default { get; set; }
            public Brush Keyword { get; set; }
            public Brush Type { get; set; }
            public Brush String { get; set; }
            public Brush Comment { get; set; }
            public Brush Number { get; set; }
        }

        private enum LanguageKind
        {
            Generic,
            Scl,
            CSharp,
            Json,
            Xml,
            Shell
        }

        private static readonly HashSet<string> SclKeywords = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "FUNCTION_BLOCK", "FUNCTION", "DATA_BLOCK", "ORGANIZATION_BLOCK",
            "VAR_INPUT", "VAR_OUTPUT", "VAR_IN_OUT", "VAR", "VAR_TEMP", "VAR_CONSTANT", "END_VAR",
            "BEGIN", "END_FUNCTION_BLOCK", "END_FUNCTION", "END_DATA_BLOCK", "END_ORGANIZATION_BLOCK",
            "IF", "THEN", "ELSIF", "ELSE", "END_IF",
            "CASE", "OF", "END_CASE",
            "FOR", "TO", "BY", "DO", "END_FOR",
            "WHILE", "END_WHILE",
            "REPEAT", "UNTIL", "END_REPEAT",
            "RETURN", "EXIT", "CONTINUE",
            "AND", "OR", "XOR", "NOT", "MOD",
            "TRUE", "FALSE",
            "REGION", "END_REGION",
            "STRUCT", "END_STRUCT",
            "ARRAY", "AT", "CONST", "END_CONST"
        };

        private static readonly HashSet<string> SclTypes = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "BOOL", "BYTE", "WORD", "DWORD", "LWORD",
            "SINT", "USINT", "INT", "UINT", "DINT", "UDINT", "LINT", "ULINT",
            "REAL", "LREAL",
            "TIME", "LTIME", "DATE", "TOD", "DT", "DTL",
            "CHAR", "WCHAR", "STRING", "WSTRING",
            "TON", "TOF", "TP", "TONR",
            "CTU", "CTD", "CTUD",
            "R_TRIG", "F_TRIG"
        };

        private static readonly HashSet<string> CSharpKeywords = new HashSet<string>(StringComparer.Ordinal)
        {
            "abstract", "as", "async", "await", "base", "break", "case", "catch", "checked", "class",
            "const", "continue", "default", "delegate", "do", "else", "enum", "event", "explicit",
            "extern", "false", "finally", "fixed", "for", "foreach", "get", "goto", "if", "implicit",
            "in", "interface", "internal", "is", "lock", "namespace", "new", "null", "operator", "out",
            "override", "params", "partial", "private", "protected", "public", "readonly", "ref",
            "return", "sealed", "set", "sizeof", "stackalloc", "static", "struct", "switch", "this",
            "throw", "true", "try", "typeof", "unchecked", "unsafe", "using", "var", "virtual", "void",
            "volatile", "when", "where", "while", "yield"
        };

        private static readonly HashSet<string> CSharpTypes = new HashSet<string>(StringComparer.Ordinal)
        {
            "bool", "byte", "char", "decimal", "double", "dynamic", "float", "int", "long", "object",
            "sbyte", "short", "string", "uint", "ulong", "ushort",
            "Boolean", "Byte", "Char", "DateTime", "Decimal", "Dictionary", "Double", "Exception",
            "Guid", "HashSet", "IEnumerable", "IList", "Int32", "Int64", "IProgress", "IReadOnlyList",
            "JArray", "JObject", "JToken", "List", "Object", "String", "StringBuilder", "Task",
            "TimeSpan", "CancellationToken", "CancellationTokenSource", "Uri"
        };

        private static readonly HashSet<string> JsonKeywords = new HashSet<string>(StringComparer.Ordinal)
        {
            "true", "false", "null"
        };

        public static FlowDocument BuildDocument(
            string language,
            string code,
            FontFamily monoFont,
            double fontSize,
            SyntaxColors colors,
            double pixelsPerDip)
        {
            var normalized = (code ?? string.Empty).Replace("\r\n", "\n").Replace('\r', '\n');
            var lines = normalized.Split('\n');
            var kind = ResolveLanguage(language);

            var longestLine = string.Empty;
            for (var i = 0; i < lines.Length; i++)
            {
                if (lines[i].Length > longestLine.Length)
                    longestLine = lines[i];
            }

            var effectiveDpi = pixelsPerDip > 0 ? pixelsPerDip : 1.0;
            var maxLineWidth = MeasureLineWidth(longestLine, monoFont, fontSize, effectiveDpi);
            var pageWidth = Math.Max(360.0, maxLineWidth + 28.0);

            var doc = new FlowDocument
            {
                PagePadding = new Thickness(0),
                PageWidth = pageWidth,
                FontFamily = monoFont,
                FontSize = fontSize,
                Foreground = colors.Default,
                TextAlignment = TextAlignment.Left
            };

            var paragraph = new Paragraph
            {
                Margin = new Thickness(0),
                LineHeight = 19.5
            };

            TokenizeAndAppend(paragraph.Inlines, normalized, kind, colors);
            doc.Blocks.Add(paragraph);
            return doc;
        }

        private static LanguageKind ResolveLanguage(string language)
        {
            var key = (language ?? string.Empty).Trim().ToLowerInvariant();
            switch (key)
            {
                case "scl":
                case "st":
                case "plc":
                case "iecst":
                    return LanguageKind.Scl;
                case "cs":
                case "csharp":
                case "c#":
                    return LanguageKind.CSharp;
                case "json":
                    return LanguageKind.Json;
                case "xml":
                case "xaml":
                case "html":
                case "htm":
                case "svg":
                    return LanguageKind.Xml;
                case "ps1":
                case "powershell":
                case "bash":
                case "sh":
                case "shell":
                    return LanguageKind.Shell;
                default:
                    return LanguageKind.Generic;
            }
        }

        private static double MeasureLineWidth(string line, FontFamily fontFamily, double fontSize, double pixelsPerDip)
        {
            if (string.IsNullOrEmpty(line))
                return 0;

            var typeface = new Typeface(fontFamily, FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);
            var formatted = new FormattedText(
                line.Replace("\t", "    "),
                CultureInfo.CurrentUICulture,
                FlowDirection.LeftToRight,
                typeface,
                fontSize,
                Brushes.Black,
                new NumberSubstitution(),
                TextFormattingMode.Display,
                pixelsPerDip);
            return formatted.WidthIncludingTrailingWhitespace;
        }

        private static void TokenizeAndAppend(
            InlineCollection inlines,
            string text,
            LanguageKind kind,
            SyntaxColors colors)
        {
            if (string.IsNullOrEmpty(text))
                return;

            switch (kind)
            {
                case LanguageKind.Scl:
                    TokenizeScl(inlines, text, colors);
                    break;
                case LanguageKind.CSharp:
                    TokenizeCSharp(inlines, text, colors);
                    break;
                case LanguageKind.Json:
                    TokenizeJson(inlines, text, colors);
                    break;
                case LanguageKind.Xml:
                    TokenizeXml(inlines, text, colors);
                    break;
                case LanguageKind.Shell:
                    TokenizeShell(inlines, text, colors);
                    break;
                default:
                    TokenizeGeneric(inlines, text, colors);
                    break;
            }
        }

        private static void TokenizeScl(InlineCollection inlines, string text, SyntaxColors colors)
        {
            var plain = new StringBuilder();
            var i = 0;

            while (i < text.Length)
            {
                var ch = text[i];
                if (ch == '\n')
                {
                    FlushPlain(inlines, plain);
                    inlines.Add(new LineBreak());
                    i++;
                    continue;
                }

                // 单行注释 //
                if (ch == '/' && i + 1 < text.Length && text[i + 1] == '/')
                {
                    FlushPlain(inlines, plain);
                    var end = text.IndexOf('\n', i);
                    if (end < 0) end = text.Length;
                    EmitToken(inlines, text.Substring(i, end - i), colors.Comment);
                    i = end;
                    continue;
                }

                // 块注释 (* ... *)
                if (ch == '(' && i + 1 < text.Length && text[i + 1] == '*')
                {
                    FlushPlain(inlines, plain);
                    var end = text.IndexOf("*)", i + 2, StringComparison.Ordinal);
                    var stop = end < 0 ? text.Length : end + 2;
                    EmitMultilineToken(inlines, text.Substring(i, stop - i), colors.Comment);
                    i = stop;
                    continue;
                }

                // 单引号字符串 '...'（支持 '' 转义）
                if (ch == '\'')
                {
                    FlushPlain(inlines, plain);
                    var start = i;
                    i++;
                    while (i < text.Length && text[i] != '\n')
                    {
                        if (text[i] == '\'')
                        {
                            if (i + 1 < text.Length && text[i + 1] == '\'')
                            {
                                i += 2;
                                continue;
                            }
                            i++;
                            break;
                        }
                        i++;
                    }
                    EmitToken(inlines, text.Substring(start, i - start), colors.String);
                    continue;
                }

                // PLC 带前缀常量：T#5s、16#FF、2#1010、DINT#100 等
                if (char.IsLetterOrDigit(ch))
                {
                    var plcLen = MatchPlcLiteral(text, i);
                    if (plcLen > 0)
                    {
                        FlushPlain(inlines, plain);
                        EmitToken(inlines, text.Substring(i, plcLen), colors.Number);
                        i += plcLen;
                        continue;
                    }
                }

                // 常规数字
                if (char.IsDigit(ch))
                {
                    FlushPlain(inlines, plain);
                    var end = ReadNumber(text, i);
                    EmitToken(inlines, text.Substring(i, end - i), colors.Number);
                    i = end;
                    continue;
                }

                // 标识符 / 关键字 / 类型
                if (IsIdentStart(ch))
                {
                    var start = i;
                    i++;
                    while (i < text.Length && IsIdentPart(text[i]))
                        i++;
                    var word = text.Substring(start, i - start);
                    if (SclKeywords.Contains(word))
                    {
                        FlushPlain(inlines, plain);
                        EmitToken(inlines, word, colors.Keyword);
                    }
                    else if (SclTypes.Contains(word))
                    {
                        FlushPlain(inlines, plain);
                        EmitToken(inlines, word, colors.Type);
                    }
                    else
                    {
                        plain.Append(word);
                    }
                    continue;
                }

                plain.Append(ch);
                i++;
            }

            FlushPlain(inlines, plain);
        }

        private static int MatchPlcLiteral(string text, int start)
        {
            var i = start;
            while (i < text.Length && (char.IsLetterOrDigit(text[i]) || text[i] == '_'))
                i++;

            if (i == start || i >= text.Length || text[i] != '#')
                return 0;

            var prefix = text.Substring(start, i - start);
            if (!IsPlcLiteralPrefix(prefix))
                return 0;

            i++; // skip '#'
            while (i < text.Length)
            {
                var c = text[i];
                if (char.IsLetterOrDigit(c) || c == '_' || c == '.' || c == '-' || c == ':' || c == '+')
                    i++;
                else
                    break;
            }
            return i - start;
        }

        private static bool IsPlcLiteralPrefix(string prefix)
        {
            var upper = prefix.ToUpperInvariant();
            switch (upper)
            {
                case "T":
                case "TIME":
                case "LT":
                case "LTIME":
                case "D":
                case "DATE":
                case "TOD":
                case "DT":
                case "DTL":
                case "2":
                case "8":
                case "10":
                case "16":
                case "BOOL":
                case "BYTE":
                case "WORD":
                case "DWORD":
                case "LWORD":
                case "SINT":
                case "USINT":
                case "INT":
                case "UINT":
                case "DINT":
                case "UDINT":
                case "LINT":
                case "ULINT":
                case "REAL":
                case "LREAL":
                    return true;
                default:
                    return false;
            }
        }

        private static void TokenizeCSharp(InlineCollection inlines, string text, SyntaxColors colors)
        {
            var plain = new StringBuilder();
            var i = 0;

            while (i < text.Length)
            {
                var ch = text[i];
                if (ch == '\n')
                {
                    FlushPlain(inlines, plain);
                    inlines.Add(new LineBreak());
                    i++;
                    continue;
                }

                // 单行注释 //
                if (ch == '/' && i + 1 < text.Length && text[i + 1] == '/')
                {
                    FlushPlain(inlines, plain);
                    var end = text.IndexOf('\n', i);
                    if (end < 0) end = text.Length;
                    EmitToken(inlines, text.Substring(i, end - i), colors.Comment);
                    i = end;
                    continue;
                }

                // 块注释 /* ... */
                if (ch == '/' && i + 1 < text.Length && text[i + 1] == '*')
                {
                    FlushPlain(inlines, plain);
                    var end = text.IndexOf("*/", i + 2, StringComparison.Ordinal);
                    var stop = end < 0 ? text.Length : end + 2;
                    EmitMultilineToken(inlines, text.Substring(i, stop - i), colors.Comment);
                    i = stop;
                    continue;
                }

                // 逐字字符串 @"..."
                if (ch == '@' && i + 1 < text.Length && text[i + 1] == '"')
                {
                    FlushPlain(inlines, plain);
                    var start = i;
                    i += 2;
                    while (i < text.Length)
                    {
                        if (text[i] == '"')
                        {
                            if (i + 1 < text.Length && text[i + 1] == '"')
                            {
                                i += 2;
                                continue;
                            }
                            i++;
                            break;
                        }
                        i++;
                    }
                    EmitMultilineToken(inlines, text.Substring(start, i - start), colors.String);
                    continue;
                }

                // 普通字符串 "..." / 字符 '...'
                if (ch == '"' || ch == '\'')
                {
                    FlushPlain(inlines, plain);
                    var end = ReadQuotedString(text, i, ch);
                    EmitToken(inlines, text.Substring(i, end - i), colors.String);
                    i = end;
                    continue;
                }

                // 数字
                if (char.IsDigit(ch))
                {
                    FlushPlain(inlines, plain);
                    var end = ReadNumber(text, i);
                    EmitToken(inlines, text.Substring(i, end - i), colors.Number);
                    i = end;
                    continue;
                }

                // 标识符 / 关键字 / 类型
                if (IsIdentStart(ch))
                {
                    var start = i;
                    i++;
                    while (i < text.Length && IsIdentPart(text[i]))
                        i++;
                    var word = text.Substring(start, i - start);
                    if (CSharpKeywords.Contains(word))
                    {
                        FlushPlain(inlines, plain);
                        EmitToken(inlines, word, colors.Keyword);
                    }
                    else if (CSharpTypes.Contains(word))
                    {
                        FlushPlain(inlines, plain);
                        EmitToken(inlines, word, colors.Type);
                    }
                    else
                    {
                        plain.Append(word);
                    }
                    continue;
                }

                plain.Append(ch);
                i++;
            }

            FlushPlain(inlines, plain);
        }

        private static void TokenizeJson(InlineCollection inlines, string text, SyntaxColors colors)
        {
            var plain = new StringBuilder();
            var i = 0;

            while (i < text.Length)
            {
                var ch = text[i];
                if (ch == '\n')
                {
                    FlushPlain(inlines, plain);
                    inlines.Add(new LineBreak());
                    i++;
                    continue;
                }

                if (ch == '"')
                {
                    FlushPlain(inlines, plain);
                    var end = ReadQuotedString(text, i, '"');
                    var look = end;
                    while (look < text.Length && (text[look] == ' ' || text[look] == '\t'))
                        look++;
                    var isKey = look < text.Length && text[look] == ':';
                    EmitToken(inlines, text.Substring(i, end - i), isKey ? colors.Type : colors.String);
                    i = end;
                    continue;
                }

                if (char.IsDigit(ch) || (ch == '-' && i + 1 < text.Length && char.IsDigit(text[i + 1])))
                {
                    FlushPlain(inlines, plain);
                    var end = ReadNumber(text, ch == '-' ? i + 1 : i);
                    EmitToken(inlines, text.Substring(i, end - i), colors.Number);
                    i = end;
                    continue;
                }

                if (IsIdentStart(ch))
                {
                    var start = i;
                    i++;
                    while (i < text.Length && IsIdentPart(text[i]))
                        i++;
                    var word = text.Substring(start, i - start);
                    if (JsonKeywords.Contains(word))
                    {
                        FlushPlain(inlines, plain);
                        EmitToken(inlines, word, colors.Keyword);
                    }
                    else
                    {
                        plain.Append(word);
                    }
                    continue;
                }

                plain.Append(ch);
                i++;
            }

            FlushPlain(inlines, plain);
        }

        private static void TokenizeXml(InlineCollection inlines, string text, SyntaxColors colors)
        {
            var plain = new StringBuilder();
            var i = 0;
            var inTag = false;
            var expectTagName = false;

            while (i < text.Length)
            {
                var ch = text[i];
                if (ch == '\n')
                {
                    FlushPlain(inlines, plain);
                    inlines.Add(new LineBreak());
                    i++;
                    continue;
                }

                // XML 注释 <!-- ... -->
                if (ch == '<' && i + 3 < text.Length &&
                    text[i + 1] == '!' && text[i + 2] == '-' && text[i + 3] == '-')
                {
                    FlushPlain(inlines, plain);
                    var end = text.IndexOf("-->", i + 4, StringComparison.Ordinal);
                    var stop = end < 0 ? text.Length : end + 3;
                    EmitMultilineToken(inlines, text.Substring(i, stop - i), colors.Comment);
                    i = stop;
                    continue;
                }

                if (ch == '<')
                {
                    inTag = true;
                    expectTagName = true;
                    plain.Append(ch);
                    i++;
                    if (i < text.Length && (text[i] == '/' || text[i] == '?'))
                    {
                        plain.Append(text[i]);
                        i++;
                    }
                    continue;
                }

                if (ch == '>' && inTag)
                {
                    inTag = false;
                    expectTagName = false;
                    plain.Append(ch);
                    i++;
                    continue;
                }

                if (inTag && (ch == '"' || ch == '\''))
                {
                    FlushPlain(inlines, plain);
                    var end = ReadQuotedString(text, i, ch);
                    EmitToken(inlines, text.Substring(i, end - i), colors.String);
                    i = end;
                    continue;
                }

                if (inTag && (char.IsLetter(ch) || ch == '_'))
                {
                    FlushPlain(inlines, plain);
                    var start = i;
                    i++;
                    while (i < text.Length && (char.IsLetterOrDigit(text[i]) || text[i] == '_' || text[i] == ':' || text[i] == '-' || text[i] == '.'))
                        i++;
                    var word = text.Substring(start, i - start);
                    EmitToken(inlines, word, expectTagName ? colors.Keyword : colors.Type);
                    expectTagName = false;
                    continue;
                }

                plain.Append(ch);
                i++;
            }

            FlushPlain(inlines, plain);
        }

        private static void TokenizeShell(InlineCollection inlines, string text, SyntaxColors colors)
        {
            var plain = new StringBuilder();
            var i = 0;

            while (i < text.Length)
            {
                var ch = text[i];
                if (ch == '\n')
                {
                    FlushPlain(inlines, plain);
                    inlines.Add(new LineBreak());
                    i++;
                    continue;
                }

                // 注释 #
                if (ch == '#')
                {
                    FlushPlain(inlines, plain);
                    var end = text.IndexOf('\n', i);
                    if (end < 0) end = text.Length;
                    EmitToken(inlines, text.Substring(i, end - i), colors.Comment);
                    i = end;
                    continue;
                }

                // 字符串
                if (ch == '"' || ch == '\'')
                {
                    FlushPlain(inlines, plain);
                    var end = ReadQuotedString(text, i, ch);
                    EmitToken(inlines, text.Substring(i, end - i), colors.String);
                    i = end;
                    continue;
                }

                // 变量 $var
                if (ch == '$' && i + 1 < text.Length && (IsIdentStart(text[i + 1]) || text[i + 1] == '{'))
                {
                    FlushPlain(inlines, plain);
                    var start = i;
                    i++;
                    while (i < text.Length && (IsIdentPart(text[i]) || text[i] == ':' || text[i] == '{' || text[i] == '}'))
                        i++;
                    EmitToken(inlines, text.Substring(start, i - start), colors.Type);
                    continue;
                }

                // 参数 -Flag / --option
                if (ch == '-' &&
                    (i == 0 || char.IsWhiteSpace(text[i - 1])) &&
                    i + 1 < text.Length &&
                    (char.IsLetter(text[i + 1]) || text[i + 1] == '-'))
                {
                    FlushPlain(inlines, plain);
                    var start = i;
                    i++;
                    while (i < text.Length && (char.IsLetterOrDigit(text[i]) || text[i] == '-' || text[i] == '_'))
                        i++;
                    EmitToken(inlines, text.Substring(start, i - start), colors.Keyword);
                    continue;
                }

                if (char.IsDigit(ch) && (i == 0 || !IsIdentPart(text[i - 1])))
                {
                    FlushPlain(inlines, plain);
                    var end = ReadNumber(text, i);
                    EmitToken(inlines, text.Substring(i, end - i), colors.Number);
                    i = end;
                    continue;
                }

                plain.Append(ch);
                i++;
            }

            FlushPlain(inlines, plain);
        }

        private static void TokenizeGeneric(InlineCollection inlines, string text, SyntaxColors colors)
        {
            var plain = new StringBuilder();
            var i = 0;

            while (i < text.Length)
            {
                var ch = text[i];
                if (ch == '\n')
                {
                    FlushPlain(inlines, plain);
                    inlines.Add(new LineBreak());
                    i++;
                    continue;
                }

                // 通用注释 // 或 #
                if ((ch == '/' && i + 1 < text.Length && text[i + 1] == '/') || ch == '#')
                {
                    FlushPlain(inlines, plain);
                    var end = text.IndexOf('\n', i);
                    if (end < 0) end = text.Length;
                    EmitToken(inlines, text.Substring(i, end - i), colors.Comment);
                    i = end;
                    continue;
                }

                if (ch == '"' || ch == '\'')
                {
                    FlushPlain(inlines, plain);
                    var end = ReadQuotedString(text, i, ch);
                    EmitToken(inlines, text.Substring(i, end - i), colors.String);
                    i = end;
                    continue;
                }

                if (char.IsDigit(ch) && (i == 0 || !IsIdentPart(text[i - 1])))
                {
                    FlushPlain(inlines, plain);
                    var end = ReadNumber(text, i);
                    EmitToken(inlines, text.Substring(i, end - i), colors.Number);
                    i = end;
                    continue;
                }

                plain.Append(ch);
                i++;
            }

            FlushPlain(inlines, plain);
        }

        private static int ReadQuotedString(string text, int start, char quote)
        {
            var i = start + 1;
            while (i < text.Length && text[i] != '\n')
            {
                if (text[i] == '\\' && i + 1 < text.Length && text[i + 1] != '\n')
                {
                    i += 2;
                    continue;
                }
                if (text[i] == quote)
                {
                    i++;
                    break;
                }
                i++;
            }
            return i;
        }

        private static int ReadNumber(string text, int start)
        {
            var i = start;
            if (text[i] == '0' && i + 1 < text.Length && (text[i + 1] == 'x' || text[i + 1] == 'X'))
            {
                i += 2;
                while (i < text.Length && (char.IsDigit(text[i]) || IsHexLetter(text[i]) || text[i] == '_'))
                    i++;
                return i;
            }

            while (i < text.Length && (char.IsDigit(text[i]) || text[i] == '.' || text[i] == '_'))
                i++;

            if (i < text.Length && (text[i] == 'f' || text[i] == 'F' || text[i] == 'd' || text[i] == 'D' ||
                text[i] == 'm' || text[i] == 'M' || text[i] == 'l' || text[i] == 'L' || text[i] == 'u' || text[i] == 'U'))
            {
                i++;
            }

            return i;
        }

        private static bool IsHexLetter(char c)
        {
            return (c >= 'a' && c <= 'f') || (c >= 'A' && c <= 'F');
        }

        private static bool IsIdentStart(char c)
        {
            return char.IsLetter(c) || c == '_';
        }

        private static bool IsIdentPart(char c)
        {
            return char.IsLetterOrDigit(c) || c == '_';
        }

        private static void FlushPlain(InlineCollection inlines, StringBuilder plain)
        {
            if (plain.Length == 0)
                return;
            inlines.Add(new Run(plain.ToString()));
            plain.Clear();
        }

        private static void EmitToken(InlineCollection inlines, string token, Brush foreground)
        {
            if (string.IsNullOrEmpty(token))
                return;
            inlines.Add(new Run(token) { Foreground = foreground });
        }

        private static void EmitMultilineToken(InlineCollection inlines, string token, Brush foreground)
        {
            if (string.IsNullOrEmpty(token))
                return;

            var parts = token.Split('\n');
            for (var p = 0; p < parts.Length; p++)
            {
                if (p > 0)
                    inlines.Add(new LineBreak());
                if (parts[p].Length > 0)
                    inlines.Add(new Run(parts[p]) { Foreground = foreground });
            }
        }
    }
}
