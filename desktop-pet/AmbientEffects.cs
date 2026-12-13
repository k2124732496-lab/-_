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
    static class AmbientEffects {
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

        sealed class Star {
            public double X, Y;
            public double Core, Halo, Streak;
            public double Alpha, Period, Dim;
            public double Fall, ShiftX, Delay, Duration;
            public EasingFunctionBase Landing;
            public double DriftX, DriftY, DriftXPeriod, DriftYPeriod;
            public double GlowPeriod, GlowDim;
            public bool IsNear;
            public Color Tint, HaloTint;
            public Grid Holder, Body, Glow, Cross;
            public TranslateTransform Slide, Float;
            public ScaleTransform EnterScale, CrossScale;
            public RotateTransform CrossSpin;
        }

        static FrameworkElement BuildNightScene() {
            var root = new Grid { IsHitTestVisible = false };

            // 顶部一层冷月天幕柔光
            var veil = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(0, 1) };
            veil.GradientStops.Add(new GradientStop(Color.FromArgb(30, 132, 158, 226), 0));
            veil.GradientStops.Add(new GradientStop(Color.FromArgb(0, 132, 158, 226), 0.58));
            veil.Freeze();
            root.Children.Add(new Rectangle { Fill = veil, IsHitTestVisible = false });

            root.Children.Add(BuildMoon());
            root.Children.Add(BuildJellyfishLayer());
            root.Children.Add(BuildStarField());
            root.Children.Add(BuildMeteorLayer());
            return root;
        }

        // 夜间专属淡影水母：在远景缓慢舒张上浮，呼应小糸侑最喜欢的水母意象。
        static FrameworkElement BuildJellyfishLayer() {
            var layer = new Canvas { IsHitTestVisible = false };

            double[] xs = { 0.16, 0.80 };
            double[] ys = { 0.62, 0.34 };
            double[] sizes = { 1.05, 0.78 };
            double[] alphas = { 0.13, 0.10 };
            Color[] tints = { Theme.ParseColor("#B8CEFC"), Theme.ParseColor("#D0C2FA") };

            var holders = new Grid[2];
            var pulses = new ScaleTransform[2];
            var drifts = new TranslateTransform[2];

            for (int i = 0; i < 2; i++) {
                double sc = sizes[i];
                var jelly = new Grid {
                    Width = 42 * sc,
                    Height = 56 * sc,
                    Opacity = alphas[i],
                    IsHitTestVisible = false,
                    RenderTransformOrigin = new Point(0.5, 0.25)
                };

                var pulse = new ScaleTransform(1, 1);
                var drift = new TranslateTransform();
                var group = new TransformGroup();
                group.Children.Add(pulse);
                group.Children.Add(drift);
                jelly.RenderTransform = group;

                var stroke = Theme.Solid(tints[i]);
                var bell = new Path {
                    Width = 36 * sc,
                    Height = 20 * sc,
                    Stretch = Stretch.Uniform,
                    Data = Geometry.Parse("M4,18 C4,5 32,5 32,18 Q18,22 4,18 Z"),
                    Stroke = stroke,
                    StrokeThickness = 1.4,
                    Fill = Theme.RadialGlow(tints[i], 0.22),
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Top,
                    IsHitTestVisible = false
                };
                jelly.Children.Add(bell);

                var tentacles = new Path {
                    Width = 28 * sc,
                    Height = 32 * sc,
                    Stretch = Stretch.Uniform,
                    Data = Geometry.Parse("M6,2 Q4,12 8,22 M12,3 Q14,15 11,28 M18,3 Q16,15 19,28 M24,2 Q26,12 22,22"),
                    Stroke = stroke,
                    StrokeThickness = 1.1,
                    StrokeStartLineCap = PenLineCap.Round,
                    StrokeEndLineCap = PenLineCap.Round,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Bottom,
                    Margin = new Thickness(0, 14 * sc, 0, 0),
                    IsHitTestVisible = false
                };
                jelly.Children.Add(tentacles);

                holders[i] = jelly;
                pulses[i] = pulse;
                drifts[i] = drift;
                layer.Children.Add(jelly);
            }

            Action layout = delegate {
                double w = layer.ActualWidth, h = layer.ActualHeight;
                if (w <= 1 || h <= 1) return;
                for (int i = 0; i < 2; i++) {
                    Canvas.SetLeft(holders[i], xs[i] * w - holders[i].Width / 2);
                    Canvas.SetTop(holders[i], ys[i] * h - holders[i].Height / 2);
                }
            };

            AttachVisibilityLifecycle(layer, delegate {
                layout();
                for (int i = 0; i < 2; i++) {
                    double pSec = 4.6 + i * 1.1;
                    var sy = new DoubleAnimation(0.91, 1.07, new Duration(TimeSpan.FromSeconds(pSec))) {
                        BeginTime = TimeSpan.FromSeconds(i * 1.2),
                        AutoReverse = true,
                        RepeatBehavior = RepeatBehavior.Forever,
                        EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut }
                    };
                    var sx = new DoubleAnimation(1.04, 0.95, new Duration(TimeSpan.FromSeconds(pSec))) {
                        BeginTime = TimeSpan.FromSeconds(i * 1.2),
                        AutoReverse = true,
                        RepeatBehavior = RepeatBehavior.Forever,
                        EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut }
                    };
                    pulses[i].BeginAnimation(ScaleTransform.ScaleYProperty, sy);
                    pulses[i].BeginAnimation(ScaleTransform.ScaleXProperty, sx);
                    SwayTransform(drifts[i], TranslateTransform.YProperty, 14, -18, 19.0 + i * 4.0, i * 0.8);
                    SwayTransform(drifts[i], TranslateTransform.XProperty, -10, 10, 23.0 + i * 3.5, i * 1.4);
                }
            }, delegate {
                for (int i = 0; i < 2; i++) {
                    pulses[i].BeginAnimation(ScaleTransform.ScaleXProperty, null);
                    pulses[i].BeginAnimation(ScaleTransform.ScaleYProperty, null);
                    drifts[i].BeginAnimation(TranslateTransform.XProperty, null);
                    drifts[i].BeginAnimation(TranslateTransform.YProperty, null);
                }
            });

            layer.SizeChanged += delegate { layout(); };
            return layer;
        }

        static FrameworkElement BuildMoon() {
            var canvas = new Canvas { IsHitTestVisible = false };

            var holder = new Grid { Width = 96, Height = 96, Opacity = 0, IsHitTestVisible = false };
            var slide = new TranslateTransform();
            var rock = new RotateTransform(0);
            var group = new TransformGroup();
            group.Children.Add(rock);
            group.Children.Add(slide);
            holder.RenderTransformOrigin = new Point(0.5, 0.5);
            holder.RenderTransform = group;

            var outerHalo = new Ellipse {
                Width = 96,
                Height = 96,
                Fill = Theme.RadialGlow(Theme.ParseColor("#9CB8F8"), 0.24),
                RenderTransformOrigin = new Point(0.5, 0.5),
                IsHitTestVisible = false
            };
            var haloScale = new ScaleTransform(1, 1);
            outerHalo.RenderTransform = haloScale;
            holder.Children.Add(outerHalo);

            var innerHalo = new Ellipse {
                Width = 54,
                Height = 54,
                Fill = Theme.RadialGlow(Theme.ParseColor("#DCE7FF"), 0.32),
                IsHitTestVisible = false
            };
            holder.Children.Add(innerHalo);

            var crescent = new Path {
                Width = 32,
                Height = 32,
                Stretch = Stretch.Uniform,
                Fill = Theme.Solid(Theme.ParseColor("#EEF3FF")),
                Data = new CombinedGeometry(
                    GeometryCombineMode.Exclude,
                    new EllipseGeometry(new Point(16, 16), 12.5, 12.5),
                    new EllipseGeometry(new Point(22.5, 11.5), 10.8, 10.8)),
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                IsHitTestVisible = false
            };
            holder.Children.Add(crescent);
            canvas.Children.Add(holder);

            bool entered = false;
            Action layout = delegate {
                double w = canvas.ActualWidth;
                if (w <= 1) return;
                Canvas.SetLeft(holder, Math.Max(32, w - 118));
                Canvas.SetTop(holder, 18);
            };

            Action startAmbient = delegate {
                PulseOpacity(outerHalo, 0.68, 1.0, 7.2, 0);
                PulseScale(haloScale, 0.94, 1.08, 7.2, 0.3);
                RockAngle(rock, -2.5, 2.5, 14.0, 0);
            };

            AttachVisibilityLifecycle(canvas, delegate {
                layout();
                if (!entered) {
                    entered = true;
                    var span = new Duration(TimeSpan.FromSeconds(1.8));
                    var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
                    holder.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(0, 0.88, span) {
                        BeginTime = TimeSpan.FromSeconds(0.25),
                        EasingFunction = ease
                    });
                    slide.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(-14, 0, span) {
                        BeginTime = TimeSpan.FromSeconds(0.25),
                        EasingFunction = ease
                    });
                } else {
                    holder.BeginAnimation(UIElement.OpacityProperty, null);
                    slide.BeginAnimation(TranslateTransform.YProperty, null);
                    holder.Opacity = 0.88;
                    slide.Y = 0;
                }
                startAmbient();
            }, delegate {
                outerHalo.BeginAnimation(UIElement.OpacityProperty, null);
                haloScale.BeginAnimation(ScaleTransform.ScaleXProperty, null);
                haloScale.BeginAnimation(ScaleTransform.ScaleYProperty, null);
                rock.BeginAnimation(RotateTransform.AngleProperty, null);
            });

            canvas.SizeChanged += delegate { layout(); };
            return canvas;
        }

        static FrameworkElement BuildStarField() {
            var sky = new Canvas { IsHitTestVisible = false };
            var stars = new List<Star>();

            // 远景微尘（16 颗）
            double[,] dust = {
                { 0.05, 0.07 }, { 0.14, 0.19 }, { 0.22, 0.05 }, { 0.30, 0.30 },
                { 0.37, 0.13 }, { 0.45, 0.25 }, { 0.53, 0.07 }, { 0.61, 0.18 },
                { 0.69, 0.33 }, { 0.77, 0.09 }, { 0.84, 0.24 }, { 0.93, 0.08 },
                { 0.10, 0.44 }, { 0.41, 0.42 }, { 0.66, 0.48 }, { 0.88, 0.39 }
            };
            for (int i = 0; i < dust.GetLength(0); i++) {
                stars.Add(new Star {
                    X = dust[i, 0], Y = dust[i, 1],
                    Core = 1.2 + (i % 3) * 0.25,
                    Alpha = 0.24 + (i % 4) * 0.05,
                    Period = 4.5 + (i % 4) * 0.9,
                    Dim = 0.38,
                    Fall = 24 + (i % 3) * 6 + Jitter(i, 3) * 10,
                    ShiftX = (i % 2 == 0 ? 1 : -1) * (4 + Jitter(i, 9) * 5),
                    Delay = 0.08 + dust[i, 1] * 1.9 + Jitter(i, 1) * 0.55,
                    Duration = 1.1 + Jitter(i, 2) * 0.65,
                    Landing = new QuadraticEase { EasingMode = EasingMode.EaseOut },
                    DriftX = 4 + Jitter(i, 4) * 4,
                    DriftY = 3 + Jitter(i, 5) * 3,
                    DriftXPeriod = 9 + Jitter(i, 6) * 4,
                    DriftYPeriod = 11 + Jitter(i, 7) * 4,
                    GlowPeriod = 0,
                    GlowDim = 1,
                    Tint = Theme.ParseColor("#DCE7FB"),
                    HaloTint = Theme.ParseColor("#DCE7FB")
                });
            }

            // 中景星点（11 颗）
            double[,] mid = {
                { 0.08, 0.14 }, { 0.19, 0.35 }, { 0.27, 0.10 }, { 0.39, 0.20 },
                { 0.49, 0.12 }, { 0.58, 0.29 }, { 0.65, 0.09 }, { 0.74, 0.26 },
                { 0.82, 0.16 }, { 0.91, 0.32 }, { 0.33, 0.49 }
            };
            for (int i = 0; i < mid.GetLength(0); i++) {
                stars.Add(new Star {
                    X = mid[i, 0], Y = mid[i, 1],
                    Core = 1.9 + (i % 2) * 0.45,
                    Halo = 14 + (i % 3) * 3,
                    Alpha = 0.58 + (i % 3) * 0.08,
                    Period = 3.2 + (i % 4) * 0.85,
                    Dim = 0.30,
                    Fall = 36 + (i % 3) * 7 + Jitter(i, 3) * 12,
                    ShiftX = (i % 2 == 0 ? -1 : 1) * (5 + Jitter(i, 9) * 5),
                    Delay = 0.22 + mid[i, 1] * 2.0 + Jitter(i, 1) * 0.55,
                    Duration = 1.35 + Jitter(i, 2) * 0.65,
                    Landing = new CubicEase { EasingMode = EasingMode.EaseOut },
                    DriftX = 6 + Jitter(i, 4) * 5,
                    DriftY = 4 + Jitter(i, 5) * 4,
                    DriftXPeriod = 8 + Jitter(i, 6) * 4.5,
                    DriftYPeriod = 10 + Jitter(i, 7) * 4.5,
                    GlowPeriod = 4.8 + Jitter(i, 8) * 3.0,
                    GlowDim = 0.42,
                    Tint = i % 3 == 0 ? Theme.ParseColor("#F5EAD6") : Theme.ParseColor("#EEF2FD"),
                    HaloTint = Theme.ParseColor("#9FB6EE")
                });
            }

            // 近景亮星（5 颗：色温错落、带十字星芒呼吸）
            double[,] near = {
                { 0.12, 0.24 }, { 0.46, 0.08 }, { 0.68, 0.37 }, { 0.79, 0.11 }, { 0.25, 0.43 }
            };
            for (int i = 0; i < near.GetLength(0); i++) {
                bool warmStar = i % 2 == 1;
                stars.Add(new Star {
                    X = near[i, 0], Y = near[i, 1],
                    Core = 2.8 + (i % 2) * 0.4,
                    Halo = 32 + (i % 2) * 6,
                    Streak = 20 + (i % 2) * 5,
                    Alpha = 0.84 + (i % 2) * 0.05,
                    Period = 3.8 + i * 0.65,
                    Dim = 0.40,
                    IsNear = true,
                    Fall = 48 + (i % 2) * 10 + Jitter(i, 3) * 10,
                    ShiftX = (i % 2 == 0 ? 1 : -1) * (6 + Jitter(i, 9) * 4),
                    Delay = 0.35 + near[i, 1] * 2.0 + Jitter(i, 1) * 0.5,
                    Duration = 1.6 + Jitter(i, 2) * 0.6,
                    Landing = new QuarticEase { EasingMode = EasingMode.EaseOut },
                    DriftX = 8 + Jitter(i, 4) * 4,
                    DriftY = 5 + Jitter(i, 5) * 4,
                    DriftXPeriod = 7.5 + Jitter(i, 6) * 3.5,
                    DriftYPeriod = 9.5 + Jitter(i, 7) * 3.5,
                    GlowPeriod = 5.2 + Jitter(i, 8) * 2.5,
                    GlowDim = 0.46,
                    Tint = warmStar ? Theme.ParseColor("#FFF4DE") : Theme.ParseColor("#F6F8FF"),
                    HaloTint = warmStar ? Theme.ParseColor("#F0CF9C") : Theme.ParseColor("#A8C0F6")
                });
            }

            foreach (var s in stars) BuildStar(s, sky);

            bool entered = false;

            Action layout = delegate {
                double w = sky.ActualWidth, h = sky.ActualHeight;
                if (w <= 1 || h <= 1) return;
                foreach (var s in stars) {
                    Canvas.SetLeft(s.Holder, s.X * w - s.Holder.Width / 2);
                    Canvas.SetTop(s.Holder, s.Y * h - s.Holder.Height / 2);
                }
            };

            Action<Star> clear = delegate(Star s) {
                s.Holder.BeginAnimation(UIElement.OpacityProperty, null);
                s.Body.BeginAnimation(UIElement.OpacityProperty, null);
                s.Glow.BeginAnimation(UIElement.OpacityProperty, null);
                s.Slide.BeginAnimation(TranslateTransform.XProperty, null);
                s.Slide.BeginAnimation(TranslateTransform.YProperty, null);
                s.EnterScale.BeginAnimation(ScaleTransform.ScaleXProperty, null);
                s.EnterScale.BeginAnimation(ScaleTransform.ScaleYProperty, null);
                s.Float.BeginAnimation(TranslateTransform.XProperty, null);
                s.Float.BeginAnimation(TranslateTransform.YProperty, null);
                if (s.CrossScale != null) {
                    s.CrossScale.BeginAnimation(ScaleTransform.ScaleXProperty, null);
                    s.CrossScale.BeginAnimation(ScaleTransform.ScaleYProperty, null);
                }
                if (s.CrossSpin != null) {
                    s.CrossSpin.BeginAnimation(RotateTransform.AngleProperty, null);
                }
            };

            Action<Star, double> settle = delegate(Star s, double at) {
                if (s.Period > 0) PulseOpacity(s.Body, 1.0, s.Dim, s.Period, at);
                SwayTransform(s.Float, TranslateTransform.XProperty, -s.DriftX, s.DriftX, s.DriftXPeriod, at);
                SwayTransform(s.Float, TranslateTransform.YProperty, -s.DriftY, s.DriftY, s.DriftYPeriod, at + s.DriftYPeriod * 0.21);
                if (s.GlowPeriod > 0) PulseOpacity(s.Glow, 1.0, s.GlowDim, s.GlowPeriod, at + s.GlowPeriod * 0.37);
                if (s.IsNear && s.CrossScale != null) {
                    PulseScale(s.CrossScale, 0.78, 1.16, s.Period * 1.15, at + 0.4);
                    RockAngle(s.CrossSpin, -12, 12, s.Period * 2.2, at + 0.2);
                }
            };

            Action startOrResume = delegate {
                layout();
                if (sky.ActualWidth <= 1) return;
                if (!entered) {
                    entered = true;
                    foreach (var s in stars) {
                        clear(s);
                        s.Holder.Opacity = 0;
                        var span = new Duration(TimeSpan.FromSeconds(s.Duration));
                        var begin = TimeSpan.FromSeconds(s.Delay);

                        s.Holder.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(0, s.Alpha, span) {
                            BeginTime = begin,
                            EasingFunction = s.Landing
                        });
                        s.Slide.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(-s.Fall, 0, span) {
                            BeginTime = begin,
                            EasingFunction = s.Landing
                        });
                        s.Slide.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(s.ShiftX, 0, span) {
                            BeginTime = begin,
                            EasingFunction = s.Landing
                        });
                        var pop = new DoubleAnimation(0.55, 1.0, span) {
                            BeginTime = begin,
                            EasingFunction = s.Landing
                        };
                        s.EnterScale.BeginAnimation(ScaleTransform.ScaleXProperty, pop);
                        s.EnterScale.BeginAnimation(ScaleTransform.ScaleYProperty, pop);

                        settle(s, s.Delay + s.Duration * 0.8);
                    }
                } else {
                    foreach (var s in stars) {
                        clear(s);
                        s.Holder.Opacity = s.Alpha;
                        s.Slide.X = 0;
                        s.Slide.Y = 0;
                        s.EnterScale.ScaleX = 1;
                        s.EnterScale.ScaleY = 1;
                        settle(s, 0);
                    }
                }
            };

            AttachVisibilityLifecycle(sky, startOrResume, delegate {
                foreach (var s in stars) {
                    clear(s);
                    s.Holder.Opacity = s.Alpha;
                }
            });

            sky.SizeChanged += delegate {
                layout();
                if (!entered && sky.IsLoaded && sky.IsVisible) startOrResume();
            };

            return sky;
        }

        static void BuildStar(Star s, Canvas sky) {
            double box = Math.Max(Math.Max(s.Core, s.Halo), s.Streak) + 6;
            var holder = new Grid {
                Width = box,
                Height = box,
                IsHitTestVisible = false,
                Opacity = 0,
                RenderTransformOrigin = new Point(0.5, 0.5)
            };
            var slide = new TranslateTransform();
            var enterScale = new ScaleTransform(1, 1);
            var enterGroup = new TransformGroup();
            enterGroup.Children.Add(enterScale);
            enterGroup.Children.Add(slide);
            holder.RenderTransform = enterGroup;

            var body = new Grid { IsHitTestVisible = false };
            var drift = new TranslateTransform();
            body.RenderTransform = drift;
            holder.Children.Add(body);

            var glow = new Grid { IsHitTestVisible = false };
            body.Children.Add(glow);

            if (s.Halo > 0) {
                glow.Children.Add(new Ellipse {
                    Width = s.Halo,
                    Height = s.Halo,
                    Fill = Theme.RadialGlow(s.HaloTint, s.Halo > 20 ? 0.34 : 0.24),
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center,
                    IsHitTestVisible = false
                });
            }

            if (s.Streak > 0) {
                var cross = new Grid {
                    Width = s.Streak,
                    Height = s.Streak,
                    RenderTransformOrigin = new Point(0.5, 0.5),
                    IsHitTestVisible = false
                };
                var crossScale = new ScaleTransform(1, 1);
                var crossSpin = new RotateTransform(0);
                var crossGroup = new TransformGroup();
                crossGroup.Children.Add(crossScale);
                crossGroup.Children.Add(crossSpin);
                cross.RenderTransform = crossGroup;

                cross.Children.Add(new Ellipse {
                    Width = s.Streak,
                    Height = 1.6,
                    Fill = Theme.RadialGlow(s.HaloTint, 0.65),
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center,
                    IsHitTestVisible = false
                });
                cross.Children.Add(new Ellipse {
                    Width = 1.6,
                    Height = s.Streak,
                    Fill = Theme.RadialGlow(s.HaloTint, 0.65),
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center,
                    IsHitTestVisible = false
                });
                glow.Children.Add(cross);
                s.Cross = cross;
                s.CrossScale = crossScale;
                s.CrossSpin = crossSpin;
            }

            body.Children.Add(new Ellipse {
                Width = s.Core,
                Height = s.Core,
                Fill = Theme.Solid(s.Tint),
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                IsHitTestVisible = false
            });

            s.Holder = holder;
            s.Body = body;
            s.Glow = glow;
            s.Slide = slide;
            s.Float = drift;
            s.EnterScale = enterScale;
            sky.Children.Add(holder);
        }

        // 流星图层：定时在夜空上层斜向划过一颗带柔光尾巴的流星，完成后自动销毁节点。
        static FrameworkElement BuildMeteorLayer() {
            var layer = new Canvas { IsHitTestVisible = false };
            var timer = new DispatcherTimer();
            bool running = false;

            Action spawnMeteor = delegate {
                double w = layer.ActualWidth, h = layer.ActualHeight;
                if (w < 120 || h < 120) return;

                double tailLen = 78 + rng.Next(48);
                double angleDeg = 22 + rng.Next(14); // 朝左下角划落
                double rad = angleDeg * Math.PI / 180.0;
                double travel = 170 + rng.Next(120);
                double dx = -Math.Cos(rad) * travel;
                double dy = Math.Sin(rad) * travel;

                double startX = w * (0.35 + rng.NextDouble() * 0.58);
                double startY = h * (0.04 + rng.NextDouble() * 0.24);

                var meteor = new Grid {
                    Width = tailLen + 8,
                    Height = 8,
                    Opacity = 0,
                    IsHitTestVisible = false,
                    RenderTransformOrigin = new Point(0, 0.5)
                };

                var tailGrad = new LinearGradientBrush { StartPoint = new Point(0, 0.5), EndPoint = new Point(1, 0.5) };
                tailGrad.GradientStops.Add(new GradientStop(Color.FromArgb(245, 255, 255, 255), 0));
                tailGrad.GradientStops.Add(new GradientStop(Color.FromArgb(145, 224, 236, 255), 0.25));
                tailGrad.GradientStops.Add(new GradientStop(Color.FromArgb(0, 224, 236, 255), 1));
                tailGrad.Freeze();

                meteor.Children.Add(new Rectangle {
                    Width = tailLen,
                    Height = 1.6,
                    Fill = tailGrad,
                    HorizontalAlignment = HorizontalAlignment.Right,
                    VerticalAlignment = VerticalAlignment.Center,
                    Margin = new Thickness(4, 0, 0, 0),
                    IsHitTestVisible = false
                });
                meteor.Children.Add(new Ellipse {
                    Width = 5,
                    Height = 5,
                    Fill = Theme.RadialGlow(Theme.ParseColor("#FFFFFF"), 0.95),
                    HorizontalAlignment = HorizontalAlignment.Left,
                    VerticalAlignment = VerticalAlignment.Center,
                    IsHitTestVisible = false
                });

                var move = new TranslateTransform();
                var group = new TransformGroup();
                group.Children.Add(new RotateTransform(-angleDeg));
                group.Children.Add(move);
                meteor.RenderTransform = group;

                Canvas.SetLeft(meteor, startX);
                Canvas.SetTop(meteor, startY);
                layer.Children.Add(meteor);

                double durSec = 0.88 + rng.NextDouble() * 0.36;
                var moveEase = new QuadraticEase { EasingMode = EasingMode.EaseIn };
                move.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(0, dx, new Duration(TimeSpan.FromSeconds(durSec))) {
                    EasingFunction = moveEase
                });
                move.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(0, dy, new Duration(TimeSpan.FromSeconds(durSec))) {
                    EasingFunction = moveEase
                });

                var op = new DoubleAnimationUsingKeyFrames();
                op.KeyFrames.Add(new LinearDoubleKeyFrame(0, KeyTime.FromPercent(0)));
                op.KeyFrames.Add(new LinearDoubleKeyFrame(0.88, KeyTime.FromPercent(0.20)));
                op.KeyFrames.Add(new LinearDoubleKeyFrame(0.82, KeyTime.FromPercent(0.65)));
                op.KeyFrames.Add(new LinearDoubleKeyFrame(0, KeyTime.FromPercent(1.0)));
                op.Duration = new Duration(TimeSpan.FromSeconds(durSec));
                op.Completed += delegate {
                    meteor.BeginAnimation(UIElement.OpacityProperty, null);
                    move.BeginAnimation(TranslateTransform.XProperty, null);
                    move.BeginAnimation(TranslateTransform.YProperty, null);
                    layer.Children.Remove(meteor);
                };
                meteor.BeginAnimation(UIElement.OpacityProperty, op);
            };

            timer.Tick += delegate {
                timer.Stop();
                if (!running) return;
                spawnMeteor();
                timer.Interval = TimeSpan.FromSeconds(6.5 + rng.NextDouble() * 7.0);
                timer.Start();
            };

            AttachVisibilityLifecycle(layer, delegate {
                running = true;
                timer.Stop();
                timer.Interval = TimeSpan.FromSeconds(3.2 + rng.NextDouble() * 1.5);
                timer.Start();
            }, delegate {
                running = false;
                timer.Stop();
                layer.Children.Clear();
            });

            return layer;
        }

        // ================== 日间：暖阳源头 + 树影光柱 + 上升金尘 + 飘瓣 ==================

        sealed class ShaftInfo {
            public Rectangle Shape;
            public TranslateTransform Shift;
            public RotateTransform Tilt;
            public ScaleTransform Stretch;
            public double BaseAngle;
            public double BaseAlpha;
        }

        sealed class Mote {
            public double X, Y;
            public double Core, Halo, Alpha;
            public double Period, Dim, Rise, Sway, Drift;
            public double Delay, Duration;
            public EasingFunctionBase Landing;
            public double GlowPeriod, GlowDim;
            public Color Tint, HaloTint;
            public Grid Holder, Body, Glow;
            public TranslateTransform Slide, Float;
        }

        static FrameworkElement BuildDayScene() {
            var root = new Grid { IsHitTestVisible = false };

            // 底部书桌暖晕
            Color groundColor = Theme.ParseColor("#E8B48A");
            var ground = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(0, 1) };
            ground.GradientStops.Add(new GradientStop(Color.FromArgb(0, groundColor.R, groundColor.G, groundColor.B), 0.40));
            ground.GradientStops.Add(new GradientStop(Color.FromArgb(52, groundColor.R, groundColor.G, groundColor.B), 1));
            ground.Freeze();
            var groundRect = new Rectangle { Fill = ground, IsHitTestVisible = false };
            root.Children.Add(groundRect);

            // 右上角暖阳源头双层光晕
            var sunCanvas = new Canvas { IsHitTestVisible = false };
            var sunScale = new ScaleTransform(1, 1);
            var sunOuter = new Ellipse {
                Width = 340,
                Height = 340,
                Fill = Theme.RadialGlow(Theme.ParseColor("#F5B885"), 0.34),
                RenderTransformOrigin = new Point(0.5, 0.5),
                RenderTransform = sunScale,
                IsHitTestVisible = false
            };
            Canvas.SetRight(sunOuter, -110);
            Canvas.SetTop(sunOuter, -135);
            sunCanvas.Children.Add(sunOuter);

            var sunCore = new Ellipse {
                Width = 190,
                Height = 190,
                Fill = Theme.RadialGlow(Theme.ParseColor("#FFE8C2"), 0.44),
                IsHitTestVisible = false
            };
            Canvas.SetRight(sunCore, -50);
            Canvas.SetTop(sunCore, -70);
            sunCanvas.Children.Add(sunCore);
            root.Children.Add(sunCanvas);

            // 5 道错落丁达尔光柱
            var beams = new Canvas { IsHitTestVisible = false };
            Color warm = Theme.ParseColor("#FFD6A8");
            Color pale = Theme.ParseColor("#FFE5C4");
            var shafts = new List<ShaftInfo> {
                Shaft(820, 72, 290, 150, -34, warm, 0.48),
                Shaft(760, 48, 200, 196, -47, pale, 0.38),
                Shaft(700, 38, 276, 56, -21, warm, 0.34),
                Shaft(640, 26, 232, 114, -28, pale, 0.28),
                Shaft(680, 56, 150, 238, -53, warm, 0.26)
            };
            foreach (var shaft in shafts) beams.Children.Add(shaft.Shape);
            root.Children.Add(beams);

            bool lit = false;

            Action clear = delegate {
                sunOuter.BeginAnimation(UIElement.OpacityProperty, null);
                sunScale.BeginAnimation(ScaleTransform.ScaleXProperty, null);
                sunScale.BeginAnimation(ScaleTransform.ScaleYProperty, null);
                sunCore.BeginAnimation(UIElement.OpacityProperty, null);
                groundRect.BeginAnimation(UIElement.OpacityProperty, null);
                foreach (var shaft in shafts) {
                    shaft.Shape.BeginAnimation(UIElement.OpacityProperty, null);
                    shaft.Shift.BeginAnimation(TranslateTransform.XProperty, null);
                    shaft.Tilt.BeginAnimation(RotateTransform.AngleProperty, null);
                    shaft.Stretch.BeginAnimation(ScaleTransform.ScaleXProperty, null);
                }
            };

            Action<double> settle = delegate(double at) {
                PulseOpacity(groundRect, 1.0, 0.72, 11.0, at + 0.2);
                PulseOpacity(sunOuter, 1.0, 0.74, 8.5, at);
                PulseScale(sunScale, 0.94, 1.08, 8.5, at);
                PulseOpacity(sunCore, 1.0, 0.78, 6.2, at + 0.4);

                for (int i = 0; i < shafts.Count; i++) {
                    var s = shafts[i];
                    double delay = at + i * 0.45;
                    PulseOpacity(s.Shape, 1.0, 0.56 + (i % 3) * 0.06, 5.8 + i * 1.1, delay);
                    SwayTransform(s.Shift, TranslateTransform.XProperty, -10 - i * 2, 10 + i * 2, 11.0 + i * 1.8, delay);
                    RockAngle(s.Tilt, s.BaseAngle - 1.5, s.BaseAngle + 1.5, 9.5 + i * 1.4, delay + 0.3);
                }
            };

            AttachVisibilityLifecycle(root, delegate {
                if (!lit) {
                    lit = true;
                    clear();
                    for (int i = 0; i < shafts.Count; i++) {
                        var s = shafts[i];
                        double begin = 0.10 + i * 0.16;
                        var span = new Duration(TimeSpan.FromSeconds(1.45 + i * 0.15));
                        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };

                        s.Shape.Opacity = 0;
                        s.Stretch.ScaleX = 0.65;

                        s.Shape.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(0, 1.0, span) {
                            BeginTime = TimeSpan.FromSeconds(begin),
                            EasingFunction = ease
                        });
                        s.Stretch.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(0.65, 1.0, span) {
                            BeginTime = TimeSpan.FromSeconds(begin),
                            EasingFunction = ease
                        });
                    }
                    settle(2.2);
                } else {
                    clear();
                    foreach (var s in shafts) {
                        s.Shape.Opacity = 1;
                        s.Stretch.ScaleX = 1;
                        s.Tilt.Angle = s.BaseAngle;
                        s.Shift.X = 0;
                    }
                    settle(0);
                }
            }, delegate {
                clear();
            });

            root.Children.Add(BuildDayMotes());
            root.Children.Add(BuildPetalLayer());
            return root;
        }

        static ShaftInfo Shaft(double length, double width, double fromRight, double centerY, double angle, Color color, double strength) {
            Color body = Color.FromArgb((byte)Math.Round(255 * strength), color.R, color.G, color.B);
            Color clear = Color.FromArgb(0, color.R, color.G, color.B);

            var across = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(0, 1) };
            across.GradientStops.Add(new GradientStop(clear, 0));
            across.GradientStops.Add(new GradientStop(body, 0.34));
            across.GradientStops.Add(new GradientStop(body, 0.66));
            across.GradientStops.Add(new GradientStop(clear, 1));
            across.Freeze();

            var along = new LinearGradientBrush { StartPoint = new Point(1, 0), EndPoint = new Point(0, 0) };
            along.GradientStops.Add(new GradientStop(Color.FromArgb(255, 255, 255, 255), 0));
            along.GradientStops.Add(new GradientStop(Color.FromArgb(255, 255, 255, 255), 0.30));
            along.GradientStops.Add(new GradientStop(Color.FromArgb(0, 255, 255, 255), 1));
            along.Freeze();

            var stretch = new ScaleTransform(1, 1);
            var shift = new TranslateTransform();
            var tilt = new RotateTransform(angle);
            var transform = new TransformGroup();
            transform.Children.Add(stretch);
            transform.Children.Add(shift);
            transform.Children.Add(tilt);

            var shaft = new Rectangle {
                Width = length,
                Height = width,
                Fill = across,
                OpacityMask = along,
                RenderTransform = transform,
                RenderTransformOrigin = new Point(1.0, 0.5),
                IsHitTestVisible = false
            };
            Canvas.SetRight(shaft, fromRight - length / 2);
            Canvas.SetTop(shaft, centerY - width / 2);
            return new ShaftInfo {
                Shape = shaft,
                Shift = shift,
                Tilt = tilt,
                Stretch = stretch,
                BaseAngle = angle,
                BaseAlpha = strength
            };
        }

        // 20 粒持续循环上升的暖金浮尘
        static FrameworkElement BuildDayMotes() {
            var field = new Canvas { IsHitTestVisible = false };
            var motes = new List<Mote>();

            double[,] spots = {
                { 0.12, 0.12 }, { 0.22, 0.28 }, { 0.30, 0.08 }, { 0.38, 0.36 }, { 0.46, 0.18 },
                { 0.54, 0.42 }, { 0.62, 0.11 }, { 0.70, 0.30 }, { 0.78, 0.15 }, { 0.86, 0.28 },
                { 0.92, 0.10 }, { 0.18, 0.46 }, { 0.49, 0.52 }, { 0.66, 0.47 }, { 0.82, 0.44 },
                { 0.34, 0.22 }, { 0.59, 0.24 }, { 0.74, 0.06 }, { 0.89, 0.38 }, { 0.25, 0.38 }
            };
            for (int i = 0; i < spots.GetLength(0); i++) {
                bool big = i % 3 == 0;
                motes.Add(new Mote {
                    X = spots[i, 0],
                    Y = spots[i, 1],
                    Core = big ? 2.8 + (i % 2) * 0.4 : 1.7 + (i % 3) * 0.25,
                    Halo = big ? 20 + (i % 2) * 4 : 10,
                    Alpha = big ? 0.78 + (i % 2) * 0.08 : 0.48 + (i % 4) * 0.06,
                    Period = 4.5 + (i % 4) * 1.1,
                    Dim = 0.45,
                    Rise = 34 + (i % 4) * 9,
                    Sway = 10 + (i % 4) * 3,
                    Drift = 8.0 + (i % 5) * 1.4,
                    Delay = 0.12 + spots[i, 1] * 1.6 + Jitter(i, 11) * 0.5,
                    Duration = 1.2 + Jitter(i, 12) * 0.7,
                    Landing = new CubicEase { EasingMode = EasingMode.EaseOut },
                    GlowPeriod = big ? 5.8 + Jitter(i, 13) * 3.0 : 0,
                    GlowDim = 0.52,
                    Tint = Theme.ParseColor("#E6A05E"),
                    HaloTint = Theme.ParseColor("#F4C490")
                });
            }

            foreach (var m in motes) BuildMote(m, field);

            bool entered = false;

            Action layout = delegate {
                double w = field.ActualWidth, h = field.ActualHeight;
                if (w <= 1 || h <= 1) return;
                foreach (var m in motes) {
                    Canvas.SetLeft(m.Holder, m.X * w - m.Holder.Width / 2);
                    Canvas.SetTop(m.Holder, m.Y * h - m.Holder.Height / 2);
                }
            };

            Action<Mote> clear = delegate(Mote m) {
                m.Holder.BeginAnimation(UIElement.OpacityProperty, null);
                m.Body.BeginAnimation(UIElement.OpacityProperty, null);
                m.Glow.BeginAnimation(UIElement.OpacityProperty, null);
                m.Slide.BeginAnimation(TranslateTransform.YProperty, null);
                m.Float.BeginAnimation(TranslateTransform.XProperty, null);
                m.Float.BeginAnimation(TranslateTransform.YProperty, null);
            };

            Action<Mote, double> settle = delegate(Mote m, double at) {
                var riseAnim = new DoubleAnimation(m.Rise * 0.35, -m.Rise * 0.65, new Duration(TimeSpan.FromSeconds(m.Drift))) {
                    BeginTime = TimeSpan.FromSeconds(at),
                    RepeatBehavior = RepeatBehavior.Forever
                };
                m.Float.BeginAnimation(TranslateTransform.YProperty, riseAnim);

                SwayTransform(m.Float, TranslateTransform.XProperty, -m.Sway, m.Sway, m.Drift * 0.85, at + m.Drift * 0.18);

                // 每次上升周期从下方淡入、经过光区渐亮、到达顶部柔和淡出，形成无接缝循环金尘。
                var bodyCycle = new DoubleAnimationUsingKeyFrames {
                    BeginTime = TimeSpan.FromSeconds(at),
                    Duration = new Duration(TimeSpan.FromSeconds(m.Drift)),
                    RepeatBehavior = RepeatBehavior.Forever
                };
                bodyCycle.KeyFrames.Add(new LinearDoubleKeyFrame(0.05, KeyTime.FromPercent(0)));
                bodyCycle.KeyFrames.Add(new LinearDoubleKeyFrame(1.0, KeyTime.FromPercent(0.28)));
                bodyCycle.KeyFrames.Add(new LinearDoubleKeyFrame(0.85, KeyTime.FromPercent(0.72)));
                bodyCycle.KeyFrames.Add(new LinearDoubleKeyFrame(0.05, KeyTime.FromPercent(1.0)));
                m.Body.BeginAnimation(UIElement.OpacityProperty, bodyCycle);

                if (m.GlowPeriod > 0) PulseOpacity(m.Glow, 1.0, m.GlowDim, m.GlowPeriod, at + 0.3);
            };

            Action startOrResume = delegate {
                layout();
                if (field.ActualWidth <= 1) return;
                if (!entered) {
                    entered = true;
                    foreach (var m in motes) {
                        clear(m);
                        m.Holder.Opacity = 0;
                        var span = new Duration(TimeSpan.FromSeconds(m.Duration));
                        var begin = TimeSpan.FromSeconds(m.Delay);
                        m.Holder.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(0, m.Alpha, span) {
                            BeginTime = begin,
                            EasingFunction = m.Landing
                        });
                        m.Slide.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(18, 0, span) {
                            BeginTime = begin,
                            EasingFunction = m.Landing
                        });
                        settle(m, m.Delay + m.Duration * 0.5);
                    }
                } else {
                    foreach (var m in motes) {
                        clear(m);
                        m.Holder.Opacity = m.Alpha;
                        m.Slide.Y = 0;
                        settle(m, 0);
                    }
                }
            };

            AttachVisibilityLifecycle(field, startOrResume, delegate {
                foreach (var m in motes) {
                    clear(m);
                    m.Holder.Opacity = m.Alpha;
                }
            });

            field.SizeChanged += delegate {
                layout();
                if (!entered && field.IsLoaded && field.IsVisible) startOrResume();
            };

            return field;
        }

        static void BuildMote(Mote m, Canvas field) {
            double box = Math.Max(m.Core, m.Halo) + 2;
            var holder = new Grid { Width = box, Height = box, IsHitTestVisible = false, Opacity = 0 };
            var slide = new TranslateTransform();
            holder.RenderTransform = slide;

            var body = new Grid { IsHitTestVisible = false };
            var drift = new TranslateTransform();
            body.RenderTransform = drift;
            holder.Children.Add(body);

            var glow = new Grid { IsHitTestVisible = false };
            body.Children.Add(glow);

            if (m.Halo > 0) {
                glow.Children.Add(new Ellipse {
                    Width = m.Halo,
                    Height = m.Halo,
                    Fill = Theme.RadialGlow(m.HaloTint, m.Halo > 12 ? 0.30 : 0.22),
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center,
                    IsHitTestVisible = false
                });
            }

            body.Children.Add(new Ellipse {
                Width = m.Core * 2.4,
                Height = m.Core * 2.4,
                Fill = Theme.RadialGlow(m.Tint, 0.68),
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                IsHitTestVisible = false
            });

            m.Holder = holder;
            m.Body = body;
            m.Glow = glow;
            m.Slide = slide;
            m.Float = drift;
            field.Children.Add(holder);
        }

        // 日间微风飘瓣层：偶发释放 1-2 片半透明暖杏/浅樱花瓣随阳光斜角缓缓飘落，结束后自动清理。
        static FrameworkElement BuildPetalLayer() {
            var layer = new Canvas { IsHitTestVisible = false };
            var timer = new DispatcherTimer();
            bool running = false;

            Action spawnPetal = delegate {
                double w = layer.ActualWidth, h = layer.ActualHeight;
                if (w < 120 || h < 120) return;

                double size = 9 + rng.Next(5);
                Color pColor1, pColor2;
                switch (Theme.CurrentOutfit) {
                    case "white":
                        pColor1 = Theme.ParseColor("#FFFFFF");
                        pColor2 = Theme.ParseColor("#D8EAD9");
                        break;
                    case "navy":
                        pColor1 = Theme.ParseColor("#DAE7FA");
                        pColor2 = Theme.ParseColor("#F5EFE6");
                        break;
                    case "star":
                        pColor1 = Theme.ParseColor("#E4D8F8");
                        pColor2 = Theme.ParseColor("#F4E4F8");
                        break;
                    default:
                        pColor1 = Theme.ParseColor("#F6C5A8");
                        pColor2 = Theme.ParseColor("#F8D8C4");
                        break;
                }
                var petal = new Path {
                    Width = size,
                    Height = size * 0.72,
                    Stretch = Stretch.Uniform,
                    Data = Geometry.Parse("M1,6 C4,1 11,1 14,5 C11,10 4,10 1,6 Z"),
                    Fill = Theme.Solid(rng.Next(2) == 0 ? pColor1 : pColor2),
                    Opacity = 0,
                    IsHitTestVisible = false,
                    RenderTransformOrigin = new Point(0.5, 0.5)
                };

                var spin = new RotateTransform(rng.Next(360));
                var move = new TranslateTransform();
                var group = new TransformGroup();
                group.Children.Add(spin);
                group.Children.Add(move);
                petal.RenderTransform = group;

                double startX = w * (0.45 + rng.NextDouble() * 0.50);
                double startY = -12;
                Canvas.SetLeft(petal, startX);
                Canvas.SetTop(petal, startY);
                layer.Children.Add(petal);

                double durSec = 4.8 + rng.NextDouble() * 2.0;
                double fallY = h * (0.48 + rng.NextDouble() * 0.34);
                double driftX = -(90 + rng.Next(110));

                move.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(0, fallY, new Duration(TimeSpan.FromSeconds(durSec))) {
                    EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut }
                });
                move.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(0, driftX, new Duration(TimeSpan.FromSeconds(durSec))) {
                    EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut }
                });
                spin.BeginAnimation(RotateTransform.AngleProperty, new DoubleAnimation(spin.Angle, spin.Angle + (rng.Next(2) == 0 ? 150 : -150), new Duration(TimeSpan.FromSeconds(durSec))));

                var op = new DoubleAnimationUsingKeyFrames {
                    Duration = new Duration(TimeSpan.FromSeconds(durSec))
                };
                op.KeyFrames.Add(new LinearDoubleKeyFrame(0, KeyTime.FromPercent(0)));
                op.KeyFrames.Add(new LinearDoubleKeyFrame(0.52, KeyTime.FromPercent(0.18)));
                op.KeyFrames.Add(new LinearDoubleKeyFrame(0.45, KeyTime.FromPercent(0.74)));
                op.KeyFrames.Add(new LinearDoubleKeyFrame(0, KeyTime.FromPercent(1.0)));
                op.Completed += delegate {
                    petal.BeginAnimation(UIElement.OpacityProperty, null);
                    move.BeginAnimation(TranslateTransform.XProperty, null);
                    move.BeginAnimation(TranslateTransform.YProperty, null);
                    spin.BeginAnimation(RotateTransform.AngleProperty, null);
                    layer.Children.Remove(petal);
                };
                petal.BeginAnimation(UIElement.OpacityProperty, op);
            };

            timer.Tick += delegate {
                timer.Stop();
                if (!running) return;
                spawnPetal();
                if (rng.Next(3) == 0) spawnPetal();
                timer.Interval = TimeSpan.FromSeconds(7.0 + rng.NextDouble() * 7.0);
                timer.Start();
            };

            AttachVisibilityLifecycle(layer, delegate {
                running = true;
                timer.Stop();
                timer.Interval = TimeSpan.FromSeconds(2.8 + rng.NextDouble() * 1.5);
                timer.Start();
            }, delegate {
                running = false;
                timer.Stop();
                layer.Children.Clear();
            });

            return layer;
        }
    }
}
