// 皮肤编辑器自定义动作模块：左栏自定义动作入口与独立编辑、口令调试及动画预览窗口。
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using GuideLine = System.Windows.Shapes.Line;
using Microsoft.Win32;

namespace Xiaosiyou {
    sealed partial class SkinEditorWindow {
        static readonly double[] CustomZoomLevels = { 1.0, 1.5, 2.0 };
        static readonly string[] CustomZoomLabels = { "1x", "1.5x", "2x" };
        static readonly double[] CustomSpeedLevels = { 0.5, 1.0, 1.5, 2.0 };
        static readonly string[] CustomSpeedLabels = { "0.5x", "1x", "1.5x", "2x" };
        static readonly char[] AliasSeparators = { ',', '，', '|', '、', ';', '；' };

        Border BuildCustomActionsRail() {
            var box = new Border {
                BorderBrush = Theme.Border,
                BorderThickness = new Thickness(0, 1, 0, 0),
                Padding = new Thickness(10, 8, 10, 8),
                MaxHeight = 166,
                Visibility = Visibility.Collapsed
            };

            var dock = new DockPanel();
            var header = new DockPanel { Margin = new Thickness(2, 0, 2, 5) };
            var addBtn = Theme.IconBtn("plus", "新增或管理自定义动作", delegate { ShowCustomActionsDialog(null, true); }, false, 24, 12);
            DockPanel.SetDock(addBtn, Dock.Right);
            header.Children.Add(addBtn);

            customActionsRailTitle = new TextBlock {
                Text = "自定义动作 (0)",
                FontFamily = Theme.SerifFont,
                FontSize = 12.5,
                FontWeight = FontWeights.SemiBold,
                Foreground = Theme.Ink,
                VerticalAlignment = VerticalAlignment.Center
            };
            header.Children.Add(customActionsRailTitle);
            DockPanel.SetDock(header, Dock.Top);
            dock.Children.Add(header);

            customActionsRailList = new ListBox {
                Style = Theme.StyleOf("CleanListBoxStyle"),
                MaxHeight = 114
            };
            customActionsRailList.MouseLeftButtonUp += delegate {
                var item = customActionsRailList.SelectedItem as ListBoxItem;
                string id = item != null ? (item.Tag as string) : null;
                if (!String.IsNullOrEmpty(id)) {
                    customActionsRailList.SelectedItem = null;
                    ShowCustomActionsDialog(id, false);
                }
            };
            dock.Children.Add(customActionsRailList);

            box.Child = dock;
            return box;
        }

        void RefreshCustomActionsRail() {
            bool isRole = doc != null && doc.IsRole;
            if (customActionsRail != null)
                customActionsRail.Visibility = isRole ? Visibility.Visible : Visibility.Collapsed;
            if (!isRole) return;

            CharacterAction[] actions = doc.Actions ?? new CharacterAction[0];
            if (customActionsRailTitle != null)
                customActionsRailTitle.Text = "自定义动作 (" + actions.Length + ")";
            if (roleCustomCountText != null)
                roleCustomCountText.Text = actions.Length + " 个动作";

            if (customActionsRailList == null) return;
            customActionsRailList.Items.Clear();
            if (actions.Length == 0) {
                customActionsRailList.Items.Add(new ListBoxItem {
                    Content = new TextBlock {
                        Text = "暂无自定义动作，点 + 新增",
                        FontSize = 11.5,
                        Foreground = Theme.Muted
                    },
                    IsEnabled = false,
                    Padding = new Thickness(6, 5, 6, 5)
                });
                return;
            }

            for (int i = 0; i < actions.Length; i++) {
                CharacterAction act = actions[i];
                if (act == null) continue;
                int frames = act.delays != null ? act.delays.Length : 1;
                var row = new Grid();
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

                var title = new TextBlock {
                    Text = String.IsNullOrWhiteSpace(act.name) ? act.id : act.name,
                    FontSize = 12,
                    TextTrimming = TextTrimming.CharacterEllipsis,
                    VerticalAlignment = VerticalAlignment.Center
                };
                Grid.SetColumn(title, 0);
                row.Children.Add(title);

                var badge = new Border {
                    Background = Theme.AccentSoft,
                    BorderBrush = Theme.AccentSoftBorder,
                    BorderThickness = new Thickness(1),
                    CornerRadius = new CornerRadius(7),
                    Padding = new Thickness(5, 1, 5, 1),
                    Margin = new Thickness(6, 0, 0, 0),
                    Child = new TextBlock {
                        Text = frames + "帧",
                        FontSize = 10,
                        Foreground = Theme.AccentInk
                    }
                };
                Grid.SetColumn(badge, 1);
                row.Children.Add(badge);

                customActionsRailList.Items.Add(new ListBoxItem {
                    Style = Theme.StyleOf("SidebarListBoxItemStyle"),
                    Padding = new Thickness(6, 4, 6, 4),
                    Margin = new Thickness(0, 1, 0, 1),
                    Content = row,
                    Tag = act.id,
                    ToolTip = act.FileName + " · 口令：" + FormatAliases(act.aliases)
                });
            }
        }

