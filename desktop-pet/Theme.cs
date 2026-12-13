// 集中管理暖杏书笺配色、随换装联动的主题画刷、矢量图标与全局 WPF 控件模板。
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using System.Windows.Shell;
using System.Windows.Threading;

namespace Xiaosiyou {
    static class Theme {
        public static readonly SolidColorBrush Paper = MakeBrush("#FAF6F0");
        public static readonly SolidColorBrush Sidebar = MakeBrush("#F3ECE2");
        public static readonly SolidColorBrush Surface = MakeBrush("#FFFFFF");
        public static readonly SolidColorBrush CodeBg = MakeBrush("#F4EFE6");
        public static readonly SolidColorBrush Border = MakeBrush("#E6DDD0");
        public static readonly SolidColorBrush BorderStrong = MakeBrush("#D2C5B4");
        public static readonly SolidColorBrush Ink = MakeBrush("#2E2623");
        public static readonly SolidColorBrush Muted = MakeBrush("#6E615B");
        public static readonly SolidColorBrush Hover = MakeBrush("#EAE0D3");
        public static readonly SolidColorBrush Danger = MakeBrush("#C43E32");
        public static readonly SolidColorBrush DangerSoft = MakeBrush("#FCEEEB");

        public static readonly SolidColorBrush Accent = MakeBrush("#C85A40");
        public static readonly SolidColorBrush AccentHover = MakeBrush("#B54E35");
        public static readonly SolidColorBrush AccentPressed = MakeBrush("#9E422C");
        public static readonly SolidColorBrush AccentSoft = MakeBrush("#FCEBE5");
        public static readonly SolidColorBrush AccentSoftBorder = MakeBrush("#F2CEC2");
        public static readonly SolidColorBrush AccentInk = MakeBrush("#9E422C");

        // 选项栏（右键菜单 / 设置与记录下拉）专用底色，比纯白更贴近书笺纸面。
        public static readonly SolidColorBrush Menu = MakeBrush("#FFFCF7");
        public static readonly SolidColorBrush MenuBorder = MakeBrush("#DCCFBD");
        public static readonly SolidColorBrush DangerPressed = MakeBrush("#F7DCD6");

        public static readonly FontFamily UiFont = new FontFamily("Microsoft YaHei UI");
        public static readonly FontFamily MonoFont = new FontFamily("Consolas, Microsoft YaHei UI");

        public static ImageSource AvatarHead { get; private set; }
        public static ImageSource AvatarFull { get; private set; }
        public static string CurrentOutfit { get; private set; }
        public static event Action OutfitChanged;

        static readonly Dictionary<string, ImageSource> gestureThumbs = new Dictionary<string, ImageSource>();

        public static void SetGestureThumbnails(Dictionary<string, ImageSource> thumbs) {
            gestureThumbs.Clear();
            if (thumbs != null) {
                foreach (var pair in thumbs) gestureThumbs[pair.Key] = pair.Value;
            }
        }

        public static ImageSource GestureThumb(string name) {
            ImageSource source;
            if (name != null && gestureThumbs.TryGetValue(name, out source)) return source;
            return AvatarFull;
        }

        public static string ModeSetting { get; private set; }
        public static bool IsNight { get; private set; }
        public static event Action ThemeChanged;

        static bool initialized;
        static DispatcherTimer autoThemeTimer;
        static Brush dayGrainBrush;
        static Brush nightGrainBrush;

        static Theme() {
            CurrentOutfit = "original";
            ModeSetting = "auto";
        }

        static SolidColorBrush MakeBrush(string hex) {
            return new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
        }

        public static Color ParseColor(string hex) {
            return (Color)ColorConverter.ConvertFromString(hex);
        }

        public static void Initialize(Application app) {
            Initialize(app, "auto");
        }

        public static void Initialize(Application app, string savedMode) {
            if (initialized || app == null) return;
            initialized = true;

            string forced = Environment.GetEnvironmentVariable("XIAOSIYOU_THEME");
            if (!String.IsNullOrWhiteSpace(forced)) {
                ModeSetting = NormalizeMode(forced);
            } else {
                ModeSetting = NormalizeMode(savedMode);
            }

            ApplyPalette(ResolveNight(ModeSetting));
            ApplyAccent(CurrentOutfit);
            RefreshResources(app);

            var dict = (ResourceDictionary)XamlReader.Parse(ResourceXaml);
            app.Resources.MergedDictionaries.Add(dict);

            autoThemeTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(60) };
            autoThemeTimer.Tick += delegate {
                if (ModeSetting == "auto") {
                    bool night = ResolveNight("auto");
                    if (night != IsNight) ApplyMode("auto");
                }
            };
            autoThemeTimer.Start();
        }

        static string NormalizeMode(string value) {
            if (String.IsNullOrWhiteSpace(value)) return "auto";
            string v = value.Trim().ToLowerInvariant();
            if (v == "night" || v == "dark" || v == "夜间") return "night";
            if (v == "day" || v == "light" || v == "日间") return "day";
            return "auto";
        }

        // 6:00–17:59 视为日间，其余为夜间。
        static bool ResolveNight(string mode) {
            if (mode == "night") return true;
            if (mode == "day") return false;
            var now = DateTime.Now;
            return now.Hour < 6 || now.Hour >= 18;
        }

        public static void ApplyMode(string mode) {
            ModeSetting = NormalizeMode(mode);
            ApplyPalette(ResolveNight(ModeSetting));
            ApplyAccent(CurrentOutfit);
            if (initialized && Application.Current != null) RefreshResources(Application.Current);
            if (ThemeChanged != null) ThemeChanged();
            if (OutfitChanged != null) OutfitChanged();
        }

        public static string CycleMode() {
            string next = ModeSetting == "auto" ? "day" : ModeSetting == "day" ? "night" : "auto";
            ApplyMode(next);
            return next;
        }

        // 画刷实例保持不变，只改颜色，所有已经引用它们的地方自动跟随。
        static void ApplyPalette(bool night) {
            IsNight = night;
            if (night) {
                Paper.Color = ParseColor("#1F1C1B");
                Sidebar.Color = ParseColor("#262221");
                Surface.Color = ParseColor("#2E2927");
                CodeBg.Color = ParseColor("#282422");
                Border.Color = ParseColor("#3B3532");
                BorderStrong.Color = ParseColor("#4C443F");
                Ink.Color = ParseColor("#EFE8E0");
                Muted.Color = ParseColor("#A99E94");
                Hover.Color = ParseColor("#38322E");
                Danger.Color = ParseColor("#E07366");
                DangerSoft.Color = ParseColor("#3B2523");
                DangerPressed.Color = ParseColor("#4A2E2B");
                Menu.Color = ParseColor("#2B2624");
                MenuBorder.Color = ParseColor("#4A423D");
            } else {
                Paper.Color = ParseColor("#FAF6F0");
                Sidebar.Color = ParseColor("#F3ECE2");
                Surface.Color = ParseColor("#FFFFFF");
                CodeBg.Color = ParseColor("#F4EFE6");
                Border.Color = ParseColor("#E6DDD0");
                BorderStrong.Color = ParseColor("#D2C5B4");
                Ink.Color = ParseColor("#2E2623");
                Muted.Color = ParseColor("#6E615B");
                Hover.Color = ParseColor("#EAE0D3");
                Danger.Color = ParseColor("#C43E32");
                DangerSoft.Color = ParseColor("#FCEEEB");
                DangerPressed.Color = ParseColor("#F7DCD6");
                Menu.Color = ParseColor("#FFFCF7");
                MenuBorder.Color = ParseColor("#DCCFBD");
            }
        }

        // 强调色随换装联动；夜间改用更亮的一档，保证在深色纸面上仍然醒目。
        static void ApplyAccent(string outfit) {
            if (IsNight) {
                switch (outfit) {
                    case "white":
                        Accent.Color = ParseColor("#5C8F6E");
                        AccentHover.Color = ParseColor("#4E7E5F");
                        AccentPressed.Color = ParseColor("#426C51");
                        AccentSoft.Color = ParseColor("#20302A");
                        AccentSoftBorder.Color = ParseColor("#355244");
                        AccentInk.Color = ParseColor("#A9D6BC");
                        break;
                    case "navy":
                        Accent.Color = ParseColor("#4A72AD");
                        AccentHover.Color = ParseColor("#3F6399");
                        AccentPressed.Color = ParseColor("#355584");
                        AccentSoft.Color = ParseColor("#1F2B3B");
                        AccentSoftBorder.Color = ParseColor("#34495F");
                        AccentInk.Color = ParseColor("#A9C6EC");
                        break;
                    case "star":
                        Accent.Color = ParseColor("#7D5BB5");
                        AccentHover.Color = ParseColor("#6E4EA3");
                        AccentPressed.Color = ParseColor("#5F4390");
                        AccentSoft.Color = ParseColor("#2A2440");
                        AccentSoftBorder.Color = ParseColor("#463B63");
                        AccentInk.Color = ParseColor("#C6B2EE");
                        break;
                    default:
                        Accent.Color = ParseColor("#D0623F");
                        AccentHover.Color = ParseColor("#C25534");
                        AccentPressed.Color = ParseColor("#B04A2C");
                        AccentSoft.Color = ParseColor("#3A2620");
                        AccentSoftBorder.Color = ParseColor("#5E3B30");
                        AccentInk.Color = ParseColor("#F3B4A2");
                        break;
                }
                return;
            }

            switch (outfit) {
                case "white":
                    Accent.Color = ParseColor("#4A7859");
                    AccentHover.Color = ParseColor("#3E684C");
                    AccentPressed.Color = ParseColor("#33573F");
                    AccentSoft.Color = ParseColor("#E8F2EB");
                    AccentSoftBorder.Color = ParseColor("#C6DFCE");
                    AccentInk.Color = ParseColor("#355C42");
                    break;
                case "navy":
                    Accent.Color = ParseColor("#34588C");
                    AccentHover.Color = ParseColor("#2B4A78");
                    AccentPressed.Color = ParseColor("#223C63");
                    AccentSoft.Color = ParseColor("#E7EEF8");
                    AccentSoftBorder.Color = ParseColor("#C4D5EC");
                    AccentInk.Color = ParseColor("#26436E");
                    break;
                case "star":
                    Accent.Color = ParseColor("#684C96");
                    AccentHover.Color = ParseColor("#593F82");
                    AccentPressed.Color = ParseColor("#4A336E");
                    AccentSoft.Color = ParseColor("#EFEAF8");
                    AccentSoftBorder.Color = ParseColor("#D4C7EC");
                    AccentInk.Color = ParseColor("#4F3778");
                    break;
                default:
                    Accent.Color = ParseColor("#C85A40");
                    AccentHover.Color = ParseColor("#B54E35");
                    AccentPressed.Color = ParseColor("#9E422C");
                    AccentSoft.Color = ParseColor("#FCEBE5");
                    AccentSoftBorder.Color = ParseColor("#F2CEC2");
                    AccentInk.Color = ParseColor("#9E422C");
                    break;
            }
        }

