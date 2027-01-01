// 皮肤编辑器实时动画预览与时间轴：还原四套基底动作分段与镜像规则，支持透明棋盘、定位辅线、缩放、变速、逐帧与点选取色。
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using GuideLine = System.Windows.Shapes.Line;

namespace Xiaosiyou {
    sealed class SkinEditorPreview : UserControl {
        static readonly ScaleTransform MirrorTransform = CreateFrozenMirror();
        static readonly double[] ZoomLevels = { 1.0, 1.5, 2.0, 3.0 };
        static readonly string[] ZoomLabels = { "1x", "1.5x", "2x", "3x" };
        static readonly double[] SpeedLevels = { 0.25, 0.5, 1.0, 1.5, 2.0 };
        static readonly string[] SpeedLabels = { "0.25x", "0.5x", "1x", "1.5x", "2x" };

        const double FootAnchorY = 198.0;
        const double GrabAnchorX = 168.0;
        const double SitAnchorY = 158.0;
        const double TopHangAnchorY = 14.0;

        sealed class FrameStep {
            public readonly int SourceIndex;
            public readonly int DelayMs;
            public readonly bool Flip;
            public FrameStep(int sourceIndex, int delayMs, bool flip) {
                SourceIndex = sourceIndex;
                DelayMs = delayMs > 0 ? delayMs : 100;
                Flip = flip;
            }
        }

        sealed class SegmentOption {
            public readonly string Key;
            public readonly string Label;
            public readonly bool AllowsDirection;
            public SegmentOption(string key, string label, bool allowsDirection) {
                Key = key;
                Label = label;
                AllowsDirection = allowsDirection;
            }
            public override string ToString() { return Label; }
        }

        readonly TextBlock titleText;
        readonly Border pickedDot;
        readonly TextBlock pickedText;
        readonly CheckBox guideToggle;
        readonly ComboBox zoomBox;
        readonly Border stageCard;
        readonly ScaleTransform stageZoom = new ScaleTransform(1.0, 1.0);
        readonly Grid frameSurface;
        readonly Image spriteImage;
        readonly Canvas guideCanvas;
        readonly GuideLine footLine;
        readonly GuideLine grabLine;
        readonly GuideLine sitLine;
        readonly GuideLine hangLine;
        readonly Border footTag;
        readonly Border grabTag;
        readonly TextBlock grabTagText;
        readonly Border sitTag;
        readonly Border hangTag;
        readonly TextBlock stepText;
        readonly Slider timelineSlider;
        readonly TextBlock sourceText;
        readonly Button prevBtn;
        readonly Button playPauseBtn;
        readonly Button nextBtn;
        readonly ComboBox speedBox;
        readonly ComboBox segmentBox;
        readonly CheckBox directionToggle;

        readonly List<SegmentOption> segments = new List<SegmentOption>();
        readonly List<FrameStep> sequence = new List<FrameStep>();
        readonly Stopwatch frameClock = new Stopwatch();

        BitmapSource currentSheet;
        BitmapSource[] cachedFrames;
        PetGesture currentClip;
        string currentBaseOutfit = "original";
        int currentStep;
        double stepElapsedMs;
        double playbackSpeed = 1.0;
        double currentZoom = 1.0;
        bool facingLeft;
        bool playing;
        bool currentFlip;
        bool renderingHooked;
        bool themeSubscribed;
        bool syncingUi;

        public event Action<Color> ColorPicked;

        public int FrameIndex {
            get {
                if (sequence.Count == 0 || currentStep < 0 || currentStep >= sequence.Count) return 0;
                return sequence[currentStep].SourceIndex;
            }
        }

        public SkinEditorPreview() {
            MinWidth = 410;
            MinHeight = 400;
            FontFamily = Theme.UiFont;
            Foreground = Theme.Ink;

            var root = new Grid { Margin = new Thickness(8, 6, 8, 6) };
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            // 顶部信息与视图栏
            var topBar = new Grid { Margin = new Thickness(0, 0, 0, 6) };
            topBar.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            topBar.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var titleRow = new Grid { VerticalAlignment = VerticalAlignment.Center };
            titleRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            titleRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            titleRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            titleText = new TextBlock {
                Text = "未加载动作",
                FontSize = 13,
                FontWeight = FontWeights.SemiBold,
                Foreground = Theme.Ink,
                TextTrimming = TextTrimming.CharacterEllipsis,
                VerticalAlignment = VerticalAlignment.Center
            };
            pickedDot = new Border {
                Width = 10,
                Height = 10,
                CornerRadius = new CornerRadius(5),
                BorderBrush = Theme.BorderStrong,
                BorderThickness = new Thickness(1),
                Margin = new Thickness(8, 0, 4, 0),
                VerticalAlignment = VerticalAlignment.Center,
                Visibility = Visibility.Collapsed
            };
            pickedText = new TextBlock {
                FontSize = 11.5,
                FontFamily = Theme.MonoFont,
                Foreground = Theme.Muted,
                VerticalAlignment = VerticalAlignment.Center,
                Visibility = Visibility.Collapsed
            };
            Grid.SetColumn(titleText, 0);
            Grid.SetColumn(pickedDot, 1);
            Grid.SetColumn(pickedText, 2);
            titleRow.Children.Add(titleText);
            titleRow.Children.Add(pickedDot);
            titleRow.Children.Add(pickedText);
            Grid.SetColumn(titleRow, 0);
            topBar.Children.Add(titleRow);

            var viewRow = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 0, 0) };
            guideToggle = new CheckBox {
                Content = "辅线",
                Style = Theme.StyleOf("PillCheckBoxStyle"),
                Padding = new Thickness(9, 4, 9, 4),
                Margin = new Thickness(0, 0, 6, 0),
                ToolTip = "显示脚底(y=198)、抓边(x=168)等锚点定位线",
                VerticalAlignment = VerticalAlignment.Center
            };
            guideToggle.Checked += OnGuideToggleChanged;
            guideToggle.Unchecked += OnGuideToggleChanged;