        void ShowCustomActionsDialog(string initialActionId, bool startNew) {
            if (IsBusy || doc == null || !doc.IsRole) return;
            preview.Pause();

            var dialog = new Window {
                Title = "自定义动作管理与调试预览",
                Owner = this,
                Width = Math.Min(860, Math.Max(740, SystemParameters.WorkArea.Width - 60)),
                Height = Math.Min(630, Math.Max(540, SystemParameters.WorkArea.Height - 60)),
                MinWidth = 720,
                MinHeight = 520,
                WindowStartupLocation = WindowStartupLocation.CenterOwner,
                ShowInTaskbar = false
            };
            var shell = Theme.AttachChrome(dialog, 42, true);
            dialog.Content = shell;

            var root = new DockPanel();
            shell.Child = root;

            // 顶部标题栏
            var topBar = new Border {
                Height = 42,
                Background = Theme.Paper,
                BorderBrush = Theme.Border,
                BorderThickness = new Thickness(0, 0, 0, 1),
                Padding = new Thickness(14, 0, 8, 0)
            };
            var topRow = new DockPanel { VerticalAlignment = VerticalAlignment.Center };
            var closeBtnDlg = Theme.IconBtn("close", "关闭", delegate { dialog.Close(); }, true, 28, 12);
            Theme.ChromeInteractive(closeBtnDlg);
            DockPanel.SetDock(closeBtnDlg, Dock.Right);
            topRow.Children.Add(closeBtnDlg);
            topRow.Children.Add(new TextBlock {
                Text = "自定义动作管理与调试预览",
                FontFamily = Theme.SerifFont,
                FontSize = 15,
                FontWeight = FontWeights.SemiBold,
                Foreground = Theme.Ink,
                VerticalAlignment = VerticalAlignment.Center
            });
            topBar.Child = topRow;
            DockPanel.SetDock(topBar, Dock.Top);
            root.Children.Add(topBar);

            // 主体两栏：左动作列表，右调试预览 + 参数编辑
            var body = new Grid { Background = Theme.Paper };
            body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(206) });
            body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1) });
            body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            root.Children.Add(body);

            // 左栏
            var listPanel = new DockPanel { Background = Theme.SidebarGradient() };
            var listHeader = new StackPanel { Margin = new Thickness(10, 10, 10, 8) };
            var listTitleText = new TextBlock {
                Text = "动作列表 (0)",
                FontFamily = Theme.SerifFont,
                FontSize = 13.5,
                FontWeight = FontWeights.SemiBold,
                Foreground = Theme.Ink,
                Margin = new Thickness(0, 0, 0, 8)
            };
            listHeader.Children.Add(listTitleText);
            var newActBtn = Theme.ActionBtn("新建动作", "plus", delegate { }, true);
            newActBtn.Padding = new Thickness(10, 5, 10, 5);
            listHeader.Children.Add(newActBtn);
            DockPanel.SetDock(listHeader, Dock.Top);
            listPanel.Children.Add(listHeader);

            var removeBtn = Theme.ActionBtn("移除选中动作", "trash", delegate { }, false);
            removeBtn.Margin = new Thickness(10, 6, 10, 10);
            removeBtn.Padding = new Thickness(10, 5, 10, 5);
            DockPanel.SetDock(removeBtn, Dock.Bottom);
            listPanel.Children.Add(removeBtn);

            var listBox = new ListBox {
                Style = Theme.StyleOf("CleanListBoxStyle"),
                Padding = new Thickness(6, 0, 6, 6)
            };
            listPanel.Children.Add(listBox);

            Grid.SetColumn(listPanel, 0);
            body.Children.Add(listPanel);
            var div = new Border { Background = Theme.Border };
            Grid.SetColumn(div, 1);
            body.Children.Add(div);

            // 右栏状态
            string editingOriginalId = null;
            BitmapSource currentSheet = null;
            byte[] currentPngBytes = null;
            BitmapSource[] frameCache = null;
            int[] previewDelays = new int[] { 120 };
            int currentFrame = 0;
            double elapsedMs = 0;
            double speed = 1.0;
            bool playing = false;
            bool renderingHooked = false;
            bool syncingForm = false;
            bool syncingSlider = false;
            var clock = new Stopwatch();

            // 右栏容器
            var rightDock = new DockPanel { Margin = new Thickness(14, 10, 14, 10) };
            Grid.SetColumn(rightDock, 2);
            body.Children.Add(rightDock);

            // 底部保存栏
            var dlgFooter = new DockPanel { Margin = new Thickness(0, 8, 0, 0) };
            var dlgStatusText = new TextBlock {
                Text = "选择左侧动作编辑，或点「新建动作」导入透明 PNG。",
                FontSize = 12,
                Foreground = Theme.Muted,
                TextTrimming = TextTrimming.CharacterEllipsis,
                VerticalAlignment = VerticalAlignment.Center
            };
            var footerBtns = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(10, 0, 0, 0) };
            var saveActBtn = Theme.ActionBtn("保存此动作", "check", delegate { }, true);
            saveActBtn.Padding = new Thickness(12, 6, 12, 6);
            saveActBtn.Margin = new Thickness(0, 0, 8, 0);
            var doneBtn = Ui.Button("关闭", delegate { dialog.Close(); });
            doneBtn.Margin = new Thickness(0);
            footerBtns.Children.Add(saveActBtn);
            footerBtns.Children.Add(doneBtn);
            DockPanel.SetDock(footerBtns, Dock.Right);
            dlgFooter.Children.Add(footerBtns);
            dlgFooter.Children.Add(dlgStatusText);
            DockPanel.SetDock(dlgFooter, Dock.Bottom);
            rightDock.Children.Add(dlgFooter);

            var rightScrollHost = new ScrollViewer {
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled
            };
            var rightStack = new StackPanel();
            rightScrollHost.Content = rightStack;
            rightDock.Children.Add(rightScrollHost);

            // 1. 调试预览卡
            var previewCard = new Border {
                Background = Theme.Surface,
                BorderBrush = Theme.Border,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(10),
                Padding = new Thickness(10),
                Margin = new Thickness(0, 0, 0, 10)
            };
            var previewGrid = new Grid();
            previewGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(222) });
            previewGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(12) });
            previewGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            var stageZoom = new ScaleTransform(1.0, 1.0);
            var spriteImg = new Image {
                Width = SkinPack.CellWidth,
                Height = SkinPack.CellHeight,
                Stretch = Stretch.Fill,
                SnapsToDevicePixels = true
            };
            RenderOptions.SetBitmapScalingMode(spriteImg, BitmapScalingMode.HighQuality);

            var footLine = new GuideLine {
                X1 = 0, Y1 = 198, X2 = SkinPack.CellWidth, Y2 = 198,
                Stroke = Theme.Solid(Theme.ParseColor("#D94E3B")),
                StrokeThickness = 1,
                StrokeDashArray = new DoubleCollection(new double[] { 4, 2 }),
                Visibility = Visibility.Collapsed
            };
            var guideOverlay = new Canvas {
                Width = SkinPack.CellWidth,
                Height = SkinPack.CellHeight,
                IsHitTestVisible = false
            };
            guideOverlay.Children.Add(footLine);

            var stageSurface = new Grid {
                Width = SkinPack.CellWidth,
                Height = SkinPack.CellHeight,
                ClipToBounds = true,
                Background = BuildCheckerBrush()
            };
            stageSurface.Children.Add(spriteImg);
            stageSurface.Children.Add(guideOverlay);

            var stageScroll = new ScrollViewer {
                Width = 220,
                Height = 226,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                Background = Theme.CodeBg,
                Content = new Border {
                    BorderBrush = Theme.BorderStrong,
                    BorderThickness = new Thickness(1),
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center,
                    LayoutTransform = stageZoom,
                    Margin = new Thickness(4),
                    Child = stageSurface
                }
            };
            var stageOuter = new Border {
                BorderBrush = Theme.Border,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(8),
                ClipToBounds = true,
                Child = stageScroll
            };
            Grid.SetColumn(stageOuter, 0);
            previewGrid.Children.Add(stageOuter);

            // 右侧播放与口令调试区
            var ctrlStack = new StackPanel();
            var sheetSpecText = new TextBlock {
                Text = "未导入 PNG（单帧 192×208，多帧 8 列 1536×208n）",
                FontSize = 11.5,
                Foreground = Theme.Muted,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 0, 0, 8)
            };
            ctrlStack.Children.Add(sheetSpecText);

            var imgBar = new WrapPanel { Margin = new Thickness(0, 0, 0, 8) };
            var importPngBtn = Theme.ActionBtn("导入动作 PNG…", "folder", delegate { }, false);
            importPngBtn.Padding = new Thickness(10, 5, 10, 5);
            importPngBtn.Margin = new Thickness(0, 0, 6, 4);

            var guideCheck = new CheckBox {
                Content = "脚底线(198)",
                Style = Theme.StyleOf("PillCheckBoxStyle"),
                Padding = new Thickness(8, 4, 8, 4),
                Margin = new Thickness(0, 0, 6, 4),
                VerticalAlignment = VerticalAlignment.Center
            };
            guideCheck.Checked += delegate { footLine.Visibility = Visibility.Visible; };
            guideCheck.Unchecked += delegate { footLine.Visibility = Visibility.Collapsed; };

            var zoomCombo = new ComboBox { MinWidth = 60, FontSize = 12, Margin = new Thickness(0, 0, 0, 4) };
            for (int i = 0; i < CustomZoomLabels.Length; i++) zoomCombo.Items.Add(CustomZoomLabels[i]);
            zoomCombo.SelectedIndex = 0;
            zoomCombo.SelectionChanged += delegate {
                int zIdx = zoomCombo.SelectedIndex;
                if (zIdx < 0 || zIdx >= CustomZoomLevels.Length) return;
                double z = CustomZoomLevels[zIdx];
                stageZoom.ScaleX = z;
                stageZoom.ScaleY = z;
                RenderOptions.SetBitmapScalingMode(spriteImg, z >= 2.0 ? BitmapScalingMode.NearestNeighbor : BitmapScalingMode.HighQuality);
            };
            imgBar.Children.Add(importPngBtn);
            imgBar.Children.Add(guideCheck);
            imgBar.Children.Add(zoomCombo);
            ctrlStack.Children.Add(imgBar);

            // 时间轴
            var frameReadout = new TextBlock {
                Text = "0 / 0 · 0ms",
                FontFamily = Theme.MonoFont,
                FontSize = 11.5,
                Foreground = Theme.Muted,
                Margin = new Thickness(0, 0, 0, 3)
            };
            ctrlStack.Children.Add(frameReadout);

            var frameSlider = new Slider {
                Minimum = 0,
                Maximum = 0,
                TickFrequency = 1,
                IsSnapToTickEnabled = true,
                IsMoveToPointEnabled = true,
                Margin = new Thickness(0, 0, 0, 6)
            };
            ctrlStack.Children.Add(frameSlider);

            var playRow = new WrapPanel { Margin = new Thickness(0, 0, 0, 10) };
            var prevBtn = new Button { Content = "上一帧", Style = Theme.StyleOf("SecondaryButtonStyle"), FontSize = 11.5, Padding = new Thickness(8, 4, 8, 4), Margin = new Thickness(0, 0, 5, 4) };
            var playBtn = new Button { Content = "播放", Style = Theme.StyleOf("PrimaryButtonStyle"), FontSize = 11.5, Padding = new Thickness(12, 4, 12, 4), Margin = new Thickness(0, 0, 5, 4) };
            var nextBtn = new Button { Content = "下一帧", Style = Theme.StyleOf("SecondaryButtonStyle"), FontSize = 11.5, Padding = new Thickness(8, 4, 8, 4), Margin = new Thickness(0, 0, 6, 4) };
            var speedCombo = new ComboBox { MinWidth = 64, FontSize = 11.5, Margin = new Thickness(0, 0, 0, 4) };
            for (int i = 0; i < CustomSpeedLabels.Length; i++) speedCombo.Items.Add(CustomSpeedLabels[i]);
            speedCombo.SelectedIndex = 1;
            speedCombo.SelectionChanged += delegate {
                int sIdx = speedCombo.SelectedIndex;
                if (sIdx >= 0 && sIdx < CustomSpeedLevels.Length) speed = CustomSpeedLevels[sIdx];
            };
            playRow.Children.Add(prevBtn);
            playRow.Children.Add(playBtn);
            playRow.Children.Add(nextBtn);
            playRow.Children.Add(speedCombo);
            ctrlStack.Children.Add(playRow);

            // 口令调试区
            ctrlStack.Children.Add(MakeFieldLabel("调试触发（测试名称 / 口令 / ID 匹配并试播）"));
            var testRow = new Grid();
            testRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            testRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var testInput = new TextBox {
                FontSize = 12,
                Padding = new Thickness(7, 4, 7, 4),
                ToolTip = "输入聊天词测试是否命中当前动作"
            };
            var testBtn = Ui.Button("测试触发", delegate { });
            testBtn.Margin = new Thickness(6, 0, 0, 0);
            testBtn.Padding = new Thickness(9, 4, 9, 4);
            Grid.SetColumn(testInput, 0);
            Grid.SetColumn(testBtn, 1);
            testRow.Children.Add(testInput);
            testRow.Children.Add(testBtn);
            ctrlStack.Children.Add(testRow);

            var testResultText = new TextBlock {
                FontSize = 11,
                Foreground = Theme.Muted,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 4, 0, 0)
            };
            ctrlStack.Children.Add(testResultText);

            Grid.SetColumn(ctrlStack, 2);
            previewGrid.Children.Add(ctrlStack);
            previewCard.Child = previewGrid;
            rightStack.Children.Add(previewCard);

            // 2. 动作参数配置卡
            var formCard = new Border {
                Background = Theme.Surface,
                BorderBrush = Theme.Border,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(10),
                Padding = new Thickness(12, 10, 12, 12)
            };
            var formStack = new StackPanel();

            var row1 = new Grid { Margin = new Thickness(0, 0, 0, 8) };
            row1.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row1.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(10) });
            row1.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            var idCol = new StackPanel();
            idCol.Children.Add(MakeFieldLabel("动作 ID（如 salute -> action-salute.png）"));
            var idBox = new TextBox { FontFamily = Theme.MonoFont, FontSize = 12.5, Padding = new Thickness(8, 5, 8, 5) };
            idCol.Children.Add(idBox);
            Grid.SetColumn(idCol, 0);
            row1.Children.Add(idCol);

            var nameCol = new StackPanel();
            nameCol.Children.Add(MakeFieldLabel("显示名称（必填，如 敬礼）"));
            var actNameBox = new TextBox { FontSize = 12.5, Padding = new Thickness(8, 5, 8, 5) };
            nameCol.Children.Add(actNameBox);
            Grid.SetColumn(nameCol, 2);
            row1.Children.Add(nameCol);
            formStack.Children.Add(row1);

            var row2 = new Grid { Margin = new Thickness(0, 0, 0, 8) };
            row2.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row2.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(10) });
            row2.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(140) });

            var aliasCol = new StackPanel();
            aliasCol.Children.Add(MakeFieldLabel("触发口令（逗号或 | 分隔，可选）"));
            var aliasesBox = new TextBox { FontSize = 12.5, Padding = new Thickness(8, 5, 8, 5), ToolTip = "例如：行礼, 敬个礼" };
            aliasCol.Children.Add(aliasesBox);
            Grid.SetColumn(aliasCol, 0);
            row2.Children.Add(aliasCol);

            var weightCol = new StackPanel();
            weightCol.Children.Add(MakeFieldLabel("闲置权重 (0~100)"));
            var weightBox = new TextBox { FontFamily = Theme.MonoFont, FontSize = 12.5, Padding = new Thickness(8, 5, 8, 5), Text = "0", ToolTip = "0 表示不参与闲置随机播放" };
            weightCol.Children.Add(weightBox);
            Grid.SetColumn(weightCol, 2);
            row2.Children.Add(weightCol);
            formStack.Children.Add(row2);

            formStack.Children.Add(MakeFieldLabel("触发回应台词（可选）"));
            var replyBox = new TextBox { FontSize = 12.5, Padding = new Thickness(8, 5, 8, 5), Margin = new Thickness(0, 0, 0, 8) };
            formStack.Children.Add(replyBox);

            // 帧数与时长快捷生成
            var timingRow = new Grid { Margin = new Thickness(0, 0, 0, 6) };
            timingRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(95) });
            timingRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(8) });
            timingRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(110) });
            timingRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(8) });
            timingRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var fcCol = new StackPanel();
            fcCol.Children.Add(MakeFieldLabel("帧数 (1~120)"));
            var frameCountBox = new TextBox { FontFamily = Theme.MonoFont, FontSize = 12, Padding = new Thickness(7, 4, 7, 4), Text = "1" };
            fcCol.Children.Add(frameCountBox);
            Grid.SetColumn(fcCol, 0);
            timingRow.Children.Add(fcCol);

            var msCol = new StackPanel();
            msCol.Children.Add(MakeFieldLabel("统一时长 (ms)"));
            var uniformMsBox = new TextBox { FontFamily = Theme.MonoFont, FontSize = 12, Padding = new Thickness(7, 4, 7, 4), Text = "120" };
            msCol.Children.Add(uniformMsBox);
            Grid.SetColumn(msCol, 2);
            timingRow.Children.Add(msCol);

            var fillDelaysBtn = Ui.Button("按统一时长填充", delegate { });
            fillDelaysBtn.VerticalAlignment = VerticalAlignment.Bottom;
            fillDelaysBtn.Margin = new Thickness(0);
            fillDelaysBtn.Padding = new Thickness(10, 5, 10, 5);
            Grid.SetColumn(fillDelaysBtn, 4);
            timingRow.Children.Add(fillDelaysBtn);
            formStack.Children.Add(timingRow);

            formStack.Children.Add(MakeFieldLabel("每帧时长数组（逗号分隔，每帧 20~5000ms）"));
            var delaysBox = new TextBox {
                FontFamily = Theme.MonoFont,
                FontSize = 12,
                Padding = new Thickness(8, 5, 8, 5),
                Text = "120"
            };
            formStack.Children.Add(delaysBox);

            formCard.Child = formStack;
            rightStack.Children.Add(formCard);

            // 预览播放器内部方法
            Action<string, bool> setDlgStatus = delegate(string msg, bool isErr) {
                dlgStatusText.Text = msg;
                dlgStatusText.ToolTip = msg;
                dlgStatusText.Foreground = isErr ? Theme.Danger : Theme.Muted;
            };

            EventHandler onRender = null;
            Action stopClock = delegate {
                if (renderingHooked && onRender != null) {
                    CompositionTarget.Rendering -= onRender;
                    renderingHooked = false;
                }
                clock.Stop();
            };

            Action renderFrame = delegate {
                int count = previewDelays != null ? previewDelays.Length : 0;
                if (currentSheet == null || count <= 0) {
                    spriteImg.Source = null;
                    syncingSlider = true;
                    frameSlider.Maximum = 0;
                    frameSlider.Value = 0;
                    syncingSlider = false;
                    frameReadout.Text = "0 / 0 · 0ms";
                    return;
                }
                if (currentFrame < 0 || currentFrame >= count) currentFrame = 0;
                BitmapSource frameBmp = null;
                if (frameCache != null && currentFrame < frameCache.Length) {
                    frameBmp = frameCache[currentFrame];
                    if (frameBmp == null) {
                        try {
                            frameBmp = SkinEditorBitmap.Frame(currentSheet, currentFrame);
                            frameCache[currentFrame] = frameBmp;
                        } catch (Exception) { frameBmp = null; }
                    }
                }
                spriteImg.Source = frameBmp;
                syncingSlider = true;
                frameSlider.Maximum = Math.Max(0, count - 1);
                frameSlider.Value = currentFrame;
                syncingSlider = false;
                frameReadout.Text = "第 " + (currentFrame + 1) + " / " + count + " 帧 · " + previewDelays[currentFrame] + "ms";
            };

            Action updatePlayUi = delegate {
                bool canPlay = currentSheet != null && previewDelays != null && previewDelays.Length > 1;
                playBtn.Content = playing ? "暂停" : "播放";
                playBtn.IsEnabled = canPlay;
                prevBtn.IsEnabled = canPlay;
                nextBtn.IsEnabled = canPlay;
                frameSlider.IsEnabled = canPlay;
            };

            Action startClock = delegate {
                if (renderingHooked || !playing || currentSheet == null || previewDelays == null || previewDelays.Length <= 1) return;
                renderingHooked = true;
                clock.Restart();
                CompositionTarget.Rendering += onRender;
            };

            onRender = delegate {
                if (!playing || currentSheet == null || previewDelays == null || previewDelays.Length <= 1) {
                    stopClock();
                    return;
                }
                double dt = clock.Elapsed.TotalMilliseconds;
                clock.Restart();
                if (dt <= 0) return;
                if (dt > 250) dt = 250;
                elapsedMs += dt * speed;
                int prev = currentFrame;
                int guard = 0;
                while (guard < previewDelays.Length + 2) {
                    int delay = Math.Max(20, previewDelays[currentFrame]);
                    if (elapsedMs < delay) break;
                    elapsedMs -= delay;
                    currentFrame = (currentFrame + 1) % previewDelays.Length;
                    guard++;
                }
                if (guard >= previewDelays.Length + 2) elapsedMs = 0;
                if (currentFrame != prev) renderFrame();
            };

            Action<BitmapSource, byte[], int[], bool> loadPreview = delegate(BitmapSource sheet, byte[] rawBytes, int[] delays, bool autoPlay) {
                stopClock();
                currentSheet = sheet;
                currentPngBytes = rawBytes;
                previewDelays = (delays != null && delays.Length > 0) ? delays : new int[] { 120 };
                frameCache = sheet != null ? new BitmapSource[previewDelays.Length] : null;
                currentFrame = 0;
                elapsedMs = 0;
                playing = autoPlay && sheet != null && previewDelays.Length > 1;
                if (sheet == null) {
                    sheetSpecText.Text = "未导入 PNG（单帧 192×208，多帧 8 列 1536×208n）";
                } else if (sheet.PixelWidth == SkinPack.CellWidth && sheet.PixelHeight == SkinPack.CellHeight) {
                    sheetSpecText.Text = "已加载：单帧 192×208 PNG";
                } else {
                    int rows = sheet.PixelHeight / SkinPack.CellHeight;
                    int minF = (rows - 1) * SkinPack.SheetColumns + 1;
                    int maxF = Math.Min(120, rows * SkinPack.SheetColumns);
                    sheetSpecText.Text = "已加载：" + sheet.PixelWidth + "×" + sheet.PixelHeight + " 图集（允许 " + minF + "~" + maxF + " 帧）";
                }
                updatePlayUi();
                renderFrame();
                if (playing) startClock();
            };

            Action<CharacterAction> bindForm = delegate(CharacterAction act) {
                syncingForm = true;
                testResultText.Text = "";
                if (act == null) {
                    editingOriginalId = null;
                    idBox.Text = "";
                    actNameBox.Text = "";
                    aliasesBox.Text = "";
                    weightBox.Text = "0";
                    replyBox.Text = "";
                    frameCountBox.Text = "1";
                    uniformMsBox.Text = "120";
                    delaysBox.Text = "120";
                    loadPreview(null, null, new int[] { 120 }, false);
                    removeBtn.IsEnabled = false;
                } else {
                    editingOriginalId = act.id;
                    idBox.Text = act.id ?? "";
                    actNameBox.Text = act.name ?? "";
                    aliasesBox.Text = FormatAliases(act.aliases);
                    weightBox.Text = act.idleWeight.ToString(CultureInfo.InvariantCulture);
                    replyBox.Text = act.reply ?? "";
                    int[] ds = (act.delays != null && act.delays.Length > 0) ? (int[])act.delays.Clone() : new int[] { 120 };
                    frameCountBox.Text = ds.Length.ToString(CultureInfo.InvariantCulture);
                    uniformMsBox.Text = ds[0].ToString(CultureInfo.InvariantCulture);
                    delaysBox.Text = FormatDelays(ds);
                    BitmapSource sheet = null;
                    try { sheet = doc.GetActionSheet(act.id); } catch (Exception) { }
                    loadPreview(sheet, null, ds, true);
                    removeBtn.IsEnabled = true;
                }
                syncingForm = false;
            };

            Action<string> rebuildList = delegate(string selectId) {
                CharacterAction[] actions = doc.Actions ?? new CharacterAction[0];
                listTitleText.Text = "动作列表 (" + actions.Length + ")";
                syncingForm = true;
                listBox.Items.Clear();
                ListBoxItem toSelect = null;
                for (int i = 0; i < actions.Length; i++) {
                    CharacterAction act = actions[i];
                    if (act == null) continue;
                    int frames = act.delays != null ? act.delays.Length : 1;
                    var sp = new StackPanel();
                    sp.Children.Add(new TextBlock {
                        Text = String.IsNullOrWhiteSpace(act.name) ? act.id : act.name,
                        FontSize = 12.5,
                        FontWeight = FontWeights.SemiBold,
                        TextTrimming = TextTrimming.CharacterEllipsis
                    });
                    sp.Children.Add(new TextBlock {
                        Text = act.id + " · " + frames + "帧 · 权重" + act.idleWeight,
                        FontFamily = Theme.MonoFont,
                        FontSize = 10.5,
                        Foreground = Theme.Muted
                    });
                    var item = new ListBoxItem {
                        Style = Theme.StyleOf("CardListBoxItemStyle"),
                        Padding = new Thickness(8, 6, 8, 6),
                        Margin = new Thickness(0, 0, 0, 4),
                        Content = sp,
                        Tag = act
                    };
                    listBox.Items.Add(item);
                    if (!String.IsNullOrEmpty(selectId) && String.Equals(act.id, selectId, StringComparison.OrdinalIgnoreCase))
                        toSelect = item;
                }
                listBox.SelectedItem = toSelect;
                syncingForm = false;
            };

            listBox.SelectionChanged += delegate {
                if (syncingForm) return;
                var item = listBox.SelectedItem as ListBoxItem;
                var act = item != null ? item.Tag as CharacterAction : null;
                if (act != null) {
                    bindForm(act);
                    setDlgStatus("正在编辑动作「" + act.name + "」(" + act.FileName + ")。", false);
                }
            };

            newActBtn.Click += delegate {
                syncingForm = true;
                listBox.SelectedItem = null;
                syncingForm = false;
                bindForm(null);
                idBox.Focus();
                setDlgStatus("新建动作：请填写 ID、名称，导入 PNG 并设置帧时长。", false);
            };

            fillDelaysBtn.Click += delegate {
                int fc, ms;
                if (!Int32.TryParse((frameCountBox.Text ?? "").Trim(), out fc) || fc < 1 || fc > 120) {
                    setDlgStatus("帧数必须是 1~120 的整数。", true);
                    return;
                }
                if (!Int32.TryParse((uniformMsBox.Text ?? "").Trim(), out ms) || ms < 20 || ms > 5000) {
                    setDlgStatus("单帧时长必须是 20~5000 毫秒的整数。", true);
                    return;
                }
                int[] ds = BuildUniformDelays(fc, ms);
                delaysBox.Text = FormatDelays(ds);
                loadPreview(currentSheet, currentPngBytes, ds, playing);
                if (currentSheet != null) {
                    int maxCells = (currentSheet.PixelWidth == SkinPack.CellWidth && currentSheet.PixelHeight == SkinPack.CellHeight)
                        ? 1
                        : (currentSheet.PixelHeight / SkinPack.CellHeight) * SkinPack.SheetColumns;
                    if (fc > maxCells) {
                        setDlgStatus("已填入 " + fc + " 帧，但当前图集最多容纳 " + maxCells + " 帧，保存前需更换图集或调小帧数。", true);
                        return;
                    }
                }
                setDlgStatus("已生成 " + fc + " 帧 × " + ms + "ms 时长。", false);
            };

            delaysBox.LostFocus += delegate {
                int[] parsed;
                string err;
                if (TryParseDelays(delaysBox.Text, out parsed, out err)) {
                    frameCountBox.Text = parsed.Length.ToString(CultureInfo.InvariantCulture);
                    if (currentSheet != null) {
                        int maxCells = (currentSheet.PixelWidth == SkinPack.CellWidth && currentSheet.PixelHeight == SkinPack.CellHeight)
                            ? 1
                            : (currentSheet.PixelHeight / SkinPack.CellHeight) * SkinPack.SheetColumns;
                        if (parsed.Length <= maxCells) loadPreview(currentSheet, currentPngBytes, parsed, playing);
                    }
                }
            };

            importPngBtn.Click += delegate {
                var dlg = new OpenFileDialog {
                    Title = "导入自定义动作 PNG（192×208 单帧或 1536×208n 多帧图集）",
                    Filter = "PNG 图片 (*.png)|*.png",
                    CheckFileExists = true
                };
                if (dlg.ShowDialog(dialog) != true) return;
                try {
                    byte[] bytes = File.ReadAllBytes(dlg.FileName);
                    int w, h;
                    if (!TryReadPngDimensions(bytes, out w, out h))
                        throw new InvalidDataException("不是有效的 PNG 文件。");

                    int[] targetDelays;
                    string parseErr;
                    int uniformMs = 100;
                    int parsedMs;
                    if (Int32.TryParse((uniformMsBox.Text ?? "").Trim(), out parsedMs) && parsedMs >= 20 && parsedMs <= 5000)
                        uniformMs = parsedMs;

                    if (w == SkinPack.CellWidth && h == SkinPack.CellHeight) {
                        targetDelays = new int[] { uniformMs };
                    } else if (w == SkinPack.SheetWidth && h >= SkinPack.CellHeight && (h % SkinPack.CellHeight) == 0) {
                        int rows = h / SkinPack.CellHeight;
                        int minF = (rows - 1) * SkinPack.SheetColumns + 1;
                        int maxF = Math.Min(120, rows * SkinPack.SheetColumns);
                        if (minF > 120)
                            throw new InvalidDataException("图集行数过多，自定义动作最多支持 120 帧。");
                        int[] curDelays;
                        if (TryParseDelays(delaysBox.Text, out curDelays, out parseErr)
                            && curDelays.Length >= minF && curDelays.Length <= maxF) {
                            targetDelays = curDelays;
                        } else {
                            targetDelays = BuildUniformDelays(maxF, uniformMs);
                        }
                    } else {
                        throw new InvalidDataException("尺寸不合法：单帧需 192×208，多帧 8 列图集需 1536×(208×行数)，实际为 " + w + "×" + h + "。");
                    }

                    // 调用 [10] CharacterActions.Decode 做契约级解码校验
                    var probe = new CharacterAction {
                        id = IsValidRoleId((idBox.Text ?? "").Trim()) ? (idBox.Text ?? "").Trim() : "preview",
                        name = String.IsNullOrWhiteSpace(actNameBox.Text) ? "预览" : actNameBox.Text.Trim(),
                        delays = targetDelays,
                        idleWeight = 0
                    };
                    BitmapSource decoded = CharacterActions.Decode(bytes, probe);
                    frameCountBox.Text = targetDelays.Length.ToString(CultureInfo.InvariantCulture);
                    delaysBox.Text = FormatDelays(targetDelays);
                    loadPreview(decoded, bytes, targetDelays, true);
                    setDlgStatus("已导入 " + Path.GetFileName(dlg.FileName) + "（" + w + "×" + h + "，当前 " + targetDelays.Length + " 帧）。", false);
                } catch (Exception ex) {
                    string msg = FormatError(ex);
                    setDlgStatus("导入失败：" + msg, true);
                    Ui.Alert(dialog, "导入自定义动作 PNG 失败", msg);
                }
            };

            playBtn.Click += delegate {
                if (currentSheet == null || previewDelays == null || previewDelays.Length <= 1) return;
                playing = !playing;
                updatePlayUi();
                if (playing) startClock();
                else stopClock();
            };

            prevBtn.Click += delegate {
                if (previewDelays == null || previewDelays.Length <= 1) return;
                playing = false;
                stopClock();
                updatePlayUi();
                currentFrame = (currentFrame - 1 + previewDelays.Length) % previewDelays.Length;
                elapsedMs = 0;
                renderFrame();
            };

            nextBtn.Click += delegate {
                if (previewDelays == null || previewDelays.Length <= 1) return;
                playing = false;
                stopClock();
                updatePlayUi();
                currentFrame = (currentFrame + 1) % previewDelays.Length;
                elapsedMs = 0;
                renderFrame();
            };

            frameSlider.PreviewMouseLeftButtonDown += delegate {
                if (playing) {
                    playing = false;
                    stopClock();
                    updatePlayUi();
                }
            };
            frameSlider.ValueChanged += delegate {
                if (syncingSlider || previewDelays == null || previewDelays.Length == 0) return;
                int next = (int)Math.Round(frameSlider.Value);
                if (next < 0) next = 0;
                if (next >= previewDelays.Length) next = previewDelays.Length - 1;
                if (next != currentFrame) {
                    currentFrame = next;
                    elapsedMs = 0;
                    renderFrame();
                }
            };

            Action runTriggerTest = delegate {
                string query = (testInput.Text ?? "").Trim();
                if (query.Length == 0) {
                    testResultText.Text = "请输入要测试的名称、口令或动作 ID。";
                    testResultText.Foreground = Theme.Muted;
                    return;
                }
                string cid = (idBox.Text ?? "").Trim();
                string cname = (actNameBox.Text ?? "").Trim();
                string[] caliases = ParseAliases(aliasesBox.Text);
                string creply = (replyBox.Text ?? "").Trim();

                bool matched = MatchesActionDraft(cid, cname, caliases, query);
                if (matched) {
                    string replyHint = creply.Length > 0 ? (" · 回应：「" + creply + "」") : "";
                    testResultText.Text = "命中动作「" + (cname.Length > 0 ? cname : cid) + "」" + replyHint;
                    testResultText.Foreground = Theme.AccentInk;
                    if (currentSheet != null) {
                        currentFrame = 0;
                        elapsedMs = 0;
                        playing = previewDelays != null && previewDelays.Length > 1;
                        updatePlayUi();
                        renderFrame();
                        if (playing) startClock();
                    }
                } else {
                    testResultText.Text = "未命中当前编辑动作（可检查名称或触发口令）。";
                    testResultText.Foreground = Theme.Danger;
                }
            };
            testBtn.Click += delegate { runTriggerTest(); };
            testInput.KeyDown += delegate(object s, KeyEventArgs e) {
                if (e.Key == Key.Enter) {
                    runTriggerTest();
                    e.Handled = true;
                }
            };

            saveActBtn.Click += delegate {
                try {
                    string cid = (idBox.Text ?? "").Trim();
                    string cname = (actNameBox.Text ?? "").Trim();
                    if (!IsValidRoleId(cid))
                        throw new InvalidDataException("动作 ID 无效：必须以小写字母开头，仅含 a-z / 0-9 / _ / -，长度 1~48。");
                    if (cname.Length == 0)
                        throw new InvalidDataException("请填写动作显示名称。");
                    if (currentSheet == null)
                        throw new InvalidDataException("请先导入动作 PNG 图像。");

                    int weight;
                    if (!Int32.TryParse((weightBox.Text ?? "").Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out weight)
                        || weight < 0 || weight > 100)
                        throw new InvalidDataException("闲置权重必须为 0~100 的整数。");

                    int[] delays;
                    string delayErr;
                    if (!TryParseDelays(delaysBox.Text, out delays, out delayErr))
                        throw new InvalidDataException(delayErr);

                    // 防止改 ID 时覆盖其他已有动作
                    CharacterAction[] existing = doc.Actions ?? new CharacterAction[0];
                    for (int i = 0; i < existing.Length; i++) {
                        if (existing[i] == null) continue;
                        if (String.Equals(existing[i].id, cid, StringComparison.OrdinalIgnoreCase)
                            && !String.Equals(editingOriginalId, cid, StringComparison.OrdinalIgnoreCase))
                            throw new InvalidDataException("已存在相同动作 ID「" + cid + "」，请换一个 ID。");
                    }

                    var candidate = new CharacterAction {
                        id = cid,
                        name = cname,
                        aliases = ParseAliases(aliasesBox.Text),
                        delays = delays,
                        idleWeight = weight,
                        reply = (replyBox.Text ?? "").Trim()
                    };
                    candidate.Validate();

                    byte[] bytesToVerify = currentPngBytes ?? SkinEditorBitmap.Encode(currentSheet);
                    BitmapSource verifiedSheet = CharacterActions.Decode(bytesToVerify, candidate);

                    doc.SetAction(candidate, verifiedSheet);
                    if (!String.IsNullOrEmpty(editingOriginalId)
                        && !String.Equals(editingOriginalId, cid, StringComparison.OrdinalIgnoreCase)) {
                        doc.RemoveAction(editingOriginalId);
                    }
                    editingOriginalId = cid;
                    currentSheet = verifiedSheet;
                    currentPngBytes = bytesToVerify;

                    rebuildList(cid);
                    loadPreview(verifiedSheet, bytesToVerify, delays, true);
                    removeBtn.IsEnabled = true;
                    RefreshCustomActionsRail();
                    UpdateDocumentHeader();
                    setDlgStatus("已保存自定义动作「" + cname + "」(" + candidate.FileName + ")。", false);
                    SetStatus("已更新自定义动作「" + cname + "」。", false);
                } catch (Exception ex) {
                    string msg = FormatError(ex);
                    setDlgStatus("保存失败：" + msg, true);
                    Ui.Alert(dialog, "保存自定义动作失败", msg);
                }
            };

            removeBtn.Click += delegate {
                if (String.IsNullOrEmpty(editingOriginalId)) return;
                string targetId = editingOriginalId;
                if (!Ui.Confirm(dialog, "移除自定义动作", "确定移除动作「" + targetId + "」及其 PNG 图集吗？", "移除", true))
                    return;
                try {
                    doc.RemoveAction(targetId);
                    RefreshCustomActionsRail();
                    UpdateDocumentHeader();
                    CharacterAction[] remain = doc.Actions ?? new CharacterAction[0];
                    if (remain.Length > 0 && remain[0] != null) {
                        rebuildList(remain[0].id);
                        bindForm(remain[0]);
                    } else {
                        rebuildList(null);
                        bindForm(null);
                    }
                    setDlgStatus("已移除自定义动作「" + targetId + "」。", false);
                    SetStatus("已移除自定义动作「" + targetId + "」。", false);
                } catch (Exception ex) {
                    string msg = FormatError(ex);
                    setDlgStatus("移除失败：" + msg, true);
                    Ui.Alert(dialog, "移除自定义动作失败", msg);
                }
            };

            Action onDlgThemeChanged = delegate {
                stageSurface.Background = BuildCheckerBrush();
                listPanel.Background = Theme.SidebarGradient();
            };
            Theme.ThemeChanged += onDlgThemeChanged;
            dialog.PreviewKeyDown += delegate(object s, KeyEventArgs e) {
                if (e.Key == Key.Escape) {
                    dialog.Close();
                    e.Handled = true;
                }
            };
            dialog.Closed += delegate {
                stopClock();
                Theme.ThemeChanged -= onDlgThemeChanged;
            };

            // 初始选中状态
            CharacterAction[] initActions = doc.Actions ?? new CharacterAction[0];
            if (startNew || initActions.Length == 0) {
                rebuildList(null);
                bindForm(null);
            } else {
                CharacterAction target = null;
                if (!String.IsNullOrEmpty(initialActionId)) {
                    for (int i = 0; i < initActions.Length; i++) {
                        if (initActions[i] != null && String.Equals(initActions[i].id, initialActionId, StringComparison.OrdinalIgnoreCase)) {
                            target = initActions[i];
                            break;
                        }
                    }
                }
                if (target == null) target = initActions[0];
                rebuildList(target.id);
                bindForm(target);
            }

            dialog.ShowDialog();
            RefreshCustomActionsRail();
            UpdateDocumentHeader();
        }

        static Brush BuildCheckerBrush() {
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
            return brush;
        }

        static string[] ParseAliases(string raw) {
            if (String.IsNullOrWhiteSpace(raw)) return new string[0];
            string[] parts = raw.Split(AliasSeparators, StringSplitOptions.RemoveEmptyEntries);
            var list = new List<string>(parts.Length);
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < parts.Length; i++) {
                string item = parts[i].Trim();
                if (item.Length > 0 && seen.Add(item)) list.Add(item);
            }
            return list.ToArray();
        }

        static string FormatAliases(string[] aliases) {
            if (aliases == null || aliases.Length == 0) return "";
            return String.Join(", ", aliases);
        }

        static int[] BuildUniformDelays(int frameCount, int ms) {
            var arr = new int[frameCount];
            for (int i = 0; i < frameCount; i++) arr[i] = ms;
            return arr;
        }

        static string FormatDelays(int[] delays) {
            if (delays == null || delays.Length == 0) return "120";
            var sb = new StringBuilder(delays.Length * 4);
            for (int i = 0; i < delays.Length; i++) {
                if (i > 0) sb.Append(',');
                sb.Append(delays[i].ToString(CultureInfo.InvariantCulture));
            }
            return sb.ToString();
        }

        static bool TryParseDelays(string raw, out int[] delays, out string error) {
            delays = null;
            error = null;
            if (String.IsNullOrWhiteSpace(raw)) {
                error = "请填写每帧时长（至少 1 帧，20~5000ms）。";
                return false;
            }
            string[] parts = raw.Split(new char[] { ',', '，', ' ', '\t', '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length < 1 || parts.Length > 120) {
                error = "动作帧数必须在 1~120 之间（当前 " + parts.Length + " 帧）。";
                return false;
            }
            var list = new int[parts.Length];
            for (int i = 0; i < parts.Length; i++) {
                int val;
                if (!Int32.TryParse(parts[i], NumberStyles.Integer, CultureInfo.InvariantCulture, out val)
                    || val < 20 || val > 5000) {
                    error = "第 " + (i + 1) + " 帧时长无效（须为 20~5000 毫秒整数）。";
                    return false;
                }
                list[i] = val;
            }
            delays = list;
            return true;
        }

        static bool MatchesActionDraft(string id, string name, string[] aliases, string input) {
            if (String.IsNullOrWhiteSpace(input)) return false;
            string q = input.Trim();
            if (!String.IsNullOrEmpty(name) && String.Equals(q, name, StringComparison.OrdinalIgnoreCase)) return true;
            if (!String.IsNullOrEmpty(id)) {
                if (String.Equals(q, id, StringComparison.OrdinalIgnoreCase)) return true;
                if (String.Equals(q, "custom:" + id, StringComparison.OrdinalIgnoreCase)) return true;
            }
            if (aliases != null) {
                for (int i = 0; i < aliases.Length; i++) {
                    if (!String.IsNullOrWhiteSpace(aliases[i])
                        && String.Equals(q, aliases[i].Trim(), StringComparison.OrdinalIgnoreCase))
                        return true;
                }
            }
            return false;
        }
    }
}
