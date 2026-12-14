// 将聊天消息解析为轻量富文本块（代码块、引用、标题、列表、加粗与行内代码），并支持一键复制。
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace Xiaosiyou {
    static class MarkdownView {
        static readonly Regex HeadingRegex = new Regex(@"^(#{1,3})\s+(.+)$");
        static readonly Regex BulletRegex = new Regex(@"^\s*[-*•]\s+(.+)$");
        static readonly Regex OrderedRegex = new Regex(@"^\s*(\d+\.)\s+(.+)$");
        static readonly Regex TableSepRegex = new Regex(@"^\s*\|?[\s:-]+\|[\s|:-]*$");
        static readonly Regex InlineRegex = new Regex(@"((?<!\\)\$\$[^\r\n]+?\$\$|(?<![\\$])\$(?![\s$])[^$\r\n]+?(?<!\s)\$(?![\d$])|\[[^\]\r\n]+\]\(https?://[^\s\)\r\n]+\)|https?://[^\s<>\)\]\r\n]+|`[^`\r\n]+`|\*\*[^*\r\n]+\*\*|\*[^*\r\n]+\*)");
        static readonly Regex CodeTokenRegex = new Regex(
            @"(?<comment>//[^\r\n]*|/\*[\s\S]*?\*/|#[^\r\n]*)" +
            @"|(?<str>""(?:\\.|[^""\\])*""|'(?:\\.|[^'\\])*')" +
            @"|(?<kw>\b(?:using|namespace|class|struct|interface|enum|public|private|internal|protected|static|readonly|const|void|bool|int|long|double|float|string|var|return|if|else|for|foreach|while|switch|case|break|continue|new|try|catch|finally|throw|async|await|def|import|from|as|with|lambda|yield|True|False|None|function|let|export|default|type|null|true|false|this|base|select|where|join|on|in|is|not|and|or)\b)" +
            @"|(?<num>\b\d+(?:\.\d+)?\b)");

        public static UIElement Render(string markdown, bool isUser) {
            string text = (markdown ?? "").Replace("\r\n", "\n").Trim();
            if (text.Length == 0) return PlainBox("", text);

            bool hasMarkdown = text.Contains("$$") || (text.IndexOf('$') >= 0 && InlineRegex.IsMatch(text)) || text.IndexOf("```", StringComparison.Ordinal) >= 0
                || text.IndexOf('`') >= 0
                || text.IndexOf("**", StringComparison.Ordinal) >= 0
                || text.IndexOf("http://", StringComparison.OrdinalIgnoreCase) >= 0
                || text.IndexOf("https://", StringComparison.OrdinalIgnoreCase) >= 0
                || (text.IndexOf('|') >= 0 && text.IndexOf('\n') >= 0)
                || Regex.IsMatch(text, @"(?m)^(#{1,3}\s|>|\s*[-*•]\s|\s*\d+\.\s)");

            if (!hasMarkdown) return PlainBox(text, text);

            var stack = new StackPanel();
            string[] lines = text.Split('\n');
            int i = 0;
            bool first = true;

            while (i < lines.Length) {
                string line = lines[i];
                string trimmed = line.TrimStart();

                if (trimmed.StartsWith("```", StringComparison.Ordinal)) {
                    string lang = trimmed.Substring(3).Trim();
                    var code = new StringBuilder();
                    i++;
                    while (i < lines.Length && !lines[i].TrimStart().StartsWith("```", StringComparison.Ordinal)) {
                        if (code.Length > 0) code.Append('\n');
                        code.Append(lines[i]);
                        i++;
                    }
                    if (i < lines.Length) i++;
                    AddBlock(stack, CodeBlock(lang, code.ToString()), ref first, 8);
                    continue;
                }

                int last;
                if (DisplayEnd(lines,i,out last)) {
                    string raw = String.Join("\n",lines,i,last-i+1).Trim();
                    string formula = raw.Substring(2,raw.Length-4).Trim();
                    var layout = MathText.Layout(formula,17);
                    layout.HorizontalAlignment = HorizontalAlignment.Center;
                    var math = new ScrollViewer { Content=layout, HorizontalScrollBarVisibility=ScrollBarVisibility.Auto,
                        VerticalScrollBarVisibility=ScrollBarVisibility.Disabled, MaxWidth=isUser ? 416 : 480 };
                    AttachParagraphMenu(math,raw,text);
                    AddBlock(stack,math,ref first,8);
                    i=last+1;
                    continue;
                }

                if (String.IsNullOrWhiteSpace(line)) {
                    i++;
                    continue;
                }

                if (trimmed.StartsWith(">", StringComparison.Ordinal)) {
                    var quoteLines = new List<string>();
                    while (i < lines.Length) {
                        string qt = lines[i].TrimStart();
                        if (!qt.StartsWith(">", StringComparison.Ordinal)) break;
                        string body = qt.Length > 1 && qt[1] == ' ' ? qt.Substring(2) : qt.Substring(1);
                        quoteLines.Add(body);
                        i++;
                    }
                    AddBlock(stack, QuoteBlock(String.Join("\n", quoteLines.ToArray()), text, isUser), ref first, 8);
                    continue;
                }

                if (i + 1 < lines.Length && lines[i].IndexOf('|') >= 0 && TableSepRegex.IsMatch(lines[i + 1])) {
                    var tableRows = new List<string[]>();
                    tableRows.Add(SplitTableRow(lines[i]));
                    i += 2;
                    while (i < lines.Length && lines[i].IndexOf('|') >= 0 && !String.IsNullOrWhiteSpace(lines[i])) {
                        tableRows.Add(SplitTableRow(lines[i]));
                        i++;
                    }
                    AddBlock(stack, TableBlock(tableRows, text), ref first, 8);
                    continue;
                }

                var hMatch = HeadingRegex.Match(trimmed);
                if (hMatch.Success) {
                    int level = hMatch.Groups[1].Value.Length;
                    double size = level == 1 ? 16.5 : level == 2 ? 15.5 : 14.5;
                    var tb = RichTextBlock(hMatch.Groups[2].Value.Trim(), text, size, FontWeights.SemiBold);
                    AddBlock(stack, tb, ref first, 8);
                    i++;
                    continue;
                }

                var bMatch = BulletRegex.Match(line);
                if (bMatch.Success) {
                    var listPanel = new StackPanel();
                    while (i < lines.Length) {
                        var bm = BulletRegex.Match(lines[i]);
                        if (!bm.Success) break;
                        listPanel.Children.Add(ListRow("•", bm.Groups[1].Value, text, true));
                        i++;
                    }
                    AddBlock(stack, listPanel, ref first, 6);
                    continue;
                }

                var oMatch = OrderedRegex.Match(line);
                if (oMatch.Success) {
                    var listPanel = new StackPanel();
                    while (i < lines.Length) {
                        var om = OrderedRegex.Match(lines[i]);
                        if (!om.Success) break;
                        listPanel.Children.Add(ListRow(om.Groups[1].Value, om.Groups[2].Value, text, false));
                        i++;
                    }
                    AddBlock(stack, listPanel, ref first, 6);
                    continue;
                }

                var para = new List<string>();
                while (i < lines.Length) {
                    string cur = lines[i];
                    string ct = cur.TrimStart();
                    if (DisplayEnd(lines,i,out last) || String.IsNullOrWhiteSpace(cur)
                        || ct.StartsWith("```", StringComparison.Ordinal)
                        || ct.StartsWith(">", StringComparison.Ordinal)
                        || (i + 1 < lines.Length && cur.IndexOf('|') >= 0 && TableSepRegex.IsMatch(lines[i + 1]))
                        || HeadingRegex.IsMatch(ct)
                        || BulletRegex.IsMatch(cur)
                        || OrderedRegex.IsMatch(cur)) break;
                    para.Add(cur);
                    i++;
                }
                AddBlock(stack, RichTextBlock(String.Join("\n", para.ToArray()), text, 14, FontWeights.Normal), ref first, 6);
            }

            return stack;
        }

        static bool DisplayEnd(string[] lines, int start, out int end) {
            end=start;
            string first=lines[start].Trim();
            if (!first.StartsWith("$$")) return false;
            if (first.Length>3 && first.EndsWith("$$")) return true;
            for (int i=start+1;i<lines.Length;i++) {
                if (lines[i].TrimStart().StartsWith("```")) break;
                if (lines[i].TrimEnd().EndsWith("$$")) { end=i; return true; }
            }
            return false;
        }

        static void AddBlock(StackPanel parent, FrameworkElement element, ref bool first, double topMargin) {
            if (!first) element.Margin = new Thickness(0, topMargin, 0, 0);
            first = false;
            parent.Children.Add(element);
        }

        static TextBox PlainBox(string text, string fullMessage) {
            var box = new TextBox {
                Text = text,
                IsReadOnly = true,
                TextWrapping = TextWrapping.Wrap,
                FontSize = 14,
                FontFamily = Theme.UiFont,
                Foreground = Theme.Ink,
                Style = Theme.StyleOf("BorderlessTextBoxStyle")
            };
            AttachParagraphMenu(box, text, fullMessage);
            return box;
        }

        static FrameworkElement CodeBlock(string lang, string code) {
            var card = new Border {
                Background = Theme.CodeBg,
                BorderBrush = Theme.Border,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(8),
                SnapsToDevicePixels = true
            };

            var stack = new StackPanel();
            var header = new DockPanel {
                Margin = new Thickness(10, 5, 6, 4)
            };

            var copyLabel = new TextBlock {
                Text = "复制",
                FontSize = 11.5,
                Foreground = Theme.Muted,
                VerticalAlignment = VerticalAlignment.Center
            };
            var copyRow = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            var copyIconHost = new ContentControl {
                Content = Theme.Icon("copy", 12, Theme.Muted),
                Margin = new Thickness(0, 0, 4, 0),
                VerticalAlignment = VerticalAlignment.Center
            };
            copyRow.Children.Add(copyIconHost);
            copyRow.Children.Add(copyLabel);

            var copyBtn = new Button {
                Content = copyRow,
                Padding = new Thickness(7, 3, 7, 3),
                Style = Theme.StyleOf("GhostButtonStyle")
            };
            DockPanel.SetDock(copyBtn, Dock.Right);
            header.Children.Add(copyBtn);

            var langText = new TextBlock {
                Text = String.IsNullOrWhiteSpace(lang) ? "代码" : lang,
                FontSize = 11.5,
                FontWeight = FontWeights.SemiBold,
                Foreground = Theme.Muted,
                VerticalAlignment = VerticalAlignment.Center
            };
            header.Children.Add(langText);

            copyBtn.Click += delegate {
                CopyText(code);
                copyLabel.Text = "已复制";
                copyLabel.Foreground = Theme.AccentInk;
                copyIconHost.Content = Theme.Icon("check", 12, Theme.AccentInk);
                var reset = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(1500) };
                reset.Tick += delegate {
                    reset.Stop();
                    copyLabel.Text = "复制";
                    copyLabel.Foreground = Theme.Muted;
                    copyIconHost.Content = Theme.Icon("copy", 12, Theme.Muted);
                };
                reset.Start();
            };

            var divider = new Border { Height = 1, Background = Theme.Border };

            var para = new Paragraph {
                Margin = new Thickness(0),
                LineHeight = 19
            };
            AppendHighlightedCode(para.Inlines, code);

            var codeBox = new RichTextBox {
                Document = new FlowDocument(para) { PagePadding = new Thickness(0) },
                IsReadOnly = true,
                Background = Brushes.Transparent,
                BorderThickness = new Thickness(0),
                FontFamily = Theme.MonoFont,
                FontSize = 12.5,
                Foreground = Theme.Ink,
                SelectionBrush = Theme.Accent,
                CaretBrush = Theme.Ink,
                VerticalScrollBarVisibility = ScrollBarVisibility.Disabled,
                Margin = new Thickness(10, 7, 10, 9)
            };
            var codeMenu = new ContextMenu();
            var copyCodeItem = Theme.MenuEntry("复制代码", "copy");
            copyCodeItem.Click += delegate { CopyText(code); };
            codeMenu.Items.Add(copyCodeItem);
            codeBox.ContextMenu = codeMenu;

            stack.Children.Add(header);
            stack.Children.Add(divider);
            stack.Children.Add(codeBox);
            card.Child = stack;
            return card;
        }

        static void AppendHighlightedCode(InlineCollection inlines, string code) {
            if (String.IsNullOrEmpty(code)) return;
            Brush commentBrush = Theme.Solid(Theme.ParseColor(Theme.IsNight ? "#857C74" : "#8A7D75"));
            Brush strBrush = Theme.Solid(Theme.ParseColor(Theme.IsNight ? "#8FCB9E" : "#3E6E4F"));
            Brush kwBrush = Theme.Solid(Theme.ParseColor(Theme.IsNight ? "#E88B6E" : "#9C412B"));
            Brush numBrush = Theme.Solid(Theme.ParseColor(Theme.IsNight ? "#8BB4E8" : "#355C8C"));

            int pos = 0;
            foreach (Match m in CodeTokenRegex.Matches(code)) {
                if (m.Index > pos) {
                    inlines.Add(new Run(code.Substring(pos, m.Index - pos)));
                }
                var run = new Run(m.Value);
                if (m.Groups["comment"].Success) run.Foreground = commentBrush;
                else if (m.Groups["str"].Success) run.Foreground = strBrush;
                else if (m.Groups["kw"].Success) { run.Foreground = kwBrush; run.FontWeight = FontWeights.SemiBold; }
                else if (m.Groups["num"].Success) run.Foreground = numBrush;
                inlines.Add(run);
                pos = m.Index + m.Length;
            }
            if (pos < code.Length) {
                inlines.Add(new Run(code.Substring(pos)));
            }
        }

        static FrameworkElement QuoteBlock(string body, string fullMessage, bool isUser) {
            var border = new Border {
                Background = isUser ? Theme.Surface : Theme.Paper,
                BorderBrush = Theme.Accent,
                BorderThickness = new Thickness(3, 0, 0, 0),
                CornerRadius = new CornerRadius(0, 8, 8, 0),
                Padding = new Thickness(10, 7, 10, 7)
            };
            var tb = RichTextBlock(body, fullMessage, 13.5, FontWeights.Normal);
            tb.Foreground = Theme.Muted;
            border.Child = tb;
            return border;
        }

        static FrameworkElement ListRow(string marker, string body, string fullMessage, bool bullet) {
            var grid = new Grid { Margin = new Thickness(0, 2, 0, 2) };
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            var mark = new TextBlock {
                Text = marker,
                FontSize = 14,
                FontWeight = bullet ? FontWeights.Bold : FontWeights.SemiBold,
                Foreground = bullet ? Theme.Accent : Theme.Muted,
                Margin = new Thickness(2, 0, 7, 0),
                VerticalAlignment = VerticalAlignment.Top,
                LineHeight = 22
            };
            Grid.SetColumn(mark, 0);
            grid.Children.Add(mark);

            var tb = RichTextBlock(body, fullMessage, 14, FontWeights.Normal);
            Grid.SetColumn(tb, 1);
            grid.Children.Add(tb);
            return grid;
        }

        static TextBlock RichTextBlock(string content, string fullMessage, double fontSize, FontWeight weight) {
            var tb = new TextBlock {
                TextWrapping = TextWrapping.Wrap,
                FontSize = fontSize,
                FontWeight = weight,
                FontFamily = Theme.UiFont,
                Foreground = Theme.Ink,
                LineHeight = fontSize * 1.55
            };
            AppendInlines(tb.Inlines, content);
            AttachParagraphMenu(tb, content, fullMessage);
            return tb;
        }

        static string[] SplitTableRow(string line) {
            string s = (line ?? "").Trim();
            if (s.StartsWith("|", StringComparison.Ordinal)) s = s.Substring(1);
            if (s.EndsWith("|", StringComparison.Ordinal)) s = s.Substring(0, s.Length - 1);
            string[] parts = s.Split('|');
            for (int i = 0; i < parts.Length; i++) parts[i] = parts[i].Trim();
            return parts;
        }

        static FrameworkElement TableBlock(List<string[]> rows, string fullMessage) {
            int cols = 0;
            foreach (var r in rows) {
                if (r.Length > cols) cols = r.Length;
            }
            if (cols == 0) return PlainBox("", fullMessage);

            var grid = new Grid();
            for (int c = 0; c < cols; c++) {
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            }
            for (int r = 0; r < rows.Count; r++) {
                grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                bool header = r == 0;
                for (int c = 0; c < cols; c++) {
                    string cellText = c < rows[r].Length ? rows[r][c] : "";
                    var cell = new Border {
                        Background = header ? Theme.CodeBg : Brushes.Transparent,
                        BorderBrush = Theme.Border,
                        BorderThickness = new Thickness(c == 0 ? 0 : 1, r == 0 ? 0 : 1, 0, 0),
                        Padding = new Thickness(10, 6, 10, 6)
                    };
                    var tb = RichTextBlock(cellText, fullMessage, 13, header ? FontWeights.SemiBold : FontWeights.Normal);
                    tb.MaxWidth = 220;
                    cell.Child = tb;
                    Grid.SetRow(cell, r);
                    Grid.SetColumn(cell, c);
                    grid.Children.Add(cell);
                }
            }

            var scroller = new ScrollViewer {
                Content = grid,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
                VerticalScrollBarVisibility = ScrollBarVisibility.Disabled
            };

            return new Border {
                Background = Theme.Surface,
                BorderBrush = Theme.Border,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(8),
                ClipToBounds = true,
                Child = scroller
            };
        }

        static void AppendInlines(InlineCollection inlines, string text) {
            int pos = 0;
            foreach (Match m in InlineRegex.Matches(text)) {
                if (m.Index > pos) {
                    inlines.Add(new Run(text.Substring(pos, m.Index - pos)));
                }
                string token = m.Value;
                if (token.StartsWith("$")) {
                    int delimiter = token.StartsWith("$$") ? 2 : 1;
                    var math = MathText.Layout(token.Substring(delimiter,token.Length-2*delimiter),15);
                    inlines.Add(new InlineUIContainer(math) { BaselineAlignment=BaselineAlignment.Center });
                } else if (token.StartsWith("[", StringComparison.Ordinal)) {
                    int mid = token.IndexOf("](", StringComparison.Ordinal);
                    if (mid > 1 && token.EndsWith(")", StringComparison.Ordinal)) {
                        string label = token.Substring(1, mid - 1);
                        string url = token.Substring(mid + 2, token.Length - mid - 3);
                        inlines.Add(CreateLink(label, url));
                    } else {
                        inlines.Add(new Run(token));
                    }
                } else if (token.StartsWith("http://", StringComparison.OrdinalIgnoreCase) || token.StartsWith("https://", StringComparison.OrdinalIgnoreCase)) {
                    inlines.Add(CreateLink(token, token));
                } else if (token.StartsWith("`", StringComparison.Ordinal) && token.Length >= 2) {
                    var codeSpan = new Span(new Run(" " + token.Substring(1, token.Length - 2) + " ")) {
                        FontFamily = Theme.MonoFont,
                        FontSize = 12.8,
                        Background = Theme.CodeBg,
                        Foreground = Theme.AccentInk
                    };
                    inlines.Add(codeSpan);
                } else if (token.StartsWith("**", StringComparison.Ordinal) && token.Length >= 4) {
                    inlines.Add(new Bold(new Run(token.Substring(2, token.Length - 4))));
                } else if (token.StartsWith("*", StringComparison.Ordinal) && token.Length >= 2) {
                    inlines.Add(new Italic(new Run(token.Substring(1, token.Length - 2))));
                } else {
                    inlines.Add(new Run(token));
                }
                pos = m.Index + m.Length;
            }
            if (pos < text.Length) {
                inlines.Add(new Run(text.Substring(pos)));
            }
        }

        static Hyperlink CreateLink(string label, string url) {
            var link = new Hyperlink(new Run(label)) {
                Foreground = Theme.AccentInk,
                ToolTip = url,
                Cursor = Cursors.Hand
            };
            link.Click += delegate {
                try {
                    Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
                } catch (Exception) { }
            };
            return link;
        }

        static void AttachParagraphMenu(FrameworkElement element, string sectionText, string fullMessage) {
            var menu = new ContextMenu();
            if (!String.Equals(sectionText, fullMessage, StringComparison.Ordinal)) {
                var copyPart = Theme.MenuEntry("复制本段", "copy");
                copyPart.Click += delegate { CopyText(sectionText); };
                menu.Items.Add(copyPart);
            }
            var copyAll = Theme.MenuEntry("复制整条消息", "copy");
            copyAll.Click += delegate { CopyText(fullMessage); };
            menu.Items.Add(copyAll);
            element.ContextMenu = menu;
        }

        public static void CopyText(string text) {
            if (text == null) return;
            try { Clipboard.SetText(text); } catch (Exception) { }
        }
    }
}
