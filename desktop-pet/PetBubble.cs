// 桌宠头顶的轻量穿透语音气泡：不抢占焦点，跟随桌宠移动，支持点击直达后台回复。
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
    class PetBubble : Window {
        readonly Window anchor;
        readonly TextBlock message = new TextBlock();
        readonly TextBlock hint = new TextBlock();
        readonly Path topTail = new Path();
        readonly Path bottomTail = new Path();
        readonly Border card = new Border();
        readonly TranslateTransform slide = new TranslateTransform();
        readonly DispatcherTimer hideTimer = new DispatcherTimer();

        Action clickAction;
        int generation;
        bool placedBelow;

        public PetBubble(Window pet) {
            anchor = pet;
            WindowStyle = WindowStyle.None;
            AllowsTransparency = true;
            Background = Brushes.Transparent;
            ResizeMode = ResizeMode.NoResize;
            Topmost = true;
            ShowInTaskbar = false;
            ShowActivated = false;
            SizeToContent = SizeToContent.WidthAndHeight;

            var outer = new StackPanel {
                Margin = new Thickness(10, 8, 10, 10),
                RenderTransform = slide
            };

            topTail.Data = Geometry.Parse("M0,6 L6,0 L12,6 Z");
            topTail.Fill = Theme.Menu;
            topTail.Stroke = Theme.MenuBorder;
            topTail.StrokeThickness = 1;
            topTail.HorizontalAlignment = HorizontalAlignment.Center;
            topTail.Margin = new Thickness(0, 0, 0, -1);
            topTail.Visibility = Visibility.Collapsed;
            outer.Children.Add(topTail);

            card.Background = Theme.Menu;
            card.BorderBrush = Theme.MenuBorder;
            card.BorderThickness = new Thickness(1);
            card.CornerRadius = new CornerRadius(12);
            card.Padding = new Thickness(12, 7, 12, 7);
            card.MaxWidth = 224;

            var inner = new StackPanel();
            message.Foreground = Theme.Ink;
            message.FontFamily = Theme.UiFont;
            message.FontSize = 12.5;
            message.TextWrapping = TextWrapping.Wrap;
            message.LineHeight = 18;
            inner.Children.Add(message);

            hint.Text = "点击查看对话";
            hint.Foreground = Theme.AccentInk;
            hint.FontFamily = Theme.UiFont;
            hint.FontSize = 11;
            hint.Margin = new Thickness(0, 3, 0, 0);
            hint.Visibility = Visibility.Collapsed;
            inner.Children.Add(hint);

            card.Child = inner;
            var shadowed = Theme.Shadowed(card, 12, 3, 0.16);
            outer.Children.Add(shadowed);

            bottomTail.Data = Geometry.Parse("M0,0 L6,6 L12,0 Z");
            bottomTail.Fill = Theme.Menu;
            bottomTail.Stroke = Theme.MenuBorder;
            bottomTail.StrokeThickness = 1;
            bottomTail.HorizontalAlignment = HorizontalAlignment.Center;
            bottomTail.Margin = new Thickness(0, -1, 0, 0);
            outer.Children.Add(bottomTail);

            Content = outer;

            outer.MouseLeftButtonDown += delegate(object s, MouseButtonEventArgs e) {
                if (clickAction != null) {
                    var act = clickAction;
                    e.Handled = true;
                    HideImmediate();
                    act();
                } else {
                    HideImmediate();
                }
            };

            hideTimer.Tick += delegate {
                hideTimer.Stop();
                FadeOut(generation);
            };

            SizeChanged += delegate {
                if (IsVisible) Reposition();
            };

            anchor.LocationChanged += delegate {
                if (IsVisible) Reposition();
            };
            anchor.IsVisibleChanged += delegate {
                if (!anchor.IsVisible) HideImmediate();
            };
        }

        public void Say(string text, int durationMs = 3400, Action onClick = null) {
            if (String.IsNullOrWhiteSpace(text) || !anchor.IsVisible) return;

            generation++;
            hideTimer.Stop();
            BeginAnimation(UIElement.OpacityProperty, null);
            slide.BeginAnimation(TranslateTransform.YProperty, null);

            clickAction = onClick;
            Cursor = onClick != null ? Cursors.Hand : Cursors.Arrow;
            hint.Visibility = onClick != null ? Visibility.Visible : Visibility.Collapsed;
            card.BorderBrush = onClick != null ? Theme.AccentSoftBorder : Theme.MenuBorder;
            message.Text = text.Trim();

            if (!IsVisible) {
                Opacity = 0;
                Show();
            }

            UpdateLayout();
            Reposition();

            double fromY = placedBelow ? -6 : 6;
            slide.Y = fromY;
            var dur = new Duration(TimeSpan.FromMilliseconds(220));
            var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
            BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(0, 1, dur) { EasingFunction = ease });
            slide.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(fromY, 0, dur) { EasingFunction = ease });

            hideTimer.Interval = TimeSpan.FromMilliseconds(durationMs);
            hideTimer.Start();
        }

        void FadeOut(int gen) {
            if (!IsVisible || gen != generation) return;
            var anim = new DoubleAnimation(Opacity, 0, new Duration(TimeSpan.FromMilliseconds(240)));
            anim.Completed += delegate {
                if (gen == generation) Hide();
            };
            BeginAnimation(UIElement.OpacityProperty, anim);
        }

        public void HideImmediate() {
            generation++;
            hideTimer.Stop();
            BeginAnimation(UIElement.OpacityProperty, null);
            slide.BeginAnimation(TranslateTransform.YProperty, null);
            Hide();
        }

        void Reposition() {
            Rect bounds = CurrentWorkArea(anchor);
            double w = ActualWidth > 1 ? ActualWidth : 160;
            double h = ActualHeight > 1 ? ActualHeight : 54;

            double left = anchor.Left + (anchor.Width - w) / 2.0;
            if (left < bounds.Left + 6) left = bounds.Left + 6;
            if (left + w > bounds.Right - 6) left = bounds.Right - w - 6;

            double top = anchor.Top - h + 4;
            if (top < bounds.Top + 6) {
                placedBelow = true;
                top = anchor.Top + anchor.Height - 4;
                topTail.Visibility = Visibility.Visible;
                bottomTail.Visibility = Visibility.Collapsed;
            } else {
                placedBelow = false;
                topTail.Visibility = Visibility.Collapsed;
                bottomTail.Visibility = Visibility.Visible;
            }
            if (top + h > bounds.Bottom - 6) top = bounds.Bottom - h - 6;

            Left = left;
            Top = top;
        }

        // 获取锚点窗口当前所在屏幕的工作区（DIP 坐标），支持多屏跟随。
        static Rect CurrentWorkArea(Window target) {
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
}
