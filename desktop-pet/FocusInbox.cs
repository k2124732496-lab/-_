// 专注期间的免打扰未读收纳标记：不抢焦点、无正文预览、无提示音，支持逐条打开并仅清除对应条目。
using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Shapes;

namespace Xiaosiyou {
    sealed class FocusInbox : Window {
        sealed class Entry {
            public object Tag;
            public string Prefix;
            public string Title;
            public Func<string> TitleProvider;
            public string FallbackTitle;
            public string IconName;
            public int MergedCount = 1;
            public Action Open;

            public string FormatLabel() {
                string raw = TitleProvider != null ? TitleProvider() : Title;
                string label = Prefix + TrimTitle(raw, FallbackTitle);
                return MergedCount > 1 ? (label + "（" + MergedCount + " 条）") : label;
            }
        }

        readonly Window anchor;
        readonly List<Entry> entries = new List<Entry>();
        readonly Border card = new Border();
        readonly Ellipse dot = new Ellipse();
        readonly TextBlock countText = new TextBlock();
        bool closed;

        public int Count { get { return entries.Count; } }

        public FocusInbox(Window pet) {
            anchor = pet;
            WindowStyle = WindowStyle.None;
            AllowsTransparency = true;
            Background = Brushes.Transparent;
            ResizeMode = ResizeMode.NoResize;
            Topmost = true;
            ShowInTaskbar = false;
            ShowActivated = false;
            Focusable = false;
            SizeToContent = SizeToContent.WidthAndHeight;

            var outer = new Grid { Margin = new Thickness(6, 4, 6, 6) };
            card.Background = Theme.Menu;
            card.BorderBrush = Theme.AccentSoftBorder;
            card.BorderThickness = new Thickness(1);
            card.CornerRadius = new CornerRadius(12);
            card.Padding = new Thickness(9, 4, 9, 4);
            card.Cursor = Cursors.Hand;

            var row = new StackPanel {
                Orientation = Orientation.Horizontal,
                VerticalAlignment = VerticalAlignment.Center
            };
            dot.Width = 7;
            dot.Height = 7;
            dot.Fill = Theme.Accent;
            dot.VerticalAlignment = VerticalAlignment.Center;
            dot.Margin = new Thickness(0, 0, 5, 0);
            row.Children.Add(dot);

            countText.FontFamily = Theme.UiFont;
            countText.FontSize = 11.5;
            countText.FontWeight = FontWeights.SemiBold;
            countText.Foreground = Theme.AccentInk;
            countText.VerticalAlignment = VerticalAlignment.Center;
            row.Children.Add(countText);

            card.Child = row;
            outer.Children.Add(Theme.Shadowed(card, 10, 2, 0.16));
            Content = outer;

            card.MouseLeftButtonUp += delegate(object sender, MouseButtonEventArgs e) {
                e.Handled = true;
                OnBadgeClicked();
            };

            SizeChanged += delegate {
                if (IsVisible) Reposition();
            };
            anchor.LocationChanged += OnAnchorChanged;
            anchor.SizeChanged += OnAnchorChanged;
            anchor.IsVisibleChanged += OnAnchorVisibleChanged;

            Theme.ThemeChanged += RefreshBrushes;
            Theme.OutfitChanged += RefreshBrushes;
            Closed += delegate {
                closed = true;
                entries.Clear();
                anchor.LocationChanged -= OnAnchorChanged;
                anchor.SizeChanged -= OnAnchorChanged;
                anchor.IsVisibleChanged -= OnAnchorVisibleChanged;
                Theme.ThemeChanged -= RefreshBrushes;
                Theme.OutfitChanged -= RefreshBrushes;
            };
        }

        // 同一对话有多条后台回复时合并为一条未读，仅展示标题不泄露正文。
        public void AddReply(object conversationTag, string title, Action open) {
            AddReplyInternal(conversationTag, title, null, open);
        }

        public void AddReply(object conversationTag, Func<string> titleProvider, Action open) {
            AddReplyInternal(conversationTag, null, titleProvider, open);
        }

        void AddReplyInternal(object conversationTag, string title, Func<string> titleProvider, Action open) {
            if (closed || open == null) return;
            if (!Dispatcher.CheckAccess()) {
                Dispatcher.BeginInvoke(new Action(delegate { AddReplyInternal(conversationTag, title, titleProvider, open); }));
                return;
            }
            for (int i = 0; i < entries.Count; i++) {
                if (conversationTag != null && Object.Equals(entries[i].Tag, conversationTag)) {
                    entries[i].Title = title;
                    entries[i].TitleProvider = titleProvider;
                    entries[i].MergedCount++;
                    entries[i].Open = open;
                    SyncBadge();
                    return;
                }
            }
            entries.Add(new Entry {
                Tag = conversationTag,
                Prefix = "对话 · ",
                Title = title,
                TitleProvider = titleProvider,
                FallbackTitle = "未命名对话",
                IconName = "chat",
                Open = open
            });
            SyncBadge();
        }

        // 每份完成的任务报告独立保留一条，点击后打开对应任务正文。
        public void AddTaskReport(string jobId, string goal, Action open) {
            if (closed || open == null) return;
            if (!Dispatcher.CheckAccess()) {
                Dispatcher.BeginInvoke(new Action(delegate { AddTaskReport(jobId, goal, open); }));
                return;
            }
            entries.Add(new Entry {
                Tag = String.IsNullOrEmpty(jobId) ? (object)new object() : (object)("job:" + jobId),
                Prefix = "任务报告 · ",
                Title = goal,
                FallbackTitle = "已完成任务",
                IconName = "terminal",
                Open = open
            });
            SyncBadge();
        }