            zoomBox = new ComboBox {
                MinWidth = 68,
                FontSize = 12,
                ToolTip = "预览缩放倍率（也支持 Ctrl+滚轮）",
                VerticalAlignment = VerticalAlignment.Center
            };
            for (int i = 0; i < ZoomLabels.Length; i++) zoomBox.Items.Add(ZoomLabels[i]);
            zoomBox.SelectedIndex = 0;
            zoomBox.SelectionChanged += OnZoomChanged;

            viewRow.Children.Add(guideToggle);
            viewRow.Children.Add(zoomBox);
            Grid.SetColumn(viewRow, 1);
            topBar.Children.Add(viewRow);
            Grid.SetRow(topBar, 0);
            root.Children.Add(topBar);

            // 中央透明棋盘舞台
            spriteImage = new Image {
                Width = SkinPack.CellWidth,
                Height = SkinPack.CellHeight,
                Stretch = Stretch.Fill,
                RenderTransformOrigin = new Point(0.5, 0.5),
                SnapsToDevicePixels = true,
                IsHitTestVisible = false
            };
            RenderOptions.SetBitmapScalingMode(spriteImage, BitmapScalingMode.HighQuality);

            guideCanvas = new Canvas {
                Width = SkinPack.CellWidth,
                Height = SkinPack.CellHeight,
                IsHitTestVisible = false,
                Visibility = Visibility.Collapsed
            };
            footLine = MakeGuideLine(0, FootAnchorY, SkinPack.CellWidth, FootAnchorY, "#D94E3B", new double[] { 4, 2 });
            grabLine = MakeGuideLine(GrabAnchorX, 0, GrabAnchorX, SkinPack.CellHeight, "#2D8A8A", new double[] { 4, 2 });
            sitLine = MakeGuideLine(0, SitAnchorY, SkinPack.CellWidth, SitAnchorY, "#C88A2B", new double[] { 2, 3 });
            hangLine = MakeGuideLine(0, TopHangAnchorY, SkinPack.CellWidth, TopHangAnchorY, "#7C63C4", new double[] { 2, 3 });

            footTag = MakeGuideTag("脚198", "#D94E3B");
            Canvas.SetLeft(footTag, 3);
            Canvas.SetTop(footTag, FootAnchorY - 14);

            grabTag = MakeGuideTag("抓168", "#2D8A8A", out grabTagText);
            Canvas.SetLeft(grabTag, GrabAnchorX - 34);
            Canvas.SetTop(grabTag, 3);

            sitTag = MakeGuideTag("臀158", "#C88A2B");
            Canvas.SetLeft(sitTag, 3);
            Canvas.SetTop(sitTag, SitAnchorY - 14);

            hangTag = MakeGuideTag("挂14", "#7C63C4");
            Canvas.SetLeft(hangTag, 3);
            Canvas.SetTop(hangTag, TopHangAnchorY + 2);

            guideCanvas.Children.Add(footLine);
            guideCanvas.Children.Add(grabLine);
            guideCanvas.Children.Add(sitLine);
            guideCanvas.Children.Add(hangLine);
            guideCanvas.Children.Add(footTag);
            guideCanvas.Children.Add(grabTag);
            guideCanvas.Children.Add(sitTag);
            guideCanvas.Children.Add(hangTag);

            frameSurface = new Grid {
                Width = SkinPack.CellWidth,
                Height = SkinPack.CellHeight,
                ClipToBounds = true,
                Cursor = Cursors.Cross,
                ToolTip = "点击非透明像素取色并自动暂停"
            };
            frameSurface.Children.Add(spriteImage);
            frameSurface.Children.Add(guideCanvas);
            frameSurface.MouseLeftButtonDown += OnFrameSurfaceMouseDown;

            var stageFrame = new Border {
                BorderBrush = Theme.BorderStrong,
                BorderThickness = new Thickness(1),
                SnapsToDevicePixels = true,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                LayoutTransform = stageZoom,
                Child = frameSurface
            };

            var stageCenter = new Grid {
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(10)
            };
            stageCenter.Children.Add(stageFrame);

            var scroller = new ScrollViewer {
                HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                Focusable = false,
                Content = stageCenter
            };
            scroller.PreviewMouseWheel += OnStagePreviewMouseWheel;

            stageCard = new Border {
                Background = Theme.CodeBg,
                BorderBrush = Theme.Border,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(10),
                ClipToBounds = true,
                Child = scroller
            };
            Grid.SetRow(stageCard, 1);
            root.Children.Add(stageCard);

