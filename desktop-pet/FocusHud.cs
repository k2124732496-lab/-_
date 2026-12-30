// 番茄钟桌面交互浮层：脚下常驻透明倒计时铭牌与屡次摸鱼时的居中抓包警告条。
using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using System.Windows.Threading;

namespace Xiaosiyou {
    class FocusPlaque : Window {
        readonly Window anchor;
        readonly Border card = new Border();
        readonly Ellipse statusDot = new Ellipse();
        readonly TextBlock clockText = new TextBlock();
        readonly TextBlock stateTag = new TextBlock();
        readonly Border barTrack = new Border();
        readonly Border barFill = new Border();
        readonly TextBlock goalText = new TextBlock();
        readonly StackPanel controlsRow = new StackPanel();
        readonly Button pauseBtn;
        readonly Button inspectBtn;
        readonly Button stopBtn;

        public Action OnTogglePause, OnSkipBreak;
        bool canSkip;
        public Action OnManualInspect;
        public Action OnRequestStop;

        bool canInspect = true;
        bool isInspecting, suspended;

        public void SetSuspended(bool pauseInspection, bool pauseClock, bool skipBreak) {
            canSkip = skipBreak;
            inspectBtn.Content = canSkip ? "跳过" : "抽查";
            inspectBtn.Visibility = canSkip || canInspect ? Visibility.Visible : Visibility.Collapsed;
            suspended = pauseInspection;
            inspectBtn.IsEnabled = !pauseClock && (canSkip || (canInspect && !pauseInspection && !isInspecting));
        }
        bool isAlerting;
        bool isPaused;

