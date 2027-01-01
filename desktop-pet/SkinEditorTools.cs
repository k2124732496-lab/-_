// 皮肤编辑器右侧美术工具面板：提供单帧/整张导入导出、像素平移、局部取色改色及撤销恢复。
using System;
using System.Globalization;
using System.IO;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using System.Windows.Threading;
using Microsoft.Win32;

namespace Xiaosiyou {
    internal sealed class SkinEditorTools : UserControl {
        static readonly int[] ShiftSteps = { 1, 2, 4, 8 };

        readonly SkinEditorPreview preview;
        readonly Action<string> changed;
        readonly Action<bool> busy;

        SkinEditorDocument currentDoc;
        PetGesture currentClip;
        bool hasCurrentSheet;
        bool isBusy;

        int shiftStep;
        bool hasPickedColor;
        Color pickedColor;
        Color targetColor;
        double targetHue;
        double targetSat;
        double targetVal;
        int tolerance;
        bool updatingColorUi;
        bool updatingToleranceUi;

        // 顶部状态与历史按钮
        TextBlock targetTitleText;
        TextBlock targetBadgeText;
        Border targetBadge;
        TextBlock targetSpecText;
        Button undoBtn;
        Button redoBtn;
        Button resetBtn;

        // 导入导出与平移按钮
        Button importFrameBtn;
        Button importSheetBtn;
        Button exportFrameBtn;
        Button exportSheetBtn;
        Button[] stepButtons;
        Button shiftUpBtn;
        Button shiftDownBtn;
        Button shiftLeftBtn;
        Button shiftRightBtn;

        // 取色改色控件
        Border pickedSwatch;
        TextBlock pickedHexText;
        TextBlock pickedHintText;
        Border targetSwatch;
        TextBox targetHexBox;
        Button copyPickedBtn;
        Grid svBox;
        Border svHueLayer;
        Grid svThumb;
        Border hueBar;
        Border hueThumb;
        Slider toleranceSlider;
        TextBox toleranceBox;
        Button recolorFrameBtn;
        Button recolorActionBtn;
        Button recolorAllBtn;

        // 内联提示与错误条
        Border statusBanner;
        TextBlock statusText;

        public SkinEditorTools(SkinEditorPreview preview, Action<string> changed, Action<bool> busy) {
            this.preview = preview;
            this.changed = changed;
            this.busy = busy;

            shiftStep = 1;
            tolerance = 36;
            targetColor = Color.FromRgb(0xC4, 0x55, 0x3B);
            RgbToHsv(targetColor, out targetHue, out targetSat, out targetVal);

            Width = 264;
            HorizontalAlignment = HorizontalAlignment.Left;
            FontFamily = Theme.UiFont;
            Foreground = Theme.Ink;

            Content = BuildLayout();
            SyncTargetColorUi(true);
            SyncStepButtons();
            UpdatePickedColorUi();
            UpdateTargetHeader();
            UpdateButtonStates();

            if (this.preview != null) {
                this.preview.ColorPicked += OnPreviewColorPicked;
            }
        }

        public void Bind(SkinEditorDocument doc, PetGesture clip) {
            currentDoc = doc;
            currentClip = clip;
            hasCurrentSheet = TryGetCurrentSheet() != null;
            UpdateTargetHeader();
            UpdateButtonStates();
        }

        UIElement BuildLayout() {
            var root = new StackPanel {
                Orientation = Orientation.Vertical
            };

            root.Children.Add(BuildHeaderCard());
            root.Children.Add(BuildIoCard());
            root.Children.Add(BuildShiftCard());
            root.Children.Add(BuildRecolorCard());
            root.Children.Add(BuildStatusBanner());
            return root;
        }

        Border MakeCard(string title) {
            var stack = new StackPanel { Orientation = Orientation.Vertical };
            if (!String.IsNullOrEmpty(title)) {
                stack.Children.Add(new TextBlock {
                    Text = title,
                    FontSize = 12.5,
                    FontWeight = FontWeights.SemiBold,
                    Foreground = Theme.Ink,
                    Margin = new Thickness(0, 0, 0, 8)
                });
            }
            return new Border {
                Background = Theme.Surface,
                BorderBrush = Theme.Border,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(10),
                Padding = new Thickness(10, 9, 10, 10),
                Margin = new Thickness(0, 0, 0, 10),
                SnapsToDevicePixels = true,
                Child = stack
            };
        }

        Border BuildHeaderCard() {
            var card = MakeCard(null);
            var stack = (StackPanel)card.Child;

            var titleRow = new Grid { Margin = new Thickness(0, 0, 0, 4) };
            titleRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            titleRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            targetTitleText = new TextBlock {
                FontSize = 13,
                FontWeight = FontWeights.SemiBold,
                Foreground = Theme.Ink,
                TextTrimming = TextTrimming.CharacterEllipsis,
                VerticalAlignment = VerticalAlignment.Center
            };
            Grid.SetColumn(targetTitleText, 0);
            titleRow.Children.Add(targetTitleText);

            targetBadgeText = new TextBlock {
                FontSize = 11,
                Foreground = Theme.AccentInk,
                VerticalAlignment = VerticalAlignment.Center
            };
            targetBadge = new Border {
                Background = Theme.AccentSoft,
                BorderBrush = Theme.AccentSoftBorder,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(9),
                Padding = new Thickness(7, 1.5, 7, 1.5),
                Margin = new Thickness(6, 0, 0, 0),
                VerticalAlignment = VerticalAlignment.Center,
                Child = targetBadgeText
            };
            Grid.SetColumn(targetBadge, 1);
            titleRow.Children.Add(targetBadge);
            stack.Children.Add(titleRow);

            targetSpecText = new TextBlock {
                FontSize = 11,
                Foreground = Theme.Muted,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 0, 0, 9)
            };
            stack.Children.Add(targetSpecText);

