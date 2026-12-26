// 消息气泡与悬停操作。
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using System.Windows.Threading;

namespace Xiaosiyou {
    partial class ChatWindow {
        void Append(Line line, int index, bool animateEnter) {
            bool isUser = line.role == "user";
            if (isUser) {
                var userWrap = new StackPanel {
                    HorizontalAlignment = HorizontalAlignment.Right,
                    Margin = new Thickness(48, 0, 0, 10)
                };
                var bubble = new Border {
                    Background = Theme.AccentSoft,
                    BorderBrush = Theme.AccentSoftBorder,
                    BorderThickness = new Thickness(1),
                    CornerRadius = new CornerRadius(15, 15, 4, 15),
                    Padding = new Thickness(14, 9, 14, 9),
                    MaxWidth = 500,
                    HorizontalAlignment = HorizontalAlignment.Right,
                    Child = MarkdownView.Render(line.content, true, activeSearchQuery, files.Folder)
                };
                turnViews.Add(bubble);
                userWrap.Children.Add(bubble);

                var actionRow = new StackPanel {
                    Orientation = Orientation.Horizontal,
                    HorizontalAlignment = HorizontalAlignment.Right,
                    Margin = new Thickness(0, 3, 2, 0),
                    Opacity = 0
                };
                var editBtn = MiniActionButton("edit", "编辑", false, delegate { EditTurn(index); });
                var delBtn = MiniActionButton("trash", "删除", true, delegate { DeleteTurn(index); });
                actionRow.Children.Add(MemoryButton(line));
                actionRow.Children.Add(editBtn);
                actionRow.Children.Add(delBtn);
                userWrap.Children.Add(actionRow);

                userWrap.MouseEnter += delegate {
                    actionRow.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(1, new Duration(TimeSpan.FromMilliseconds(140))));
                };
                userWrap.MouseLeave += delegate {
                    actionRow.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(0, new Duration(TimeSpan.FromMilliseconds(160))));
                };

                if (animateEnter) AmbientEffects.AnimateExpoIn(userWrap, 10, 0.30, 0);
                turns.Children.Add(userWrap);
                return;
            }

            var row = new Grid {
                Margin = new Thickness(0, 0, 36, 14),
                HorizontalAlignment = HorizontalAlignment.Left
            };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            var badge = Theme.AvatarBadge(30, Theme.AvatarHead);
            badge.VerticalAlignment = VerticalAlignment.Top;
            badge.Margin = new Thickness(0, 2, 10, 0);
            var img = badge.Child as Image;
            if (img != null) headAvatars.Add(img);
            Grid.SetColumn(badge, 0);
            row.Children.Add(badge);

            var col = new StackPanel { MaxWidth = 580, HorizontalAlignment = HorizontalAlignment.Left };
            var cardInner = new StackPanel();

            string savedReason;
            if (conversation.ReasoningByIndex.TryGetValue(index, out savedReason) && !String.IsNullOrWhiteSpace(savedReason)) {
                double secs = 0;
                conversation.ThinkSecondsByIndex.TryGetValue(index, out secs);
                cardInner.Children.Add(BuildSavedReasoningStrip(savedReason, secs));
            }
            WindowReadResult savedExcerpt;
            if (conversation.ExcerptByIndex.TryGetValue(index, out savedExcerpt) && savedExcerpt != null) {
                cardInner.Children.Add(BuildSavedExcerptStrip(savedExcerpt));
            }
            cardInner.Children.Add(MarkdownView.Render(line.content, false, activeSearchQuery, files.Folder));

            var card = new Border {
                Background = Theme.Surface,
                BorderBrush = Theme.Border,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(4, 15, 15, 15),
                Padding = new Thickness(15, 11, 15, 11),
                Child = cardInner
            };
            turnViews.Add(card);
            col.Children.Add(card);

            Brush sub = Theme.HighContrast ? Theme.Ink : Theme.Muted;
            var copyLabel = new TextBlock { Text = "复制", FontSize = 11.5 * Theme.UiScale, Foreground = sub, VerticalAlignment = VerticalAlignment.Center };
            var copyIcHost = new ContentControl {
                Content = Theme.Icon("copy", 12 * Theme.UiScale, sub),
                Margin = new Thickness(0, 0, 4, 0),
                VerticalAlignment = VerticalAlignment.Center
            };
            var copyRow = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            copyRow.Children.Add(copyIcHost);
            copyRow.Children.Add(copyLabel);