        // XAML 里用 DynamicResource 取这些画刷，换装或换风格后需要重新克隆一份。
        static void RefreshResources(Application app) {
            var res = app.Resources;
            res["PaperBrush"] = Paper.Clone();
            res["SidebarBrush"] = Sidebar.Clone();
            res["SurfaceBrush"] = Surface.Clone();
            res["CodeBgBrush"] = CodeBg.Clone();
            res["BorderBrush"] = Border.Clone();
            res["BorderStrongBrush"] = BorderStrong.Clone();
            res["InkBrush"] = Ink.Clone();
            res["MutedBrush"] = Muted.Clone();
            res["HoverBrush"] = Hover.Clone();
            res["DangerBrush"] = Danger.Clone();
            res["DangerSoftBrush"] = DangerSoft.Clone();
            res["DangerPressedBrush"] = DangerPressed.Clone();
            res["MenuBrush"] = Menu.Clone();
            res["MenuBorderBrush"] = MenuBorder.Clone();

            res["AccentBrush"] = Accent.Clone();
            res["AccentHoverBrush"] = AccentHover.Clone();
            res["AccentPressedBrush"] = AccentPressed.Clone();
            res["AccentSoftBrush"] = AccentSoft.Clone();
            res["AccentSoftBorderBrush"] = AccentSoftBorder.Clone();
            res["AccentInkBrush"] = AccentInk.Clone();
        }

        public static void ApplyOutfit(string key, BitmapSource idleSheet) {
            CurrentOutfit = String.IsNullOrEmpty(key) ? "original" : key;
            ApplyAccent(CurrentOutfit);

            if (idleSheet != null) {
                try {
                    int w = idleSheet.PixelWidth;
                    int h = idleSheet.PixelHeight;
                    if (w >= 192 && h >= 208) {
                        var head = new CroppedBitmap(idleSheet, new Int32Rect(36, 14, 120, 120));
                        head.Freeze();
                        AvatarHead = head;

                        var full = new CroppedBitmap(idleSheet, new Int32Rect(0, 0, 192, 208));
                        full.Freeze();
                        AvatarFull = full;
                    }
                } catch (Exception) {
                }
            }

            if (initialized && Application.Current != null) RefreshResources(Application.Current);

            if (OutfitChanged != null) OutfitChanged();
        }

        public static Style StyleOf(string key) {
            if (Application.Current == null) return null;
            return Application.Current.TryFindResource(key) as Style;
        }

        public static Border AvatarBadge(double size, ImageSource source) {
            var img = new Image {
                Source = source,
                Stretch = Stretch.UniformToFill
            };
            RenderOptions.SetBitmapScalingMode(img, BitmapScalingMode.HighQuality);
            return new Border {
                Width = size,
                Height = size,
                CornerRadius = new CornerRadius(size / 2.0),
                Background = AccentSoft,
                BorderBrush = AccentSoftBorder,
                BorderThickness = new Thickness(1),
                ClipToBounds = true,
                SnapsToDevicePixels = true,
                Child = img
            };
        }

        public static SolidColorBrush Solid(Color color) {
            var brush = new SolidColorBrush(color);
            brush.Freeze();
            return brush;
        }

        public static Brush PaperGrainBrush() {
            if (IsNight && nightGrainBrush != null) return nightGrainBrush;
            if (!IsNight && dayGrainBrush != null) return dayGrainBrush;

            const int size = 96;
            var wb = new WriteableBitmap(size, size, 96, 96, PixelFormats.Bgra32, null);
            byte[] pixels = new byte[size * size * 4];
            for (int y = 0; y < size; y++) {
                for (int x = 0; x < size; x++) {
                    double v = Math.Sin(x * 12.9898 + y * 78.233) * 43758.5453;
                    double n = v - Math.Floor(v);
                    int idx = (y * size + x) * 4;
                    if (n < 0.34) {
                        byte a = (byte)(3 + (int)(n * 22));
                        if (IsNight) {
                            pixels[idx] = 226; pixels[idx + 1] = 232; pixels[idx + 2] = 240; pixels[idx + 3] = a;
                        } else {
                            pixels[idx] = 35; pixels[idx + 1] = 38; pixels[idx + 2] = 46; pixels[idx + 3] = a;
                        }
                    } else if (n > 0.78) {
                        byte a = (byte)(2 + (int)((n - 0.78) * 32));
                        if (IsNight) {
                            pixels[idx] = 10; pixels[idx + 1] = 10; pixels[idx + 2] = 12; pixels[idx + 3] = a;
                        } else {
                            pixels[idx] = 250; pixels[idx + 1] = 253; pixels[idx + 2] = 255; pixels[idx + 3] = a;
                        }
                    }
                }
            }
            wb.WritePixels(new Int32Rect(0, 0, size, size), pixels, size * 4, 0);
            wb.Freeze();

            var brush = new ImageBrush(wb) {
                TileMode = TileMode.Tile,
                Viewport = new Rect(0, 0, size, size),
                ViewportUnits = BrushMappingMode.Absolute
            };
            brush.Freeze();
            if (IsNight) nightGrainBrush = brush;
            else dayGrainBrush = brush;
            return brush;
        }

        public static Brush TopRimBrush() {
            return Solid(IsNight ? ParseColor("#18FFFFFF") : ParseColor("#55FFFFFF"));
        }

        // 中心亮、边缘完全淡出的柔光，不会被容器边界切出硬边。
        public static Brush RadialGlow(Color color, double strength) {
            var brush = new RadialGradientBrush {
                GradientOrigin = new Point(0.5, 0.5),
                Center = new Point(0.5, 0.5),
                RadiusX = 0.5,
                RadiusY = 0.5
            };
            brush.GradientStops.Add(new GradientStop(Color.FromArgb((byte)Math.Round(255 * strength), color.R, color.G, color.B), 0));
            brush.GradientStops.Add(new GradientStop(Color.FromArgb(0, color.R, color.G, color.B), 1));
            brush.Freeze();
            return brush;
        }

        public static DropShadowEffect Shadow(double blur, double depth, double opacity) {
            var effect = new DropShadowEffect {
                BlurRadius = blur,
                ShadowDepth = depth,
                Opacity = opacity,
                Color = ParseColor("#2E2623")
            };
            effect.Freeze();
            return effect;
        }

        // 给卡片加阴影：阴影画在同形状的底层 Border 上，卡片本身不挂特效。
        // 特效会把整棵子树画进离屏表面，容器里的文字会失去 ClearType、变成灰度抗锯齿，看起来发糊。
        // 卡片原本的尺寸约束（外边距、宽高、对齐）整体移到外层 Grid 上，阴影层与卡片保持同样大小。
        public static Grid Shadowed(Border card, double blur, double depth, double opacity) {
            var layer = new Border {
                Background = card.Background,
                BorderBrush = card.BorderBrush,
                BorderThickness = card.BorderThickness,
                CornerRadius = card.CornerRadius,
                Effect = Shadow(blur, depth, opacity),
                IsHitTestVisible = false
            };
            var grid = new Grid {
                Margin = card.Margin,
                Width = card.Width,
                Height = card.Height,
                MaxWidth = card.MaxWidth,
                MaxHeight = card.MaxHeight,
                HorizontalAlignment = card.HorizontalAlignment,
                VerticalAlignment = card.VerticalAlignment
            };
            card.Margin = new Thickness(0);
            card.Width = double.NaN;
            card.Height = double.NaN;
            card.MaxWidth = double.PositiveInfinity;
            card.MaxHeight = double.PositiveInfinity;
            card.HorizontalAlignment = HorizontalAlignment.Stretch;
            card.VerticalAlignment = VerticalAlignment.Stretch;

            grid.Children.Add(layer);
            grid.Children.Add(card);
            return grid;
        }