            // 时间轴拖动条
            var timelineRow = new Grid { Margin = new Thickness(0, 8, 0, 2) };
            timelineRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            timelineRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            timelineRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            stepText = new TextBlock {
                Text = "0/0",
                FontSize = 11.5,
                FontFamily = Theme.MonoFont,
                Foreground = Theme.Muted,
                MinWidth = 44,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 6, 0)
            };
            timelineSlider = new Slider {
                Minimum = 0,
                Maximum = 0,
                Value = 0,
                TickFrequency = 1,
                IsSnapToTickEnabled = true,
                IsMoveToPointEnabled = true,
                VerticalAlignment = VerticalAlignment.Center,
                Cursor = Cursors.Hand,
                ToolTip = "拖动时间轴定位帧"
            };
            timelineSlider.PreviewMouseLeftButtonDown += OnTimelineMouseDown;
            timelineSlider.ValueChanged += OnTimelineValueChanged;

            sourceText = new TextBlock {
                Text = "格 #0",
                FontSize = 11.5,
                FontFamily = Theme.MonoFont,
                Foreground = Theme.Muted,
                MinWidth = 84,
                TextAlignment = TextAlignment.Right,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(6, 0, 0, 0),
                ToolTip = "当前源图 0 基格号与物理帧延时"
            };
            Grid.SetColumn(stepText, 0);
            Grid.SetColumn(timelineSlider, 1);
            Grid.SetColumn(sourceText, 2);
            timelineRow.Children.Add(stepText);
            timelineRow.Children.Add(timelineSlider);
            timelineRow.Children.Add(sourceText);
            Grid.SetRow(timelineRow, 2);
            root.Children.Add(timelineRow);

            // 播放控制栏（WrapPanel 保证窄宽不溢出）
            var controlBar = new WrapPanel {
                Orientation = Orientation.Horizontal,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 4, 0, 0)
            };

            prevBtn = MakeStepButton(true, "上一帧", OnPrevClicked);
            playPauseBtn = new Button {
                Width = 32,
                Height = 30,
                Padding = new Thickness(0),
                Margin = new Thickness(0, 2, 4, 2),
                Style = Theme.StyleOf("PrimaryButtonStyle"),
                ToolTip = "播放 / 暂停",
                VerticalAlignment = VerticalAlignment.Center
            };
            playPauseBtn.Click += OnPlayPauseClicked;

            nextBtn = MakeStepButton(false, "下一帧", OnNextClicked);
            nextBtn.Margin = new Thickness(0, 2, 8, 2);

            speedBox = new ComboBox {
                MinWidth = 74,
                Margin = new Thickness(0, 2, 6, 2),
                FontSize = 12,
                ToolTip = "播放倍速",
                VerticalAlignment = VerticalAlignment.Center
            };
            for (int i = 0; i < SpeedLabels.Length; i++) speedBox.Items.Add(SpeedLabels[i]);
            speedBox.SelectedIndex = 2; // 1x
            speedBox.SelectionChanged += OnSpeedChanged;

            segmentBox = new ComboBox {
                MinWidth = 98,
                Margin = new Thickness(0, 2, 6, 2),
                FontSize = 12,
                ToolTip = "切换动作分段或全格检查",
                VerticalAlignment = VerticalAlignment.Center
            };
            segmentBox.SelectionChanged += OnSegmentChanged;

            directionToggle = new CheckBox {
                Content = "右向",
                Style = Theme.StyleOf("PillCheckBoxStyle"),
                Padding = new Thickness(9, 4, 9, 4),
                Margin = new Thickness(0, 2, 0, 2),
                ToolTip = "切换左右方向播放（遵循运行时镜像规则）",
                VerticalAlignment = VerticalAlignment.Center
            };
            directionToggle.Checked += OnDirectionChanged;
            directionToggle.Unchecked += OnDirectionChanged;

            controlBar.Children.Add(prevBtn);
            controlBar.Children.Add(playPauseBtn);
            controlBar.Children.Add(nextBtn);
            controlBar.Children.Add(speedBox);
            controlBar.Children.Add(segmentBox);
            controlBar.Children.Add(directionToggle);
            Grid.SetRow(controlBar, 3);
            root.Children.Add(controlBar);

            Content = root;

            RefreshCheckerBrush();
            UpdatePlayPauseIcon();
            UpdateControlsEnabled();

            Loaded += OnLoaded;
            Unloaded += OnUnloaded;
            IsVisibleChanged += OnIsVisibleChanged;
        }

        public void ShowSheet(BitmapSource sheet, PetGesture clip, string baseOutfit, bool keepFrame) {
            string normalizedOutfit = NormalizeOutfit(baseOutfit);
            bool sameClip = clip == currentClip;
            bool sameOutfit = String.Equals(normalizedOutfit, currentBaseOutfit, StringComparison.Ordinal);
            int prevSourceIndex = FrameIndex;
            int prevStep = currentStep;
            string prevSegKey = CurrentSegmentKey();

            currentSheet = sheet;
            currentClip = clip;
            currentBaseOutfit = normalizedOutfit;
            int totalCells = TotalCellCount(clip);
            cachedFrames = new BitmapSource[totalCells];

            if (!keepFrame) {
                if (clip == null) {
                    pickedDot.Visibility = Visibility.Collapsed;
                    pickedText.Text = "";
                    pickedText.Visibility = Visibility.Collapsed;
                }
                facingLeft = false;
                RebuildSegmentOptions(clip, normalizedOutfit, null);
                RebuildSequence(false, 0, 0);
                currentStep = 0;
                stepElapsedMs = 0;
                playing = currentSheet != null && sequence.Count > 1;
            } else if (sameClip && sameOutfit && segments.Count > 0) {
                if (sequence.Count == 0) {
                    RebuildSequence(true, prevSourceIndex, prevStep);
                } else {
                    if (currentStep < 0) currentStep = 0;
                    if (currentStep >= sequence.Count) currentStep = sequence.Count - 1;
                }
                if (currentSheet == null || sequence.Count <= 1) playing = false;
            } else {
                RebuildSegmentOptions(clip, normalizedOutfit, sameClip ? prevSegKey : null);
                RebuildSequence(true, prevSourceIndex, prevStep);
                if (currentSheet == null || sequence.Count <= 1) playing = false;
            }

            UpdateTitleText();
            UpdateGuideVisibility();
            UpdateDirectionControl();
            UpdateControlsEnabled();
            UpdatePlayPauseIcon();
            RenderCurrentFrame();

            if (playing && currentSheet != null && sequence.Count > 1) StartClock();
            else StopClock();
        }

        public void Pause() {
            playing = false;
            StopClock();
            UpdatePlayPauseIcon();
        }

        void OnLoaded(object sender, RoutedEventArgs e) {
            if (!themeSubscribed) {
                Theme.ThemeChanged += OnThemeChanged;
                themeSubscribed = true;
            }
            RefreshCheckerBrush();
            if (playing && currentSheet != null && sequence.Count > 1 && IsVisible) StartClock();
        }

        void OnUnloaded(object sender, RoutedEventArgs e) {
            StopClock();
            if (themeSubscribed) {
                Theme.ThemeChanged -= OnThemeChanged;
                themeSubscribed = false;
            }
        }

        void OnIsVisibleChanged(object sender, DependencyPropertyChangedEventArgs e) {
            if (!IsVisible) {
                StopClock();
            } else if (IsLoaded && playing && currentSheet != null && sequence.Count > 1) {
                StartClock();
            }
        }

        void OnThemeChanged() {
            RefreshCheckerBrush();
        }

        void StartClock() {
            if (renderingHooked || !playing || currentSheet == null || sequence.Count <= 1 || !IsLoaded || !IsVisible) return;
            renderingHooked = true;
            frameClock.Restart();
            CompositionTarget.Rendering += OnRendering;
        }

        void StopClock() {
            if (renderingHooked) {
                CompositionTarget.Rendering -= OnRendering;
                renderingHooked = false;
            }
            frameClock.Stop();
        }

        void OnRendering(object sender, EventArgs e) {
            if (!playing || currentSheet == null || sequence.Count <= 1 || !IsVisible) {
                StopClock();
                return;
            }
            double dtMs = frameClock.Elapsed.TotalMilliseconds;
            frameClock.Restart();
            if (dtMs <= 0) return;
            if (dtMs > 250) dtMs = 250;

            stepElapsedMs += dtMs * playbackSpeed;
            int prev = currentStep;
            int guard = 0;
            while (guard < sequence.Count + 2) {
                int delay = Math.Max(1, sequence[currentStep].DelayMs);
                if (stepElapsedMs < delay) break;
                stepElapsedMs -= delay;
                currentStep = (currentStep + 1) % sequence.Count;
                guard++;
            }
            if (guard >= sequence.Count + 2) stepElapsedMs = 0;
            if (currentStep != prev) RenderCurrentFrame();
        }

        void OnPlayPauseClicked(object sender, RoutedEventArgs e) {
            if (currentSheet == null || sequence.Count <= 1) return;
            if (playing) {
                Pause();
            } else {
                playing = true;
                stepElapsedMs = 0;
                UpdatePlayPauseIcon();
                StartClock();
            }
        }

        void OnPrevClicked(object sender, RoutedEventArgs e) {
            StepBy(-1);
        }

        void OnNextClicked(object sender, RoutedEventArgs e) {
            StepBy(1);
        }

        void StepBy(int delta) {
            if (sequence.Count <= 1) return;
            Pause();
            int next = (currentStep + delta) % sequence.Count;
            if (next < 0) next += sequence.Count;
            currentStep = next;
            stepElapsedMs = 0;
            RenderCurrentFrame();
        }

        void OnTimelineMouseDown(object sender, MouseButtonEventArgs e) {
            if (playing) Pause();
        }

        void OnTimelineValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e) {
            if (syncingUi || sequence.Count == 0) return;
            int next = (int)Math.Round(timelineSlider.Value);
            if (next < 0) next = 0;
            if (next >= sequence.Count) next = sequence.Count - 1;
            if (next != currentStep) {
                currentStep = next;
                stepElapsedMs = 0;
                RenderCurrentFrame();
            }
        }

        void OnSpeedChanged(object sender, SelectionChangedEventArgs e) {
            int idx = speedBox.SelectedIndex;
            if (idx >= 0 && idx < SpeedLevels.Length) playbackSpeed = SpeedLevels[idx];
        }

        void OnZoomChanged(object sender, SelectionChangedEventArgs e) {
            int idx = zoomBox.SelectedIndex;
            if (idx < 0 || idx >= ZoomLevels.Length) return;
            ApplyZoom(ZoomLevels[idx]);
        }

        void OnStagePreviewMouseWheel(object sender, MouseWheelEventArgs e) {
            if ((Keyboard.Modifiers & ModifierKeys.Control) == 0) return;
            int idx = zoomBox.SelectedIndex;
            if (idx < 0) idx = 0;
            int next = e.Delta > 0 ? Math.Min(ZoomLevels.Length - 1, idx + 1) : Math.Max(0, idx - 1);
            if (next != idx) zoomBox.SelectedIndex = next;
            e.Handled = true;
        }

        void ApplyZoom(double zoom) {
            currentZoom = zoom;
            stageZoom.ScaleX = zoom;
            stageZoom.ScaleY = zoom;
            RenderOptions.SetBitmapScalingMode(spriteImage,
                zoom >= 2.0 ? BitmapScalingMode.NearestNeighbor : BitmapScalingMode.HighQuality);
            double stroke = Math.Max(0.35, 1.0 / zoom);
            footLine.StrokeThickness = stroke;
            grabLine.StrokeThickness = stroke;
            sitLine.StrokeThickness = stroke;
            hangLine.StrokeThickness = stroke;
        }

        void OnGuideToggleChanged(object sender, RoutedEventArgs e) {
            UpdateGuideVisibility();
        }

        void OnSegmentChanged(object sender, SelectionChangedEventArgs e) {
            if (syncingUi) return;
            int prevSrc = FrameIndex;
            int prevStep = currentStep;
            RebuildSequence(true, prevSrc, prevStep);
            stepElapsedMs = 0;
            UpdateDirectionControl();
            UpdateControlsEnabled();
            RenderCurrentFrame();
            if (playing && currentSheet != null && sequence.Count > 1) StartClock();
            else StopClock();
        }

        void OnDirectionChanged(object sender, RoutedEventArgs e) {
            if (syncingUi) return;
            facingLeft = directionToggle.IsChecked == true;
            int prevStep = currentStep;
            int prevSrc = FrameIndex;
            RebuildSequence(true, prevSrc, prevStep);
            stepElapsedMs = 0;
            UpdateDirectionControl();
            RenderCurrentFrame();
        }

        void OnFrameSurfaceMouseDown(object sender, MouseButtonEventArgs e) {
            if (currentSheet == null) return;
            BitmapSource frame = GetFrameBitmap(FrameIndex);
            if (frame == null) return;

            Point pos = e.GetPosition(frameSurface);
            int vx = (int)Math.Floor(pos.X);
            int vy = (int)Math.Floor(pos.Y);
            if (vx < 0 || vx >= SkinPack.CellWidth || vy < 0 || vy >= SkinPack.CellHeight) return;

            // 镜像时将视觉坐标折返到源图坐标，保证取色与源图一致。
            int srcX = currentFlip ? (SkinPack.CellWidth - 1 - vx) : vx;
            int srcY = vy;
            if (srcX < 0 || srcX >= frame.PixelWidth || srcY < 0 || srcY >= frame.PixelHeight) return;

            byte[] pixel = new byte[4];
            try {
                var dot = new CroppedBitmap(frame, new Int32Rect(srcX, srcY, 1, 1));
                BitmapSource bgra = dot.Format == PixelFormats.Bgra32
                    ? (BitmapSource)dot
                    : new FormatConvertedBitmap(dot, PixelFormats.Bgra32, null, 0);
                bgra.CopyPixels(pixel, 4, 0);
            } catch (Exception) {
                return;
            }
            if (pixel[3] == 0) return;

            Pause();
            Color picked = Color.FromRgb(pixel[2], pixel[1], pixel[0]);
            ShowPickedColor(picked);
            Action<Color> handler = ColorPicked;
            if (handler != null) handler(picked);
            e.Handled = true;
        }

        void ShowPickedColor(Color color) {
            pickedDot.Background = Theme.Solid(color);
            pickedDot.Visibility = Visibility.Visible;
            pickedText.Text = String.Format("#{0:X2}{1:X2}{2:X2}", color.R, color.G, color.B);
            pickedText.Visibility = Visibility.Visible;
        }

        void RebuildSegmentOptions(PetGesture clip, string outfitKey, string preferKey) {
            segments.Clear();
            if (clip == null) {
                segments.Add(new SegmentOption("idle", "静态待机", false));
            } else if (clip == PetGesture.Walk || clip == PetGesture.Run) {
                segments.Add(new SegmentOption("all", "完整动作", true));
                int count = clip.Frames.Length;
                int cycleStart, cycleCount;
                if (TryWalkCycle(clip, outfitKey, out cycleStart, out cycleCount)) {
                    if (cycleStart > 0 && cycleStart <= count) segments.Add(new SegmentOption("walk:lead", "起步", true));
                    if (cycleCount > 0 && cycleStart + cycleCount <= count) segments.Add(new SegmentOption("walk:cycle", "循环步态", true));
                    if (cycleStart + cycleCount < count) segments.Add(new SegmentOption("walk:tail", "收步", true));
                }
                segments.Add(new SegmentOption("raw", "全格检查", false));
            } else if (clip == PetGesture.Vault) {
                segments.Add(new SegmentOption("all", "完整动作", true));
                if (TrySegment(clip, "vault") != null) segments.Add(new SegmentOption("seg:vault", "翻窗", true));
                if (TrySegment(clip, "turnRight") != null) segments.Add(new SegmentOption("seg:turnRight", "右回正", false));
                if (TrySegment(clip, "turnLeft") != null) segments.Add(new SegmentOption("seg:turnLeft", "左回正", false));
                if (TrySegment(clip, "sit") != null) segments.Add(new SegmentOption("seg:sit", "落座", false));
                segments.Add(new SegmentOption("raw", "全格检查", false));
            } else {
                bool canMirror = SupportsMirror(clip);
                segments.Add(new SegmentOption("all", "完整动作", canMirror));
                if (clip == PetGesture.Jump) {
                    PetGesture.MotionSegment air = TrySegment(clip, "air");
                    if (air != null) {
                        if (air.Start > 0) segments.Add(new SegmentOption("jump:pre", "起跳蓄力", canMirror));
                        segments.Add(new SegmentOption("seg:air", "腾空", canMirror));
                        if (air.Start + air.Count < clip.Frames.Length) segments.Add(new SegmentOption("jump:post", "收势", canMirror));
                    }
                }
                segments.Add(new SegmentOption("raw", "全格检查", false));
            }

            int selectIdx = 0;
            if (!String.IsNullOrEmpty(preferKey)) {
                for (int i = 0; i < segments.Count; i++) {
                    if (String.Equals(segments[i].Key, preferKey, StringComparison.Ordinal)) {
                        selectIdx = i;
                        break;
                    }
                }
            }

            syncingUi = true;
            segmentBox.Items.Clear();
            for (int i = 0; i < segments.Count; i++) segmentBox.Items.Add(segments[i]);
            segmentBox.SelectedIndex = selectIdx;
            syncingUi = false;
        }

        void RebuildSequence(bool preservePosition, int prevSourceIndex, int prevStep) {
            sequence.Clear();
            SegmentOption seg = CurrentSegment();
            string segKey = seg != null ? seg.Key : "all";
            bool effectiveLeft = seg != null && seg.AllowsDirection && facingLeft;

            if (currentClip == null) {
                sequence.Add(new FrameStep(0, 100, false));
            } else if (segKey == "raw") {
                BuildRawSequence(currentClip);
            } else if (currentClip == PetGesture.Walk || currentClip == PetGesture.Run) {
                BuildWalkSequence(currentClip, segKey, effectiveLeft);
            } else if (currentClip == PetGesture.Vault) {
                BuildVaultSequence(currentClip, segKey, effectiveLeft);
            } else if (currentClip == PetGesture.Jump && (segKey == "jump:pre" || segKey == "jump:post")) {
                PetGesture.MotionSegment air = TrySegment(currentClip, "air");
                if (air != null) {
                    if (segKey == "jump:pre") AppendRange(currentClip, 0, air.Start, effectiveLeft);
                    else AppendRange(currentClip, air.Start + air.Count, currentClip.Frames.Length - (air.Start + air.Count), effectiveLeft);
                }
            } else if (segKey.StartsWith("seg:", StringComparison.Ordinal)) {
                string rawKey = segKey.Substring(4);
                PetGesture.MotionSegment ms = TrySegment(currentClip, rawKey);
                if (ms != null) AppendRange(currentClip, ms.Start, ms.Count, effectiveLeft);
            } else {
                AppendRange(currentClip, 0, currentClip.Frames.Length, effectiveLeft);
            }

            if (sequence.Count == 0) {
                int fallbackCount = currentClip == null ? 1 : Math.Max(1, currentClip.Frames.Length);
                for (int i = 0; i < fallbackCount; i++) {
                    sequence.Add(new FrameStep(i, SafeDelay(currentClip, i), false));
                }
            }

            if (!preservePosition) {
                currentStep = 0;
                return;
            }
            if (prevStep >= 0 && prevStep < sequence.Count && sequence[prevStep].SourceIndex == prevSourceIndex) {
                currentStep = prevStep;
                return;
            }
            for (int i = 0; i < sequence.Count; i++) {
                if (sequence[i].SourceIndex == prevSourceIndex) {
                    currentStep = i;
                    return;
                }
            }
            currentStep = Math.Max(0, Math.Min(sequence.Count - 1, prevStep));
        }

        // 全格检查按 0..FrameCount-1 原向依次展示（含步态末尾 4 张左转附帧）。
        void BuildRawSequence(PetGesture clip) {
            int total = TotalCellCount(clip);
            int baseCount = clip.Frames.Length;
            for (int i = 0; i < total; i++) {
                int delay;
                if (i < baseCount) {
                    delay = SafeDelay(clip, i);
                } else {
                    int extra = i - baseCount;
                    if (extra == 0) delay = SafeDelay(clip, 1);
                    else if (extra == 1) delay = SafeDelay(clip, 2);
                    else if (extra == 2) delay = SafeDelay(clip, baseCount - 3);
                    else delay = SafeDelay(clip, baseCount - 2);
                }
                sequence.Add(new FrameStep(i, delay, false));
            }
        }

        // 遵循 Pet.cs Display 规则：左向步态只镜像侧身帧，正反转身替换末尾 4 张附帧且不镜像。
        void BuildWalkSequence(PetGesture clip, string segKey, bool left) {
            int count = clip.Frames.Length;
            int total = TotalCellCount(clip);
            int start = 0;
            int end = count;
            int cycleStart, cycleCount;
            if (segKey != "all" && TryWalkCycle(clip, currentBaseOutfit, out cycleStart, out cycleCount)) {
                if (segKey == "walk:lead") { start = 0; end = Math.Min(count, cycleStart); }
                else if (segKey == "walk:cycle") { start = Math.Min(count, cycleStart); end = Math.Min(count, cycleStart + cycleCount); }
                else if (segKey == "walk:tail") { start = Math.Min(count, cycleStart + cycleCount); end = count; }
            }

            for (int f = start; f < end; f++) {
                int src = f;
                bool flip = false;
                if (left) {
                    if (f == 1 || f == 2) {
                        int extra = count + f - 1;
                        if (extra < total) src = extra;
                    } else if (f == count - 3 || f == count - 2) {
                        int extra = count + 2 + (f - (count - 3));
                        if (extra < total) src = extra;
                    } else {
                        flip = f > 2 && f < count - 3;
                    }
                }
                sequence.Add(new FrameStep(src, SafeDelay(clip, f), flip));
            }
        }

        // 遵循 Pet.Surfaces 翻窗规则：仅 vault 段随左向镜像，turnRight/turnLeft/sit 绝不镜像。
        void BuildVaultSequence(PetGesture clip, string segKey, bool left) {
            if (segKey == "all") {
                PetGesture.MotionSegment vault = TrySegment(clip, "vault");
                PetGesture.MotionSegment turn = TrySegment(clip, left ? "turnLeft" : "turnRight");
                PetGesture.MotionSegment sit = TrySegment(clip, "sit");
                if (vault != null) AppendRange(clip, vault.Start, vault.Count, left);
                if (turn != null) AppendRange(clip, turn.Start, turn.Count, false);
                if (sit != null) AppendRange(clip, sit.Start, sit.Count, false);
                return;
            }
            if (segKey == "seg:vault") {
                PetGesture.MotionSegment seg = TrySegment(clip, "vault");
                if (seg != null) AppendRange(clip, seg.Start, seg.Count, left);
            } else if (segKey == "seg:turnRight") {
                PetGesture.MotionSegment seg = TrySegment(clip, "turnRight");
                if (seg != null) AppendRange(clip, seg.Start, seg.Count, false);
            } else if (segKey == "seg:turnLeft") {
                PetGesture.MotionSegment seg = TrySegment(clip, "turnLeft");
                if (seg != null) AppendRange(clip, seg.Start, seg.Count, false);
            } else if (segKey == "seg:sit") {
                PetGesture.MotionSegment seg = TrySegment(clip, "sit");
                if (seg != null) AppendRange(clip, seg.Start, seg.Count, false);
            }
        }

        void AppendRange(PetGesture clip, int start, int count, bool flip) {
            if (clip == null || count <= 0) return;
            int total = TotalCellCount(clip);
            int max = Math.Min(total, clip.Frames.Length);
            int from = Math.Max(0, start);
            int to = Math.Min(max, from + count);
            for (int i = from; i < to; i++) {
                sequence.Add(new FrameStep(i, SafeDelay(clip, i), flip));
            }
        }

        void RenderCurrentFrame() {
            if (sequence.Count == 0 || currentStep < 0 || currentStep >= sequence.Count) {
                currentFlip = false;
                spriteImage.Source = null;
                spriteImage.RenderTransform = Transform.Identity;
                UpdateTimelineReadout(0, 0, 0);
                UpdateGuidePositions();
                return;
            }

            FrameStep step = sequence[currentStep];
            currentFlip = step.Flip;
            spriteImage.RenderTransform = currentFlip ? MirrorTransform : Transform.Identity;
            spriteImage.Source = GetFrameBitmap(step.SourceIndex);

            UpdateTimelineReadout(currentStep, step.SourceIndex, step.DelayMs);
            UpdateGuidePositions();
        }

        BitmapSource GetFrameBitmap(int sourceIndex) {
            if (currentSheet == null || cachedFrames == null) return null;
            if (sourceIndex < 0 || sourceIndex >= cachedFrames.Length) return null;
            BitmapSource cached = cachedFrames[sourceIndex];
            if (cached != null) return cached;
            try {
                BitmapSource frame = SkinEditorBitmap.Frame(currentSheet, sourceIndex);
                if (frame != null && frame.CanFreeze && !frame.IsFrozen) frame.Freeze();
                cachedFrames[sourceIndex] = frame;
                return frame;
            } catch (Exception) {
                return null;
            }
        }

        void UpdateTimelineReadout(int stepIdx, int sourceIdx, int delayMs) {
            int totalSteps = sequence.Count;
            syncingUi = true;
            timelineSlider.Maximum = Math.Max(0, totalSteps - 1);
            timelineSlider.Value = totalSteps > 0 ? stepIdx : 0;
            syncingUi = false;

            stepText.Text = totalSteps > 0 ? String.Format("{0}/{1}", stepIdx + 1, totalSteps) : "0/0";
            if (currentClip == null) {
                sourceText.Text = "格 #0 · 静态";
            } else {
                sourceText.Text = String.Format("格 #{0} · {1}ms", sourceIdx, delayMs);
            }
        }

        void UpdateTitleText() {
            string baseLabel;
            if (!SkinPack.BaseNames.TryGetValue(currentBaseOutfit, out baseLabel)) baseLabel = currentBaseOutfit;
            string clipLabel = currentClip == null ? "待机 (idle)" : currentClip.Name;
            bool staticFallback = currentClip != null && currentSheet != null &&
                currentSheet.PixelWidth == SkinPack.CellWidth && currentSheet.PixelHeight == SkinPack.CellHeight;
            titleText.Text = staticFallback
                ? String.Format("{0} · {1}（静态图）", clipLabel, baseLabel)
                : String.Format("{0} · {1}", clipLabel, baseLabel);
        }

        void UpdateGuideVisibility() {
            bool show = guideToggle.IsChecked == true;
            guideCanvas.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
            if (!show) return;

            bool showGrab = currentClip == PetGesture.EdgeGrab || currentClip == PetGesture.Climb || currentClip == PetGesture.Vault;
            bool showSit = currentClip == PetGesture.DangleSit || currentClip == PetGesture.Vault;
            bool showHang = currentClip == PetGesture.TopHang;
            grabLine.Visibility = showGrab ? Visibility.Visible : Visibility.Collapsed;
            grabTag.Visibility = showGrab ? Visibility.Visible : Visibility.Collapsed;
            sitLine.Visibility = showSit ? Visibility.Visible : Visibility.Collapsed;
            sitTag.Visibility = showSit ? Visibility.Visible : Visibility.Collapsed;
            hangLine.Visibility = showHang ? Visibility.Visible : Visibility.Collapsed;
            hangTag.Visibility = showHang ? Visibility.Visible : Visibility.Collapsed;
            UpdateGuidePositions();
        }

        void UpdateGuidePositions() {
            double grabX = currentFlip ? (SkinPack.CellWidth - GrabAnchorX) : GrabAnchorX;
            grabLine.X1 = grabX;
            grabLine.X2 = grabX;
            grabTagText.Text = currentFlip ? "抓24" : "抓168";
            Canvas.SetLeft(grabTag, currentFlip ? (grabX + 3) : (grabX - 34));
        }

        void UpdateDirectionControl() {
            SegmentOption seg = CurrentSegment();
            bool allowsDir = seg != null && seg.AllowsDirection;
            syncingUi = true;
            directionToggle.IsEnabled = allowsDir;
            directionToggle.IsChecked = allowsDir && facingLeft;
            directionToggle.Content = allowsDir ? (facingLeft ? "左向" : "右向") : "原向";
            directionToggle.ToolTip = allowsDir
                ? "切换左右方向播放（遵循运行时镜像规则）"
                : (seg != null && seg.Key == "raw" ? "全格检查按源图原始方向显示" : "该动作运行时不镜像");
            syncingUi = false;
        }

        void UpdateControlsEnabled() {
            bool multi = currentSheet != null && sequence.Count > 1;
            prevBtn.IsEnabled = multi;
            playPauseBtn.IsEnabled = multi;
            nextBtn.IsEnabled = multi;
            speedBox.IsEnabled = multi;
            timelineSlider.IsEnabled = multi;
            segmentBox.IsEnabled = segments.Count > 1;
        }

        void UpdatePlayPauseIcon() {
            playPauseBtn.Content = Theme.Icon(playing ? "pause" : "play", 13, Brushes.White);
            playPauseBtn.ToolTip = playing ? "暂停动画" : "播放动画";
        }

        void RefreshCheckerBrush() {
            Color c1 = Theme.IsNight ? Theme.ParseColor("#2D2927") : Theme.ParseColor("#F1EDE6");
            Color c2 = Theme.IsNight ? Theme.ParseColor("#3B3633") : Theme.ParseColor("#DFD9CE");
            var group = new DrawingGroup();
            group.Children.Add(new GeometryDrawing(Theme.Solid(c1), null, new RectangleGeometry(new Rect(0, 0, 16, 16))));
            var b2 = Theme.Solid(c2);
            group.Children.Add(new GeometryDrawing(b2, null, new RectangleGeometry(new Rect(0, 0, 8, 8))));
            group.Children.Add(new GeometryDrawing(b2, null, new RectangleGeometry(new Rect(8, 8, 8, 8))));
            var brush = new DrawingBrush(group) {
                TileMode = TileMode.Tile,
                Viewport = new Rect(0, 0, 16, 16),
                ViewportUnits = BrushMappingMode.Absolute
            };
            brush.Freeze();
            frameSurface.Background = brush;
        }

        SegmentOption CurrentSegment() {
            int idx = segmentBox.SelectedIndex;
            if (idx >= 0 && idx < segments.Count) return segments[idx];
            return segments.Count > 0 ? segments[0] : null;
        }

        string CurrentSegmentKey() {
            SegmentOption seg = CurrentSegment();
            return seg != null ? seg.Key : null;
        }

        static Button MakeStepButton(bool prev, string tip, RoutedEventHandler click) {
            var icon = Theme.Icon("chevron-right", 13, Theme.Ink);
            if (prev) {
                icon.RenderTransformOrigin = new Point(0.5, 0.5);
                icon.RenderTransform = MirrorTransform;
            }
            var btn = new Button {
                Width = 28,
                Height = 30,
                Padding = new Thickness(0),
                Margin = new Thickness(0, 2, 4, 2),
                Style = Theme.StyleOf("SecondaryButtonStyle"),
                Content = icon,
                ToolTip = tip,
                VerticalAlignment = VerticalAlignment.Center
            };
            btn.Click += click;
            return btn;
        }

        static GuideLine MakeGuideLine(double x1, double y1, double x2, double y2, string hex, double[] dash) {
            return new GuideLine {
                X1 = x1,
                Y1 = y1,
                X2 = x2,
                Y2 = y2,
                Stroke = Theme.Solid(Theme.ParseColor(hex)),
                StrokeThickness = 1.0,
                StrokeDashArray = new DoubleCollection(dash),
                SnapsToDevicePixels = true,
                Opacity = 0.85
            };
        }

        static Border MakeGuideTag(string label, string hex) {
            TextBlock dummy;
            return MakeGuideTag(label, hex, out dummy);
        }

        static Border MakeGuideTag(string label, string hex, out TextBlock text) {
            Color c = Theme.ParseColor(hex);
            text = new TextBlock {
                Text = label,
                FontSize = 9,
                FontFamily = Theme.MonoFont,
                Foreground = Brushes.White,
                LineHeight = 10
            };
            return new Border {
                Background = Theme.Solid(Color.FromArgb(204, c.R, c.G, c.B)),
                CornerRadius = new CornerRadius(3),
                Padding = new Thickness(3, 1, 3, 1),
                Child = text
            };
        }

        static ScaleTransform CreateFrozenMirror() {
            var t = new ScaleTransform(-1, 1);
            t.Freeze();
            return t;
        }

        static string NormalizeOutfit(string baseOutfit) {
            if (!String.IsNullOrEmpty(baseOutfit) && SkinPack.BaseNames.ContainsKey(baseOutfit)) return baseOutfit;
            return "original";
        }

        static int TotalCellCount(PetGesture clip) {
            return clip == null ? 1 : Math.Max(1, SkinPack.FrameCount(clip));
        }

        static int SafeDelay(PetGesture clip, int index) {
            if (clip == null || clip.Delays == null || clip.Delays.Length == 0) return 100;
            if (index < 0) index = 0;
            if (index >= clip.Delays.Length) index = clip.Delays.Length - 1;
            int d = clip.Delays[index];
            return d > 0 ? d : 100;
        }

        static bool SupportsMirror(PetGesture clip) {
            if (clip == null) return false;
            return clip == PetGesture.Walk ||
                clip == PetGesture.Run ||
                clip == PetGesture.Vault ||
                clip == PetGesture.EdgeGrab ||
                clip == PetGesture.Climb ||
                clip == PetGesture.Jump ||
                clip == PetGesture.Landing ||
                clip == PetGesture.Fall ||
                clip == PetGesture.Drag ||
                clip == PetGesture.ShakePanic ||
                clip == PetGesture.Dizzy ||
                clip == PetGesture.DangleSit ||
                clip == PetGesture.TopHang;
        }

        static PetGesture.MotionSegment TrySegment(PetGesture clip, string key) {
            if (clip == null || String.IsNullOrEmpty(key)) return null;
            try { return clip.Segment(key); } catch (Exception) { return null; }
        }

        static bool TryWalkCycle(PetGesture clip, string outfitKey, out int cycleStart, out int cycleCount) {
            cycleStart = 0;
            cycleCount = 0;
            string track = clip == PetGesture.Run ? (outfitKey + "-run") : outfitKey;
            try {
                cycleStart = PetWalk.CycleStart(track);
                cycleCount = PetWalk.CycleCount(track);
                return cycleStart >= 0 && cycleCount > 0;
            } catch (Exception) {
                return false;
            }
        }
    }
}