        public FocusPlaque(Window pet) {
            anchor = pet;
            WindowStyle = WindowStyle.None;
            AllowsTransparency = true;
            Background = Brushes.Transparent;
            ResizeMode = ResizeMode.NoResize;
            Topmost = true;
            ShowInTaskbar = false;
            ShowActivated = false;
            SizeToContent = SizeToContent.WidthAndHeight;

            var outer = new StackPanel { Margin = new Thickness(8, 2, 8, 8) };

            card.Background = Theme.Menu;
            card.BorderBrush = Theme.MenuBorder;
            card.BorderThickness = new Thickness(1);
            card.CornerRadius = new CornerRadius(11);
            card.Padding = new Thickness(10, 6, 10, 6);
            card.MinWidth = 128;
            card.MaxWidth = 196;

            var root = new StackPanel();
            root.Children.Add(new Border {
                Height = 1,
                Background = Theme.TopRimBrush(),
                Margin = new Thickness(2, -5, 2, 5),
                IsHitTestVisible = false
            });

            var topRow = new DockPanel { VerticalAlignment = VerticalAlignment.Center };
            statusDot.Width = 7;
            statusDot.Height = 7;
            statusDot.Fill = Theme.Accent;
            statusDot.VerticalAlignment = VerticalAlignment.Center;
            statusDot.Margin = new Thickness(0, 0, 6, 0);
            DockPanel.SetDock(statusDot, Dock.Left);
            topRow.Children.Add(statusDot);

            stateTag.FontFamily = Theme.UiFont;
            stateTag.FontSize = 10.5;
            stateTag.FontWeight = FontWeights.SemiBold;
            stateTag.Foreground = Theme.Accent;
            stateTag.VerticalAlignment = VerticalAlignment.Center;
            stateTag.Margin = new Thickness(8, 0, 0, 0);
            stateTag.Visibility = Visibility.Collapsed;
            DockPanel.SetDock(stateTag, Dock.Right);
            topRow.Children.Add(stateTag);

            clockText.FontFamily = Theme.MonoFont;
            clockText.FontSize = 15;
            clockText.FontWeight = FontWeights.Bold;
            clockText.Foreground = Theme.Ink;
            clockText.VerticalAlignment = VerticalAlignment.Center;
            clockText.Text = "25:00";
            topRow.Children.Add(clockText);

            root.Children.Add(topRow);

            barTrack.Height = 3.5;
            barTrack.CornerRadius = new CornerRadius(2);
            barTrack.Background = Theme.Border;
            barTrack.Margin = new Thickness(0, 5, 0, 0);
            barTrack.MinWidth = 128;
            barTrack.HorizontalAlignment = HorizontalAlignment.Stretch;

            barFill.Height = 3.5;
            barFill.CornerRadius = new CornerRadius(2);
            barFill.Background = Theme.Accent;
            barFill.HorizontalAlignment = HorizontalAlignment.Left;
            barFill.Width = 128;
            barTrack.Child = barFill;
            root.Children.Add(barTrack);

            goalText.FontFamily = Theme.UiFont;
            goalText.FontSize = 10.5;
            goalText.Foreground = Theme.Muted;
            goalText.TextTrimming = TextTrimming.CharacterEllipsis;
            goalText.Margin = new Thickness(0, 4, 0, 0);
            goalText.Visibility = Visibility.Collapsed;
            root.Children.Add(goalText);

            controlsRow.Orientation = Orientation.Horizontal;
            controlsRow.HorizontalAlignment = HorizontalAlignment.Center;
            controlsRow.Margin = new Thickness(0, 6, 0, 0);
            controlsRow.Visibility = Visibility.Collapsed;

            pauseBtn = MiniButton("暂停", delegate {
                if (OnTogglePause != null) OnTogglePause();
            });
            inspectBtn = MiniButton("抽查", delegate {
                if (canSkip) OnSkipBreak();
                else if (OnManualInspect != null) OnManualInspect();
            });
            stopBtn = MiniButton("结束", delegate {
                if (OnRequestStop != null) OnRequestStop();
            });
            stopBtn.Margin = new Thickness(4, 0, 0, 0);
            inspectBtn.Margin = new Thickness(4, 0, 0, 0);

            controlsRow.Children.Add(pauseBtn);
            controlsRow.Children.Add(inspectBtn);
            controlsRow.Children.Add(stopBtn);
            root.Children.Add(controlsRow);

            card.Child = root;
            outer.Children.Add(Theme.Shadowed(card, 12, 3, 0.16));
            Content = outer;

            MouseEnter += delegate {
                controlsRow.Visibility = Visibility.Visible;
                UpdateLayout();
                Reposition();
            };
            MouseLeave += delegate {
                controlsRow.Visibility = Visibility.Collapsed;
                UpdateLayout();
                Reposition();
            };

            SizeChanged += delegate {
                if (IsVisible) Reposition();
            };
            anchor.LocationChanged += delegate {
                if (IsVisible) Reposition();
            };
            anchor.SizeChanged += delegate {
                if (IsVisible) Reposition();
            };
            anchor.IsVisibleChanged += delegate {
                if (!anchor.IsVisible && IsVisible) Hide();
            };

            Theme.ThemeChanged += RefreshBrushes;
            Theme.OutfitChanged += RefreshBrushes;
            Closed += delegate {
                Theme.ThemeChanged -= RefreshBrushes;
                Theme.OutfitChanged -= RefreshBrushes;
            };
        }

        static Button MiniButton(string label, RoutedEventHandler click) {
            var b = new Button {
                Content = label,
                Style = Theme.StyleOf("PillButtonStyle"),
                FontSize = 10.5,
                Padding = new Thickness(7, 2, 7, 2),
                Cursor = Cursors.Hand
            };
            b.Click += click;
            return b;
        }

        void RefreshBrushes() {
            card.Background = Theme.Menu;
            card.BorderBrush = isAlerting ? Theme.Danger : Theme.MenuBorder;
            clockText.Foreground = Theme.Ink;
            goalText.Foreground = Theme.Muted;
            barTrack.Background = Theme.Border;
            ApplyStatusStyle();
        }