        // 侧栏底色：从侧栏色缓缓过渡到纸面色，让左右两栏之间有前后层次。
        public static Brush SidebarGradient() {
            var brush = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(0, 1) };
            brush.GradientStops.Add(new GradientStop(Sidebar.Color, 0));
            brush.GradientStops.Add(new GradientStop(Paper.Color, 1));
            brush.Freeze();
            return brush;
        }

        // 对话画布背后的装饰层由 AmbientEffects 提供，不参与命中测试。
        public static FrameworkElement Ambient() {
            return AmbientEffects.CreateAmbient();
        }

        // 桌宠身后的柔光与脚下阴影：日间暖色、夜间冷色，平时保持柔和呼吸感。
        public static Grid PetStage(Image sprite, double scale) {
            var stage = new Grid();

            var haloScale = new ScaleTransform(1, 1);
            var halo = new Ellipse {
                Width = 132 * scale,
                Height = 132 * scale,
                Fill = RadialGlow(IsNight ? ParseColor("#7C96D8") : ParseColor("#F6B48A"), IsNight ? 0.30 : 0.38),
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                RenderTransformOrigin = new Point(0.5, 0.5),
                RenderTransform = haloScale,
                IsHitTestVisible = false
            };
            stage.Children.Add(halo);

            var ground = new Ellipse {
                Width = 74 * scale,
                Height = 14 * scale,
                Fill = RadialGlow(ParseColor("#2E2623"), IsNight ? 0.42 : 0.26),
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Bottom,
                Margin = new Thickness(0, 0, 0, 6 * scale),
                IsHitTestVisible = false
            };
            stage.Children.Add(ground);

            stage.Children.Add(sprite);

            Action syncColors = delegate {
                halo.Fill = RadialGlow(IsNight ? ParseColor("#7C96D8") : ParseColor("#F6B48A"), IsNight ? 0.30 : 0.38);
                ground.Fill = RadialGlow(ParseColor("#2E2623"), IsNight ? 0.42 : 0.26);
            };
            bool subscribed = false;

            AmbientEffects.AttachVisibilityLifecycle(stage, delegate {
                if (!subscribed) { ThemeChanged += syncColors; subscribed = true; }
                syncColors();
                AmbientEffects.PulseOpacity(halo, 0.76, 1.0, 4.2, 0);
                AmbientEffects.PulseScale(haloScale, 0.94, 1.06, 4.2, 0);
            }, delegate {
                if (subscribed) { ThemeChanged -= syncColors; subscribed = false; }
                halo.BeginAnimation(UIElement.OpacityProperty, null);
                haloScale.BeginAnimation(ScaleTransform.ScaleXProperty, null);
                haloScale.BeginAnimation(ScaleTransform.ScaleYProperty, null);
            });

            return stage;
        }

        // 侧栏底部可点击的日间/夜间切换胶囊：支持在 自动 / 日间 / 夜间 之间实时轮换。
        public static FrameworkElement ModeChip(Action onClick = null) {
            var row = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            var iconHost = new ContentControl { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 6, 0) };
            var label = new TextBlock { FontSize = 12, Foreground = AccentInk, VerticalAlignment = VerticalAlignment.Center };
            row.Children.Add(iconHost);
            row.Children.Add(label);

            var chip = new Button {
                Style = StyleOf("PillButtonStyle"),
                Background = AccentSoft,
                BorderBrush = AccentSoftBorder,
                Padding = new Thickness(9, 4, 10, 4),
                Margin = new Thickness(2, 0, 0, 6),
                HorizontalAlignment = HorizontalAlignment.Left,
                ToolTip = "点击切换：跟随时间 / 日间模式 / 夜间模式",
                Content = row
            };

            RotateTransform activeSpin = null;
            Action updateVisual = delegate {
                if (activeSpin != null) activeSpin.BeginAnimation(RotateTransform.AngleProperty, null);
                var icon = Icon(IsNight ? "moon" : "sun", 13, AccentInk);
                activeSpin = new RotateTransform(0);
                icon.RenderTransformOrigin = new Point(0.5, 0.5);
                icon.RenderTransform = activeSpin;
                iconHost.Content = icon;

                label.Text = ModeSetting == "auto"
                    ? (IsNight ? "自动 · 夜间" : "自动 · 日间")
                    : (IsNight ? "夜间模式" : "日间模式");

                if (chip.IsLoaded && chip.IsVisible) {
                    if (IsNight) AmbientEffects.RockAngle(activeSpin, -10, 10, 4.4, 0);
                    else AmbientEffects.SpinAngle(activeSpin, 24.0);
                }
            };

            chip.Click += delegate {
                if (onClick != null) onClick();
                else CycleMode();
            };

            bool subscribed = false;
            AmbientEffects.AttachVisibilityLifecycle(chip, delegate {
                if (!subscribed) { ThemeChanged += updateVisual; subscribed = true; }
                updateVisual();
            }, delegate {
                if (subscribed) { ThemeChanged -= updateVisual; subscribed = false; }
                if (activeSpin != null) activeSpin.BeginAnimation(RotateTransform.AngleProperty, null);
            });

            updateVisual();
            return chip;
        }

        // 带图标的选项栏条目；图标与文字都跟随主题画刷，夜间不会变成白底黑字。
        public static MenuItem MenuEntry(string label, string iconName = null, bool danger = false) {
            var item = new MenuItem();
            if (String.IsNullOrEmpty(iconName)) {
                item.Header = label;
            } else {
                var row = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
                var icon = Icon(iconName, 14, danger ? Danger : Muted);
                icon.Margin = new Thickness(0, 0, 9, 0);
                row.Children.Add(icon);
                row.Children.Add(new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center });
                item.Header = row;
            }
            if (danger) item.Foreground = Danger;
            return item;
        }

        public static Path Icon(string name, double size, Brush stroke) {
            bool filled = false;
            string data = IconGeometry(name, out filled);
            var path = new Path {
                Width = size,
                Height = size,
                Stretch = Stretch.Uniform,
                Data = Geometry.Parse(data),
                SnapsToDevicePixels = false,
                VerticalAlignment = VerticalAlignment.Center,
                HorizontalAlignment = HorizontalAlignment.Center
            };
            if (filled) {
                path.Fill = stroke;
            } else {
                path.Stroke = stroke;
                path.StrokeThickness = 1.6;
                path.StrokeStartLineCap = PenLineCap.Round;
                path.StrokeEndLineCap = PenLineCap.Round;
                path.StrokeLineJoin = PenLineJoin.Round;
            }
            return path;
        }

        static string IconGeometry(string name, out bool filled) {
            filled = false;
            switch (name) {
                case "sidebar":
                    return "M3,4 H17 A2,2 0 0 1 19,6 V16 A2,2 0 0 1 17,18 H3 A2,2 0 0 1 1,16 V6 A2,2 0 0 1 3,4 Z M7,4 V18";
                case "plus":
                    return "M10,3 V17 M3,10 H17";
                case "send":
                    return "M10,16 V4 M5,9 L10,4 L15,9";
                case "stop":
                    filled = true;
                    return "M5,5 H15 A1.5,1.5 0 0 1 16.5,6.5 V13.5 A1.5,1.5 0 0 1 15,15 H5 A1.5,1.5 0 0 1 3.5,13.5 V6.5 A1.5,1.5 0 0 1 5,5 Z";
                case "sparkle":
                    return "M10,2 L12,7.5 L17.5,9.5 L12,11.5 L10,17 L8,11.5 L2.5,9.5 L8,7.5 Z";
                case "window":
                    return "M2.5,4 H17.5 A1.5,1.5 0 0 1 19,5.5 V15.5 A1.5,1.5 0 0 1 17.5,17 H2.5 A1.5,1.5 0 0 1 1,15.5 V5.5 A1.5,1.5 0 0 1 2.5,4 Z M1,8 H19";
                case "camera":
                    return "M3,6.5 H6.5 L8,4.5 H12 L13.5,6.5 H17 A1.5,1.5 0 0 1 18.5,8 V15.5 A1.5,1.5 0 0 1 17,17 H3 A1.5,1.5 0 0 1 1.5,15.5 V8 A1.5,1.5 0 0 1 3,6.5 Z M10,14.5 A3,3 0 1 0 10,8.5 A3,3 0 1 0 10,14.5 Z";
                case "refresh":
                    return "M16.5,7.5 A6.5,6.5 0 1 0 15.5,14.5 M16.5,3.5 V7.5 H12.5";
                case "copy":
                    return "M7,7 H16 A1.5,1.5 0 0 1 17.5,8.5 V16.5 A1.5,1.5 0 0 1 16,18 H7 A1.5,1.5 0 0 1 5.5,16.5 V8.5 A1.5,1.5 0 0 1 7,7 Z M4,13.5 H3.5 A1.5,1.5 0 0 1 2,12 V4 A1.5,1.5 0 0 1 3.5,2.5 H11.5 A1.5,1.5 0 0 1 13,4 V4.5";
                case "check":
                    return "M4,10.5 L8.2,14.5 L16,6";
                case "edit":
                    return "M13.5,3.5 L16.5,6.5 L7,16 H4 V13 Z";
                case "trash":
                    return "M3.5,5.5 H16.5 M7.5,5.5 V3.5 H12.5 V5.5 M5.5,5.5 L6.2,16.5 A1,1 0 0 0 7.2,17.5 H12.8 A1,1 0 0 0 13.8,16.5 L14.5,5.5";
                case "settings":
                    return "M4,6 H16 M4,10 H16 M4,14 H16";
                case "minimize":
                    return "M4,10 H16";
                case "maximize":
                    return "M4.5,4.5 H15.5 V15.5 H4.5 Z";
                case "close":
                    return "M5,5 L15,15 M15,5 L5,15";
                case "eye":
                    return "M2,10 C4.5,5.5 7.5,4.5 10,4.5 C12.5,4.5 15.5,5.5 18,10 C15.5,14.5 12.5,15.5 10,15.5 C7.5,15.5 4.5,14.5 2,10 Z M10,12 A2,2 0 1 0 10,8 A2,2 0 1 0 10,12 Z";
                case "eye-off":
                    return "M3,3 L17,17 M6.5,5.5 C7.6,4.9 8.8,4.5 10,4.5 C12.5,4.5 15.5,5.5 18,10 C17,11.8 15.8,13.1 14.5,14 M11.5,15.2 C11,15.4 10.5,15.5 10,15.5 C7.5,15.5 4.5,14.5 2,10 C3.1,8.1 4.4,6.7 5.8,5.8";
                case "folder":
                    return "M2.5,5.5 A1.5,1.5 0 0 1 4,4 H8 L9.8,6 H16 A1.5,1.5 0 0 1 17.5,7.5 V15.5 A1.5,1.5 0 0 1 16,17 H4 A1.5,1.5 0 0 1 2.5,15.5 Z";
                case "external":
                    return "M11,3.5 H16.5 V9 M16.5,3.5 L9.5,10.5 M14.5,11.5 V15.5 A1.5,1.5 0 0 1 13,17 H4.5 A1.5,1.5 0 0 1 3,15.5 V7 A1.5,1.5 0 0 1 4.5,5.5 H8.5";
                case "chevron-down":
                    return "M5,7.5 L10,12.5 L15,7.5";
                case "sun":
                    return "M10,6.5 A3.5,3.5 0 1 0 10,13.5 A3.5,3.5 0 1 0 10,6.5 Z M10,1.6 V3.4 M10,16.6 V18.4 M1.6,10 H3.4 M16.6,10 H18.4 M4.2,4.2 L5.4,5.4 M14.6,14.6 L15.8,15.8 M15.8,4.2 L14.6,5.4 M5.4,14.6 L4.2,15.8";
                case "moon":
                    return "M17.5,12.9 A7.5,7.5 0 1 1 9.3,2.6 A5.9,5.9 0 0 0 17.5,12.9 Z";
                case "list":
                    return "M6.5,5 H17 M6.5,10 H17 M6.5,15 H17 M3,5 H3.4 M3,10 H3.4 M3,15 H3.4";
                case "chat":
                    return "M3.5,4 H16.5 A1.5,1.5 0 0 1 18,5.5 V12.5 A1.5,1.5 0 0 1 16.5,14 H9.5 L6,17 V14 H3.5 A1.5,1.5 0 0 1 2,12.5 V5.5 A1.5,1.5 0 0 1 3.5,4 Z";
                case "run":
                    return "M2.5,15.5 L7,11 L10.5,13.5 L17,6.5 M17,6.5 H13.2 M17,6.5 V10.3";
                case "jump":
                    return "M10,15 V5.5 M6,9.5 L10,5.5 L14,9.5 M4,17.5 H16";
                case "shirt":
                    return "M7,3 L10,5.2 L13,3 L17.5,5.8 L15.6,9 L14,8 V17 H6 V8 L4.4,9 L2.5,5.8 Z";
                case "exit":
                    return "M11.5,3.5 H16 A1.5,1.5 0 0 1 17.5,5 V15 A1.5,1.5 0 0 1 16,16.5 H11.5 M7.5,6.5 L3.5,10 L7.5,13.5 M3.5,10 H12";
                case "smile":
                    return "M10,2.5 A7.5,7.5 0 1 0 10,17.5 A7.5,7.5 0 1 0 10,2.5 Z M7.2,8.2 H7.5 M12.5,8.2 H12.8 M6.8,12 C7.8,13.4 9,14 10,14 C11,14 12.2,13.4 13.2,12";
                case "arrow-down":
                    return "M10,4 V15.5 M5.5,11.5 L10,16 L14.5,11.5";
                case "search":
                    return "M8.8,3.2 A5.6,5.6 0 1 0 8.8,14.4 A5.6,5.6 0 1 0 8.8,3.2 Z M13,13 L17,17";
                case "crop":
                    return "M6,2.5 V13.5 H17 M2.5,6 H13.5 V17";
                case "paperclip":
                    return "M13.5,6.5 L7.5,12.5 A2.2,2.2 0 0 0 10.6,15.6 L16.5,9.7 A3.6,3.6 0 0 0 11.4,4.6 L5.2,10.8 A5,5 0 0 0 12.3,17.8 L17.5,12.6";
                case "clock":
                    return "M10,2.5 A7.5,7.5 0 1 0 10,17.5 A7.5,7.5 0 1 0 10,2.5 Z M10,5.5 V10 L13,12";
                default:
                    return "M10,10 m-4,0 a4,4 0 1,0 8,0 a4,4 0 1,0 -8,0";
            }
        }

        [DllImport("dwmapi.dll", PreserveSig = true)]
        static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);
        public static Border AttachChrome(Window window, double captionHeight, bool resizable) {
            window.WindowStyle = WindowStyle.None;
            window.ResizeMode = resizable ? ResizeMode.CanResize : ResizeMode.NoResize;
            window.FontFamily = UiFont;
            window.Foreground = Ink;
            window.Background = Paper;

            var chrome = new WindowChrome {
                CaptionHeight = captionHeight,
                ResizeBorderThickness = resizable ? new Thickness(6) : new Thickness(0),
                GlassFrameThickness = new Thickness(1),
                CornerRadius = new CornerRadius(0),
                UseAeroCaptionButtons = false
            };
            WindowChrome.SetWindowChrome(window, chrome);

            var shell = new Border {
                Background = Paper,
                BorderBrush = BorderStrong,
                BorderThickness = new Thickness(1)
            };

            window.SourceInitialized += delegate {
                try {
                    IntPtr hwnd = new WindowInteropHelper(window).Handle;
                    int round = 2; // DWMWCP_ROUND
                    DwmSetWindowAttribute(hwnd, 33, ref round, sizeof(int));
                } catch (Exception) {
                }
            };

            window.StateChanged += delegate {
                if (window.WindowState == WindowState.Maximized) {
                    shell.Padding = new Thickness(7);
                    shell.BorderThickness = new Thickness(0);
                } else {
                    shell.Padding = new Thickness(0);
                    shell.BorderThickness = new Thickness(1);
                }
            };

            return shell;
        }

        public static void ChromeInteractive(UIElement element) {
            WindowChrome.SetIsHitTestVisibleInChrome(element, true);
        }

        public static Button IconBtn(string iconName, string tip, RoutedEventHandler click, bool danger = false, double boxSize = 30, double iconSize = 14) {
            var btn = new Button {
                Width = boxSize,
                Height = boxSize,
                ToolTip = tip,
                Content = Icon(iconName, iconSize, Muted),
                Style = StyleOf(danger ? "DangerGhostButtonStyle" : "IconButtonStyle")
            };
            // 预设删除按钮需要等编辑器创建完毕后再绑定事件。
            if (click != null) btn.Click += click;
            return btn;
        }

        public static Button ActionBtn(string text, string iconName, RoutedEventHandler click, bool primary = false) {
            var sp = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            if (!String.IsNullOrEmpty(iconName)) {
                var ic = Icon(iconName, 14, primary ? Brushes.White : Ink);
                ic.Margin = new Thickness(0, 0, 6, 0);
                sp.Children.Add(ic);
            }
            sp.Children.Add(new TextBlock { Text = text, VerticalAlignment = VerticalAlignment.Center });
            var btn = new Button {
                Content = sp,
                Style = StyleOf(primary ? "PrimaryButtonStyle" : "SecondaryButtonStyle")
            };
            btn.Click += click;
            return btn;
        }

        const string ResourceXaml = @"
