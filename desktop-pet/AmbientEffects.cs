// 聊天画布的日间暖阳、夜间星辰背景与全界面通用的轻量 WPF 动效辅助。
using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using System.Windows.Threading;

namespace Xiaosiyou {
    static partial class AmbientEffects {
        static readonly Random rng = new Random();

        public static FrameworkElement CreateAmbient() {
            var root = new Grid { IsHitTestVisible = false, ClipToBounds = true };
            bool lastNight = Theme.IsNight;

            Action rebuild = delegate {
                lastNight = Theme.IsNight;
                root.Children.Clear();

                Color sheenColor = Theme.IsNight ? Theme.ParseColor("#000000") : Theme.ParseColor("#FFFFFF");
                var sheen = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(0, 1) };
                sheen.GradientStops.Add(new GradientStop(Color.FromArgb(Theme.IsNight ? (byte)74 : (byte)132, sheenColor.R, sheenColor.G, sheenColor.B), 0));
                sheen.GradientStops.Add(new GradientStop(Color.FromArgb(0, sheenColor.R, sheenColor.G, sheenColor.B), 0.62));
                sheen.Freeze();
                root.Children.Add(new Rectangle { Fill = sheen, IsHitTestVisible = false });
                root.Children.Add(new Rectangle { Fill = Theme.PaperGrainBrush(), IsHitTestVisible = false });

                root.Children.Add(BuildNebulaLayer());
                root.Children.Add(Theme.IsNight ? BuildNightScene() : BuildDayScene());
            };

            rebuild();

            bool hooked = false;
            root.Loaded += delegate {
                if (lastNight != Theme.IsNight) rebuild();
                if (!hooked) {
                    Theme.ThemeChanged += rebuild;
                    hooked = true;
                }
            };
            root.Unloaded += delegate {
                if (hooked) {
                    Theme.ThemeChanged -= rebuild;
                    hooked = false;
                }
            };
            return root;
        }

        // 三层缓慢呼吸的角落光晕：在日/夜间分别衬托阳光与月色，并融入一抹当前服装的强调色氛围雾。
        static FrameworkElement BuildNebulaLayer() {
            var canvas = new Canvas { IsHitTestVisible = false };

            var cornerScale = new ScaleTransform(1, 1);
            var cornerShift = new TranslateTransform();
            var cornerGroup = new TransformGroup();
            cornerGroup.Children.Add(cornerScale);
            cornerGroup.Children.Add(cornerShift);
            var corner = new Ellipse {
                Width = 540,
                Height = 540,
                Fill = Theme.RadialGlow(Theme.IsNight ? Theme.ParseColor("#6C8CD5") : Theme.ParseColor("#F4A77C"), Theme.IsNight ? 0.28 : 0.25),
                RenderTransformOrigin = new Point(0.5, 0.5),
                RenderTransform = cornerGroup,
                IsHitTestVisible = false
            };
            Canvas.SetRight(corner, -170);
            Canvas.SetTop(corner, -210);
            canvas.Children.Add(corner);

            var farScale = new ScaleTransform(1, 1);
            var farShift = new TranslateTransform();
            var farGroup = new TransformGroup();
            farGroup.Children.Add(farScale);
            farGroup.Children.Add(farShift);
            var far = new Ellipse {
                Width = 440,
                Height = 440,
                Fill = Theme.RadialGlow(Theme.IsNight ? Theme.ParseColor("#8A6FC9") : Theme.ParseColor("#F3C9A0"), Theme.IsNight ? 0.20 : 0.28),
                RenderTransformOrigin = new Point(0.5, 0.5),
                RenderTransform = farGroup,
                IsHitTestVisible = false
            };
            Canvas.SetLeft(far, -180);
            Canvas.SetBottom(far, -220);
            canvas.Children.Add(far);

            var auraScale = new ScaleTransform(1, 1);
            var aura = new Ellipse {
                Width = 360,
                Height = 360,
                Fill = Theme.RadialGlow(Theme.Accent.Color, Theme.IsNight ? 0.09 : 0.08),
                RenderTransformOrigin = new Point(0.5, 0.5),
                RenderTransform = auraScale,
                IsHitTestVisible = false
            };
            Canvas.SetRight(aura, -110);
            Canvas.SetBottom(aura, -140);
            canvas.Children.Add(aura);

            Action syncOutfit = delegate {
                aura.Fill = Theme.RadialGlow(Theme.Accent.Color, Theme.IsNight ? 0.09 : 0.08);
            };
            bool subscribed = false;

            AttachVisibilityLifecycle(canvas, delegate {
                if (!subscribed) {
                    Theme.OutfitChanged += syncOutfit;
                    subscribed = true;
                }
                syncOutfit();
                PulseScale(cornerScale, 0.93, 1.07, 12.0, 0);
                SwayTransform(cornerShift, TranslateTransform.XProperty, -12, 12, 15.0, 0.4);
                SwayTransform(cornerShift, TranslateTransform.YProperty, -10, 10, 19.0, 1.1);

                PulseScale(farScale, 0.94, 1.08, 14.0, 1.5);
                SwayTransform(farShift, TranslateTransform.XProperty, -10, 12, 17.0, 0.8);
                SwayTransform(farShift, TranslateTransform.YProperty, -12, 10, 21.0, 2.0);

                PulseScale(auraScale, 0.92, 1.08, 11.0, 0.9);
            }, delegate {
                if (subscribed) {
                    Theme.OutfitChanged -= syncOutfit;
                    subscribed = false;
                }
                cornerScale.BeginAnimation(ScaleTransform.ScaleXProperty, null);
                cornerScale.BeginAnimation(ScaleTransform.ScaleYProperty, null);
                cornerShift.BeginAnimation(TranslateTransform.XProperty, null);
                cornerShift.BeginAnimation(TranslateTransform.YProperty, null);
                farScale.BeginAnimation(ScaleTransform.ScaleXProperty, null);
                farScale.BeginAnimation(ScaleTransform.ScaleYProperty, null);
                farShift.BeginAnimation(TranslateTransform.XProperty, null);
                farShift.BeginAnimation(TranslateTransform.YProperty, null);
                auraScale.BeginAnimation(ScaleTransform.ScaleXProperty, null);
                auraScale.BeginAnimation(ScaleTransform.ScaleYProperty, null);
            });

            return canvas;
        }

