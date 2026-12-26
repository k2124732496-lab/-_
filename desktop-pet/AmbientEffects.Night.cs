// 夜间星空、月亮与流星。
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

            double[] xs = { 0.065, 0.87 };
            double[] ys = { 0.62, 0.34 };
            double[] sizes = { 1.0, 0.78 };
            double[] alphas = { 0.10, 0.09 };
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

    }
}
