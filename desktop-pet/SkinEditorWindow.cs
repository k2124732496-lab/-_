// 可视化皮肤编辑器主窗口：承接皮肤文档生命周期、动作导航、预览宿主、属性面板与另存应用。
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Ellipse = System.Windows.Shapes.Ellipse;
using Microsoft.Win32;

namespace Xiaosiyou {
    sealed partial class SkinEditorWindow : Window {
        const double LeftRailWidth = 220;
        const double RightPanelWidth = 294;
        const double CenterMinWidth = 446;
        const double WorkspaceMinWidth = LeftRailWidth + CenterMinWidth + RightPanelWidth + 2;
        const double WorkspaceMinHeight = 476;

        sealed class ActionEntry {
            public readonly PetGesture Clip;
            public readonly string Title;
            public readonly string FileName;
            public readonly int TotalFrames;
            public readonly bool IsIdle;
            public readonly bool IsBuiltIn;
            public ListBoxItem Item;
            public TextBlock BadgeText;
            public Border BadgeBorder;

            public ActionEntry(PetGesture clip, bool isBuiltIn) {
                Clip = clip;
                IsIdle = clip == null;
                IsBuiltIn = isBuiltIn;
                Title = clip == null ? "待机" : clip.Name;
                FileName = clip == null ? "idle.png" : (clip.Name + ".png");
                TotalFrames = clip == null ? 1 : SkinPack.FrameCount(clip);
            }
        }

        readonly string skinRootDir;
        readonly string initialFolder;
        readonly string initialBaseOutfit;
        readonly Action<SkinPack, bool> onSaved;
        readonly List<ActionEntry> allActions = new List<ActionEntry>();

        SkinEditorDocument doc;
        ActionEntry selectedEntry;
        string filterMode = "all";
        bool suppressSelectionChange;
        bool suppressMetaSync;
        bool initialLoadStarted;
        bool windowBusy;
        bool toolsBusy;

        Border leftRail;
        StackPanel fileActionsPanel;
        ScrollViewer workspaceScroll;
        ScrollViewer rightScroll;
        Grid workspaceGrid;
        StackPanel footerActions;
        Button closeBtn;
        Button maxBtn;
        Button saveBtn;
        Button applyBtn;

        TextBlock titleSkinText;
        Border roleTypeBadge;
        TextBlock roleTypeBadgeText;
        Border dirtyBadge;
        TextBlock coverageText;
        TextBox searchBox;
        Button filterAllBtn;
        Button filterPresentBtn;
        Button filterMissingBtn;
        ListBox actionList;
        Border customActionsRail;
        TextBlock customActionsRailTitle;
        ListBox customActionsRailList;

        TextBlock actionTitleText;
        TextBlock actionFileText;
        Border sourceBadge;
        TextBlock sourceText;
        SkinEditorPreview preview;

        TextBlock metaCardTitleText;
        Border baseBadge;
        TextBlock baseOutfitBadgeText;
        TextBlock roleIdentityText;
        TextBlock roleMainMissingText;
        TextBlock nameFieldLabel;
        TextBox nameBox;
        TextBox authorBox;
        TextBlock versionFieldLabel;
        TextBox versionBox;
        TextBlock fallbackFieldLabel;
        ComboBox fallbackBox;
        Border roleFallbackLock;
        Border roleSectionCard;
        SkinEditorTools tools;

        Ellipse statusDot;
        TextBlock statusText;

        bool IsBusy { get { return windowBusy || toolsBusy; } }

        public SkinEditorWindow(string skinRootDir, string initialFolder, string initialBaseOutfit, Action<SkinPack, bool> onSaved) {
            this.skinRootDir = skinRootDir;
            this.initialFolder = initialFolder;
            this.initialBaseOutfit = NormalizeBaseOutfit(initialBaseOutfit);
            this.onSaved = onSaved;

            Name = "SkinEditorWindow";
            Title = "小丝侑 · 皮肤编辑器";
            WindowStartupLocation = WindowStartupLocation.CenterScreen;

            Rect workArea = SystemParameters.WorkArea;
            Width = Math.Min(1060, Math.Max(760, workArea.Width - 36));
            Height = Math.Min(690, Math.Max(560, workArea.Height - 36));
            MinWidth = Math.Min(780, workArea.Width - 24);
            MinHeight = Math.Min(520, workArea.Height - 24);

            BuildActionEntries();
            BuildLayout();

            preview.ColorPicked += OnPreviewColorPicked;
            PreviewKeyDown += OnWindowPreviewKeyDown;
            Theme.ThemeChanged += OnThemeChanged;
            Loaded += OnLoaded;
            Closing += OnClosing;
            Closed += OnClosed;
            StateChanged += delegate { UpdateMaximizeTip(); };
        }

        static string NormalizeBaseOutfit(string value) {
            if (!String.IsNullOrEmpty(value) && SkinPack.BaseNames.ContainsKey(value)) return value;
            return "original";
        }

        static string BaseOutfitLabel(string key) {
            string label;
            if (!String.IsNullOrEmpty(key) && SkinPack.BaseNames.TryGetValue(key, out label)) return label;
            return "原装";
        }

        // 保留业务层异常消息（包含文件名与校验上下文），仅解包最外层 AggregateException。
        static string FormatError(Exception ex) {
            if (ex == null) return "未知错误。";
            var agg = ex as AggregateException;
            if (agg != null && agg.InnerExceptions != null && agg.InnerExceptions.Count > 0)
                ex = agg.InnerExceptions[0];
            return String.IsNullOrWhiteSpace(ex.Message) ? ex.GetType().Name : ex.Message;
        }

        void BuildActionEntries() {
            allActions.Clear();
            allActions.Add(new ActionEntry(null, false));
            var builtInSet = new HashSet<PetGesture>(PetGesture.BuiltIn);
            for (int i = 0; i < SkinPack.KnownGestures.Length; i++) {
                PetGesture clip = SkinPack.KnownGestures[i];
                allActions.Add(new ActionEntry(clip, builtInSet.Contains(clip)));
            }
            selectedEntry = allActions[0];
        }