        public void StartSession(string goal, int totalSeconds, bool inspectEnabled) {
            canInspect = inspectEnabled;
            isInspecting = false;
            isAlerting = false;
            isPaused = false;
            inspectBtn.Visibility = inspectEnabled ? Visibility.Visible : Visibility.Collapsed;

            string trimmed = (goal ?? "").Trim();
            if (trimmed.Length > 0) {
                goalText.Text = trimmed;
                goalText.Visibility = Visibility.Visible;
            } else {
                goalText.Text = "";
                goalText.Visibility = Visibility.Collapsed;
            }

            controlsRow.Visibility = Visibility.Collapsed;
            UpdateState(totalSeconds, totalSeconds, false, false);

            if (!IsVisible && anchor.IsVisible) {
                Opacity = 0;
                Show();
                UpdateLayout();
                Reposition();
                BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(0, 1, new Duration(TimeSpan.FromMilliseconds(200))));
            } else {
                UpdateLayout();
                Reposition();
            }
        }

        public void UpdateState(int secondsLeft, int totalSeconds, bool paused, bool alerting) {
            isPaused = paused;
            isAlerting = alerting;

            int mm = Math.Max(0, secondsLeft) / 60;
            int ss = Math.Max(0, secondsLeft) % 60;
            clockText.Text = mm.ToString("00") + ":" + ss.ToString("00");
            pauseBtn.Content = paused ? "继续" : "暂停";

            double ratio = totalSeconds > 0 ? Math.Max(0.0, Math.Min(1.0, secondsLeft / (double)totalSeconds)) : 0.0;
            double fullW = barTrack.ActualWidth > 10 ? barTrack.ActualWidth : 128;
            barFill.Width = Math.Max(4, fullW * ratio);

            if (isInspecting) {
                stateTag.Text = "巡检中";
                stateTag.Visibility = Visibility.Visible;
            } else if (paused) {
                stateTag.Text = "已暂停";
                stateTag.Visibility = Visibility.Visible;
            } else if (suspended) {
                stateTag.Text = "暂停巡检";
                stateTag.Visibility = Visibility.Visible;
            } else if (alerting) {
                stateTag.Text = "摸鱼!";
                stateTag.Visibility = Visibility.Visible;
            } else {
                stateTag.Visibility = Visibility.Collapsed;
            }

            ApplyStatusStyle();
        }

        public void SetInspecting(bool inspecting) {
            isInspecting = inspecting;
            if (inspecting) {
                stateTag.Text = "巡检中";
                stateTag.Visibility = Visibility.Visible;
                inspectBtn.IsEnabled = false;
            } else {
                inspectBtn.IsEnabled = canInspect;
                if (!isPaused && !isAlerting) stateTag.Visibility = Visibility.Collapsed;
                else if (isPaused) stateTag.Text = "已暂停";
                else if (isAlerting) stateTag.Text = "摸鱼!";
            }
            ApplyStatusStyle();
        }

        void ApplyStatusStyle() {
            if (isAlerting) {
                card.BorderBrush = Theme.Danger;
                statusDot.Fill = Theme.Danger;
                barFill.Background = Theme.Danger;
                stateTag.Foreground = Theme.Danger;
            } else if (isPaused) {
                var amber = new SolidColorBrush(Color.FromRgb(214, 148, 42));
                amber.Freeze();
                card.BorderBrush = Theme.MenuBorder;
                statusDot.Fill = amber;
                barFill.Background = amber;
                stateTag.Foreground = amber;
            } else {
                card.BorderBrush = Theme.MenuBorder;
                statusDot.Fill = Theme.Accent;
                barFill.Background = Theme.Accent;
                stateTag.Foreground = Theme.Accent;
            }
        }

        public void HidePlaque() {
            BeginAnimation(UIElement.OpacityProperty, null);
            if (IsVisible) Hide();
        }

        void Reposition() {
            Rect bounds = CurrentWorkArea(anchor);
            double w = ActualWidth > 1 ? ActualWidth : 150;
            double h = ActualHeight > 1 ? ActualHeight : 54;

            double left = anchor.Left + (anchor.Width - w) / 2.0;
            if (left < bounds.Left + 6) left = bounds.Left + 6;
            if (left + w > bounds.Right - 6) left = bounds.Right - w - 6;

            double top = anchor.Top + anchor.Height - 4;
            if (top + h > bounds.Bottom - 4) top = bounds.Bottom - h - 4;
            if (top < bounds.Top + 4) top = bounds.Top + 4;

            Left = left;
            Top = top;
        }