            var historyGrid = new Grid();
            historyGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            historyGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(6) });
            historyGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            historyGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(6) });
            historyGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            undoBtn = MakeToolButton("撤销", "撤销上一步图片修改 (Ctrl+Z)", OnUndoClick, false, 12, new Thickness(4, 5, 4, 5));
            redoBtn = MakeToolButton("重做", "重做已撤销的图片修改 (Ctrl+Y)", OnRedoClick, false, 12, new Thickness(4, 5, 4, 5));
            resetBtn = MakeToolButton("恢复动作", "恢复当前动作原始图或未提供状态", OnResetClick, false, 12, new Thickness(4, 5, 4, 5));

            Grid.SetColumn(undoBtn, 0);
            Grid.SetColumn(redoBtn, 2);
            Grid.SetColumn(resetBtn, 4);
            historyGrid.Children.Add(undoBtn);
            historyGrid.Children.Add(redoBtn);
            historyGrid.Children.Add(resetBtn);
            stack.Children.Add(historyGrid);

            return card;
        }

        Border BuildIoCard() {
            var card = MakeCard("导入与导出 PNG");
            var stack = (StackPanel)card.Child;

            var grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(6) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(6) });
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            importFrameBtn = MakeToolButton("导入单帧", "导入 192×208 PNG 替换当前帧", OnImportFrameClick, false, 12.5, new Thickness(6, 6, 6, 6));
            importSheetBtn = MakeToolButton("导入整张", "导入单帧或整张动作图集 PNG", OnImportSheetClick, false, 12.5, new Thickness(6, 6, 6, 6));
            exportFrameBtn = MakeToolButton("导出单帧", "导出当前原始格 192×208 PNG", OnExportFrameClick, false, 12.5, new Thickness(6, 6, 6, 6));
            exportSheetBtn = MakeToolButton("导出整张", "导出当前动作整张 PNG", OnExportSheetClick, false, 12.5, new Thickness(6, 6, 6, 6));

            Grid.SetRow(importFrameBtn, 0); Grid.SetColumn(importFrameBtn, 0);
            Grid.SetRow(importSheetBtn, 0); Grid.SetColumn(importSheetBtn, 2);
            Grid.SetRow(exportFrameBtn, 2); Grid.SetColumn(exportFrameBtn, 0);
            Grid.SetRow(exportSheetBtn, 2); Grid.SetColumn(exportSheetBtn, 2);

            grid.Children.Add(importFrameBtn);
            grid.Children.Add(importSheetBtn);
            grid.Children.Add(exportFrameBtn);
            grid.Children.Add(exportSheetBtn);
            stack.Children.Add(grid);

            return card;
        }

        Border BuildShiftCard() {
            var card = MakeCard("定位微调（像素平移）");
            var stack = (StackPanel)card.Child;

            var stepRow = new Grid { Margin = new Thickness(0, 0, 0, 8) };
            stepButtons = new Button[ShiftSteps.Length];
            for (int i = 0; i < ShiftSteps.Length; i++) {
                if (i > 0) stepRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(4) });
                stepRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

                int stepVal = ShiftSteps[i];
                var btn = new Button {
                    Content = stepVal + "px",
                    FontSize = 11.5,
                    Padding = new Thickness(4, 3.5, 4, 3.5),
                    ToolTip = "每次平移 " + stepVal + " 像素",
                    Style = Theme.StyleOf("PillButtonStyle")
                };
                btn.Click += delegate {
                    shiftStep = stepVal;
                    SyncStepButtons();
                };
                Grid.SetColumn(btn, i * 2);
                stepRow.Children.Add(btn);
                stepButtons[i] = btn;
            }
            stack.Children.Add(stepRow);

            var pad = new Grid { Margin = new Thickness(0, 0, 0, 7) };
            pad.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            pad.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(6) });
            pad.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            pad.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(6) });
            pad.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            pad.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            pad.RowDefinitions.Add(new RowDefinition { Height = new GridLength(6) });
            pad.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            shiftUpBtn = MakeToolButton("↑ 上", "向上平移当前帧", delegate { ApplyShift(0, -shiftStep); }, false, 12, new Thickness(4, 5, 4, 5));
            shiftLeftBtn = MakeToolButton("← 左", "向左平移当前帧（原图坐标）", delegate { ApplyShift(-shiftStep, 0); }, false, 12, new Thickness(4, 5, 4, 5));
            shiftDownBtn = MakeToolButton("↓ 下", "向下平移当前帧", delegate { ApplyShift(0, shiftStep); }, false, 12, new Thickness(4, 5, 4, 5));
            shiftRightBtn = MakeToolButton("→ 右", "向右平移当前帧（原图坐标）", delegate { ApplyShift(shiftStep, 0); }, false, 12, new Thickness(4, 5, 4, 5));

            Grid.SetRow(shiftUpBtn, 0); Grid.SetColumn(shiftUpBtn, 2);
            Grid.SetRow(shiftLeftBtn, 2); Grid.SetColumn(shiftLeftBtn, 0);
            Grid.SetRow(shiftDownBtn, 2); Grid.SetColumn(shiftDownBtn, 2);
            Grid.SetRow(shiftRightBtn, 2); Grid.SetColumn(shiftRightBtn, 4);

            pad.Children.Add(shiftUpBtn);
            pad.Children.Add(shiftLeftBtn);
            pad.Children.Add(shiftDownBtn);
            pad.Children.Add(shiftRightBtn);
            stack.Children.Add(pad);

            stack.Children.Add(new TextBlock {
                Text = "按原图单格(192×208)平移，超出边缘像素会直接裁切；镜像预览时仍移动原图格。",
                FontSize = 11,
                Foreground = Theme.Muted,
                TextWrapping = TextWrapping.Wrap
            });

            return card;
        }

        Border BuildRecolorCard() {
            var card = MakeCard("局部取色改色");
            var stack = (StackPanel)card.Child;

            // 源色（吸管取色）
            var pickedRow = new Grid { Margin = new Thickness(0, 0, 0, 8) };
            pickedRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            pickedRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            pickedRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            pickedSwatch = new Border {
                Width = 24,
                Height = 24,
                CornerRadius = new CornerRadius(6),
                BorderBrush = Theme.BorderStrong,
                BorderThickness = new Thickness(1),
                Background = Theme.CodeBg,
                Margin = new Thickness(0, 0, 8, 0),
                VerticalAlignment = VerticalAlignment.Center
            };
            Grid.SetColumn(pickedSwatch, 0);
            pickedRow.Children.Add(pickedSwatch);

            var pickedLabel = new TextBlock {
                Text = "源色",
                FontSize = 12,
                Foreground = Theme.Muted,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 8, 0)
            };
            Grid.SetColumn(pickedLabel, 1);
            pickedRow.Children.Add(pickedLabel);

            var pickedInfo = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            pickedHexText = new TextBlock {
                FontFamily = Theme.MonoFont,
                FontSize = 12,
                Foreground = Theme.Ink
            };
            pickedHintText = new TextBlock {
                FontSize = 10.5,
                Foreground = Theme.Muted
            };
            pickedInfo.Children.Add(pickedHexText);
            pickedInfo.Children.Add(pickedHintText);
            Grid.SetColumn(pickedInfo, 2);
            pickedRow.Children.Add(pickedInfo);
            stack.Children.Add(pickedRow);

            // 目标色 + HEX + 同源复制
            var targetRow = new Grid { Margin = new Thickness(0, 0, 0, 8) };
            targetRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            targetRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            targetRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            targetRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            targetSwatch = new Border {
                Width = 24,
                Height = 24,
                CornerRadius = new CornerRadius(6),
                BorderBrush = Theme.BorderStrong,
                BorderThickness = new Thickness(1),
                Margin = new Thickness(0, 0, 8, 0),
                VerticalAlignment = VerticalAlignment.Center
            };
            Grid.SetColumn(targetSwatch, 0);
            targetRow.Children.Add(targetSwatch);

            var targetLabel = new TextBlock {
                Text = "目标",
                FontSize = 12,
                Foreground = Theme.Muted,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 6, 0)
            };
            Grid.SetColumn(targetLabel, 1);
            targetRow.Children.Add(targetLabel);

            targetHexBox = new TextBox {
                FontFamily = Theme.MonoFont,
                FontSize = 12,
                Padding = new Thickness(7, 4, 7, 4),
                MaxLength = 9,
                VerticalAlignment = VerticalAlignment.Center,
                ToolTip = "输入 6 位 HEX 色值，例如 #C4553B"
            };
            targetHexBox.TextChanged += OnTargetHexChanged;
            targetHexBox.LostFocus += OnTargetHexLostFocus;
            targetHexBox.KeyDown += OnTargetHexKeyDown;
            Grid.SetColumn(targetHexBox, 2);
            targetRow.Children.Add(targetHexBox);

            copyPickedBtn = new Button {
                Content = "同源",
                FontSize = 11.5,
                Padding = new Thickness(7, 4.5, 7, 4.5),
                Margin = new Thickness(6, 0, 0, 0),
                VerticalAlignment = VerticalAlignment.Center,
                ToolTip = "将吸取的源色填入目标色以便微调",
                Style = Theme.StyleOf("GhostButtonStyle")
            };
            copyPickedBtn.Click += OnCopyPickedClick;
            Grid.SetColumn(copyPickedBtn, 3);
            targetRow.Children.Add(copyPickedBtn);
            stack.Children.Add(targetRow);

            // 目标色二维饱和度/明度画板
            stack.Children.Add(BuildSvPicker());
            // 目标色色相条
            stack.Children.Add(BuildHueBar());

            // 容差滑块 0~255
            var tolRow = new Grid { Margin = new Thickness(0, 0, 0, 9) };
            tolRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            tolRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            tolRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(46) });

            var tolLabel = new TextBlock {
                Text = "容差",
                FontSize = 12,
                Foreground = Theme.Muted,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 6, 0)
            };
            Grid.SetColumn(tolLabel, 0);
            tolRow.Children.Add(tolLabel);

            toleranceSlider = new Slider {
                Minimum = 0,
                Maximum = 255,
                TickFrequency = 1,
                IsSnapToTickEnabled = true,
                Value = tolerance,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 6, 0),
                ToolTip = "颜色匹配容差（0~255）"
            };
            toleranceSlider.ValueChanged += OnToleranceSliderChanged;
            Grid.SetColumn(toleranceSlider, 1);
            tolRow.Children.Add(toleranceSlider);

            toleranceBox = new TextBox {
                Text = tolerance.ToString(CultureInfo.InvariantCulture),
                FontFamily = Theme.MonoFont,
                FontSize = 12,
                Padding = new Thickness(4, 3.5, 4, 3.5),
                MaxLength = 3,
                TextAlignment = TextAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                ToolTip = "容差数值（0~255）"
            };
            toleranceBox.TextChanged += OnToleranceBoxChanged;
            toleranceBox.LostFocus += OnToleranceBoxLostFocus;
            toleranceBox.KeyDown += OnToleranceBoxKeyDown;
            Grid.SetColumn(toleranceBox, 2);
            tolRow.Children.Add(toleranceBox);
            stack.Children.Add(tolRow);

            // 应用按钮
            var applyRow = new Grid { Margin = new Thickness(0, 0, 0, 6) };
            applyRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            applyRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(6) });
            applyRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            recolorFrameBtn = MakeToolButton("应用当前帧", "仅对当前帧进行局部改色", OnRecolorFrameClick, false, 12, new Thickness(4, 6, 4, 6));
            recolorActionBtn = MakeToolButton("应用当前动作", "对当前动作整张图片改色", OnRecolorActionClick, false, 12, new Thickness(4, 6, 4, 6));
            Grid.SetColumn(recolorFrameBtn, 0);
            Grid.SetColumn(recolorActionBtn, 2);
            applyRow.Children.Add(recolorFrameBtn);
            applyRow.Children.Add(recolorActionBtn);
            stack.Children.Add(applyRow);

            recolorAllBtn = MakeToolButton("应用至整套已提供图片", "对本皮肤已提供的全部 PNG 改色（单次撤销）", OnRecolorAllClick, true, 12.5, new Thickness(8, 7, 8, 7));
            stack.Children.Add(recolorAllBtn);

            return card;
        }

        UIElement BuildSvPicker() {
            svBox = new Grid {
                Height = 92,
                ClipToBounds = true,
                Cursor = Cursors.Cross,
                SnapsToDevicePixels = true
            };

            svHueLayer = new Border();
            var whiteGrad = new LinearGradientBrush {
                StartPoint = new Point(0, 0),
                EndPoint = new Point(1, 0)
            };
            whiteGrad.GradientStops.Add(new GradientStop(Color.FromArgb(255, 255, 255, 255), 0));
            whiteGrad.GradientStops.Add(new GradientStop(Color.FromArgb(0, 255, 255, 255), 1));
            whiteGrad.Freeze();

            var blackGrad = new LinearGradientBrush {
                StartPoint = new Point(0, 0),
                EndPoint = new Point(0, 1)
            };
            blackGrad.GradientStops.Add(new GradientStop(Color.FromArgb(0, 0, 0, 0), 0));
            blackGrad.GradientStops.Add(new GradientStop(Color.FromArgb(255, 0, 0, 0), 1));
            blackGrad.Freeze();

            svBox.Children.Add(svHueLayer);
            svBox.Children.Add(new Border { Background = whiteGrad, IsHitTestVisible = false });
            svBox.Children.Add(new Border { Background = blackGrad, IsHitTestVisible = false });

            svThumb = new Grid {
                Width = 12,
                Height = 12,
                HorizontalAlignment = HorizontalAlignment.Left,
                VerticalAlignment = VerticalAlignment.Top,
                IsHitTestVisible = false,
                RenderTransform = new TranslateTransform()
            };
            svThumb.Children.Add(new Ellipse {
                Width = 12,
                Height = 12,
                Stroke = Brushes.Black,
                StrokeThickness = 1.2,
                Fill = Brushes.Transparent
            });
            svThumb.Children.Add(new Ellipse {
                Width = 9.5,
                Height = 9.5,
                Stroke = Brushes.White,
                StrokeThickness = 1.6,
                Fill = Brushes.Transparent
            });
            svBox.Children.Add(svThumb);

            svBox.MouseLeftButtonDown += OnSvMouseDown;
            svBox.MouseMove += OnSvMouseMove;
            svBox.MouseLeftButtonUp += OnSvMouseUp;
            svBox.SizeChanged += delegate { PositionSvThumb(); };

            return new Border {
                BorderBrush = Theme.BorderStrong,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(7),
                ClipToBounds = true,
                Margin = new Thickness(0, 0, 0, 7),
                Child = svBox
            };
        }

        UIElement BuildHueBar() {
            var hueGrad = new LinearGradientBrush {
                StartPoint = new Point(0, 0),
                EndPoint = new Point(1, 0)
            };
            hueGrad.GradientStops.Add(new GradientStop(Color.FromRgb(255, 0, 0), 0.0 / 6.0));
            hueGrad.GradientStops.Add(new GradientStop(Color.FromRgb(255, 255, 0), 1.0 / 6.0));
            hueGrad.GradientStops.Add(new GradientStop(Color.FromRgb(0, 255, 0), 2.0 / 6.0));
            hueGrad.GradientStops.Add(new GradientStop(Color.FromRgb(0, 255, 255), 3.0 / 6.0));
            hueGrad.GradientStops.Add(new GradientStop(Color.FromRgb(0, 0, 255), 4.0 / 6.0));
            hueGrad.GradientStops.Add(new GradientStop(Color.FromRgb(255, 0, 255), 5.0 / 6.0));
            hueGrad.GradientStops.Add(new GradientStop(Color.FromRgb(255, 0, 0), 6.0 / 6.0));
            hueGrad.Freeze();

            var host = new Grid { Height = 16, ClipToBounds = false };
            hueBar = new Border {
                Height = 12,
                CornerRadius = new CornerRadius(6),
                BorderBrush = Theme.BorderStrong,
                BorderThickness = new Thickness(1),
                Background = hueGrad,
                Cursor = Cursors.Hand,
                VerticalAlignment = VerticalAlignment.Center
            };
            host.Children.Add(hueBar);

            hueThumb = new Border {
                Width = 8,
                Height = 16,
                CornerRadius = new CornerRadius(4),
                Background = Brushes.White,
                BorderBrush = Theme.Ink,
                BorderThickness = new Thickness(1.2),
                HorizontalAlignment = HorizontalAlignment.Left,
                VerticalAlignment = VerticalAlignment.Center,
                IsHitTestVisible = false,
                RenderTransform = new TranslateTransform()
            };
            host.Children.Add(hueThumb);

            hueBar.MouseLeftButtonDown += OnHueMouseDown;
            hueBar.MouseMove += OnHueMouseMove;
            hueBar.MouseLeftButtonUp += OnHueMouseUp;
            hueBar.SizeChanged += delegate { PositionHueThumb(); };

            return new Border {
                Margin = new Thickness(0, 0, 0, 9),
                Child = host
            };
        }

        Border BuildStatusBanner() {
            statusText = new TextBlock {
                FontSize = 11.5,
                TextWrapping = TextWrapping.Wrap
            };
            statusBanner = new Border {
                CornerRadius = new CornerRadius(8),
                BorderThickness = new Thickness(1),
                Padding = new Thickness(9, 7, 9, 7),
                Margin = new Thickness(0, 0, 0, 4),
                Visibility = Visibility.Collapsed,
                Child = statusText
            };
            return statusBanner;
        }

        Button MakeToolButton(string text, string tip, RoutedEventHandler click, bool primary, double fontSize, Thickness padding) {
            var btn = new Button {
                Content = text,
                ToolTip = tip,
                FontSize = fontSize,
                Padding = padding,
                Style = Theme.StyleOf(primary ? "PrimaryButtonStyle" : "SecondaryButtonStyle")
            };
            btn.Click += click;
            return btn;
        }

        void OnPreviewColorPicked(Color color) {
            if (!Dispatcher.CheckAccess()) {
                Dispatcher.BeginInvoke(new Action<Color>(OnPreviewColorPicked), color);
                return;
            }
            pickedColor = Color.FromRgb(color.R, color.G, color.B);
            hasPickedColor = true;
            UpdatePickedColorUi();
            UpdateButtonStates();
        }

        void OnCopyPickedClick(object sender, RoutedEventArgs e) {
            if (!hasPickedColor) return;
            targetColor = pickedColor;
            double h, s, v;
            RgbToHsv(targetColor, out h, out s, out v);
            if (s > 0.0001) targetHue = h;
            targetSat = s;
            targetVal = v;
            SyncTargetColorUi(true);
        }

        void OnSvMouseDown(object sender, MouseButtonEventArgs e) {
            if (isBusy) return;
            svBox.CaptureMouse();
            UpdateSvFromPoint(e.GetPosition(svBox));
            e.Handled = true;
        }

        void OnSvMouseMove(object sender, MouseEventArgs e) {
            if (e.LeftButton == MouseButtonState.Pressed && svBox.IsMouseCaptured) {
                UpdateSvFromPoint(e.GetPosition(svBox));
            }
        }

        void OnSvMouseUp(object sender, MouseButtonEventArgs e) {
            if (svBox.IsMouseCaptured) {
                svBox.ReleaseMouseCapture();
            }
        }

        void UpdateSvFromPoint(Point pt) {
            double w = svBox.ActualWidth;
            double h = svBox.ActualHeight;
            if (w <= 0 || h <= 0) return;
            targetSat = Clamp01(pt.X / w);
            targetVal = 1.0 - Clamp01(pt.Y / h);
            targetColor = HsvToColor(targetHue, targetSat, targetVal);
            SyncTargetColorUi(true);
        }

        void OnHueMouseDown(object sender, MouseButtonEventArgs e) {
            if (isBusy) return;
            hueBar.CaptureMouse();
            UpdateHueFromPoint(e.GetPosition(hueBar));
            e.Handled = true;
        }

        void OnHueMouseMove(object sender, MouseEventArgs e) {
            if (e.LeftButton == MouseButtonState.Pressed && hueBar.IsMouseCaptured) {
                UpdateHueFromPoint(e.GetPosition(hueBar));
            }
        }

        void OnHueMouseUp(object sender, MouseButtonEventArgs e) {
            if (hueBar.IsMouseCaptured) {
                hueBar.ReleaseMouseCapture();
            }
        }

        void UpdateHueFromPoint(Point pt) {
            double w = hueBar.ActualWidth;
            if (w <= 0) return;
            double ratio = Clamp01(pt.X / w);
            targetHue = ratio * 360.0;
            if (targetHue >= 360.0) targetHue = 359.99;
            targetColor = HsvToColor(targetHue, targetSat, targetVal);
            SyncTargetColorUi(true);
        }

        void OnTargetHexChanged(object sender, TextChangedEventArgs e) {
            if (updatingColorUi) return;
            Color parsed;
            if (TryParseHexColor(targetHexBox.Text, out parsed)) {
                targetHexBox.ClearValue(Control.BorderBrushProperty);
                targetColor = parsed;
                double h, s, v;
                RgbToHsv(parsed, out h, out s, out v);
                if (s > 0.0001) targetHue = h;
                targetSat = s;
                targetVal = v;
                SyncTargetColorUi(false);
            } else {
                targetHexBox.BorderBrush = Theme.Danger;
            }
        }

        void OnTargetHexLostFocus(object sender, RoutedEventArgs e) {
            targetHexBox.ClearValue(Control.BorderBrushProperty);
            SyncTargetColorUi(true);
        }

        void OnTargetHexKeyDown(object sender, KeyEventArgs e) {
            if (e.Key == Key.Enter) {
                targetHexBox.ClearValue(Control.BorderBrushProperty);
                SyncTargetColorUi(true);
                Keyboard.ClearFocus();
                e.Handled = true;
            }
        }

        void OnToleranceSliderChanged(object sender, RoutedPropertyChangedEventArgs<double> e) {
            if (updatingToleranceUi) return;
            int val = ClampInt((int)Math.Round(e.NewValue), 0, 255);
            tolerance = val;
            updatingToleranceUi = true;
            try {
                if (toleranceBox != null) {
                    toleranceBox.Text = val.ToString(CultureInfo.InvariantCulture);
                    toleranceBox.ClearValue(Control.BorderBrushProperty);
                }
            } finally {
                updatingToleranceUi = false;
            }
        }

        void OnToleranceBoxChanged(object sender, TextChangedEventArgs e) {
            if (updatingToleranceUi) return;
            int val;
            if (Int32.TryParse((toleranceBox.Text ?? "").Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out val)
                && val >= 0 && val <= 255) {
                toleranceBox.ClearValue(Control.BorderBrushProperty);
                tolerance = val;
                updatingToleranceUi = true;
                try {
                    toleranceSlider.Value = val;
                } finally {
                    updatingToleranceUi = false;
                }
            } else {
                toleranceBox.BorderBrush = Theme.Danger;
            }
        }

        void OnToleranceBoxLostFocus(object sender, RoutedEventArgs e) {
            CommitToleranceText();
        }

        void OnToleranceBoxKeyDown(object sender, KeyEventArgs e) {
            if (e.Key == Key.Enter) {
                CommitToleranceText();
                Keyboard.ClearFocus();
                e.Handled = true;
            }
        }

        void CommitToleranceText() {
            int val;
            if (Int32.TryParse((toleranceBox.Text ?? "").Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out val)) {
                tolerance = ClampInt(val, 0, 255);
            }
            updatingToleranceUi = true;
            try {
                toleranceSlider.Value = tolerance;
                toleranceBox.Text = tolerance.ToString(CultureInfo.InvariantCulture);
                toleranceBox.ClearValue(Control.BorderBrushProperty);
            } finally {
                updatingToleranceUi = false;
            }
        }

        void SyncTargetColorUi(bool updateHexText) {
            updatingColorUi = true;
            try {
                targetSwatch.Background = Theme.Solid(targetColor);
                svHueLayer.Background = Theme.Solid(HsvToColor(targetHue, 1.0, 1.0));
                PositionSvThumb();
                PositionHueThumb();
                if (updateHexText) {
                    targetHexBox.Text = FormatHex(targetColor);
                    targetHexBox.ClearValue(Control.BorderBrushProperty);
                }
            } finally {
                updatingColorUi = false;
            }
        }

        void PositionSvThumb() {
            if (svBox == null || svThumb == null) return;
            double w = svBox.ActualWidth;
            double h = svBox.ActualHeight;
            if (w <= 0 || h <= 0) return;
            var tx = (TranslateTransform)svThumb.RenderTransform;
            tx.X = targetSat * w - svThumb.Width * 0.5;
            tx.Y = (1.0 - targetVal) * h - svThumb.Height * 0.5;
        }

        void PositionHueThumb() {
            if (hueBar == null || hueThumb == null) return;
            double w = hueBar.ActualWidth;
            if (w <= 0) return;
            double ratio = Clamp01(targetHue / 360.0);
            var tx = (TranslateTransform)hueThumb.RenderTransform;
            tx.X = ratio * Math.Max(0.0, w - hueThumb.Width);
        }

        void UpdatePickedColorUi() {
            if (hasPickedColor) {
                pickedSwatch.Background = Theme.Solid(pickedColor);
                pickedHexText.Text = FormatHex(pickedColor);
                pickedHintText.Text = "点左侧预览可重新取色";
            } else {
                pickedSwatch.Background = Theme.CodeBg;
                pickedHexText.Text = "未取色";
                pickedHintText.Text = "点击左侧预览图直接吸色";
            }
        }

        void SyncStepButtons() {
            if (stepButtons == null) return;
            for (int i = 0; i < stepButtons.Length; i++) {
                bool active = ShiftSteps[i] == shiftStep;
                var btn = stepButtons[i];
                btn.Background = active ? Theme.AccentSoft : Theme.Paper;
                btn.BorderBrush = active ? Theme.AccentSoftBorder : Theme.Border;
                btn.Foreground = active ? Theme.AccentInk : Theme.Ink;
                btn.FontWeight = active ? FontWeights.SemiBold : FontWeights.Normal;
            }
        }

        void UpdateTargetHeader() {
            if (currentDoc == null) {
                targetTitleText.Text = "未加载皮肤";
                targetBadgeText.Text = "空闲";
                targetSpecText.Text = "请先新建或打开皮肤包。";
                return;
            }

            if (currentClip == null) {
                targetTitleText.Text = "待机 (idle.png)";
                targetBadgeText.Text = "基础底图";
                targetSpecText.Text = "单帧规格：192×208 PNG";
            } else {
                int frames = SkinPack.FrameCount(currentClip);
                int sheetH = SkinPack.ExpectedSheetHeight(currentClip);
                targetTitleText.Text = currentClip.Name + ".png";
                targetBadgeText.Text = currentDoc.Has(currentClip) ? "已提供" : "回退中";
                targetSpecText.Text = "单帧 192×208 · 整张 " + SkinPack.SheetWidth + "×" + sheetH + "（" + frames + "帧）";
            }
        }

        void UpdateButtonStates() {
            bool ready = !isBusy && currentDoc != null;
            bool isAction = currentClip != null;
            bool canEditSheet = ready && hasCurrentSheet;

            undoBtn.IsEnabled = ready && currentDoc.CanUndo;
            redoBtn.IsEnabled = ready && currentDoc.CanRedo;
            resetBtn.IsEnabled = ready && (!isAction || currentDoc.Has(currentClip));

            importFrameBtn.IsEnabled = ready;
            importSheetBtn.IsEnabled = ready && isAction;
            exportFrameBtn.IsEnabled = canEditSheet;
            exportSheetBtn.IsEnabled = canEditSheet && isAction;

            shiftUpBtn.IsEnabled = canEditSheet;
            shiftDownBtn.IsEnabled = canEditSheet;
            shiftLeftBtn.IsEnabled = canEditSheet;
            shiftRightBtn.IsEnabled = canEditSheet;

            copyPickedBtn.IsEnabled = !isBusy && hasPickedColor;
            recolorFrameBtn.IsEnabled = canEditSheet && hasPickedColor;
            recolorActionBtn.IsEnabled = canEditSheet && isAction && hasPickedColor;
            recolorAllBtn.IsEnabled = ready && hasPickedColor;

            targetHexBox.IsEnabled = !isBusy;
            toleranceSlider.IsEnabled = !isBusy;
            toleranceBox.IsEnabled = !isBusy;
            for (int i = 0; i < stepButtons.Length; i++) {
                stepButtons[i].IsEnabled = !isBusy;
            }
        }

        async void OnImportFrameClick(object sender, RoutedEventArgs e) {
            if (isBusy || currentDoc == null) return;
            PausePreview();

            SkinEditorDocument doc = currentDoc;
            PetGesture clip = currentClip;
            int index = clip == null ? 0 : GetFrameIndex();
            BitmapSource baseSheet = TryGetCurrentSheet();
            if (clip != null && baseSheet == null) {
                ShowStatus("当前动作缺少底图，无法替换单帧。", true);
                return;
            }

            var dlg = new OpenFileDialog {
                Title = "导入单帧 PNG（192×208）",
                Filter = "PNG 图片 (*.png)|*.png",
                CheckFileExists = true
            };
            if (dlg.ShowDialog(Window.GetWindow(this)) != true) return;

            string path = dlg.FileName;

            await RunWorkAsync("导入单帧", async () => {
                await Task.Run((Action)(() => {
                    byte[] bytes = File.ReadAllBytes(path);
                    BitmapSource frame = SkinEditorBitmap.Decode(bytes, null);
                    BitmapSource updated = clip == null ? frame : SkinEditorBitmap.Replace(baseSheet, clip, index, frame);
                    doc.SetSheet(clip, updated);
                }));
                return "已导入单帧到「" + ClipLabel(clip) + "」" + (clip == null ? "" : "第 " + (index + 1) + " 格");
            });
        }

        async void OnImportSheetClick(object sender, RoutedEventArgs e) {
            if (isBusy || currentDoc == null || currentClip == null) return;
            PausePreview();

            PetGesture clip = currentClip;
            int sheetH = SkinPack.ExpectedSheetHeight(clip);
            var dlg = new OpenFileDialog {
                Title = "导入「" + clip.Name + "」PNG（192×208 或 1536×" + sheetH + "）",
                Filter = "PNG 图片 (*.png)|*.png",
                CheckFileExists = true
            };
            if (dlg.ShowDialog(Window.GetWindow(this)) != true) return;

            SkinEditorDocument doc = currentDoc;
            string path = dlg.FileName;

            await RunWorkAsync("导入整张动作", async () => {
                await Task.Run((Action)(() => {
                    byte[] bytes = File.ReadAllBytes(path);
                    BitmapSource sheet = SkinEditorBitmap.Decode(bytes, clip);
                    doc.SetSheet(clip, sheet);
                }));
                return "已替换「" + clip.Name + "」动作图片";
            });
        }

        async void OnExportFrameClick(object sender, RoutedEventArgs e) {
            if (isBusy || currentDoc == null) return;
            PausePreview();

            PetGesture clip = currentClip;
            int index = clip == null ? 0 : GetFrameIndex();
            BitmapSource sheet = TryGetCurrentSheet();
            if (sheet == null) {
                ShowStatus("当前动作没有可导出的图片。", true);
                return;
            }

            var dlg = new SaveFileDialog {
                Title = "导出单帧 PNG",
                Filter = "PNG 图片 (*.png)|*.png",
                DefaultExt = ".png",
                FileName = clip == null ? "idle.png" : (clip.Name + "_帧" + (index + 1) + ".png")
            };
            if (dlg.ShowDialog(Window.GetWindow(this)) != true) return;

            string path = dlg.FileName;
            await RunWorkAsync("导出单帧", async () => {
                await Task.Run((Action)(() => {
                    BitmapSource frame = SkinEditorBitmap.Frame(sheet, index);
                    byte[] bytes = SkinEditorBitmap.Encode(frame);
                    File.WriteAllBytes(path, bytes);
                }));
                ShowStatus("已导出单帧：" + System.IO.Path.GetFileName(path), false);
                return (string)null;
            });
        }

        async void OnExportSheetClick(object sender, RoutedEventArgs e) {
            if (isBusy || currentDoc == null || currentClip == null) return;
            PausePreview();

            PetGesture clip = currentClip;
            BitmapSource sheet = TryGetCurrentSheet();
            if (sheet == null) {
                ShowStatus("当前动作没有可导出的图片。", true);
                return;
            }

            var dlg = new SaveFileDialog {
                Title = "导出整张动作 PNG",
                Filter = "PNG 图片 (*.png)|*.png",
                DefaultExt = ".png",
                FileName = clip.Name + ".png"
            };
            if (dlg.ShowDialog(Window.GetWindow(this)) != true) return;

            string path = dlg.FileName;
            await RunWorkAsync("导出整张动作", async () => {
                await Task.Run((Action)(() => {
                    byte[] bytes = SkinEditorBitmap.Encode(sheet);
                    File.WriteAllBytes(path, bytes);
                }));
                ShowStatus("已导出整张：" + System.IO.Path.GetFileName(path), false);
                return (string)null;
            });
        }

        async void ApplyShift(int dx, int dy) {
            if (isBusy || currentDoc == null) return;
            PausePreview();

            SkinEditorDocument doc = currentDoc;
            PetGesture clip = currentClip;
            int index = clip == null ? 0 : GetFrameIndex();
            BitmapSource sheet = TryGetCurrentSheet();
            if (sheet == null) {
                ShowStatus("当前动作没有可平移的图片。", true);
                return;
            }

            await RunWorkAsync("平移当前帧", async () => {
                await Task.Run((Action)(() => {
                    BitmapSource frame = SkinEditorBitmap.Frame(sheet, index);
                    BitmapSource shifted = SkinEditorBitmap.Shift(frame, dx, dy);
                    BitmapSource updated = SkinEditorBitmap.Replace(sheet, clip, index, shifted);
                    doc.SetSheet(clip, updated);
                }));
                string sx = dx > 0 ? ("+" + dx) : dx.ToString(CultureInfo.InvariantCulture);
                string sy = dy > 0 ? ("+" + dy) : dy.ToString(CultureInfo.InvariantCulture);
                return "已平移「" + ClipLabel(clip) + "」当前帧 (" + sx + ", " + sy + ")px";
            });
        }

        async void OnRecolorFrameClick(object sender, RoutedEventArgs e) {
            if (isBusy || currentDoc == null || !hasPickedColor) return;
            PausePreview();

            SkinEditorDocument doc = currentDoc;
            PetGesture clip = currentClip;
            int index = clip == null ? 0 : GetFrameIndex();
            BitmapSource sheet = TryGetCurrentSheet();
            if (sheet == null) {
                ShowStatus("当前动作没有可改色的图片。", true);
                return;
            }

            Color from = pickedColor;
            Color to = targetColor;
            int tol = ClampInt(tolerance, 0, 255);

            await RunWorkAsync("当前帧改色", async () => {
                bool applied = await Task.Run<bool>(() => {
                    BitmapSource frame = SkinEditorBitmap.Frame(sheet, index);
                    BitmapSource recolored = SkinEditorBitmap.Recolor(frame, from, to, tol);
                    if (Object.ReferenceEquals(recolored, frame)) return false;
                    BitmapSource updated = SkinEditorBitmap.Replace(sheet, clip, index, recolored);
                    doc.SetSheet(clip, updated);
                    return true;
                });
                if (!applied) {
                    ShowStatus("当前帧未匹配到相近颜色，可适当调大容差。", false);
                    return (string)null;
                }
                return "已对「" + ClipLabel(clip) + "」当前帧局部改色";
            });
        }

        async void OnRecolorActionClick(object sender, RoutedEventArgs e) {
            if (isBusy || currentDoc == null || currentClip == null || !hasPickedColor) return;
            PausePreview();

            SkinEditorDocument doc = currentDoc;
            PetGesture clip = currentClip;
            BitmapSource sheet = TryGetCurrentSheet();
            if (sheet == null) {
                ShowStatus("当前动作没有可改色的图片。", true);
                return;
            }

            Color from = pickedColor;
            Color to = targetColor;
            int tol = ClampInt(tolerance, 0, 255);

            await RunWorkAsync("当前动作改色", async () => {
                bool applied = await Task.Run<bool>(() => {
                    BitmapSource recolored = SkinEditorBitmap.Recolor(sheet, from, to, tol);
                    if (Object.ReferenceEquals(recolored, sheet)) return false;
                    doc.SetSheet(clip, recolored);
                    return true;
                });
                if (!applied) {
                    ShowStatus("当前动作未匹配到相近颜色，可适当调大容差。", false);
                    return (string)null;
                }
                return "已对「" + clip.Name + "」整张动作改色";
            });
        }

        async void OnRecolorAllClick(object sender, RoutedEventArgs e) {
            if (isBusy || currentDoc == null || !hasPickedColor) return;
            PausePreview();

            SkinEditorDocument doc = currentDoc;
            Color from = pickedColor;
            Color to = targetColor;
            int tol = ClampInt(tolerance, 0, 255);

            await RunWorkAsync("整套改色", async () => {
                int count = await Task.Run<int>(() => doc.RecolorAll(from, to, tol));
                if (count <= 0) {
                    ShowStatus("整套已提供图片中未匹配到相近颜色。", false);
                    return (string)null;
                }
                return "已对整套皮肤改色（更新 " + count + " 张图）";
            });
        }

        public void UndoImage() {
            if (isBusy || currentDoc == null || !currentDoc.CanUndo) return;
            PausePreview();
            try {
                ClearStatus();
                currentDoc.Undo();
                RefreshAfterMutation();
                NotifyChanged("已撤销上一步图片修改");
            } catch (Exception ex) {
                ShowStatus("撤销失败：" + ex.Message, true);
            }
        }

        public void RedoImage() {
            if (isBusy || currentDoc == null || !currentDoc.CanRedo) return;
            PausePreview();
            try {
                ClearStatus();
                currentDoc.Redo();
                RefreshAfterMutation();
                NotifyChanged("已重做图片修改");
            } catch (Exception ex) {
                ShowStatus("重做失败：" + ex.Message, true);
            }
        }

        void OnUndoClick(object sender, RoutedEventArgs e) {
            UndoImage();
        }

        void OnRedoClick(object sender, RoutedEventArgs e) {
            RedoImage();
        }

        void OnResetClick(object sender, RoutedEventArgs e) {
            if (isBusy || currentDoc == null) return;
            if (currentClip != null && !currentDoc.Has(currentClip)) return;
            PausePreview();
            try {
                ClearStatus();
                PetGesture clip = currentClip;
                currentDoc.Reset(clip);
                RefreshAfterMutation();
                NotifyChanged("已恢复「" + ClipLabel(clip) + "」");
            } catch (Exception ex) {
                ShowStatus("恢复动作失败：" + ex.Message, true);
            }
        }

        async Task RunWorkAsync(string actionName, Func<Task<string>> work) {
            string statusToNotify = null;
            ClearStatus();
            SetBusyState(true);
            try {
                statusToNotify = await work();
            } catch (Exception ex) {
                ShowStatus(actionName + "失败：" + ex.Message, true);
            } finally {
                isBusy = false;
                hasCurrentSheet = TryGetCurrentSheet() != null;
                UpdateTargetHeader();
                UpdateButtonStates();
                if (busy != null) {
                    busy(false);
                }
            }

            if (statusToNotify != null) {
                NotifyChanged(statusToNotify);
            }
        }

        void SetBusyState(bool value) {
            isBusy = value;
            UpdateButtonStates();
            if (busy != null) {
                busy(value);
            }
        }

        void RefreshAfterMutation() {
            hasCurrentSheet = TryGetCurrentSheet() != null;
            UpdateTargetHeader();
            UpdateButtonStates();
        }

        void NotifyChanged(string message) {
            if (changed != null) {
                changed(message);
            }
        }

        void PausePreview() {
            if (preview != null) {
                preview.Pause();
            }
        }

        int GetFrameIndex() {
            if (preview == null) return 0;
            int idx = preview.FrameIndex;
            return idx < 0 ? 0 : idx;
        }

        BitmapSource TryGetCurrentSheet() {
            if (currentDoc == null) return null;
            try {
                return currentDoc.GetSheet(currentClip);
            } catch (Exception) {
                return null;
            }
        }

        void ClearStatus() {
            statusBanner.Visibility = Visibility.Collapsed;
            statusText.Text = "";
        }

        void ShowStatus(string message, bool isError) {
            statusText.Text = message;
            if (isError) {
                statusBanner.Background = Theme.DangerSoft;
                statusBanner.BorderBrush = Theme.Danger;
                statusText.Foreground = Theme.Danger;
            } else {
                statusBanner.Background = Theme.AccentSoft;
                statusBanner.BorderBrush = Theme.AccentSoftBorder;
                statusText.Foreground = Theme.AccentInk;
            }
            statusBanner.Visibility = Visibility.Visible;
            if (isError) {
                // 从 Collapsed 展开后待外层 ScrollViewer 完成布局再滚入视野。
                Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(() => {
                    if (statusBanner.Visibility == Visibility.Visible) {
                        statusBanner.BringIntoView();
                    }
                }));
            } else {
                statusBanner.BringIntoView();
            }
        }

        static string ClipLabel(PetGesture clip) {
            return clip == null ? "待机" : clip.Name;
        }

        static string FormatHex(Color c) {
            return String.Format(CultureInfo.InvariantCulture, "#{0:X2}{1:X2}{2:X2}", c.R, c.G, c.B);
        }

        static bool TryParseHexColor(string raw, out Color color) {
            color = Colors.Black;
            if (String.IsNullOrWhiteSpace(raw)) return false;
            string s = raw.Trim();
            if (s.StartsWith("#", StringComparison.Ordinal)) s = s.Substring(1);
            if (s.Length == 3) {
                s = new string(new char[] { s[0], s[0], s[1], s[1], s[2], s[2] });
            }
            if (s.Length != 6) return false;
            byte r, g, b;
            if (!Byte.TryParse(s.Substring(0, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out r)) return false;
            if (!Byte.TryParse(s.Substring(2, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out g)) return false;
            if (!Byte.TryParse(s.Substring(4, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out b)) return false;
            color = Color.FromRgb(r, g, b);
            return true;
        }

        static void RgbToHsv(Color c, out double h, out double s, out double v) {
            double r = c.R / 255.0;
            double g = c.G / 255.0;
            double b = c.B / 255.0;
            double max = Math.Max(r, Math.Max(g, b));
            double min = Math.Min(r, Math.Min(g, b));
            double delta = max - min;

            v = max;
            s = max <= 0.00001 ? 0.0 : (delta / max);
            if (delta <= 0.00001) {
                h = 0.0;
                return;
            }
            if (max == r) {
                h = 60.0 * (((g - b) / delta) % 6.0);
            } else if (max == g) {
                h = 60.0 * (((b - r) / delta) + 2.0);
            } else {
                h = 60.0 * (((r - g) / delta) + 4.0);
            }
            if (h < 0.0) h += 360.0;
        }

        static Color HsvToColor(double h, double s, double v) {
            double hh = h % 360.0;
            if (hh < 0.0) hh += 360.0;
            double c = v * s;
            double x = c * (1.0 - Math.Abs((hh / 60.0) % 2.0 - 1.0));
            double m = v - c;
            double r, g, b;
            if (hh < 60.0) { r = c; g = x; b = 0; }
            else if (hh < 120.0) { r = x; g = c; b = 0; }
            else if (hh < 180.0) { r = 0; g = c; b = x; }
            else if (hh < 240.0) { r = 0; g = x; b = c; }
            else if (hh < 300.0) { r = x; g = 0; b = c; }
            else { r = c; g = 0; b = x; }
            return Color.FromRgb(
                (byte)ClampInt((int)Math.Round((r + m) * 255.0), 0, 255),
                (byte)ClampInt((int)Math.Round((g + m) * 255.0), 0, 255),
                (byte)ClampInt((int)Math.Round((b + m) * 255.0), 0, 255));
        }

        static double Clamp01(double value) {
            if (value < 0.0) return 0.0;
            if (value > 1.0) return 1.0;
            return value;
        }

        static int ClampInt(int value, int min, int max) {
            if (value < min) return min;
            if (value > max) return max;
            return value;
        }
    }
}