        void BuildLayout() {
            var shell = Theme.AttachChrome(this, 44, true);
            Content = shell;

            var root = new DockPanel();
            shell.Child = root;

            var topBar = BuildTopBar();
            DockPanel.SetDock(topBar, Dock.Top);
            root.Children.Add(topBar);

            var bottomBar = BuildBottomBar();
            DockPanel.SetDock(bottomBar, Dock.Bottom);
            root.Children.Add(bottomBar);

            workspaceGrid = new Grid {
                Background = Theme.Paper
            };
            workspaceGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(LeftRailWidth) });
            workspaceGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1) });
            workspaceGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star), MinWidth = CenterMinWidth });
            workspaceGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1) });
            workspaceGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(RightPanelWidth) });

            leftRail = BuildLeftRail();
            Grid.SetColumn(leftRail, 0);
            workspaceGrid.Children.Add(leftRail);

            var leftDivider = new Border { Background = Theme.Border };
            Grid.SetColumn(leftDivider, 1);
            workspaceGrid.Children.Add(leftDivider);

            var centerArea = BuildCenterArea();
            Grid.SetColumn(centerArea, 2);
            workspaceGrid.Children.Add(centerArea);

            var rightDivider = new Border { Background = Theme.Border };
            Grid.SetColumn(rightDivider, 3);
            workspaceGrid.Children.Add(rightDivider);

            var rightArea = BuildRightPanel();
            Grid.SetColumn(rightArea, 4);
            workspaceGrid.Children.Add(rightArea);

            workspaceScroll = new ScrollViewer {
                Content = workspaceGrid,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
                VerticalScrollBarVisibility = ScrollBarVisibility.Disabled,
                Background = Theme.Paper
            };
            workspaceScroll.SizeChanged += OnWorkspaceSizeChanged;
            root.Children.Add(workspaceScroll);
        }

        Border BuildTopBar() {
            var bar = new Border {
                Height = 44,
                Background = Theme.Paper,
                BorderBrush = Theme.Border,
                BorderThickness = new Thickness(0, 0, 0, 1),
                Padding = new Thickness(14, 0, 8, 0)
            };

            var toolbarPanel = new DockPanel { VerticalAlignment = VerticalAlignment.Center };
            bar.Child = toolbarPanel;

            var windowButtons = new StackPanel {
                Orientation = Orientation.Horizontal,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(6, 0, 0, 0)
            };
            var minBtn = Theme.IconBtn("minimize", "最小化", delegate { WindowState = WindowState.Minimized; }, false, 30, 12);
            maxBtn = Theme.IconBtn("maximize", "最大化", delegate {
                WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
            }, false, 30, 12);
            closeBtn = Theme.IconBtn("close", "关闭", delegate { Close(); }, true, 30, 12);
            Theme.ChromeInteractive(minBtn);
            Theme.ChromeInteractive(maxBtn);
            Theme.ChromeInteractive(closeBtn);
            windowButtons.Children.Add(minBtn);
            windowButtons.Children.Add(maxBtn);
            windowButtons.Children.Add(closeBtn);
            DockPanel.SetDock(windowButtons, Dock.Right);
            toolbarPanel.Children.Add(windowButtons);

            fileActionsPanel = new StackPanel {
                Orientation = Orientation.Horizontal,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 6, 0)
            };
            var newBtn = MakeChromeAction("新建", "plus", "新建独立角色主包、独立服装或旧版内置模板", delegate { NewSkin(); });
            var openBtn = MakeChromeAction("打开", "folder", "打开皮肤清单 (skin.json) 或压缩包 (.zip / .skinkit / SkinKit)", delegate { OpenSkin(); });
            var exportBtn = MakeChromeAction("导出 ZIP", "external", "将当前皮肤打包导出为 ZIP 压缩包", delegate { ExportZip(); });
            fileActionsPanel.Children.Add(newBtn);
            fileActionsPanel.Children.Add(openBtn);
            fileActionsPanel.Children.Add(exportBtn);
            DockPanel.SetDock(fileActionsPanel, Dock.Right);
            toolbarPanel.Children.Add(fileActionsPanel);

            var brand = new StackPanel {
                Orientation = Orientation.Horizontal,
                VerticalAlignment = VerticalAlignment.Center
            };
            var icon = Theme.Icon("shirt", 16, Theme.Accent);
            icon.Margin = new Thickness(0, 0, 8, 0);
            brand.Children.Add(icon);
            brand.Children.Add(new TextBlock {
                Text = "皮肤编辑器",
                FontFamily = Theme.SerifFont,
                FontSize = 15,
                FontWeight = FontWeights.SemiBold,
                Foreground = Theme.Ink,
                VerticalAlignment = VerticalAlignment.Center
            });

            brand.Children.Add(new TextBlock {
                Text = "·",
                Foreground = Theme.Muted,
                Margin = new Thickness(8, 0, 8, 0),
                VerticalAlignment = VerticalAlignment.Center
            });

            titleSkinText = new TextBlock {
                Text = "正在载入…",
                FontSize = 13,
                Foreground = Theme.Muted,
                TextTrimming = TextTrimming.CharacterEllipsis,
                MaxWidth = 220,
                VerticalAlignment = VerticalAlignment.Center
            };
            brand.Children.Add(titleSkinText);

            roleTypeBadgeText = new TextBlock {
                Text = "独立角色",
                FontSize = 11,
                FontWeight = FontWeights.SemiBold,
                Foreground = Theme.Ink
            };
            roleTypeBadge = new Border {
                Background = Theme.Surface,
                BorderBrush = Theme.BorderStrong,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(9),
                Padding = new Thickness(7, 2, 7, 2),
                Margin = new Thickness(8, 0, 0, 0),
                VerticalAlignment = VerticalAlignment.Center,
                Visibility = Visibility.Collapsed,
                Child = roleTypeBadgeText
            };
            brand.Children.Add(roleTypeBadge);

            dirtyBadge = new Border {
                Background = Theme.AccentSoft,
                BorderBrush = Theme.AccentSoftBorder,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(9),
                Padding = new Thickness(7, 2, 7, 2),
                Margin = new Thickness(8, 0, 0, 0),
                VerticalAlignment = VerticalAlignment.Center,
                Visibility = Visibility.Collapsed,
                Child = new TextBlock {
                    Text = "未保存",
                    FontSize = 11,
                    FontWeight = FontWeights.SemiBold,
                    Foreground = Theme.AccentInk
                }
            };
            brand.Children.Add(dirtyBadge);
            toolbarPanel.Children.Add(brand);

            return bar;
        }

        Button MakeChromeAction(string text, string iconName, string tip, RoutedEventHandler click) {
            var btn = Theme.ActionBtn(text, iconName, click, false);
            btn.Style = Theme.StyleOf("GhostButtonStyle");
            btn.Padding = new Thickness(9, 5, 10, 5);
            btn.Margin = new Thickness(0, 0, 2, 0);
            btn.ToolTip = tip;
            Theme.ChromeInteractive(btn);
            return btn;
        }

        Border BuildLeftRail() {
            var rail = new Border {
                Background = Theme.SidebarGradient()
            };

            var dock = new DockPanel();
            rail.Child = dock;

            var header = new StackPanel {
                Margin = new Thickness(12, 12, 12, 8)
            };
            DockPanel.SetDock(header, Dock.Top);

            var titleRow = new DockPanel { Margin = new Thickness(0, 0, 0, 8) };
            coverageText = new TextBlock {
                Text = "0 / 35",
                FontFamily = Theme.MonoFont,
                FontSize = 11.5,
                Foreground = Theme.Muted,
                VerticalAlignment = VerticalAlignment.Center
            };
            DockPanel.SetDock(coverageText, Dock.Right);
            titleRow.Children.Add(coverageText);
            titleRow.Children.Add(new TextBlock {
                Text = "动作列表",
                FontFamily = Theme.SerifFont,
                FontSize = 14,
                FontWeight = FontWeights.SemiBold,
                Foreground = Theme.Ink,
                VerticalAlignment = VerticalAlignment.Center
            });
            header.Children.Add(titleRow);

            var searchBorder = new Border {
                Background = Theme.Surface,
                BorderBrush = Theme.Border,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(8),
                Padding = new Thickness(8, 4, 8, 4),
                Margin = new Thickness(0, 0, 0, 8)
            };
            var searchRow = new Grid();
            searchRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            searchRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            var searchIcon = Theme.Icon("search", 13, Theme.Muted);
            searchIcon.Margin = new Thickness(0, 0, 6, 0);
            Grid.SetColumn(searchIcon, 0);
            searchRow.Children.Add(searchIcon);

            searchBox = new TextBox {
                Style = Theme.StyleOf("BorderlessTextBoxStyle"),
                FontSize = 12.5,
                VerticalAlignment = VerticalAlignment.Center,
                ToolTip = "按动作名称筛选"
            };
            var placeholder = new TextBlock {
                Text = "筛选待机或动作…",
                FontSize = 12.5,
                Foreground = Theme.Muted,
                Opacity = 0.72,
                IsHitTestVisible = false,
                VerticalAlignment = VerticalAlignment.Center
            };
            searchBox.TextChanged += delegate {
                placeholder.Visibility = String.IsNullOrEmpty(searchBox.Text) ? Visibility.Visible : Visibility.Collapsed;
                RebuildVisibleActions();
            };
            var inputOverlay = new Grid();
            inputOverlay.Children.Add(placeholder);
            inputOverlay.Children.Add(searchBox);
            Grid.SetColumn(inputOverlay, 1);
            searchRow.Children.Add(inputOverlay);
            searchBorder.Child = searchRow;
            header.Children.Add(searchBorder);

            var filterRow = new StackPanel { Orientation = Orientation.Horizontal };
            filterAllBtn = MakeFilterPill("全部", "all");
            filterPresentBtn = MakeFilterPill("已有", "present");
            filterMissingBtn = MakeFilterPill("缺失", "missing");
            filterRow.Children.Add(filterAllBtn);
            filterRow.Children.Add(filterPresentBtn);
            filterRow.Children.Add(filterMissingBtn);
            header.Children.Add(filterRow);
            SyncFilterButtons();

            dock.Children.Add(header);

            customActionsRail = BuildCustomActionsRail();
            DockPanel.SetDock(customActionsRail, Dock.Bottom);
            dock.Children.Add(customActionsRail);

            actionList = new ListBox {
                Style = Theme.StyleOf("CleanListBoxStyle"),
                Padding = new Thickness(0, 0, 0, 10)
            };
            actionList.SelectionChanged += OnActionSelectionChanged;
            BuildActionListItems();
            RebuildVisibleActions();
            dock.Children.Add(actionList);

            return rail;
        }

        Button MakeFilterPill(string label, string mode) {
            var btn = new Button {
                Content = label,
                Style = Theme.StyleOf("PillButtonStyle"),
                Padding = new Thickness(10, 3, 10, 3),
                Margin = new Thickness(0, 0, 5, 0),
                FontSize = 11.5
            };
            btn.Click += delegate {
                if (filterMode == mode) return;
                filterMode = mode;
                SyncFilterButtons();
                RebuildVisibleActions();
            };
            return btn;
        }

        void SyncFilterButtons() {
            ApplyFilterButtonState(filterAllBtn, filterMode == "all");
            ApplyFilterButtonState(filterPresentBtn, filterMode == "present");
            ApplyFilterButtonState(filterMissingBtn, filterMode == "missing");
        }

        static void ApplyFilterButtonState(Button btn, bool active) {
            if (btn == null) return;
            btn.Background = active ? Theme.AccentSoft : Theme.Surface;
            btn.BorderBrush = active ? Theme.AccentSoftBorder : Theme.Border;
            btn.Foreground = active ? Theme.AccentInk : Theme.Muted;
            btn.FontWeight = active ? FontWeights.SemiBold : FontWeights.Normal;
        }

        void BuildActionListItems() {
            for (int i = 0; i < allActions.Count; i++) {
                ActionEntry entry = allActions[i];
                var row = new Grid();
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

                var titleBlock = new TextBlock {
                    Text = entry.Title,
                    FontSize = 12.5,
                    TextTrimming = TextTrimming.CharacterEllipsis,
                    VerticalAlignment = VerticalAlignment.Center
                };
                Grid.SetColumn(titleBlock, 0);
                row.Children.Add(titleBlock);

                var badgeText = new TextBlock {
                    Text = "缺失",
                    FontSize = 10.5,
                    VerticalAlignment = VerticalAlignment.Center
                };
                var badgeBorder = new Border {
                    CornerRadius = new CornerRadius(7),
                    BorderThickness = new Thickness(1),
                    Padding = new Thickness(6, 1, 6, 1),
                    Margin = new Thickness(6, 0, 0, 0),
                    VerticalAlignment = VerticalAlignment.Center,
                    Child = badgeText
                };
                Grid.SetColumn(badgeBorder, 1);
                row.Children.Add(badgeBorder);

                var item = new ListBoxItem {
                    Style = Theme.StyleOf("SidebarListBoxItemStyle"),
                    Padding = new Thickness(8, 6, 8, 6),
                    Margin = new Thickness(8, 1, 8, 1),
                    Content = row,
                    Tag = entry
                };
                entry.Item = item;
                entry.BadgeText = badgeText;
                entry.BadgeBorder = badgeBorder;
            }
        }

        Grid BuildCenterArea() {
            var grid = new Grid {
                Background = Theme.Paper,
                Margin = new Thickness(14, 12, 14, 12)
            };
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star), MinHeight = 404 });

            var header = new DockPanel {
                Margin = new Thickness(2, 0, 2, 10)
            };
            Grid.SetRow(header, 0);

            sourceText = new TextBlock {
                Text = "来源：载入中",
                FontSize = 11.5,
                Foreground = Theme.Muted,
                VerticalAlignment = VerticalAlignment.Center
            };
            sourceBadge = new Border {
                Background = Theme.Surface,
                BorderBrush = Theme.Border,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(9),
                Padding = new Thickness(9, 3, 9, 3),
                VerticalAlignment = VerticalAlignment.Center,
                Child = sourceText
            };
            DockPanel.SetDock(sourceBadge, Dock.Right);
            header.Children.Add(sourceBadge);

            var titleStack = new StackPanel {
                Orientation = Orientation.Horizontal,
                VerticalAlignment = VerticalAlignment.Center
            };
            actionTitleText = new TextBlock {
                Text = "待机",
                FontFamily = Theme.SerifFont,
                FontSize = 16,
                FontWeight = FontWeights.SemiBold,
                Foreground = Theme.Ink,
                VerticalAlignment = VerticalAlignment.Center
            };
            actionFileText = new TextBlock {
                Text = "idle.png · 1 格",
                FontFamily = Theme.MonoFont,
                FontSize = 11.5,
                Foreground = Theme.Muted,
                Margin = new Thickness(10, 2, 0, 0),
                VerticalAlignment = VerticalAlignment.Center
            };
            titleStack.Children.Add(actionTitleText);
            titleStack.Children.Add(actionFileText);
            header.Children.Add(titleStack);
            grid.Children.Add(header);

            preview = new SkinEditorPreview {
                HorizontalAlignment = HorizontalAlignment.Stretch,
                VerticalAlignment = VerticalAlignment.Stretch
            };

            var previewCard = new Border {
                Background = Theme.Surface,
                BorderBrush = Theme.Border,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(12),
                MinWidth = 414,
                MinHeight = 402,
                ClipToBounds = true,
                Child = preview
            };
            Grid.SetRow(previewCard, 1);
            grid.Children.Add(previewCard);

            return grid;
        }

        ScrollViewer BuildRightPanel() {
            var stack = new StackPanel {
                Margin = new Thickness(11, 12, 11, 14)
            };

            var metaCard = new Border {
                Background = Theme.Surface,
                BorderBrush = Theme.Border,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(11),
                Padding = new Thickness(12, 10, 12, 12)
            };
            var metaStack = new StackPanel();

            var metaHeader = new DockPanel { Margin = new Thickness(0, 0, 0, 8) };
            baseOutfitBadgeText = new TextBlock {
                Text = "基底 · 原装",
                FontSize = 11,
                Foreground = Theme.AccentInk,
                FontWeight = FontWeights.SemiBold
            };
            baseBadge = new Border {
                Background = Theme.AccentSoft,
                BorderBrush = Theme.AccentSoftBorder,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(8),
                Padding = new Thickness(7, 2, 7, 2),
                VerticalAlignment = VerticalAlignment.Center,
                Child = baseOutfitBadgeText
            };
            DockPanel.SetDock(baseBadge, Dock.Right);
            metaHeader.Children.Add(baseBadge);
            metaCardTitleText = new TextBlock {
                Text = "皮肤属性",
                FontFamily = Theme.SerifFont,
                FontSize = 14,
                FontWeight = FontWeights.SemiBold,
                Foreground = Theme.Ink,
                VerticalAlignment = VerticalAlignment.Center
            };
            metaHeader.Children.Add(metaCardTitleText);
            metaStack.Children.Add(metaHeader);

            roleIdentityText = new TextBlock {
                FontFamily = Theme.MonoFont,
                FontSize = 11,
                Foreground = Theme.Muted,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 0, 0, 6),
                Visibility = Visibility.Collapsed
            };
            metaStack.Children.Add(roleIdentityText);

            roleMainMissingText = new TextBlock {
                FontSize = 11,
                Foreground = Theme.Danger,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 0, 0, 8),
                Visibility = Visibility.Collapsed
            };
            metaStack.Children.Add(roleMainMissingText);

            nameFieldLabel = MakeFieldLabel("皮肤名称");
            metaStack.Children.Add(nameFieldLabel);
            nameBox = new TextBox {
                FontSize = 12.5,
                Padding = new Thickness(8, 5, 8, 5),
                Margin = new Thickness(0, 0, 0, 8),
                ToolTip = "皮肤包或角色显示名称"
            };
            nameBox.TextChanged += OnMetadataTextChanged;
            metaStack.Children.Add(nameBox);

            metaStack.Children.Add(MakeFieldLabel("作者（可选）"));
            authorBox = new TextBox {
                FontSize = 12.5,
                Padding = new Thickness(8, 5, 8, 5),
                Margin = new Thickness(0, 0, 0, 8),
                ToolTip = "作者署名"
            };
            authorBox.TextChanged += OnMetadataTextChanged;
            metaStack.Children.Add(authorBox);

            versionFieldLabel = MakeFieldLabel("版本号");
            versionFieldLabel.Visibility = Visibility.Collapsed;
            metaStack.Children.Add(versionFieldLabel);
            versionBox = new TextBox {
                FontSize = 12.5,
                Padding = new Thickness(8, 5, 8, 5),
                Margin = new Thickness(0, 0, 0, 8),
                ToolTip = "角色包版本号，例如 1.0",
                Visibility = Visibility.Collapsed
            };
            versionBox.TextChanged += OnMetadataTextChanged;
            metaStack.Children.Add(versionBox);

            fallbackFieldLabel = MakeFieldLabel("缺失动作回退");
            metaStack.Children.Add(fallbackFieldLabel);
            fallbackBox = new ComboBox {
                FontSize = 12.5,
                Padding = new Thickness(8, 5, 8, 5),
                ToolTip = "未提供动作图像时的运行时回退方式"
            };
            fallbackBox.Items.Add(new ComboBoxItem { Content = "回退待机图 (idle)", Tag = "idle" });
            fallbackBox.Items.Add(new ComboBoxItem { Content = "回退基底动作 (base)", Tag = "base" });
            fallbackBox.SelectedIndex = 0;
            fallbackBox.SelectionChanged += OnFallbackChanged;
            metaStack.Children.Add(fallbackBox);

            roleFallbackLock = new Border {
                Background = Theme.Paper,
                BorderBrush = Theme.Border,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(7),
                Padding = new Thickness(8, 6, 8, 6),
                Visibility = Visibility.Collapsed,
                Child = new TextBlock {
                    Text = "独立角色强制仅回退自身待机图，禁用内置原图回退。",
                    FontSize = 11,
                    Foreground = Theme.Muted,
                    TextWrapping = TextWrapping.Wrap
                }
            };
            metaStack.Children.Add(roleFallbackLock);

            metaCard.Child = metaStack;
            stack.Children.Add(metaCard);

            roleSectionCard = BuildRoleSectionCard();
            stack.Children.Add(roleSectionCard);

            tools = new SkinEditorTools(preview, OnToolsChanged, OnToolsBusy) {
                Margin = new Thickness(0, 10, 0, 0),
                HorizontalAlignment = HorizontalAlignment.Stretch
            };
            stack.Children.Add(tools);

            rightScroll = new ScrollViewer {
                Content = stack,
                Background = Theme.Paper,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled
            };
            return rightScroll;
        }

        static TextBlock MakeFieldLabel(string text) {
            return new TextBlock {
                Text = text,
                FontSize = 11.5,
                Foreground = Theme.Muted,
                Margin = new Thickness(0, 0, 0, 4)
            };
        }

        Border BuildBottomBar() {
            var bar = new Border {
                Height = 50,
                Background = Theme.Paper,
                BorderBrush = Theme.Border,
                BorderThickness = new Thickness(0, 1, 0, 0),
                Padding = new Thickness(14, 0, 14, 0)
            };

            var dock = new DockPanel { VerticalAlignment = VerticalAlignment.Center };
            bar.Child = dock;

            footerActions = new StackPanel {
                Orientation = Orientation.Horizontal,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(12, 0, 0, 0)
            };

            saveBtn = Theme.ActionBtn("另存皮肤", "copy", delegate { SaveCopyAsync(false); }, false);
            saveBtn.Padding = new Thickness(12, 6, 12, 6);
            saveBtn.Margin = new Thickness(0, 0, 8, 0);
            saveBtn.ToolTip = "在 Skins 目录另存为新皮肤包（不覆盖原皮肤）";

            applyBtn = Theme.ActionBtn("另存并应用", "check", delegate { SaveCopyAsync(true); }, true);
            applyBtn.Padding = new Thickness(14, 6, 14, 6);
            applyBtn.ToolTip = "另存为新皮肤包并立即让小丝侑换上";

            footerActions.Children.Add(saveBtn);
            footerActions.Children.Add(applyBtn);
            DockPanel.SetDock(footerActions, Dock.Right);
            dock.Children.Add(footerActions);

            var statusRow = new StackPanel {
                Orientation = Orientation.Horizontal,
                VerticalAlignment = VerticalAlignment.Center
            };
            statusDot = new Ellipse {
                Width = 7,
                Height = 7,
                Fill = Theme.Muted,
                Margin = new Thickness(0, 0, 8, 0),
                VerticalAlignment = VerticalAlignment.Center
            };
            statusText = new TextBlock {
                Text = "准备就绪",
                FontSize = 12.5,
                Foreground = Theme.Muted,
                TextTrimming = TextTrimming.CharacterEllipsis,
                VerticalAlignment = VerticalAlignment.Center
            };
            statusRow.Children.Add(statusDot);
            statusRow.Children.Add(statusText);
            dock.Children.Add(statusRow);

            return bar;
        }

        void OnWorkspaceSizeChanged(object sender, SizeChangedEventArgs e) {
            const double scrollBarSize = 8;
            bool needV = e.NewSize.Height < WorkspaceMinHeight;
            double availW = e.NewSize.Width - (needV ? scrollBarSize : 0);
            bool needH = availW < WorkspaceMinWidth;
            double availH = e.NewSize.Height - (needH ? scrollBarSize : 0);
            if (!needV && availH < WorkspaceMinHeight) needV = true;

            workspaceScroll.HorizontalScrollBarVisibility = needH ? ScrollBarVisibility.Auto : ScrollBarVisibility.Disabled;
            workspaceScroll.VerticalScrollBarVisibility = needV ? ScrollBarVisibility.Auto : ScrollBarVisibility.Disabled;
            workspaceGrid.Width = needH ? WorkspaceMinWidth : Double.NaN;
            workspaceGrid.Height = needV ? WorkspaceMinHeight : Double.NaN;
        }

        void OnThemeChanged() {
            if (!Dispatcher.CheckAccess()) {
                Dispatcher.BeginInvoke(new Action(OnThemeChanged));
                return;
            }
            if (leftRail != null) leftRail.Background = Theme.SidebarGradient();
            SyncFilterButtons();
            RefreshActionStatuses();
            UpdateActionHeader();
        }

        void UpdateMaximizeTip() {
            if (maxBtn != null)
                maxBtn.ToolTip = WindowState == WindowState.Maximized ? "还原" : "最大化";
        }

        void OnLoaded(object sender, RoutedEventArgs e) {
            if (initialLoadStarted) return;
            initialLoadStarted = true;
            LoadInitialDocumentAsync();
        }

        async void LoadInitialDocumentAsync() {
            SetWindowBusy(true, "正在载入皮肤…");
            SkinEditorDocument loaded = null;
            string notice = null;
            bool isError = false;
            try {
                if (!String.IsNullOrWhiteSpace(initialFolder) && Directory.Exists(initialFolder)) {
                    string openError = null;
                    try {
                        string folder = initialFolder;
                        loaded = await Task.Run<SkinEditorDocument>(delegate { return SkinEditorDocument.Open(folder); });
                        notice = loaded.IsRole
                            ? "已载入独立角色包。缺失动作仅回退自身待机图，可在右侧编辑人设与自定义动作。"
                            : "已载入当前外置皮肤。点击预览取色，右侧可改色。";
                    } catch (Exception ex) {
                        openError = FormatError(ex);
                    }
                    if (loaded == null) {
                        string baseKey = initialBaseOutfit;
                        loaded = await Task.Run<SkinEditorDocument>(delegate { return SkinEditorDocument.Create(baseKey); });
                        isError = true;
                        notice = "当前外置皮肤载入失败（" + openError + "），已改载内置基底模板。";
                    }
                } else {
                    string baseKey = initialBaseOutfit;
                    loaded = await Task.Run<SkinEditorDocument>(delegate { return SkinEditorDocument.Create(baseKey); });
                    notice = "已按当前服装「" + BaseOutfitLabel(baseKey) + "」载入编辑模板。点击预览取色，右侧可改色。";
                }
            } catch (Exception ex) {
                if (!Dispatcher.HasShutdownStarted && !Dispatcher.HasShutdownFinished) {
                    string msg = FormatError(ex);
                    SetWindowBusy(false, null);
                    SetStatus("初始化皮肤失败：" + msg, true);
                    Ui.Alert(this, "打开皮肤编辑器失败", msg);
                }
                return;
            }

            if (Dispatcher.HasShutdownStarted || Dispatcher.HasShutdownFinished) return;
            SetWindowBusy(false, null);
            AttachDocument(loaded, notice, isError);
        }

        void AttachDocument(SkinEditorDocument next, string statusMessage, bool isError) {
            preview.Pause();
            doc = next;

            filterMode = "all";
            SyncFilterButtons();
            if (!String.IsNullOrEmpty(searchBox.Text)) searchBox.Text = "";

            selectedEntry = allActions[0];
            SyncMetadataControls();
            RefreshActionStatuses();
            RebuildVisibleActions();
            RefreshCustomActionsRail();
            UpdateFooterButtons();

            suppressSelectionChange = true;
            actionList.SelectedItem = selectedEntry.Item;
            actionList.ScrollIntoView(selectedEntry.Item);
            suppressSelectionChange = false;

            UpdateDocumentHeader();
            UpdateActionHeader();
            RenderSelectedAction(false);
            tools.Bind(doc, selectedEntry.Clip);
            if (rightScroll != null) rightScroll.ScrollToTop();
            SetStatus(statusMessage, isError);
        }

        void SyncMetadataControls() {
            suppressMetaSync = true;
            if (doc != null) {
                nameBox.Text = doc.Name ?? "";
                authorBox.Text = doc.Author ?? "";
                versionBox.Text = doc.IsRole ? (doc.Version ?? "1.0") : "";
                baseOutfitBadgeText.Text = "基底 · " + BaseOutfitLabel(doc.BaseOutfit);
                SelectFallbackValue(doc.IsRole ? "idle" : doc.Fallback);
            } else {
                nameBox.Text = "";
                authorBox.Text = "";
                versionBox.Text = "";
                baseOutfitBadgeText.Text = "基底 · 原装";
                SelectFallbackValue("idle");
            }
            SyncRoleMetaControls();
            suppressMetaSync = false;
        }

        void SelectFallbackValue(string value) {
            string target = String.Equals(value, "base", StringComparison.OrdinalIgnoreCase) ? "base" : "idle";
            for (int i = 0; i < fallbackBox.Items.Count; i++) {
                var item = fallbackBox.Items[i] as ComboBoxItem;
                if (item != null && String.Equals(item.Tag as string, target, StringComparison.OrdinalIgnoreCase)) {
                    fallbackBox.SelectedIndex = i;
                    return;
                }
            }
            fallbackBox.SelectedIndex = 0;
        }

        void OnMetadataTextChanged(object sender, TextChangedEventArgs e) {
            if (suppressMetaSync || doc == null) return;
            if (sender == nameBox) doc.Name = nameBox.Text;
            else if (sender == authorBox) doc.Author = authorBox.Text;
            else if (sender == versionBox && doc.IsRole) doc.Version = versionBox.Text;
            UpdateDocumentHeader();
        }

        void OnFallbackChanged(object sender, SelectionChangedEventArgs e) {
            if (suppressMetaSync || doc == null || doc.IsRole) return;
            var item = fallbackBox.SelectedItem as ComboBoxItem;
            string next = item != null ? (item.Tag as string) : "idle";
            if (String.IsNullOrEmpty(next) || String.Equals(doc.Fallback, next, StringComparison.OrdinalIgnoreCase)) return;

            doc.Fallback = next;
            RefreshActionStatuses();
            UpdateDocumentHeader();
            UpdateActionHeader();
            if (selectedEntry != null && !selectedEntry.IsIdle && !doc.Has(selectedEntry.Clip))
                RenderSelectedAction(true);
            SetStatus(next == "base" ? "缺失动作将回退至基底动作。" : "缺失动作将回退至待机图。", false);
        }

        void OnActionSelectionChanged(object sender, SelectionChangedEventArgs e) {
            if (suppressSelectionChange || doc == null) return;
            var item = actionList.SelectedItem as ListBoxItem;
            if (item == null) return;
            var entry = item.Tag as ActionEntry;
            if (entry == null || entry == selectedEntry) return;

            selectedEntry = entry;
            UpdateActionHeader();
            RenderSelectedAction(false);
            tools.Bind(doc, selectedEntry.Clip);
        }

        // 原地更新动作状态徽标与提示，避免重置列表项造成选中跳动或滚动复位。
        void RefreshActionStatuses() {
            int presentCount = 0;
            for (int i = 0; i < allActions.Count; i++) {
                ActionEntry entry = allActions[i];
                bool has = doc != null && doc.Has(entry.Clip);
                if (has) presentCount++;

                if (has) {
                    entry.BadgeText.Text = entry.IsIdle ? "待机" : (entry.TotalFrames + "帧");
                    entry.BadgeText.Foreground = Theme.AccentInk;
                    entry.BadgeBorder.Background = Theme.AccentSoft;
                    entry.BadgeBorder.BorderBrush = Theme.AccentSoftBorder;
                } else if (entry.IsIdle) {
                    entry.BadgeText.Text = "缺失";
                    entry.BadgeText.Foreground = Theme.Danger;
                    entry.BadgeBorder.Background = Theme.DangerSoft;
                    entry.BadgeBorder.BorderBrush = Theme.Danger;
                } else {
                    entry.BadgeText.Text = "缺失";
                    entry.BadgeText.Foreground = Theme.Muted;
                    entry.BadgeBorder.Background = Theme.Paper;
                    entry.BadgeBorder.BorderBrush = Theme.Border;
                }

                string sourceHint;
                if (has) sourceHint = "已包含自定义图像";
                else if (entry.IsIdle) sourceHint = "缺少必需的 idle.png";
                else if (doc != null && doc.IsRole) sourceHint = "未提供，仅回退自身待机图（不回退小丝侑原图）";
                else sourceHint = (doc != null && doc.Fallback == "base")
                    ? ("未提供，回退至基底「" + BaseOutfitLabel(doc.BaseOutfit) + "」")
                    : "未提供，回退至待机图";

                entry.Item.ToolTip = entry.Title + " (" + entry.FileName + " · " + entry.TotalFrames + " 格)\n" + sourceHint;
            }
            coverageText.Text = presentCount + " / " + allActions.Count;
        }

        void RebuildVisibleActions() {
            if (actionList == null) return;
            string keyword = searchBox != null ? (searchBox.Text ?? "").Trim() : "";

            var desired = new List<ActionEntry>();
            bool selectedVisible = false;
            for (int i = 0; i < allActions.Count; i++) {
                ActionEntry entry = allActions[i];
                bool has = doc != null && doc.Has(entry.Clip);
                if (filterMode == "present" && !has) continue;
                if (filterMode == "missing" && has) continue;
                if (keyword.Length > 0
                    && entry.Title.IndexOf(keyword, StringComparison.OrdinalIgnoreCase) < 0
                    && entry.FileName.IndexOf(keyword, StringComparison.OrdinalIgnoreCase) < 0)
                    continue;
                desired.Add(entry);
                if (entry == selectedEntry) selectedVisible = true;
            }

            bool sameItems = actionList.Items.Count == desired.Count;
            if (sameItems) {
                for (int i = 0; i < desired.Count; i++) {
                    if (!Object.ReferenceEquals(actionList.Items[i], desired[i].Item)) {
                        sameItems = false;
                        break;
                    }
                }
            }

            ListBoxItem targetSelected = selectedVisible ? selectedEntry.Item : null;
            suppressSelectionChange = true;
            if (!sameItems) {
                actionList.Items.Clear();
                for (int i = 0; i < desired.Count; i++)
                    actionList.Items.Add(desired[i].Item);
            }
            if (!Object.ReferenceEquals(actionList.SelectedItem, targetSelected))
                actionList.SelectedItem = targetSelected;
            suppressSelectionChange = false;
        }

        void UpdateDocumentHeader() {
            if (doc == null) {
                titleSkinText.Text = "未载入";
                dirtyBadge.Visibility = Visibility.Collapsed;
                Title = "小丝侑 · 皮肤编辑器";
                return;
            }
            string displayName = String.IsNullOrWhiteSpace(doc.Name) ? "未命名皮肤" : doc.Name.Trim();
            titleSkinText.Text = displayName;
            dirtyBadge.Visibility = doc.IsDirty ? Visibility.Visible : Visibility.Collapsed;
            Title = (doc.IsDirty ? "* " : "") + displayName + " — 小丝侑 · 皮肤编辑器";
        }

        void UpdateActionHeader() {
            if (selectedEntry == null) return;
            actionTitleText.Text = selectedEntry.Title;
            actionFileText.Text = selectedEntry.FileName + " · " + selectedEntry.TotalFrames + " 格";

            if (doc == null) {
                sourceText.Text = "来源：未载入";
                sourceText.Foreground = Theme.Muted;
                sourceBadge.Background = Theme.Surface;
                sourceBadge.BorderBrush = Theme.Border;
                return;
            }

            bool has = doc.Has(selectedEntry.Clip);
            if (selectedEntry.IsIdle) {
                if (has) {
                    sourceText.Text = "来源：自定义待机图 (192×208)";
                    sourceText.Foreground = Theme.AccentInk;
                    sourceBadge.Background = Theme.AccentSoft;
                    sourceBadge.BorderBrush = Theme.AccentSoftBorder;
                } else {
                    sourceText.Text = "来源：待机图缺失";
                    sourceText.Foreground = Theme.Danger;
                    sourceBadge.Background = Theme.DangerSoft;
                    sourceBadge.BorderBrush = Theme.Danger;
                }
                return;
            }

            if (has) {
                BitmapSource sheet = doc.GetSheet(selectedEntry.Clip);
                if (sheet != null && sheet.PixelWidth == SkinPack.CellWidth && sheet.PixelHeight == SkinPack.CellHeight)
                    sourceText.Text = "来源：本包单帧 (192×208)";
                else if (sheet != null)
                    sourceText.Text = "来源：本包图集 (" + sheet.PixelWidth + "×" + sheet.PixelHeight + ")";
                else
                    sourceText.Text = "来源：本包图像";
                sourceText.Foreground = Theme.AccentInk;
                sourceBadge.Background = Theme.AccentSoft;
                sourceBadge.BorderBrush = Theme.AccentSoftBorder;
            } else {
                sourceText.Text = doc.IsRole
                    ? "来源：缺失 · 仅回退自身待机图"
                    : (doc.Fallback == "base"
                        ? ("来源：缺失 · 回退基底「" + BaseOutfitLabel(doc.BaseOutfit) + "」")
                        : "来源：缺失 · 回退待机图");
                sourceText.Foreground = Theme.Muted;
                sourceBadge.Background = Theme.Surface;
                sourceBadge.BorderBrush = Theme.Border;
            }
        }

        void RenderSelectedAction(bool keepFrame) {
            if (doc == null || selectedEntry == null) return;
            // 独立角色缺少标准动作时强制仅用自身待机图预览，禁止回退小丝侑原图。
            BitmapSource sheet = (doc.IsRole && !selectedEntry.IsIdle && !doc.Has(selectedEntry.Clip))
                ? doc.GetSheet(null)
                : doc.GetSheet(selectedEntry.Clip);
            preview.ShowSheet(sheet, selectedEntry.Clip, doc.BaseOutfit, keepFrame);
        }

        void OnToolsChanged(string message) {
            if (!Dispatcher.CheckAccess()) {
                Dispatcher.BeginInvoke(new Action<string>(OnToolsChanged), message);
                return;
            }
            if (doc == null) return;
            RefreshActionStatuses();
            if (filterMode != "all") RebuildVisibleActions();
            UpdateDocumentHeader();
            UpdateActionHeader();
            RenderSelectedAction(true);
            SetStatus(String.IsNullOrWhiteSpace(message) ? "已更新当前皮肤。" : message, false);
        }

        void OnToolsBusy(bool busy) {
            if (!Dispatcher.CheckAccess()) {
                Dispatcher.BeginInvoke(new Action<bool>(OnToolsBusy), busy);
                return;
            }
            toolsBusy = busy;
            ApplyBusyUiState();
            if (busy) SetStatus("正在处理图像…", false);
            else if (statusText != null && statusText.Text == "正在处理图像…") SetStatus("准备就绪", false);
        }

        void SetWindowBusy(bool busy, string message) {
            windowBusy = busy;
            ApplyBusyUiState();
            if (!String.IsNullOrEmpty(message)) SetStatus(message, false);
        }

        void ApplyBusyUiState() {
            bool locked = IsBusy;
            if (fileActionsPanel != null) fileActionsPanel.IsEnabled = !locked;
            if (workspaceScroll != null) workspaceScroll.IsEnabled = !locked;
            if (footerActions != null) footerActions.IsEnabled = !locked;
            if (closeBtn != null) closeBtn.IsEnabled = !locked;
            Cursor = locked ? Cursors.Wait : null;
            if (statusDot != null && statusText != null && statusText.Foreground != Theme.Danger) {
                if (locked || (doc != null && doc.IsDirty)) statusDot.Fill = Theme.Accent;
                else statusDot.Fill = Theme.Muted;
            }
        }

        void SetStatus(string message, bool isError) {
            if (statusText == null) return;
            string text = String.IsNullOrWhiteSpace(message) ? "准备就绪" : message;
            statusText.Text = text;
            statusText.ToolTip = text;
            statusText.Foreground = isError ? Theme.Danger : Theme.Muted;
            if (statusDot != null) {
                if (isError) statusDot.Fill = Theme.Danger;
                else if (IsBusy) statusDot.Fill = Theme.Accent;
                else if (doc != null && doc.IsDirty) statusDot.Fill = Theme.Accent;
                else statusDot.Fill = Theme.Muted;
            }
        }

        bool ConfirmDiscardChanges(string title) {
            if (doc == null || !doc.IsDirty) return true;
            return Ui.Confirm(this, title, "当前皮肤有尚未另存的修改，继续将丢失这些更改。确定继续吗？", "放弃修改", true);
        }

        void NewSkin() {
            NewSkinOrRole();
        }

        async void OpenSkin() {
            if (IsBusy) return;
            if (!ConfirmDiscardChanges("打开皮肤")) return;

            var dlg = new OpenFileDialog {
                Title = "打开皮肤包或压缩包 (skin.json / ZIP / SkinKit)",
                Filter = "皮肤包与压缩包 (skin.json; *.zip; *.skinkit)|skin.json;*.zip;*.skinkit|皮肤清单 (skin.json)|skin.json|皮肤压缩包 (*.zip; *.skinkit)|*.zip;*.skinkit|所有文件 (*.*)|*.*",
                CheckFileExists = true,
                Multiselect = false
            };
            if (!String.IsNullOrWhiteSpace(skinRootDir) && Directory.Exists(skinRootDir))
                dlg.InitialDirectory = skinRootDir;

            if (dlg.ShowDialog(this) != true) return;

            string path = dlg.FileName;
            string ext = Path.GetExtension(path) ?? "";
            string fileName = Path.GetFileName(path) ?? "";
            bool isArchive = ext.Equals(".zip", StringComparison.OrdinalIgnoreCase)
                || ext.Equals(".skinkit", StringComparison.OrdinalIgnoreCase);

            string folderToOpen = null;
            if (!isArchive) {
                string dir = Path.GetDirectoryName(path);
                if (fileName.Equals("skin.json", StringComparison.OrdinalIgnoreCase)
                    || (!String.IsNullOrEmpty(dir) && File.Exists(Path.Combine(dir, "skin.json")))) {
                    folderToOpen = dir;
                } else {
                    Ui.Alert(this, "无法识别的文件", "请选择皮肤目录中的 skin.json，或 .zip / .skinkit 皮肤压缩包。");
                    return;
                }
            }

            preview.Pause();
            SetWindowBusy(true, "正在读取皮肤：" + fileName + "…");
            try {
                SkinEditorDocument opened = await Task.Run<SkinEditorDocument>(delegate {
                    if (isArchive) return SkinEditorArchive.Open(path);
                    return SkinEditorDocument.Open(folderToOpen);
                });
                if (Dispatcher.HasShutdownStarted || Dispatcher.HasShutdownFinished) return;
                SetWindowBusy(false, null);
                AttachDocument(opened, "已打开" + (opened.IsRole ? "角色包" : "皮肤") + "「" + (String.IsNullOrWhiteSpace(opened.Name) ? fileName : opened.Name) + "」。", false);
            } catch (Exception ex) {
                if (!Dispatcher.HasShutdownStarted && !Dispatcher.HasShutdownFinished) {
                    string msg = FormatError(ex);
                    SetWindowBusy(false, null);
                    SetStatus("打开皮肤失败：" + msg, true);
                    Ui.Alert(this, "打开皮肤失败", msg);
                }
            }
        }

        async void ExportZip() {
            if (IsBusy || doc == null) return;
            if (!EnsureValidSkinName()) return;

            string defaultDir = !String.IsNullOrWhiteSpace(skinRootDir) && Directory.Exists(skinRootDir)
                ? skinRootDir
                : Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
            string suggested = SuggestUniqueZipName(defaultDir, doc.Name);

            var dlg = new SaveFileDialog {
                Title = "导出皮肤 ZIP 压缩包",
                Filter = "皮肤压缩包 (*.zip)|*.zip",
                DefaultExt = ".zip",
                AddExtension = true,
                OverwritePrompt = false,
                InitialDirectory = defaultDir,
                FileName = suggested
            };
            if (dlg.ShowDialog(this) != true) return;

            string zipPath = dlg.FileName;
            if (File.Exists(zipPath)) {
                Ui.Alert(this, "导出 ZIP 失败", "目标文件已存在，为避免覆盖请更换新的文件名：\n" + zipPath);
                return;
            }

            preview.Pause();
            SetWindowBusy(true, "正在导出 ZIP 压缩包…");
            try {
                SkinEditorDocument current = doc;
                await Task.Run(delegate { SkinEditorArchive.Export(current, zipPath); });
                if (Dispatcher.HasShutdownStarted || Dispatcher.HasShutdownFinished) return;
                SetWindowBusy(false, null);
                SetStatus("已导出压缩包：" + Path.GetFileName(zipPath), false);
            } catch (Exception ex) {
                if (!Dispatcher.HasShutdownStarted && !Dispatcher.HasShutdownFinished) {
                    string msg = FormatError(ex);
                    SetWindowBusy(false, null);
                    SetStatus("导出 ZIP 失败：" + msg, true);
                    Ui.Alert(this, "导出 ZIP 失败", msg);
                }
            }
        }

        static string SuggestUniqueZipName(string dir, string skinName) {
            string raw = String.IsNullOrWhiteSpace(skinName) ? "xiaosiyou-skin" : skinName.Trim();
            char[] invalid = Path.GetInvalidFileNameChars();
            var chars = new char[raw.Length];
            for (int i = 0; i < raw.Length; i++)
                chars[i] = Array.IndexOf(invalid, raw[i]) >= 0 ? '_' : raw[i];
            string clean = new string(chars).Trim().Trim('.');
            if (clean.Length == 0) clean = "xiaosiyou-skin";

            string candidate = clean + ".zip";
            if (String.IsNullOrEmpty(dir) || !File.Exists(Path.Combine(dir, candidate))) return candidate;
            int idx = 2;
            while (File.Exists(Path.Combine(dir, clean + "-" + idx + ".zip"))) idx++;
            return clean + "-" + idx + ".zip";
        }

        bool EnsureValidSkinName() {
            string trimmed = doc != null && doc.Name != null ? doc.Name.Trim() : "";
            if (trimmed.Length == 0) {
                Ui.Alert(this, "请填写皮肤名称", "执行保存或导出前，请先在右侧填写皮肤名称。");
                nameBox.Focus();
                return false;
            }
            if (!String.Equals(doc.Name, trimmed, StringComparison.Ordinal)) {
                doc.Name = trimmed;
                suppressMetaSync = true;
                nameBox.Text = trimmed;
                suppressMetaSync = false;
                UpdateDocumentHeader();
            }
            return true;
        }

        async void SaveCopyAsync(bool applyNow) {
            if (IsBusy || doc == null) return;
            if (doc.IsRole) {
                InstallRoleAsync(applyNow);
                return;
            }
            if (!EnsureValidSkinName()) return;

            preview.Pause();
            SetWindowBusy(true, applyNow ? "正在另存并应用皮肤…" : "正在另存皮肤包…");
            try {
                SkinEditorDocument current = doc;
                string root = skinRootDir;
                SkinPack saved = await Task.Run<SkinPack>(delegate { return current.SaveCopy(root); });
                if (Dispatcher.HasShutdownStarted || Dispatcher.HasShutdownFinished) return;
                SetWindowBusy(false, null);
                UpdateDocumentHeader();
                if (onSaved != null) onSaved(saved, applyNow);
                RenderSelectedAction(true);

                string folderName = saved != null && !String.IsNullOrEmpty(saved.Folder)
                    ? Path.GetFileName(saved.Folder)
                    : "";
                string savedName = saved != null && !String.IsNullOrWhiteSpace(saved.Name) ? saved.Name : doc.Name;
                if (applyNow)
                    SetStatus("已另存为「" + savedName + "」并立即应用。", false);
                else
                    SetStatus("已另存新皮肤「" + savedName + "」" + (folderName.Length > 0 ? "（" + folderName + "）" : "") + "。", false);
            } catch (Exception ex) {
                if (!Dispatcher.HasShutdownStarted && !Dispatcher.HasShutdownFinished) {
                    string msg = FormatError(ex);
                    SetWindowBusy(false, null);
                    SetStatus("另存皮肤失败：" + msg, true);
                    Ui.Alert(this, "另存皮肤失败", msg);
                }
            }
        }

        void OnClosing(object sender, CancelEventArgs e) {
            if (Dispatcher.HasShutdownStarted) return;
            if (IsBusy) {
                e.Cancel = true;
                SetStatus("正在执行后台操作，请稍候再关闭。", false);
                return;
            }
            if (doc != null && doc.IsDirty && WindowState == WindowState.Minimized) {
                WindowState = WindowState.Normal;
                Activate();
            }
            if (!ConfirmDiscardChanges("关闭皮肤编辑器")) {
                e.Cancel = true;
                return;
            }
            preview.Pause();
        }

        void OnClosed(object sender, EventArgs e) {
            Theme.ThemeChanged -= OnThemeChanged;
            if (preview != null) {
                preview.ColorPicked -= OnPreviewColorPicked;
                preview.Pause();
            }
        }

        // 取色后自动滚到右侧底部露出改色工具区。
        void OnPreviewColorPicked(Color color) {
            if (!Dispatcher.CheckAccess()) {
                Dispatcher.BeginInvoke(new Action<Color>(OnPreviewColorPicked), color);
                return;
            }
            if (rightScroll == null) return;
            rightScroll.ScrollToBottom();
            Dispatcher.BeginInvoke(new Action(delegate {
                if (rightScroll != null) rightScroll.ScrollToBottom();
            }), System.Windows.Threading.DispatcherPriority.Loaded);
        }

        // 支持 Ctrl+Z / Ctrl+Y 撤销重做图像修改，不拦截文本框编辑。
        void OnWindowPreviewKeyDown(object sender, KeyEventArgs e) {
            if (Keyboard.Modifiers != ModifierKeys.Control) return;
            if (e.Key != Key.Z && e.Key != Key.Y) return;
            if (Keyboard.FocusedElement is System.Windows.Controls.Primitives.TextBoxBase
                || e.OriginalSource is System.Windows.Controls.Primitives.TextBoxBase
                || Keyboard.FocusedElement is PasswordBox)
                return;
            if (IsBusy || doc == null || tools == null) return;

            if (e.Key == Key.Z) {
                tools.UndoImage();
                e.Handled = true;
            } else if (e.Key == Key.Y) {
                tools.RedoImage();
                e.Handled = true;
            }
        }
    }
}