        // 获取桌宠当前所在屏幕的工作区（DIP 坐标），供铭牌与抓包条共用。
        internal static Rect CurrentWorkArea(Window target) {
            var source = PresentationSource.FromVisual(target);
            Matrix toDip = source != null && source.CompositionTarget != null
                ? source.CompositionTarget.TransformFromDevice
                : Matrix.Identity;
            Matrix toDev = source != null && source.CompositionTarget != null
                ? source.CompositionTarget.TransformToDevice
                : Matrix.Identity;
            System.Windows.Forms.Screen screen = null;
            try {
                Point centerDev = toDev.Transform(new Point(target.Left + target.Width * 0.5, target.Top + target.Height * 0.5));
                screen = System.Windows.Forms.Screen.FromPoint(
                    new System.Drawing.Point((int)Math.Round(centerDev.X), (int)Math.Round(centerDev.Y)));
            } catch (Exception) { }
            if (screen == null) {
                IntPtr hwnd = new WindowInteropHelper(target).Handle;
                if (hwnd != IntPtr.Zero) screen = System.Windows.Forms.Screen.FromHandle(hwnd);
            }
            if (screen == null) return SystemParameters.WorkArea;
            var area = screen.WorkingArea;
            return new Rect(toDip.Transform(new Point(area.Left, area.Top)),
                toDip.Transform(new Point(area.Right, area.Bottom)));
        }
    }

    class FocusCatchBanner : Window {
        readonly Window anchor;
        readonly Border card = new Border();
        readonly TextBlock badgeText = new TextBlock();
        readonly Border minimizedPill = new Border();
        readonly TextBlock commentText = new TextBlock();
        readonly TextBlock windowInfoText = new TextBlock();

        Action resumeAction;
        Action falsePositiveAction;

        public FocusCatchBanner(Window pet) {
            anchor = pet;
            WindowStyle = WindowStyle.None;
            AllowsTransparency = true;
            Background = Brushes.Transparent;
            ResizeMode = ResizeMode.NoResize;
            Topmost = true;
            ShowInTaskbar = false;
            Width = 336;
            SizeToContent = SizeToContent.Height;

            var outer = new Grid { Margin = new Thickness(12, 8, 12, 14) };

            card.Background = Theme.Menu;
            card.BorderBrush = Theme.Danger;
            card.BorderThickness = new Thickness(1.6);
            card.CornerRadius = new CornerRadius(14);
            card.Padding = new Thickness(16, 13, 16, 14);

            var stack = new StackPanel();

            var header = new DockPanel { Margin = new Thickness(0, 0, 0, 8) };
            var badgeBg = new Border {
                Background = Theme.DangerSoft,
                BorderBrush = Theme.Danger,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(6),
                Padding = new Thickness(7, 2, 7, 2)
            };
            var badgeRow = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            var alertIc = Theme.Icon("alert", 12, Theme.Danger);
            alertIc.Margin = new Thickness(0, 0, 5, 0);
            badgeText.FontFamily = Theme.UiFont;
            badgeText.FontSize = 11.5;
            badgeText.FontWeight = FontWeights.SemiBold;
            badgeText.Foreground = Theme.Danger;
            badgeText.VerticalAlignment = VerticalAlignment.Center;
            badgeRow.Children.Add(alertIc);
            badgeRow.Children.Add(badgeText);
            badgeBg.Child = badgeRow;
            DockPanel.SetDock(badgeBg, Dock.Left);
            header.Children.Add(badgeBg);

            minimizedPill.Background = Theme.Surface;
            minimizedPill.BorderBrush = Theme.BorderStrong;
            minimizedPill.BorderThickness = new Thickness(1);
            minimizedPill.CornerRadius = new CornerRadius(6);
            minimizedPill.Padding = new Thickness(7, 2, 7, 2);
            minimizedPill.Margin = new Thickness(6, 0, 0, 0);
            minimizedPill.Visibility = Visibility.Collapsed;
            minimizedPill.Child = new TextBlock {
                Text = "已最小化摸鱼窗口",
                FontFamily = Theme.UiFont,
                FontSize = 11,
                Foreground = Theme.Muted
            };
            DockPanel.SetDock(minimizedPill, Dock.Right);
            header.Children.Add(minimizedPill);
            stack.Children.Add(header);

            commentText.FontFamily = Theme.UiFont;
            commentText.FontSize = 13.5;
            commentText.FontWeight = FontWeights.Medium;
            commentText.Foreground = Theme.Ink;
            commentText.TextWrapping = TextWrapping.Wrap;
            commentText.LineHeight = 20;
            commentText.Margin = new Thickness(0, 0, 0, 6);
            stack.Children.Add(commentText);

            windowInfoText.FontFamily = Theme.UiFont;
            windowInfoText.FontSize = 11.5;
            windowInfoText.Foreground = Theme.Muted;
            windowInfoText.TextTrimming = TextTrimming.CharacterEllipsis;
            windowInfoText.Margin = new Thickness(0, 0, 0, 12);
            stack.Children.Add(windowInfoText);

            var actions = new StackPanel {
                Orientation = Orientation.Horizontal,
                HorizontalAlignment = HorizontalAlignment.Right
            };
            var falsePosBtn = new Button {
                Content = "其实在查资料（误判）",
                Style = Theme.StyleOf("GhostButtonStyle"),
                FontSize = 12,
                Margin = new Thickness(0, 0, 8, 0)
            };
            falsePosBtn.Click += delegate {
                var act = falsePositiveAction;
                Dismiss();
                if (act != null) act();
            };
            var okBtn = new Button {
                Content = "我这就回去干正事",
                Style = Theme.StyleOf("PrimaryButtonStyle"),
                FontSize = 12.5
            };
            okBtn.Click += delegate {
                var act = resumeAction;
                Dismiss();
                if (act != null) act();
            };
            actions.Children.Add(falsePosBtn);
            actions.Children.Add(okBtn);
            stack.Children.Add(actions);

            card.Child = stack;
            outer.Children.Add(Theme.Shadowed(card, 18, 5, 0.24));
            Content = outer;

            SizeChanged += delegate {
                if (IsVisible) Reposition();
            };
            anchor.LocationChanged += delegate {
                if (IsVisible) Reposition();
            };

            Theme.ThemeChanged += RefreshTheme;
            Closed += delegate { Theme.ThemeChanged -= RefreshTheme; };
        }

        void RefreshTheme() {
            card.Background = Theme.Menu;
            card.BorderBrush = Theme.Danger;
            badgeText.Foreground = Theme.Danger;
            commentText.Foreground = Theme.Ink;
            windowInfoText.Foreground = Theme.Muted;
        }

        public void ShowCatch(int streak, string comment, string windowTitle, bool minimized, Action onResumeWork, Action onFalsePositive) {
            resumeAction = onResumeWork;
            falsePositiveAction = onFalsePositive;
            badgeText.Text = "抓到摸鱼 · 第 " + streak + " 次";
            minimizedPill.Visibility = minimized ? Visibility.Visible : Visibility.Collapsed;
            commentText.Text = String.IsNullOrWhiteSpace(comment) ? "不要摸鱼啦，快把心思收回来！" : comment.Trim();

            string win = String.IsNullOrWhiteSpace(windowTitle) ? "当前前台窗口" : windowTitle.Trim();
            windowInfoText.Text = "检测到窗口：" + win;

            if (!IsVisible) Show();
            UpdateLayout();
            Reposition();
            Activate();
        }

        public void Dismiss() {
            if (IsVisible) Hide();
        }

        void Reposition() {
            Rect bounds = FocusPlaque.CurrentWorkArea(anchor);

            double w = ActualWidth > 1 ? ActualWidth : Width;
            double h = ActualHeight > 1 ? ActualHeight : 140;

            double left = anchor.Left + (anchor.Width - w) / 2.0;
            if (left < bounds.Left + 12) left = bounds.Left + 12;
            if (left + w > bounds.Right - 12) left = bounds.Right - w - 12;

            double top = anchor.Top + anchor.Height + 6;
            if (top + h > bounds.Bottom - 12) top = anchor.Top - h - 6;
            if (top < bounds.Top + 12) top = bounds.Top + 12;

            Left = left;
            Top = top;
        }
    }
}