            var copyBtn = new Button {
                Content = copyRow,
                Style = Theme.StyleOf("GhostButtonStyle"),
                Padding = new Thickness(6, 2, 6, 2),
                Margin = new Thickness(2, 3, 0, 0),
                HorizontalAlignment = HorizontalAlignment.Left
            };
            string rawContent = line.content ?? "";
            copyBtn.Click += delegate {
                MarkdownView.CopyText(rawContent);
                copyLabel.Text = "已复制";
                copyLabel.Foreground = Theme.AccentInk;
                copyIcHost.Content = Theme.Icon("check", 12, Theme.AccentInk);
                var t = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(1500) };
                t.Tick += delegate {
                    t.Stop();
                    Brush resetSub = Theme.HighContrast ? Theme.Ink : Theme.Muted;
                    copyLabel.Text = "复制";
                    copyLabel.Foreground = resetSub;
                    copyIcHost.Content = Theme.Icon("copy", 12 * Theme.UiScale, resetSub);
                };
                t.Start();
            };
            var actions = new StackPanel { Orientation=Orientation.Horizontal, Opacity=0 };
            actions.Children.Add(copyBtn);
            actions.Children.Add(MemoryButton(line));
            row.MouseEnter += delegate {
                actions.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(1, new Duration(TimeSpan.FromMilliseconds(140))));
            };
            row.MouseLeave += delegate {
                actions.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(0, new Duration(TimeSpan.FromMilliseconds(160))));
            };

            col.Children.Add(actions);
            Grid.SetColumn(col, 1);
            row.Children.Add(col);
            if (animateEnter) AmbientEffects.AnimateExpoIn(row, 10, 0.30, 0);
            turns.Children.Add(row);
        }

        Button MemoryButton(Line line) {
            return MiniActionButton("sparkle","记入长期记忆",false,delegate(object sender, RoutedEventArgs e) {
                try {
                    var button = (Button)sender;
                    var original = button.Content;
                    bool saved = chat.Remember(line.content);
                    button.IsEnabled = false;
                    button.Content = saved ? "已记住" : "已在记忆中";
                    var timer = new DispatcherTimer { Interval=TimeSpan.FromSeconds(2) };
                    timer.Tick += delegate {
                        timer.Stop();
                        button.Content = original;
                        button.IsEnabled = true;
                    };
                    timer.Start();
                } catch (Exception error) { SetStatus(error.Message,true); }
            });
        }

        Button MiniActionButton(string iconName, string label, bool danger, RoutedEventHandler onClick) {
            Brush sub = Theme.HighContrast ? Theme.Ink : Theme.Muted;
            var sp = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            var ic = Theme.Icon(iconName, 11.5 * Theme.UiScale, sub);
            ic.Margin = new Thickness(0, 0, 4, 0);
            sp.Children.Add(ic);
            sp.Children.Add(new TextBlock { Text = label, FontSize = 11.5 * Theme.UiScale, Foreground = sub, VerticalAlignment = VerticalAlignment.Center });
            var btn = new Button {
                Content = sp,
                Style = Theme.StyleOf(danger ? "DangerGhostButtonStyle" : "GhostButtonStyle"),
                Padding = new Thickness(6, 2, 6, 2),
                Margin = new Thickness(4, 0, 0, 0)
            };
            btn.Click += onClick;
            return btn;
        }

        Border BuildSavedReasoningStrip(string reasoning, double secs) {
            Brush sub = Theme.HighContrast ? Theme.Ink : Theme.Muted;
            var box = new Border {
                Background = Theme.Paper,
                BorderBrush = Theme.HighContrast ? Theme.BorderStrong : Theme.Border,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(8),
                Padding = new Thickness(10, 6, 10, 6),
                Margin = new Thickness(0, 0, 0, 9)
            };
            var stack = new StackPanel();
            var chevRotate = new RotateTransform(0);
            var chev = Theme.Icon("chevron-right", 11 * Theme.UiScale, sub);
            chev.Margin = new Thickness(0, 0, 6, 0);
            chev.RenderTransformOrigin = new Point(0.5, 0.5);
            chev.RenderTransform = chevRotate;

            var headerRow = new StackPanel {
                Orientation = Orientation.Horizontal,
                VerticalAlignment = VerticalAlignment.Center,
                Cursor = Cursors.Hand,
                Background = Brushes.Transparent
            };
            headerRow.Children.Add(chev);
            string headerLabel = secs >= 0.2 ? ("已思考 " + secs.ToString("0.1") + " 秒") : "思考过程";
            var headerText = new TextBlock {
                Text = headerLabel,
                FontFamily = secs >= 0.2 ? Theme.MonoFont : Theme.UiFont,
                FontSize = 11.5 * Theme.UiScale,
                FontWeight = FontWeights.Medium,
                Foreground = sub,
                VerticalAlignment = VerticalAlignment.Center
            };
            headerRow.Children.Add(headerText);

            double scale = Theme.ReadScale > 0 ? Theme.ReadScale : 1.0;
            var body = new TextBlock {
                Text = reasoning,
                FontSize = 12.5 * scale,
                Foreground = sub,
                TextWrapping = TextWrapping.Wrap,
                LineHeight = 19 * scale,
                Margin = new Thickness(0, 6, 0, 0)
            };
            var sc = new ScrollViewer {
                Content = body,
                MaxHeight = 160,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
                Visibility = Visibility.Collapsed
            };
            bool expanded = false;
            headerRow.MouseLeftButtonDown += delegate {
                expanded = !expanded;
                chevRotate.BeginAnimation(RotateTransform.AngleProperty,
                    new DoubleAnimation(expanded ? 90 : 0, new Duration(TimeSpan.FromMilliseconds(180))) {
                        EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
                    });
                sc.Visibility = expanded ? Visibility.Visible : Visibility.Collapsed;
            };
            stack.Children.Add(headerRow);
            stack.Children.Add(sc);
            box.Child = stack;
            return box;
        }

        Border BuildSavedExcerptStrip(WindowReadResult excerpt) {
            Brush fg = excerpt.UsedOcr ? Theme.Danger : (Theme.HighContrast ? Theme.Ink : Theme.Muted);
            var box = new Border {
                Background = Theme.Paper,
                BorderBrush = excerpt.UsedOcr ? Theme.Danger : (Theme.HighContrast ? Theme.BorderStrong : Theme.Border),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(8),
                Padding = new Thickness(10, 6, 10, 6),
                Margin = new Thickness(0, 0, 0, 8)
            };
            var stack = new StackPanel();
            var chevRotate = new RotateTransform(0);
            var chev = Theme.Icon("chevron-right", 11 * Theme.UiScale, fg);
            chev.Margin = new Thickness(0, 0, 6, 0);
            chev.RenderTransformOrigin = new Point(0.5, 0.5);
            chev.RenderTransform = chevRotate;

            var headerRow = new StackPanel {
                Orientation = Orientation.Horizontal,
                VerticalAlignment = VerticalAlignment.Center,
                Cursor = Cursors.Hand,
                Background = Brushes.Transparent
            };
            headerRow.Children.Add(chev);
            string tag = excerpt.UsedOcr
                ? "已读取窗口原文（本地 OCR · " + excerpt.LineCount + " 行 · 排版请核对原窗口）"
                : "已读取窗口原文（UI 直读 · " + excerpt.LineCount + " 行）";
            headerRow.Children.Add(new TextBlock {
                Text = tag,
                FontSize = 11.5 * Theme.UiScale,
                FontWeight = FontWeights.Medium,
                Foreground = fg,
                VerticalAlignment = VerticalAlignment.Center
            });

            var body = new TextBox {
                Text = excerpt.Text,
                IsReadOnly = true,
                FontFamily = Theme.MonoFont,
                FontSize = 12 * Theme.ReadScale,
                Foreground = Theme.Ink,
                TextWrapping = TextWrapping.NoWrap,
                MaxHeight = 140,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
                Margin = new Thickness(0, 6, 0, 0),
                Visibility = Visibility.Collapsed
            };
            bool expanded = false;
            headerRow.MouseLeftButtonDown += delegate {
                expanded = !expanded;
                chevRotate.BeginAnimation(RotateTransform.AngleProperty,
                    new DoubleAnimation(expanded ? 90 : 0, new Duration(TimeSpan.FromMilliseconds(180))) {
                        EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
                    });
                body.Visibility = expanded ? Visibility.Visible : Visibility.Collapsed;
            };
            stack.Children.Add(headerRow);
            stack.Children.Add(body);
            box.Child = stack;
            return box;
        }

        void EditTurn(int index) {
            if (busy || index < 0 || index >= conversation.Lines.Count) return;
            if (index + 1 < conversation.Lines.Count) {
                if (!Ui.Confirm(Host, "编辑并重新提问", "编辑这条消息会移除它之后的对话内容，确定继续吗？", "继续编辑", false)) return;
            }
            string text = conversation.Lines[index].content ?? "";
            var kept = conversation.Lines.Take(index).ToList();
            foreach (int k in conversation.ReasoningByIndex.Keys.Where(k => k >= index).ToList()) {
                conversation.ReasoningByIndex.Remove(k);
                conversation.ThinkSecondsByIndex.Remove(k);
            }
            foreach (int k in conversation.ExcerptByIndex.Keys.Where(k => k >= index).ToList()) {
                conversation.ExcerptByIndex.Remove(k);
            }
            try {
                files.ReplaceLines(conversation, kept);
                input.Text = text;
                input.Focus();
                input.CaretIndex = input.Text.Length;
                Sync();
            } catch (Exception ex) {
                SetStatus(ex.Message, true);
            }
        }

        void DeleteTurn(int index) {
            if (busy || index < 0 || index >= conversation.Lines.Count) return;
            if (!Ui.Confirm(Host, "删除本轮对话", "确定删除这条提问及其对应的回复吗？", "删除", true)) return;
            int count = (index + 1 < conversation.Lines.Count && conversation.Lines[index + 1].role == "assistant") ? 2 : 1;
            var next = new List<Line>(conversation.Lines);
            next.RemoveRange(index, count);
            conversation.ReasoningByIndex.Clear();
            conversation.ThinkSecondsByIndex.Clear();
            conversation.ExcerptByIndex.Clear();
            try {
                files.ReplaceLines(conversation, next);
                Sync();
            } catch (Exception ex) {
                SetStatus(ex.Message, true);
            }
        }

    }
}
