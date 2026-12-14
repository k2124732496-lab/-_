// 日间光束、浮尘与花瓣。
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
