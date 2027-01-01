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
    static partial class Theme {
        public static readonly SolidColorBrush Paper = MakeBrush("#FBF8F3");
        public static readonly SolidColorBrush Sidebar = MakeBrush("#F2EDE4");
        public static readonly SolidColorBrush Surface = MakeBrush("#FFFFFF");
        public static readonly SolidColorBrush CodeBg = MakeBrush("#F5F0E8");
        public static readonly SolidColorBrush Border = MakeBrush("#E3DBCF");
        public static readonly SolidColorBrush BorderStrong = MakeBrush("#CEC3B3");
        public static readonly SolidColorBrush Ink = MakeBrush("#26201D");
        public static readonly SolidColorBrush Muted = MakeBrush("#6C5F58");
        public static readonly SolidColorBrush Hover = MakeBrush("#EAE2D6");
        public static readonly SolidColorBrush Danger = MakeBrush("#C03B2F");
        public static readonly SolidColorBrush DangerSoft = MakeBrush("#FCEEEB");

        public static readonly SolidColorBrush Accent = MakeBrush("#C4553B");
        public static readonly SolidColorBrush AccentHover = MakeBrush("#B04830");
        public static readonly SolidColorBrush AccentPressed = MakeBrush("#983D28");
        public static readonly SolidColorBrush AccentSoft = MakeBrush("#FBEBE5");
        public static readonly SolidColorBrush AccentSoftBorder = MakeBrush("#F0CCC0");
        public static readonly SolidColorBrush AccentInk = MakeBrush("#983D28");

        // 选项栏（右键菜单 / 设置与记录下拉）专用底色，比纯白更贴近书笺纸面。
        public static readonly SolidColorBrush Menu = MakeBrush("#FFFDF9");
        public static readonly SolidColorBrush MenuBorder = MakeBrush("#DAD0C0");
        public static readonly SolidColorBrush DangerPressed = MakeBrush("#F6DBD4");

        // 编辑器级离线字体栈：衬线标题 + 现代无衬线正文 + 等宽数字/代码。
        public static readonly FontFamily SerifFont = new FontFamily("Georgia, Noto Serif SC, Source Han Serif SC, Microsoft YaHei UI");
        public static readonly FontFamily KickerFont = new FontFamily("Garamond, Georgia, Noto Serif SC, Microsoft YaHei UI");
        public static readonly FontFamily UiFont = new FontFamily("Segoe UI Variable Text, Noto Sans SC, Microsoft YaHei UI");
        public static readonly FontFamily MonoFont = new FontFamily("Cascadia Mono, Consolas, Microsoft YaHei UI");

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
        public static int FontScaleLevel { get; private set; }
        public static double ReadScale { get; private set; }
        public static double UiScale {
            get { return ReadScale > 1.0 ? (1.0 + (ReadScale - 1.0) * 0.55) : 1.0; }
        }
        public static bool HighContrast { get; private set; }
        public static event Action ThemeChanged;

        static bool initialized;
        static DispatcherTimer autoThemeTimer;
        static Brush dayGrainBrush;
        static Brush nightGrainBrush;

        static Theme() {
            CurrentOutfit = "original";
            ModeSetting = "auto";
            FontScaleLevel = 0;
            ReadScale = 1.0;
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

        public static void ApplyReadability(int fontScaleLevel, bool highContrast) {
            int level = Math.Max(0, Math.Min(2, fontScaleLevel));
            FontScaleLevel = level;
            ReadScale = level == 0 ? 1.0 : (level == 1 ? 1.14 : 1.28);
            HighContrast = highContrast;
            ApplyPalette(IsNight);
            ApplyAccent(CurrentOutfit);
            if (initialized && Application.Current != null) RefreshResources(Application.Current);
            if (ThemeChanged != null) ThemeChanged();
        }

        public static string CycleMode() {
            string next = ModeSetting == "auto" ? "day" : ModeSetting == "day" ? "night" : "auto";
            ApplyMode(next);
            return next;
        }

        // 画刷实例保持不变，只改颜色，所有已经引用它们的地方自动跟随。
        public static void ApplyOutfit(string key, BitmapSource idleSheet) {
            ApplyOutfit(key, idleSheet, null);
        }

        // 支持角色独立头像（120x120），未提供时回退裁剪 idleSheet，同时更新全身图并广播刷新。
        public static void ApplyOutfit(string key, BitmapSource idleSheet, BitmapSource avatar) {
            CurrentOutfit = String.IsNullOrEmpty(key) ? "original" : key;
            ApplyAccent(CurrentOutfit);

            ImageSource head = avatar != null ? (ImageSource)avatar : CropHead(idleSheet);
            ImageSource full = CropFull(idleSheet);
            if (head != null) AvatarHead = head;
            if (full != null) AvatarFull = full;

            if (initialized && Application.Current != null) RefreshResources(Application.Current);

            if (OutfitChanged != null) OutfitChanged();
        }

        internal static ImageSource CropHead(BitmapSource idleSheet) {
            if (idleSheet == null) return null;
            try {
                if (idleSheet.PixelWidth >= 192 && idleSheet.PixelHeight >= 208) {
                    var head = new CroppedBitmap(idleSheet, new Int32Rect(36, 14, 120, 120));
                    head.Freeze();
                    return head;
                }
                return idleSheet;
            } catch (Exception) {
                return null;
            }
        }

        internal static ImageSource CropFull(BitmapSource idleSheet) {
            if (idleSheet == null) return null;
            try {
                if (idleSheet.PixelWidth == 192 && idleSheet.PixelHeight == 208) return idleSheet;
                if (idleSheet.PixelWidth >= 192 && idleSheet.PixelHeight >= 208) {
                    var full = new CroppedBitmap(idleSheet, new Int32Rect(0, 0, 192, 208));
                    full.Freeze();
                    return full;
                }
                return idleSheet;
            } catch (Exception) {
                return null;
            }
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

    }
}