<ResourceDictionary xmlns=""http://schemas.microsoft.com/winfx/2006/xaml/presentation""
                    xmlns:x=""http://schemas.microsoft.com/winfx/2006/xaml"">

    <Style x:Key=""RoundedFocusVisual"">
        <Setter Property=""Control.Template"">
            <Setter.Value>
                <ControlTemplate>
                    <Rectangle Margin=""-2"" StrokeThickness=""2"" Stroke=""{DynamicResource AccentBrush}"" RadiusX=""8"" RadiusY=""8"" Opacity=""0.7""/>
                </ControlTemplate>
            </Setter.Value>
        </Setter>
    </Style>

    <Style x:Key=""PrimaryButtonStyle"" TargetType=""Button"">
        <Setter Property=""Background"" Value=""{DynamicResource AccentBrush}""/>
        <Setter Property=""Foreground"" Value=""#FFFFFF""/>
        <Setter Property=""BorderThickness"" Value=""0""/>
        <Setter Property=""Padding"" Value=""14,7""/>
        <Setter Property=""FontSize"" Value=""13""/>
        <Setter Property=""FontWeight"" Value=""SemiBold""/>
        <Setter Property=""Cursor"" Value=""Hand""/>
        <Setter Property=""FocusVisualStyle"" Value=""{StaticResource RoundedFocusVisual}""/>
        <Setter Property=""Template"">
            <Setter.Value>
                <ControlTemplate TargetType=""Button"">
                    <Border x:Name=""bd"" Background=""{TemplateBinding Background}"" CornerRadius=""8"" Padding=""{TemplateBinding Padding}"" SnapsToDevicePixels=""True"" RenderTransformOrigin=""0.5,0.5"">
                        <Border.RenderTransform>
                            <ScaleTransform x:Name=""sc"" ScaleX=""1"" ScaleY=""1""/>
                        </Border.RenderTransform>
                        <ContentPresenter HorizontalAlignment=""Center"" VerticalAlignment=""Center""/>
                    </Border>
                    <ControlTemplate.Triggers>
                        <Trigger Property=""IsMouseOver"" Value=""True"">
                            <Setter TargetName=""bd"" Property=""Background"" Value=""{DynamicResource AccentHoverBrush}""/>
                        </Trigger>
                        <Trigger Property=""IsPressed"" Value=""True"">
                            <Setter TargetName=""bd"" Property=""Background"" Value=""{DynamicResource AccentPressedBrush}""/>
                            <Trigger.EnterActions>
                                <BeginStoryboard>
                                    <Storyboard>
                                        <DoubleAnimation Storyboard.TargetName=""sc"" Storyboard.TargetProperty=""ScaleX"" To=""0.97"" Duration=""0:0:0.08""/>
                                        <DoubleAnimation Storyboard.TargetName=""sc"" Storyboard.TargetProperty=""ScaleY"" To=""0.97"" Duration=""0:0:0.08""/>
                                    </Storyboard>
                                </BeginStoryboard>
                            </Trigger.EnterActions>
                            <Trigger.ExitActions>
                                <BeginStoryboard>
                                    <Storyboard>
                                        <DoubleAnimation Storyboard.TargetName=""sc"" Storyboard.TargetProperty=""ScaleX"" To=""1"" Duration=""0:0:0.14""/>
                                        <DoubleAnimation Storyboard.TargetName=""sc"" Storyboard.TargetProperty=""ScaleY"" To=""1"" Duration=""0:0:0.14""/>
                                    </Storyboard>
                                </BeginStoryboard>
                            </Trigger.ExitActions>
                        </Trigger>
                        <Trigger Property=""IsEnabled"" Value=""False"">
                            <Setter Property=""Opacity"" Value=""0.48""/>
                        </Trigger>
                    </ControlTemplate.Triggers>
                </ControlTemplate>
            </Setter.Value>
        </Setter>
    </Style>

    <Style x:Key=""SecondaryButtonStyle"" TargetType=""Button"">
        <Setter Property=""Background"" Value=""{DynamicResource SurfaceBrush}""/>
        <Setter Property=""Foreground"" Value=""{DynamicResource InkBrush}""/>
        <Setter Property=""BorderBrush"" Value=""{DynamicResource BorderBrush}""/>
        <Setter Property=""BorderThickness"" Value=""1""/>
        <Setter Property=""Padding"" Value=""12,7""/>
        <Setter Property=""FontSize"" Value=""13""/>
        <Setter Property=""Cursor"" Value=""Hand""/>
        <Setter Property=""FocusVisualStyle"" Value=""{StaticResource RoundedFocusVisual}""/>
        <Setter Property=""Template"">
            <Setter.Value>
                <ControlTemplate TargetType=""Button"">
                    <Border x:Name=""bd"" Background=""{TemplateBinding Background}"" BorderBrush=""{TemplateBinding BorderBrush}"" BorderThickness=""{TemplateBinding BorderThickness}"" CornerRadius=""8"" Padding=""{TemplateBinding Padding}"" SnapsToDevicePixels=""True"" RenderTransformOrigin=""0.5,0.5"">
                        <Border.RenderTransform>
                            <ScaleTransform x:Name=""sc"" ScaleX=""1"" ScaleY=""1""/>
                        </Border.RenderTransform>
                        <ContentPresenter HorizontalAlignment=""Center"" VerticalAlignment=""Center""/>
                    </Border>
                    <ControlTemplate.Triggers>
                        <Trigger Property=""IsMouseOver"" Value=""True"">
                            <Setter TargetName=""bd"" Property=""Background"" Value=""{DynamicResource HoverBrush}""/>
                            <Setter TargetName=""bd"" Property=""BorderBrush"" Value=""{DynamicResource BorderStrongBrush}""/>
                        </Trigger>
                        <Trigger Property=""IsPressed"" Value=""True"">
                            <Setter TargetName=""bd"" Property=""Background"" Value=""{DynamicResource BorderBrush}""/>
                            <Trigger.EnterActions>
                                <BeginStoryboard>
                                    <Storyboard>
                                        <DoubleAnimation Storyboard.TargetName=""sc"" Storyboard.TargetProperty=""ScaleX"" To=""0.97"" Duration=""0:0:0.08""/>
                                        <DoubleAnimation Storyboard.TargetName=""sc"" Storyboard.TargetProperty=""ScaleY"" To=""0.97"" Duration=""0:0:0.08""/>
                                    </Storyboard>
                                </BeginStoryboard>
                            </Trigger.EnterActions>
                            <Trigger.ExitActions>
                                <BeginStoryboard>
                                    <Storyboard>
                                        <DoubleAnimation Storyboard.TargetName=""sc"" Storyboard.TargetProperty=""ScaleX"" To=""1"" Duration=""0:0:0.14""/>
                                        <DoubleAnimation Storyboard.TargetName=""sc"" Storyboard.TargetProperty=""ScaleY"" To=""1"" Duration=""0:0:0.14""/>
                                    </Storyboard>
                                </BeginStoryboard>
                            </Trigger.ExitActions>
                        </Trigger>
                        <Trigger Property=""IsEnabled"" Value=""False"">
                            <Setter Property=""Opacity"" Value=""0.45""/>
                        </Trigger>
                    </ControlTemplate.Triggers>
                </ControlTemplate>
            </Setter.Value>
        </Setter>
    </Style>

    <Style TargetType=""Button"" BasedOn=""{StaticResource SecondaryButtonStyle}""/>

    <Style x:Key=""GhostButtonStyle"" TargetType=""Button"">
        <Setter Property=""Background"" Value=""Transparent""/>
        <Setter Property=""Foreground"" Value=""{DynamicResource MutedBrush}""/>
        <Setter Property=""BorderThickness"" Value=""0""/>
        <Setter Property=""Padding"" Value=""8,5""/>
        <Setter Property=""FontSize"" Value=""12.5""/>
        <Setter Property=""Cursor"" Value=""Hand""/>
        <Setter Property=""FocusVisualStyle"" Value=""{StaticResource RoundedFocusVisual}""/>
        <Setter Property=""Template"">
            <Setter.Value>
                <ControlTemplate TargetType=""Button"">
                    <Border x:Name=""bd"" Background=""{TemplateBinding Background}"" CornerRadius=""7"" Padding=""{TemplateBinding Padding}"" SnapsToDevicePixels=""True"">
                        <ContentPresenter HorizontalAlignment=""Center"" VerticalAlignment=""Center""/>
                    </Border>
                    <ControlTemplate.Triggers>
                        <Trigger Property=""IsMouseOver"" Value=""True"">
                            <Setter TargetName=""bd"" Property=""Background"" Value=""{DynamicResource HoverBrush}""/>
                            <Setter Property=""Foreground"" Value=""{DynamicResource InkBrush}""/>
                        </Trigger>
                        <Trigger Property=""IsPressed"" Value=""True"">
                            <Setter TargetName=""bd"" Property=""Background"" Value=""{DynamicResource BorderBrush}""/>
                        </Trigger>
                        <Trigger Property=""IsEnabled"" Value=""False"">
                            <Setter Property=""Opacity"" Value=""0.42""/>
                        </Trigger>
                    </ControlTemplate.Triggers>
                </ControlTemplate>
            </Setter.Value>
        </Setter>
    </Style>

    <Style x:Key=""IconButtonStyle"" TargetType=""Button"" BasedOn=""{StaticResource GhostButtonStyle}"">
        <Setter Property=""Padding"" Value=""0""/>
    </Style>

    <Style x:Key=""DangerGhostButtonStyle"" TargetType=""Button"" BasedOn=""{StaticResource GhostButtonStyle}"">
        <Setter Property=""Padding"" Value=""0""/>
        <Setter Property=""Template"">
            <Setter.Value>
                <ControlTemplate TargetType=""Button"">
                    <Border x:Name=""bd"" Background=""{TemplateBinding Background}"" CornerRadius=""7"" Padding=""{TemplateBinding Padding}"" SnapsToDevicePixels=""True"">
                        <ContentPresenter HorizontalAlignment=""Center"" VerticalAlignment=""Center""/>
                    </Border>
                    <ControlTemplate.Triggers>
                        <Trigger Property=""IsMouseOver"" Value=""True"">
                            <Setter TargetName=""bd"" Property=""Background"" Value=""{DynamicResource DangerSoftBrush}""/>
                            <Setter Property=""Foreground"" Value=""{DynamicResource DangerBrush}""/>
                        </Trigger>
                        <Trigger Property=""IsPressed"" Value=""True"">
                            <Setter TargetName=""bd"" Property=""Background"" Value=""{DynamicResource DangerPressedBrush}""/>
                        </Trigger>
                    </ControlTemplate.Triggers>
                </ControlTemplate>
            </Setter.Value>
        </Setter>
    </Style>

    <Style x:Key=""PillButtonStyle"" TargetType=""Button"">
        <Setter Property=""Background"" Value=""{DynamicResource PaperBrush}""/>
        <Setter Property=""Foreground"" Value=""{DynamicResource InkBrush}""/>
        <Setter Property=""BorderBrush"" Value=""{DynamicResource BorderBrush}""/>
        <Setter Property=""BorderThickness"" Value=""1""/>
        <Setter Property=""Padding"" Value=""10,5""/>
        <Setter Property=""FontSize"" Value=""12.5""/>
        <Setter Property=""Cursor"" Value=""Hand""/>
        <Setter Property=""FocusVisualStyle"" Value=""{StaticResource RoundedFocusVisual}""/>
        <Setter Property=""Template"">
            <Setter.Value>
                <ControlTemplate TargetType=""Button"">
                    <Border x:Name=""bd"" Background=""{TemplateBinding Background}"" BorderBrush=""{TemplateBinding BorderBrush}"" BorderThickness=""1"" CornerRadius=""13"" Padding=""{TemplateBinding Padding}"" SnapsToDevicePixels=""True"" RenderTransformOrigin=""0.5,0.5"">
                        <Border.RenderTransform>
                            <ScaleTransform x:Name=""sc"" ScaleX=""1"" ScaleY=""1""/>
                        </Border.RenderTransform>
                        <ContentPresenter HorizontalAlignment=""Center"" VerticalAlignment=""Center""/>
                    </Border>
                    <ControlTemplate.Triggers>
                        <Trigger Property=""IsMouseOver"" Value=""True"">
                            <Setter TargetName=""bd"" Property=""Background"" Value=""{DynamicResource HoverBrush}""/>
                            <Setter TargetName=""bd"" Property=""BorderBrush"" Value=""{DynamicResource BorderStrongBrush}""/>
                        </Trigger>
                        <Trigger Property=""IsPressed"" Value=""True"">
                            <Setter TargetName=""bd"" Property=""Background"" Value=""{DynamicResource BorderBrush}""/>
                            <Trigger.EnterActions>
                                <BeginStoryboard>
                                    <Storyboard>
                                        <DoubleAnimation Storyboard.TargetName=""sc"" Storyboard.TargetProperty=""ScaleX"" To=""0.96"" Duration=""0:0:0.08""/>
                                        <DoubleAnimation Storyboard.TargetName=""sc"" Storyboard.TargetProperty=""ScaleY"" To=""0.96"" Duration=""0:0:0.08""/>
                                    </Storyboard>
                                </BeginStoryboard>
                            </Trigger.EnterActions>
                            <Trigger.ExitActions>
                                <BeginStoryboard>
                                    <Storyboard>
                                        <DoubleAnimation Storyboard.TargetName=""sc"" Storyboard.TargetProperty=""ScaleX"" To=""1"" Duration=""0:0:0.14""/>
                                        <DoubleAnimation Storyboard.TargetName=""sc"" Storyboard.TargetProperty=""ScaleY"" To=""1"" Duration=""0:0:0.14""/>
                                    </Storyboard>
                                </BeginStoryboard>
                            </Trigger.ExitActions>
                        </Trigger>
                        <Trigger Property=""IsEnabled"" Value=""False"">
                            <Setter Property=""Opacity"" Value=""0.42""/>
                        </Trigger>
                    </ControlTemplate.Triggers>
                </ControlTemplate>
            </Setter.Value>
        </Setter>
    </Style>

    <Style x:Key=""PillCheckBoxStyle"" TargetType=""CheckBox"">
        <Setter Property=""Background"" Value=""{DynamicResource PaperBrush}""/>
        <Setter Property=""Foreground"" Value=""{DynamicResource MutedBrush}""/>
        <Setter Property=""BorderBrush"" Value=""{DynamicResource BorderBrush}""/>
        <Setter Property=""Padding"" Value=""10,5""/>
        <Setter Property=""FontSize"" Value=""12.5""/>
        <Setter Property=""Cursor"" Value=""Hand""/>
        <Setter Property=""FocusVisualStyle"" Value=""{StaticResource RoundedFocusVisual}""/>
        <Setter Property=""Template"">
            <Setter.Value>
                <ControlTemplate TargetType=""CheckBox"">
                    <Border x:Name=""bd"" Background=""{TemplateBinding Background}"" BorderBrush=""{TemplateBinding BorderBrush}"" BorderThickness=""1"" CornerRadius=""13"" Padding=""{TemplateBinding Padding}"" SnapsToDevicePixels=""True"" RenderTransformOrigin=""0.5,0.5"">
                        <Border.RenderTransform>
                            <ScaleTransform x:Name=""sc"" ScaleX=""1"" ScaleY=""1""/>
                        </Border.RenderTransform>
                        <ContentPresenter HorizontalAlignment=""Center"" VerticalAlignment=""Center""/>
                    </Border>
                    <ControlTemplate.Triggers>
                        <Trigger Property=""IsMouseOver"" Value=""True"">
                            <Setter TargetName=""bd"" Property=""Background"" Value=""{DynamicResource HoverBrush}""/>
                            <Setter Property=""Foreground"" Value=""{DynamicResource InkBrush}""/>
                        </Trigger>
                        <Trigger Property=""IsPressed"" Value=""True"">
                            <Trigger.EnterActions>
                                <BeginStoryboard>
                                    <Storyboard>
                                        <DoubleAnimation Storyboard.TargetName=""sc"" Storyboard.TargetProperty=""ScaleX"" To=""0.96"" Duration=""0:0:0.08""/>
                                        <DoubleAnimation Storyboard.TargetName=""sc"" Storyboard.TargetProperty=""ScaleY"" To=""0.96"" Duration=""0:0:0.08""/>
                                    </Storyboard>
                                </BeginStoryboard>
                            </Trigger.EnterActions>
                            <Trigger.ExitActions>
                                <BeginStoryboard>
                                    <Storyboard>
                                        <DoubleAnimation Storyboard.TargetName=""sc"" Storyboard.TargetProperty=""ScaleX"" To=""1"" Duration=""0:0:0.14""/>
                                        <DoubleAnimation Storyboard.TargetName=""sc"" Storyboard.TargetProperty=""ScaleY"" To=""1"" Duration=""0:0:0.14""/>
                                    </Storyboard>
                                </BeginStoryboard>
                            </Trigger.ExitActions>
                        </Trigger>
                        <Trigger Property=""IsChecked"" Value=""True"">
                            <Setter TargetName=""bd"" Property=""Background"" Value=""{DynamicResource AccentSoftBrush}""/>
                            <Setter TargetName=""bd"" Property=""BorderBrush"" Value=""{DynamicResource AccentSoftBorderBrush}""/>
                            <Setter Property=""Foreground"" Value=""{DynamicResource AccentInkBrush}""/>
                            <Setter Property=""FontWeight"" Value=""SemiBold""/>
                        </Trigger>
                        <Trigger Property=""IsEnabled"" Value=""False"">
                            <Setter Property=""Opacity"" Value=""0.42""/>
                        </Trigger>
                    </ControlTemplate.Triggers>
                </ControlTemplate>
            </Setter.Value>
        </Setter>
    </Style>

    <Style TargetType=""TextBox"">
        <Setter Property=""Background"" Value=""{DynamicResource SurfaceBrush}""/>
        <Setter Property=""Foreground"" Value=""{DynamicResource InkBrush}""/>
        <Setter Property=""BorderBrush"" Value=""{DynamicResource BorderBrush}""/>
        <Setter Property=""BorderThickness"" Value=""1""/>
        <Setter Property=""Padding"" Value=""10,7""/>
        <Setter Property=""FontSize"" Value=""13.5""/>
        <Setter Property=""SelectionBrush"" Value=""{DynamicResource AccentBrush}""/>
        <Setter Property=""CaretBrush"" Value=""{DynamicResource InkBrush}""/>
        <Setter Property=""Template"">
            <Setter.Value>
                <ControlTemplate TargetType=""TextBox"">
                    <Border x:Name=""bd"" Background=""{TemplateBinding Background}"" BorderBrush=""{TemplateBinding BorderBrush}"" BorderThickness=""{TemplateBinding BorderThickness}"" CornerRadius=""8"" SnapsToDevicePixels=""True"">
                        <ScrollViewer x:Name=""PART_ContentHost"" Margin=""0"" VerticalAlignment=""Center""/>
                    </Border>
                    <ControlTemplate.Triggers>
                        <Trigger Property=""IsMouseOver"" Value=""True"">
                            <Setter TargetName=""bd"" Property=""BorderBrush"" Value=""{DynamicResource BorderStrongBrush}""/>
                        </Trigger>
                        <Trigger Property=""IsKeyboardFocused"" Value=""True"">
                            <Setter TargetName=""bd"" Property=""BorderBrush"" Value=""{DynamicResource AccentBrush}""/>
                        </Trigger>
                    </ControlTemplate.Triggers>
                </ControlTemplate>
            </Setter.Value>
        </Setter>
    </Style>

    <Style x:Key=""BorderlessTextBoxStyle"" TargetType=""TextBox"">
        <Setter Property=""Background"" Value=""Transparent""/>
        <Setter Property=""Foreground"" Value=""{DynamicResource InkBrush}""/>
        <Setter Property=""BorderThickness"" Value=""0""/>
        <Setter Property=""Padding"" Value=""0""/>
        <Setter Property=""SelectionBrush"" Value=""{DynamicResource AccentBrush}""/>
        <Setter Property=""CaretBrush"" Value=""{DynamicResource InkBrush}""/>
        <Setter Property=""Template"">
            <Setter.Value>
                <ControlTemplate TargetType=""TextBox"">
                    <ScrollViewer x:Name=""PART_ContentHost"" Margin=""0"" Padding=""0"" VerticalScrollBarVisibility=""{TemplateBinding VerticalScrollBarVisibility}"" HorizontalScrollBarVisibility=""{TemplateBinding HorizontalScrollBarVisibility}""/>
                </ControlTemplate>
            </Setter.Value>
        </Setter>
    </Style>

    <Style TargetType=""PasswordBox"">
        <Setter Property=""Background"" Value=""{DynamicResource SurfaceBrush}""/>
        <Setter Property=""Foreground"" Value=""{DynamicResource InkBrush}""/>
        <Setter Property=""BorderBrush"" Value=""{DynamicResource BorderBrush}""/>
        <Setter Property=""BorderThickness"" Value=""1""/>
        <Setter Property=""Padding"" Value=""10,7""/>
        <Setter Property=""FontSize"" Value=""13.5""/>
        <Setter Property=""SelectionBrush"" Value=""{DynamicResource AccentBrush}""/>
        <Setter Property=""CaretBrush"" Value=""{DynamicResource InkBrush}""/>
        <Setter Property=""Template"">
            <Setter.Value>
                <ControlTemplate TargetType=""PasswordBox"">
                    <Border x:Name=""bd"" Background=""{TemplateBinding Background}"" BorderBrush=""{TemplateBinding BorderBrush}"" BorderThickness=""{TemplateBinding BorderThickness}"" CornerRadius=""8"" SnapsToDevicePixels=""True"">
                        <ScrollViewer x:Name=""PART_ContentHost"" Margin=""0"" VerticalAlignment=""Center""/>
                    </Border>
                    <ControlTemplate.Triggers>
                        <Trigger Property=""IsMouseOver"" Value=""True"">
                            <Setter TargetName=""bd"" Property=""BorderBrush"" Value=""{DynamicResource BorderStrongBrush}""/>
                        </Trigger>
                        <Trigger Property=""IsKeyboardFocused"" Value=""True"">
                            <Setter TargetName=""bd"" Property=""BorderBrush"" Value=""{DynamicResource AccentBrush}""/>
                        </Trigger>
                    </ControlTemplate.Triggers>
                </ControlTemplate>
            </Setter.Value>
        </Setter>
    </Style>

    <Style x:Key=""ScrollThumbStyle"" TargetType=""Thumb"">
        <Setter Property=""OverridesDefaultStyle"" Value=""True""/>
        <Setter Property=""IsTabStop"" Value=""False""/>
        <Setter Property=""Template"">
            <Setter.Value>
                <ControlTemplate TargetType=""Thumb"">
                    <Border x:Name=""thumb"" Background=""{DynamicResource BorderStrongBrush}"" CornerRadius=""3"" Margin=""1""/>
                    <ControlTemplate.Triggers>
                        <Trigger Property=""IsMouseOver"" Value=""True"">
                            <Setter TargetName=""thumb"" Property=""Background"" Value=""{DynamicResource MutedBrush}""/>
                        </Trigger>
                    </ControlTemplate.Triggers>
                </ControlTemplate>
            </Setter.Value>
        </Setter>
    </Style>

    <Style TargetType=""ScrollBar"">
        <Setter Property=""OverridesDefaultStyle"" Value=""True""/>
        <Setter Property=""Width"" Value=""8""/>
        <Setter Property=""MinWidth"" Value=""8""/>
        <Setter Property=""Background"" Value=""Transparent""/>
        <Setter Property=""Template"">
            <Setter.Value>
                <ControlTemplate TargetType=""ScrollBar"">
                    <Grid Background=""Transparent"" SnapsToDevicePixels=""True"">
                        <Track x:Name=""PART_Track"" IsDirectionReversed=""True"">
                            <Track.Thumb>
                                <Thumb Style=""{StaticResource ScrollThumbStyle}""/>
                            </Track.Thumb>
                        </Track>
                    </Grid>
                </ControlTemplate>
            </Setter.Value>
        </Setter>
        <Style.Triggers>
            <Trigger Property=""Orientation"" Value=""Horizontal"">
                <Setter Property=""Width"" Value=""Auto""/>
                <Setter Property=""MinWidth"" Value=""0""/>
                <Setter Property=""Height"" Value=""8""/>
                <Setter Property=""MinHeight"" Value=""8""/>
                <Setter Property=""Template"">
                    <Setter.Value>
                        <ControlTemplate TargetType=""ScrollBar"">
                            <Grid Background=""Transparent"" SnapsToDevicePixels=""True"">
                                <Track x:Name=""PART_Track"" IsDirectionReversed=""False"">
                                    <Track.Thumb>
                                        <Thumb Style=""{StaticResource ScrollThumbStyle}""/>
                                    </Track.Thumb>
                                </Track>
                            </Grid>
                        </ControlTemplate>
                    </Setter.Value>
                </Setter>
            </Trigger>
        </Style.Triggers>
    </Style>

    <Style x:Key=""CleanListBoxStyle"" TargetType=""ListBox"">
        <Setter Property=""Background"" Value=""Transparent""/>
        <Setter Property=""BorderThickness"" Value=""0""/>
        <Setter Property=""Padding"" Value=""0""/>
        <Setter Property=""ScrollViewer.HorizontalScrollBarVisibility"" Value=""Disabled""/>
        <Setter Property=""Template"">
            <Setter.Value>
                <ControlTemplate TargetType=""ListBox"">
                    <ScrollViewer Focusable=""False"" Padding=""{TemplateBinding Padding}"">
                        <ItemsPresenter SnapsToDevicePixels=""{TemplateBinding SnapsToDevicePixels}""/>
                    </ScrollViewer>
                </ControlTemplate>
            </Setter.Value>
        </Setter>
    </Style>

    <Style x:Key=""SidebarListBoxItemStyle"" TargetType=""ListBoxItem"">
        <Setter Property=""Background"" Value=""Transparent""/>
        <Setter Property=""Foreground"" Value=""{DynamicResource InkBrush}""/>
        <Setter Property=""Padding"" Value=""10,7""/>
        <Setter Property=""Margin"" Value=""8,1,8,1""/>
        <Setter Property=""Cursor"" Value=""Hand""/>
        <Setter Property=""FocusVisualStyle"" Value=""{StaticResource RoundedFocusVisual}""/>
        <Setter Property=""Template"">
            <Setter.Value>
                <ControlTemplate TargetType=""ListBoxItem"">
                    <Border x:Name=""bd"" Background=""{TemplateBinding Background}"" CornerRadius=""8"" Padding=""{TemplateBinding Padding}"" SnapsToDevicePixels=""True"">
                        <Grid>
                            <Grid.ColumnDefinitions>
                                <ColumnDefinition Width=""Auto""/>
                                <ColumnDefinition Width=""*""/>
                            </Grid.ColumnDefinitions>
                            <Border x:Name=""bar"" Width=""3"" Height=""14"" CornerRadius=""1.5"" Background=""{DynamicResource AccentBrush}"" Margin=""0,0,7,0"" Visibility=""Collapsed"" VerticalAlignment=""Center""/>
                            <ContentPresenter Grid.Column=""1"" VerticalAlignment=""Center""/>
                        </Grid>
                    </Border>
                    <ControlTemplate.Triggers>
                        <Trigger Property=""IsMouseOver"" Value=""True"">
                            <Setter TargetName=""bd"" Property=""Background"" Value=""{DynamicResource HoverBrush}""/>
                        </Trigger>
                        <Trigger Property=""IsSelected"" Value=""True"">
                            <Setter TargetName=""bd"" Property=""Background"" Value=""{DynamicResource AccentSoftBrush}""/>
                            <Setter TargetName=""bar"" Property=""Visibility"" Value=""Visible""/>
                            <Setter Property=""Foreground"" Value=""{DynamicResource AccentInkBrush}""/>
                            <Setter Property=""FontWeight"" Value=""SemiBold""/>
                        </Trigger>
                    </ControlTemplate.Triggers>
                </ControlTemplate>
            </Setter.Value>
        </Setter>
    </Style>

    <Style x:Key=""CardListBoxItemStyle"" TargetType=""ListBoxItem"">
        <Setter Property=""Background"" Value=""{DynamicResource SurfaceBrush}""/>
        <Setter Property=""Foreground"" Value=""{DynamicResource InkBrush}""/>
        <Setter Property=""BorderBrush"" Value=""{DynamicResource BorderBrush}""/>
        <Setter Property=""BorderThickness"" Value=""1""/>
        <Setter Property=""Padding"" Value=""12,9""/>
        <Setter Property=""Margin"" Value=""0,0,0,6""/>
        <Setter Property=""Cursor"" Value=""Hand""/>
        <Setter Property=""FocusVisualStyle"" Value=""{StaticResource RoundedFocusVisual}""/>
        <Setter Property=""Template"">
            <Setter.Value>
                <ControlTemplate TargetType=""ListBoxItem"">
                    <Border x:Name=""bd"" Background=""{TemplateBinding Background}"" BorderBrush=""{TemplateBinding BorderBrush}"" BorderThickness=""1"" CornerRadius=""9"" Padding=""{TemplateBinding Padding}"" SnapsToDevicePixels=""True"">
                        <ContentPresenter VerticalAlignment=""Center""/>
                    </Border>
                    <ControlTemplate.Triggers>
                        <Trigger Property=""IsMouseOver"" Value=""True"">
                            <Setter TargetName=""bd"" Property=""Background"" Value=""{DynamicResource HoverBrush}""/>
                            <Setter TargetName=""bd"" Property=""BorderBrush"" Value=""{DynamicResource BorderStrongBrush}""/>
                        </Trigger>
                        <Trigger Property=""IsSelected"" Value=""True"">
                            <Setter TargetName=""bd"" Property=""Background"" Value=""{DynamicResource AccentSoftBrush}""/>
                            <Setter TargetName=""bd"" Property=""BorderBrush"" Value=""{DynamicResource AccentBrush}""/>
                            <Setter Property=""Foreground"" Value=""{DynamicResource AccentInkBrush}""/>
                            <Setter Property=""FontWeight"" Value=""SemiBold""/>
                        </Trigger>
                    </ControlTemplate.Triggers>
                </ControlTemplate>
            </Setter.Value>
        </Setter>
    </Style>

    <Style TargetType=""ToolTip"">
        <Setter Property=""Background"" Value=""{DynamicResource SurfaceBrush}""/>
        <Setter Property=""Foreground"" Value=""{DynamicResource InkBrush}""/>
        <Setter Property=""BorderBrush"" Value=""{DynamicResource BorderStrongBrush}""/>
        <Setter Property=""BorderThickness"" Value=""1""/>
        <Setter Property=""Padding"" Value=""9,5""/>
        <Setter Property=""FontSize"" Value=""12""/>
        <Setter Property=""Template"">
            <Setter.Value>
                <ControlTemplate TargetType=""ToolTip"">
                    <Grid>
                        <Border Background=""{TemplateBinding Background}"" BorderBrush=""{TemplateBinding BorderBrush}"" BorderThickness=""1"" CornerRadius=""7"">
                            <Border.Effect>
                                <DropShadowEffect BlurRadius=""10"" ShadowDepth=""2"" Opacity=""0.12"" Color=""#2E2623""/>
                            </Border.Effect>
                        </Border>
                        <Border Background=""{TemplateBinding Background}"" BorderBrush=""{TemplateBinding BorderBrush}"" BorderThickness=""1"" CornerRadius=""7"" Padding=""{TemplateBinding Padding}"">
                            <ContentPresenter/>
                        </Border>
                    </Grid>
                </ControlTemplate>
            </Setter.Value>
        </Setter>
    </Style>

    <Style TargetType=""ContextMenu"">
        <Setter Property=""Background"" Value=""{DynamicResource MenuBrush}""/>
        <Setter Property=""Foreground"" Value=""{DynamicResource InkBrush}""/>
        <Setter Property=""BorderBrush"" Value=""{DynamicResource MenuBorderBrush}""/>
        <Setter Property=""BorderThickness"" Value=""1""/>
        <Setter Property=""Padding"" Value=""6""/>
        <Setter Property=""HasDropShadow"" Value=""False""/>
        <Setter Property=""Template"">
            <Setter.Value>
                <ControlTemplate TargetType=""ContextMenu"">
                    <Grid Margin=""8"">
                        <Border Background=""{TemplateBinding Background}"" BorderBrush=""{TemplateBinding BorderBrush}"" BorderThickness=""1"" CornerRadius=""12"">
                            <Border.Effect>
                                <DropShadowEffect BlurRadius=""20"" ShadowDepth=""4"" Opacity=""0.18"" Color=""#1E1612""/>
                            </Border.Effect>
                        </Border>
                        <Border Background=""{TemplateBinding Background}"" BorderBrush=""{TemplateBinding BorderBrush}"" BorderThickness=""1"" CornerRadius=""12"" Padding=""{TemplateBinding Padding}"">
                            <StackPanel IsItemsHost=""True"" KeyboardNavigation.DirectionalNavigation=""Cycle""/>
                        </Border>
                    </Grid>
                </ControlTemplate>
            </Setter.Value>
        </Setter>
    </Style>

    <Style TargetType=""Separator"">
        <Setter Property=""Height"" Value=""1""/>
        <Setter Property=""Margin"" Value=""10,5""/>
        <Setter Property=""Background"" Value=""{DynamicResource BorderBrush}""/>
        <Setter Property=""Template"">
            <Setter.Value>
                <ControlTemplate TargetType=""Separator"">
                    <Border Height=""1"" Background=""{TemplateBinding Background}"" CornerRadius=""0.5""/>
                </ControlTemplate>
            </Setter.Value>
        </Setter>
    </Style>

    <Style TargetType=""MenuItem"">
        <Setter Property=""Foreground"" Value=""{DynamicResource InkBrush}""/>
        <Setter Property=""FontSize"" Value=""13""/>
        <Setter Property=""Padding"" Value=""10,7""/>
        <Setter Property=""Cursor"" Value=""Hand""/>
        <Setter Property=""Template"">
            <Setter.Value>
                <ControlTemplate TargetType=""MenuItem"">
                    <Border x:Name=""bd"" Background=""Transparent"" CornerRadius=""8"" Padding=""{TemplateBinding Padding}"" Margin=""0,1"" SnapsToDevicePixels=""True"">
                        <Grid>
                            <Grid.ColumnDefinitions>
                                <ColumnDefinition Width=""20""/>
                                <ColumnDefinition Width=""*""/>
                                <ColumnDefinition Width=""16""/>
                            </Grid.ColumnDefinitions>
                            <Border x:Name=""bar"" Grid.Column=""0"" Width=""3"" Height=""16"" CornerRadius=""1.5"" Background=""{DynamicResource AccentBrush}"" Margin=""3,0,0,0"" Visibility=""Collapsed"" VerticalAlignment=""Center"" HorizontalAlignment=""Left""/>
                            <Ellipse x:Name=""dot"" Grid.Column=""0"" Width=""6"" Height=""6"" Fill=""{DynamicResource AccentBrush}"" Visibility=""Collapsed"" VerticalAlignment=""Center"" HorizontalAlignment=""Center""/>
                            <ContentPresenter Grid.Column=""1"" ContentSource=""Header"" VerticalAlignment=""Center"" RecognizesAccessKey=""True""/>
                            <Path x:Name=""arrow"" Grid.Column=""2"" Data=""M6,4 L10,8 L6,12"" Stroke=""{DynamicResource MutedBrush}"" StrokeThickness=""1.5"" StrokeStartLineCap=""Round"" StrokeEndLineCap=""Round"" Visibility=""Collapsed"" VerticalAlignment=""Center"" HorizontalAlignment=""Right"" Stretch=""None""/>
                            <Popup x:Name=""PART_Popup"" Placement=""Right"" HorizontalOffset=""-2"" VerticalOffset=""-5"" IsOpen=""{Binding IsSubmenuOpen, RelativeSource={RelativeSource TemplatedParent}}"" AllowsTransparency=""True"" Focusable=""False"" PopupAnimation=""Fade"">
                                <Grid Margin=""8"">
                                    <Border Background=""{DynamicResource MenuBrush}"" BorderBrush=""{DynamicResource MenuBorderBrush}"" BorderThickness=""1"" CornerRadius=""12"">
                                        <Border.Effect>
                                            <DropShadowEffect BlurRadius=""20"" ShadowDepth=""4"" Opacity=""0.18"" Color=""#1E1612""/>
                                        </Border.Effect>
                                    </Border>
                                    <Border Background=""{DynamicResource MenuBrush}"" BorderBrush=""{DynamicResource MenuBorderBrush}"" BorderThickness=""1"" CornerRadius=""12"" Padding=""6"">
                                        <StackPanel IsItemsHost=""True"" KeyboardNavigation.DirectionalNavigation=""Cycle""/>
                                    </Border>
                                </Grid>
                            </Popup>
                        </Grid>
                    </Border>
                    <ControlTemplate.Triggers>
                        <Trigger Property=""Role"" Value=""SubmenuHeader"">
                            <Setter TargetName=""arrow"" Property=""Visibility"" Value=""Visible""/>
                        </Trigger>
                        <Trigger Property=""IsHighlighted"" Value=""True"">
                            <Setter TargetName=""bd"" Property=""Background"" Value=""{DynamicResource AccentSoftBrush}""/>
                            <Setter TargetName=""bar"" Property=""Visibility"" Value=""Visible""/>
                            <Setter Property=""Foreground"" Value=""{DynamicResource AccentInkBrush}""/>
                        </Trigger>
                        <Trigger Property=""IsChecked"" Value=""True"">
                            <Setter TargetName=""dot"" Property=""Visibility"" Value=""Visible""/>
                            <Setter TargetName=""bar"" Property=""Visibility"" Value=""Collapsed""/>
                            <Setter Property=""Foreground"" Value=""{DynamicResource AccentInkBrush}""/>
                            <Setter Property=""FontWeight"" Value=""SemiBold""/>
                        </Trigger>
                        <Trigger Property=""IsEnabled"" Value=""False"">
                            <Setter Property=""Opacity"" Value=""0.45""/>
                        </Trigger>
                    </ControlTemplate.Triggers>
                </ControlTemplate>
            </Setter.Value>
        </Setter>
    </Style>

    <Style TargetType=""Expander"">
        <Setter Property=""Foreground"" Value=""{DynamicResource InkBrush}""/>
        <Setter Property=""Background"" Value=""{DynamicResource SurfaceBrush}""/>
        <Setter Property=""BorderBrush"" Value=""{DynamicResource BorderBrush}""/>
        <Setter Property=""BorderThickness"" Value=""1""/>
        <Setter Property=""Template"">
            <Setter.Value>
                <ControlTemplate TargetType=""Expander"">
                    <Border Background=""{TemplateBinding Background}"" BorderBrush=""{TemplateBinding BorderBrush}"" BorderThickness=""1"" CornerRadius=""10"" Padding=""14,10"">
                        <StackPanel>
                            <ToggleButton x:Name=""HeaderToggle"" IsChecked=""{Binding IsExpanded, Mode=TwoWay, RelativeSource={RelativeSource TemplatedParent}}"" Background=""Transparent"" BorderThickness=""0"" Cursor=""Hand"" HorizontalContentAlignment=""Stretch"">
                                <ToggleButton.Template>
                                    <ControlTemplate TargetType=""ToggleButton"">
                                        <Grid Background=""Transparent"">
                                            <Grid.ColumnDefinitions>
                                                <ColumnDefinition Width=""*""/>
                                                <ColumnDefinition Width=""Auto""/>
                                            </Grid.ColumnDefinitions>
                                            <ContentPresenter Content=""{TemplateBinding Content}"" VerticalAlignment=""Center""/>
                                            <Path x:Name=""chev"" Grid.Column=""1"" Data=""M5,7 L10,12 L15,7"" Stroke=""{DynamicResource MutedBrush}"" StrokeThickness=""1.6"" StrokeStartLineCap=""Round"" StrokeEndLineCap=""Round"" Width=""14"" Height=""14"" Stretch=""Uniform"" VerticalAlignment=""Center"" RenderTransformOrigin=""0.5,0.5"">
                                                <Path.RenderTransform>
                                                    <RotateTransform Angle=""0""/>
                                                </Path.RenderTransform>
                                            </Path>
                                        </Grid>
                                        <ControlTemplate.Triggers>
                                            <Trigger Property=""IsChecked"" Value=""True"">
                                                <Setter TargetName=""chev"" Property=""RenderTransform"">
                                                    <Setter.Value>
                                                        <RotateTransform Angle=""180""/>
                                                    </Setter.Value>
                                                </Setter>
                                            </Trigger>
                                        </ControlTemplate.Triggers>
                                    </ControlTemplate>
                                </ToggleButton.Template>
                                <ContentPresenter ContentSource=""Header"" TextElement.FontSize=""14"" TextElement.FontWeight=""SemiBold"" TextElement.Foreground=""{DynamicResource InkBrush}""/>
                            </ToggleButton>
                            <ContentPresenter x:Name=""ExpandSite"" Visibility=""Collapsed"" Margin=""0,10,0,2""/>
                        </StackPanel>
                    </Border>
                    <ControlTemplate.Triggers>
                        <Trigger Property=""IsExpanded"" Value=""True"">
                            <Setter TargetName=""ExpandSite"" Property=""Visibility"" Value=""Visible""/>
                        </Trigger>
                    </ControlTemplate.Triggers>
                </ControlTemplate>
            </Setter.Value>
        </Setter>
    </Style>
</ResourceDictionary>";
    }
}