        public void RemoveByTag(object tag) {
            if (closed || tag == null) return;
            if (!Dispatcher.CheckAccess()) {
                Dispatcher.BeginInvoke(new Action(delegate { RemoveByTag(tag); }));
                return;
            }
            bool removed = false;
            for (int i = entries.Count - 1; i >= 0; i--) {
                if (Object.Equals(entries[i].Tag, tag)) {
                    entries.RemoveAt(i);
                    removed = true;
                }
            }
            if (removed) SyncBadge();
        }

        void OnBadgeClicked() {
            if (closed || entries.Count == 0) {
                SyncBadge();
                return;
            }
            if (entries.Count == 1) {
                Entry single = entries[0];
                entries.RemoveAt(0);
                SyncBadge();
                OpenEntry(single);
                return;
            }

            // 多条未读时弹出仅含标题的选择列表，点击某项只清除并打开这一条。
            var menu = new ContextMenu();
            for (int i = 0; i < entries.Count; i++) {
                Entry target = entries[i];
                var item = Theme.MenuEntry(target.FormatLabel(), target.IconName);
                item.Click += delegate {
                    if (!entries.Remove(target)) return;
                    SyncBadge();
                    OpenEntry(target);
                };
                menu.Items.Add(item);
            }
            menu.PlacementTarget = card;
            menu.Placement = PlacementMode.Top;
            menu.IsOpen = true;
        }

        static void OpenEntry(Entry entry) {
            if (entry == null || entry.Open == null) return;
            try { entry.Open(); } catch (Exception) { }
        }

        void SyncBadge() {
            if (closed) return;
            if (entries.Count == 0) {
                if (IsVisible) Hide();
                return;
            }
            countText.Text = "未读 " + entries.Count;
            card.ToolTip = entries.Count + " 条未读结果（点击查看，不打扰专注）";
            if (!anchor.IsVisible) {
                if (IsVisible) Hide();
                return;
            }
            if (!IsVisible) {
                Reposition();
                Show();
            }
            UpdateLayout();
            Reposition();
        }

        void OnAnchorChanged(object sender, EventArgs e) {
            if (!closed && IsVisible) Reposition();
        }

        void OnAnchorVisibleChanged(object sender, DependencyPropertyChangedEventArgs e) {
            if (closed) return;
            if (!anchor.IsVisible) {
                if (IsVisible) Hide();
            } else if (entries.Count > 0) {
                SyncBadge();
            }
        }

        void RefreshBrushes() {
            if (closed) return;
            if (!Dispatcher.CheckAccess()) {
                Dispatcher.BeginInvoke(new Action(RefreshBrushes));
                return;
            }
            card.Background = Theme.Menu;
            card.BorderBrush = Theme.AccentSoftBorder;
            dot.Fill = Theme.Accent;
            countText.Foreground = Theme.AccentInk;
        }

        // 贴在桌宠上侧左/右空位，避开桌宠本体、上方气泡与下方专注铭牌及快捷控制。
        void Reposition() {
            Rect bounds = WorkAreaForAnchor();
            double w = ActualWidth > 1 ? ActualWidth : 74;
            double h = ActualHeight > 1 ? ActualHeight : 32;

            double rightLeft = anchor.Left + anchor.Width + 6;
            double leftSide = anchor.Left - w - 6;
            double left;
            if (rightLeft + w <= bounds.Right - 6) {
                left = rightLeft;
            } else if (leftSide >= bounds.Left + 6) {
                left = leftSide;
            } else {
                left = Math.Max(bounds.Left + 6, Math.Min(bounds.Right - w - 6, rightLeft));
            }

            double top = anchor.Top + 6;
            if (top + h > bounds.Bottom - 6) top = bounds.Bottom - h - 6;
            if (top < bounds.Top + 6) top = bounds.Top + 6;

            Left = left;
            Top = top;
        }

        Rect WorkAreaForAnchor() {
            try {
                var source = PresentationSource.FromVisual(anchor);
                Matrix toDip = source != null && source.CompositionTarget != null
                    ? source.CompositionTarget.TransformFromDevice
                    : Matrix.Identity;
                Matrix toDev = source != null && source.CompositionTarget != null
                    ? source.CompositionTarget.TransformToDevice
                    : Matrix.Identity;
                System.Windows.Forms.Screen screen = null;
                Point centerDev = toDev.Transform(new Point(anchor.Left + anchor.Width * 0.5, anchor.Top + anchor.Height * 0.5));
                screen = System.Windows.Forms.Screen.FromPoint(
                    new System.Drawing.Point((int)Math.Round(centerDev.X), (int)Math.Round(centerDev.Y)));
                if (screen == null) {
                    IntPtr hwnd = new WindowInteropHelper(anchor).Handle;
                    if (hwnd != IntPtr.Zero) screen = System.Windows.Forms.Screen.FromHandle(hwnd);
                }
                if (screen != null) {
                    var area = screen.WorkingArea;
                    Point min = toDip.Transform(new Point(area.Left, area.Top));
                    Point max = toDip.Transform(new Point(area.Right, area.Bottom));
                    return new Rect(min, max);
                }
            } catch (Exception) { }
            return SystemParameters.WorkArea;
        }

        static string TrimTitle(string text, string fallback) {
            string clean = (text ?? "").Replace('\r', ' ').Replace('\n', ' ').Trim();
            if (clean.Length == 0) return fallback;
            return clean.Length > 18 ? clean.Substring(0, 18) + "…" : clean;
        }
    }
}