        // ================== 通用动效辅助 ==================

        public static TranslateTransform EnsureTranslate(UIElement el) {
            var tt = el.RenderTransform as TranslateTransform;
            if (tt != null) return tt;
            var group = el.RenderTransform as TransformGroup;
            if (group != null) {
                foreach (var t in group.Children) {
                    var existing = t as TranslateTransform;
                    if (existing != null) return existing;
                }
                tt = new TranslateTransform();
                group.Children.Add(tt);
                return tt;
            }
            tt = new TranslateTransform();
            if (el.RenderTransform == null || el.RenderTransform == Transform.Identity) {
                el.RenderTransform = tt;
            } else {
                var next = new TransformGroup();
                next.Children.Add(el.RenderTransform);
                next.Children.Add(tt);
                el.RenderTransform = next;
            }
            return tt;
        }

        public static void AnimateFadeSlideIn(FrameworkElement el, double fromY, double durationSec, double delaySec) {
            if (el == null) return;
            var tt = EnsureTranslate(el);
            var dur = new Duration(TimeSpan.FromSeconds(durationSec));
            var begin = TimeSpan.FromSeconds(delaySec);
            var ease = new CubicEase { EasingMode = EasingMode.EaseOut };

            el.Opacity = 0;
            tt.Y = fromY;

            el.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(0, 1, dur) {
                BeginTime = begin,
                EasingFunction = ease
            });
            tt.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(fromY, 0, dur) {
                BeginTime = begin,
                EasingFunction = ease
            });
        }

        // 展廊级缓出入场：前段干脆、尾段缓慢落定，适合首屏与章节卡片错落显现。
        public static void AnimateExpoIn(FrameworkElement el, double fromY, double durationSec, double delaySec) {
            if (el == null) return;
            var tt = EnsureTranslate(el);
            var dur = new Duration(TimeSpan.FromSeconds(durationSec));
            var begin = TimeSpan.FromSeconds(delaySec);
            var ease = new ExponentialEase { EasingMode = EasingMode.EaseOut, Exponent = 5 };

            el.Opacity = 0;
            tt.Y = fromY;

            el.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(0, 1, dur) {
                BeginTime = begin,
                EasingFunction = ease
            });
            tt.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(fromY, 0, dur) {
                BeginTime = begin,
                EasingFunction = ease
            });
        }

        // 宽屏编辑栏页边细线装饰：单侧留白不足 88px 时自动隐藏，不抢文字视线。
        public static FrameworkElement CreateEditorialGutters(double contentMaxWidth) {
            var layer = new Grid { IsHitTestVisible = false, ClipToBounds = true };
            var leftRail = new Canvas { Width = 72, HorizontalAlignment = HorizontalAlignment.Left, IsHitTestVisible = false };
            var rightRail = new Canvas { Width = 72, HorizontalAlignment = HorizontalAlignment.Right, IsHitTestVisible = false };
            layer.Children.Add(leftRail);
            layer.Children.Add(rightRail);

            Action rebuild = delegate {
                leftRail.Children.Clear();
                rightRail.Children.Clear();
                double w = layer.ActualWidth;
                double h = layer.ActualHeight;
                double gutter = (w - contentMaxWidth) * 0.5;
                if (gutter < 88 || h < 240) {
                    layer.Opacity = 0;
                    return;
                }
                layer.Opacity = 1;
                double railXLeft = Math.Max(18, Math.Min(gutter * 0.52, 46));
                double railXRight = Math.Max(18, Math.Min(gutter * 0.52, 46));
                Brush lineBrush = Theme.Solid(Color.FromArgb(Theme.IsNight ? (byte)46 : (byte)54, Theme.BorderStrong.Color.R, Theme.BorderStrong.Color.G, Theme.BorderStrong.Color.B));
                Brush accentBrush = Theme.Solid(Color.FromArgb(Theme.IsNight ? (byte)70 : (byte)64, Theme.Accent.Color.R, Theme.Accent.Color.G, Theme.Accent.Color.B));

                BuildGutterOrnament(leftRail, railXLeft, h, true, lineBrush, accentBrush);
                BuildGutterOrnament(rightRail, 72 - railXRight, h, false, lineBrush, accentBrush);
            };

            bool hooked = false;
            layer.SizeChanged += delegate { rebuild(); };
            layer.Loaded += delegate {
                rebuild();
                if (!hooked) {
                    Theme.ThemeChanged += rebuild;
                    Theme.OutfitChanged += rebuild;
                    hooked = true;
                }
            };
            layer.Unloaded += delegate {
                if (hooked) {
                    Theme.ThemeChanged -= rebuild;
                    Theme.OutfitChanged -= rebuild;
                    hooked = false;
                }
            };
            return layer;
        }

        static void BuildGutterOrnament(Canvas canvas, double anchorX, double height, bool isLeft, Brush lineBrush, Brush accentBrush) {
            double topY = 56;
            double bottomY = Math.Max(topY + 120, height - 36);
            double dir = isLeft ? 1 : -1;

            // 细长竖向脊线
            var stem = new System.Windows.Shapes.Line {
                X1 = anchorX, Y1 = topY, X2 = anchorX, Y2 = bottomY,
                Stroke = lineBrush, StrokeThickness = 1,
                IsHitTestVisible = false
            };
            canvas.Children.Add(stem);

            // 沿脊线锚定错落叶芽（日间）或刻度星标（夜间）
            int steps = Math.Max(3, Math.Min(7, (int)((bottomY - topY) / 96)));
            for (int i = 0; i < steps; i++) {
                double t = (i + 0.5) / steps;
                double y = topY + (bottomY - topY) * t;
                double side = ((i + (isLeft ? 0 : 1)) % 2 == 0 ? 1 : -1) * dir;
                if (Theme.IsNight) {
                    var tick = new System.Windows.Shapes.Line {
                        X1 = anchorX - 4 * dir, Y1 = y, X2 = anchorX + (side > 0 ? 10 : 6) * side, Y2 = y,
                        Stroke = i % 2 == 0 ? accentBrush : lineBrush, StrokeThickness = 1
                    };
                    canvas.Children.Add(tick);
                    if (i % 2 == 0) {
                        var star = new Polygon {
                            Fill = accentBrush,
                            Points = new PointCollection {
                                new Point(anchorX, y - 3.5),
                                new Point(anchorX + 3.5, y),
                                new Point(anchorX, y + 3.5),
                                new Point(anchorX - 3.5, y)
                            }
                        };
                        canvas.Children.Add(star);
                    }
                } else {
                    string leafData = side > 0
                        ? "M0,0 C6,-3 12,-9 14,-15 C8,-13 2,-7 0,0 Z"
                        : "M0,0 C-6,-3 -12,-9 -14,-15 C-8,-13 -2,-7 0,0 Z";
                    var leaf = new System.Windows.Shapes.Path {
                        Data = Geometry.Parse(leafData),
                        Stroke = accentBrush,
                        StrokeThickness = 1,
                        Fill = Theme.Solid(Color.FromArgb(22, Theme.Accent.Color.R, Theme.Accent.Color.G, Theme.Accent.Color.B)),
                        RenderTransform = new TranslateTransform(anchorX, y)
                    };
                    canvas.Children.Add(leaf);
                }
            }

            // 底部锚点菱形收口
            var cap = new Ellipse {
                Width = 5, Height = 5, Fill = accentBrush,
                IsHitTestVisible = false
            };
            Canvas.SetLeft(cap, anchorX - 2.5);
            Canvas.SetTop(cap, bottomY - 2.5);
            canvas.Children.Add(cap);
        }

        public static void PulseOpacity(UIElement el, double from, double to, double periodSec, double delaySec) {
            el.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(from, to, new Duration(TimeSpan.FromSeconds(periodSec))) {
                BeginTime = TimeSpan.FromSeconds(delaySec),
                AutoReverse = true,
                RepeatBehavior = RepeatBehavior.Forever,
                EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut }
            });
        }

        public static void PulseScale(ScaleTransform st, double from, double to, double periodSec, double delaySec) {
            var anim = new DoubleAnimation(from, to, new Duration(TimeSpan.FromSeconds(periodSec))) {
                BeginTime = TimeSpan.FromSeconds(delaySec),
                AutoReverse = true,
                RepeatBehavior = RepeatBehavior.Forever,
                EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut }
            };
            st.BeginAnimation(ScaleTransform.ScaleXProperty, anim);
            st.BeginAnimation(ScaleTransform.ScaleYProperty, anim);
        }

        public static void SwayTransform(TranslateTransform tt, DependencyProperty prop, double from, double to, double periodSec, double delaySec) {
            tt.BeginAnimation(prop, new DoubleAnimation(from, to, new Duration(TimeSpan.FromSeconds(periodSec))) {
                BeginTime = TimeSpan.FromSeconds(delaySec),
                AutoReverse = true,
                RepeatBehavior = RepeatBehavior.Forever,
                EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut }
            });
        }

        public static void RockAngle(RotateTransform rt, double fromDeg, double toDeg, double periodSec, double delaySec) {
            rt.BeginAnimation(RotateTransform.AngleProperty, new DoubleAnimation(fromDeg, toDeg, new Duration(TimeSpan.FromSeconds(periodSec))) {
                BeginTime = TimeSpan.FromSeconds(delaySec),
                AutoReverse = true,
                RepeatBehavior = RepeatBehavior.Forever,
                EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut }
            });
        }

        public static void SpinAngle(RotateTransform rt, double periodSec) {
            rt.BeginAnimation(RotateTransform.AngleProperty, new DoubleAnimation(0, 360, new Duration(TimeSpan.FromSeconds(periodSec))) {
                RepeatBehavior = RepeatBehavior.Forever
            });
        }

        public static void AttachVisibilityLifecycle(FrameworkElement host, Action onShow, Action onHide) {
            bool active = false;
            Action sync = delegate {
                bool shouldRun = host.IsLoaded && host.IsVisible;
                if (shouldRun && !active) {
                    active = true;
                    onShow();
                } else if (!shouldRun && active) {
                    active = false;
                    onHide();
                }
            };
            host.Loaded += delegate { sync(); };
            host.IsVisibleChanged += delegate { sync(); };
            host.Unloaded += delegate { sync(); };
        }

        static double Jitter(int index, int salt) {
            double v = Math.Sin(index * 12.9898 + salt * 78.233) * 43758.5453;
            return v - Math.Floor(v);
        }

        // ================== 夜间：弯月 + 降临星海 + 流星划过 ==================

    }
}
