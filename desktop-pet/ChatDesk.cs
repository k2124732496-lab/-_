// 对话侧栏与独立窗口共用同一份编辑面板，支持多角色会话区分、圆角无边框外壳与可折叠会话栏。
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;

namespace Xiaosiyou {
    class ChatDesk : Window {
        class RoleBadgeControls {
            public Border Container;
            public Image Avatar;
            public TextBlock Label;
        }

        class DetachedHeader {
            public TextBlock TitleText;
            public RoleBadgeControls RoleBadge;
        }

        readonly Conversations files;
        readonly LocalChat store;
        readonly Action<Conversation, string> animate;
        readonly Dictionary<Conversation, ChatWindow> panels = new Dictionary<Conversation, ChatWindow>();
        readonly Dictionary<Conversation, Window> detached = new Dictionary<Conversation, Window>();
        readonly Dictionary<Conversation, DetachedHeader> detachedHeaders = new Dictionary<Conversation, DetachedHeader>();

        readonly Border sidePanel = new Border();
        readonly ListBox list = new ListBox();
        readonly TextBox searchBox = new TextBox();
        readonly TextBlock searchHint = new TextBlock();
        readonly TextBlock searchEmpty = new TextBlock();
        readonly ContentControl page = new ContentControl();
        readonly TextBlock currentTitle = new TextBlock();
        readonly RoleBadgeControls selectedRoleBadge;
        readonly Button focusChip = new Button();
        readonly TextBlock focusLabel = new TextBlock();
        Action focusStopAction;
        readonly Image brandAvatar;
        readonly TextBlock brandNameText;
        readonly Button addBtn;
        readonly Ellipse presenceHalo;

        Conversation selected;
        bool refreshing;
        bool sidebarCollapsed;
        bool shuttingDown;
        Button pinTopBtn;
        Button readBtn;
        TextBlock readBtnLabel;
        const double SidebarWidth = 218;

        public event Action<Conversation, string> BackgroundReplyReady;
        public event Action<Conversation> ConversationRemoved;
        public event Action<Conversation> ConversationViewed;
        // 仅统计当前活跃角色的会话面板，避免后台其他角色等待回复阻塞当前桌宠。
        public bool IsBusy {
            get {
                string activeId = Conversation.NormalizeCharacterId(CharacterCatalog.ActiveId);
                return panels.Any(pair => pair.Value.IsBusy && String.Equals(Conversation.NormalizeCharacterId(pair.Key.CharacterId), activeId, StringComparison.Ordinal));
            }
        }
        public bool InUse { get { return IsActive || detached.Values.Any(w => w.IsActive); } }

        // 兼容既有仅接收动作名回调的调用方。
        public ChatDesk(LocalChat local, Action<string> play)
            : this(local, play == null ? (Action<Conversation, string>)null : delegate(Conversation c, string signal) { play(signal); }) {
        }

        public ChatDesk(LocalChat local, Action<Conversation, string> play) {
            store = local;
            animate = play;
            files = new Conversations(store);

            Title = "小丝侑 · 对话";
            Width = 820;
            MinWidth = 600;
            Height = Math.Min(720, SystemParameters.WorkArea.Height - 20);
            MinHeight = 460;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            Topmost = store.Ui.ChatTopmost;
            RestoreWindowBounds();

            PreviewKeyDown += delegate(object s, KeyEventArgs e) {
                if (e.Key == Key.F && Keyboard.Modifiers == ModifierKeys.Control) {
                    if (sidebarCollapsed) ToggleSidebar();
                    searchBox.Focus();
                    searchBox.SelectAll();
                    e.Handled = true;
                }
            };

            var shell = Theme.AttachChrome(this, 44, true);
            Content = shell;

            var root = new DockPanel();
            shell.Child = root;

            // 左侧可折叠会话栏
            sidePanel.Width = SidebarWidth;
            sidePanel.Background = Theme.SidebarGradient();
            sidePanel.BorderBrush = Theme.Border;
            sidePanel.BorderThickness = new Thickness(0, 0, 1, 0);
            DockPanel.SetDock(sidePanel, Dock.Left);
            root.Children.Add(sidePanel);

            var sideDock = new DockPanel();
            sidePanel.Child = sideDock;

            var sideTop = new StackPanel { Margin = new Thickness(12, 12, 12, 8) };
            DockPanel.SetDock(sideTop, Dock.Top);
            sideDock.Children.Add(sideTop);

            var brandRow = new StackPanel {
                Orientation = Orientation.Horizontal,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(2, 0, 0, 10)
            };
            var brandBadge = Theme.AvatarBadge(30, ResolveCharacterHead(CharacterCatalog.ActiveId));
            brandAvatar = brandBadge.Child as Image;
            brandRow.Children.Add(brandBadge);

            var wordmarkCol = new StackPanel {
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(9, 0, 6, 0)
            };
            var wordmarkTop = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            brandNameText = new TextBlock {
                Text = ResolveCharacterName(CharacterCatalog.ActiveId),
                FontFamily = Theme.SerifFont,
                FontSize = 16.5,
                FontWeight = FontWeights.SemiBold,
                Foreground = Theme.Ink,
                MaxWidth = 112,
                TextTrimming = TextTrimming.CharacterEllipsis,
                VerticalAlignment = VerticalAlignment.Center
            };
            wordmarkTop.Children.Add(brandNameText);

            var presenceBox = new Grid {
                Width = 14,
                Height = 14,
                Margin = new Thickness(5, 1, 0, 0),
                VerticalAlignment = VerticalAlignment.Center,
                ToolTip = "桌宠在线陪伴中"
            };
            var presenceScale = new ScaleTransform(1, 1);
            presenceHalo = new Ellipse {
                Width = 14,
                Height = 14,
                Fill = Theme.RadialGlow(Theme.Accent.Color, 0.45),
                RenderTransformOrigin = new Point(0.5, 0.5),
                RenderTransform = presenceScale,
                IsHitTestVisible = false
            };
            var presenceDot = new Ellipse {
                Width = 6,
                Height = 6,
                Fill = Theme.Accent,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                IsHitTestVisible = false
            };
            presenceBox.Children.Add(presenceHalo);
            presenceBox.Children.Add(presenceDot);
            AmbientEffects.AttachVisibilityLifecycle(presenceBox, delegate {
                AmbientEffects.PulseOpacity(presenceHalo, 0.35, 1.0, 3.2, 0);
                AmbientEffects.PulseScale(presenceScale, 0.85, 1.35, 3.2, 0);
            }, delegate {
                presenceHalo.BeginAnimation(UIElement.OpacityProperty, null);
                presenceScale.BeginAnimation(ScaleTransform.ScaleXProperty, null);
                presenceScale.BeginAnimation(ScaleTransform.ScaleYProperty, null);
            });
            wordmarkTop.Children.Add(presenceBox);
            wordmarkCol.Children.Add(wordmarkTop);
            wordmarkCol.Children.Add(new TextBlock {
                Text = "Desk Companion",
                FontFamily = Theme.KickerFont,
                FontStyle = FontStyles.Italic,
                FontSize = 10.5,
                Foreground = Theme.Muted,
                Margin = new Thickness(0, -1, 0, 0)
            });
            brandRow.Children.Add(wordmarkCol);

            Theme.ChromeInteractive(brandRow);
            sideTop.Children.Add(brandRow);

            addBtn = Theme.ActionBtn("新建对话", "plus", delegate {
                Select(files.Create("新对话"));
            }, true);
            addBtn.HorizontalAlignment = HorizontalAlignment.Stretch;
            Theme.ChromeInteractive(addBtn);
            sideTop.Children.Add(addBtn);
            SyncActiveBrand();

            var searchWrap = new Border {
                Background = Theme.Surface,
                BorderBrush = Theme.Border,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(8),
                Margin = new Thickness(0, 8, 0, 0),
                Padding = new Thickness(8, 4, 5, 4)
            };
            var searchGrid = new Grid();
            searchGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            searchGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            searchGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var searchIc = Theme.Icon("search", 12, Theme.Muted);
            searchIc.Margin = new Thickness(0, 0, 6, 0);
            Grid.SetColumn(searchIc, 0);
            searchGrid.Children.Add(searchIc);

            var searchHost = new Grid();
            searchHint.Text = "搜索对话…";
            searchHint.FontSize = 12.5 * Theme.UiScale;
            searchHint.Foreground = Theme.Muted;
            searchHint.VerticalAlignment = VerticalAlignment.Center;
            searchHint.IsHitTestVisible = false;
            searchBox.Style = Theme.StyleOf("BorderlessTextBoxStyle");
            searchBox.FontSize = 12.5 * Theme.UiScale;
            searchBox.VerticalAlignment = VerticalAlignment.Center;
            searchHost.Children.Add(searchHint);
            searchHost.Children.Add(searchBox);
            Grid.SetColumn(searchHost, 1);
            searchGrid.Children.Add(searchHost);

            var clearSearch = Theme.IconBtn("close", "清除搜索", delegate {
                searchBox.Clear();
                searchBox.Focus();
            }, false, 20, 10);
            clearSearch.Visibility = Visibility.Collapsed;
            Grid.SetColumn(clearSearch, 2);
            searchGrid.Children.Add(clearSearch);

            searchBox.GotKeyboardFocus += delegate { searchWrap.BorderBrush = Theme.Accent; };
            searchBox.LostKeyboardFocus += delegate { searchWrap.BorderBrush = Theme.Border; };
            searchBox.TextChanged += delegate {
                bool empty = searchBox.Text.Length == 0;
                searchHint.Visibility = empty ? Visibility.Visible : Visibility.Collapsed;
                clearSearch.Visibility = empty ? Visibility.Collapsed : Visibility.Visible;
                PopulateList();
                if (selected != null && panels.ContainsKey(selected)) {
                    panels[selected].ApplySearchQuery((searchBox.Text ?? "").Trim());
                }
            };

            searchWrap.Child = searchGrid;
            Theme.ChromeInteractive(searchWrap);
            sideTop.Children.Add(searchWrap);

            var sideFooter = new StackPanel { Margin = new Thickness(10, 4, 10, 10) };
            DockPanel.SetDock(sideFooter, Dock.Bottom);
            sideDock.Children.Add(sideFooter);

            sideFooter.Children.Add(Theme.ModeChip(delegate {
                store.Ui.ThemeMode = Theme.CycleMode();
                store.SaveUi();
            }));

            var folderContent = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            var folderIc = Theme.Icon("folder", 13, Theme.Muted);
            folderIc.Margin = new Thickness(0, 0, 6, 0);
            folderContent.Children.Add(folderIc);
            folderContent.Children.Add(new TextBlock { Text = "打开对话目录", VerticalAlignment = VerticalAlignment.Center });
            var folderBtn = new Button {
                Content = folderContent,
                Style = Theme.StyleOf("GhostButtonStyle"),
                HorizontalAlignment = HorizontalAlignment.Left,
                Padding = new Thickness(8, 5, 8, 5)
            };
            folderBtn.Click += delegate {
                try { Process.Start("explorer.exe", "\"" + files.Folder + "\""); } catch (Exception) { }
            };
            sideFooter.Children.Add(folderBtn);

            var listArea = new Grid();
            list.Style = Theme.StyleOf("CleanListBoxStyle");
            list.Margin = new Thickness(0, 2, 0, 4);
            list.SelectionChanged += delegate {
                if (refreshing) return;
                var item = list.SelectedItem as ListBoxItem;
                if (item != null && item.Tag is Conversation) {
                    Select((Conversation)item.Tag);
                }
            };
            listArea.Children.Add(list);

            searchEmpty.Text = "没有找到匹配的对话";
            searchEmpty.FontSize = 12.5;
            searchEmpty.Foreground = Theme.Muted;
            searchEmpty.HorizontalAlignment = HorizontalAlignment.Center;
            searchEmpty.Margin = new Thickness(10, 24, 10, 0);
            searchEmpty.Visibility = Visibility.Collapsed;
            searchEmpty.IsHitTestVisible = false;
            listArea.Children.Add(searchEmpty);

            sideDock.Children.Add(listArea);

            // 右侧主工作区：自定义顶栏 + 对话画布
            var mainDock = new DockPanel { Background = Theme.Paper };
            root.Children.Add(mainDock);

            var topBar = new Border {
                Height = 44,
                Background = Theme.Paper,
                BorderBrush = Theme.Border,
                BorderThickness = new Thickness(0, 0, 0, 1),
                Padding = new Thickness(10, 0, 8, 0)
            };
            DockPanel.SetDock(topBar, Dock.Top);
            mainDock.Children.Add(topBar);

            var topRow = new DockPanel { VerticalAlignment = VerticalAlignment.Center };
            topBar.Child = topRow;

            var rightActions = new StackPanel {
                Orientation = Orientation.Horizontal,
                VerticalAlignment = VerticalAlignment.Center
            };
            DockPanel.SetDock(rightActions, Dock.Right);
            topRow.Children.Add(rightActions);

            var focusRow = new StackPanel {
                Orientation = Orientation.Horizontal,
                VerticalAlignment = VerticalAlignment.Center
            };
            var focusIcon = Theme.Icon("clock", 12, Theme.Accent);
            focusIcon.Margin = new Thickness(0, 0, 5, 0);
            focusLabel.FontFamily = Theme.MonoFont;
            focusLabel.FontSize = 11.5;
            focusLabel.FontWeight = FontWeights.Medium;
            focusLabel.Foreground = Theme.Accent;
            focusLabel.VerticalAlignment = VerticalAlignment.Center;
            focusRow.Children.Add(focusIcon);
            focusRow.Children.Add(focusLabel);
            focusChip.Content = focusRow;
            focusChip.Style = Theme.StyleOf("PillButtonStyle");
            focusChip.Padding = new Thickness(9, 4, 9, 4);
            focusChip.Margin = new Thickness(0, 0, 8, 0);
            focusChip.Visibility = Visibility.Collapsed;
            focusChip.ToolTip = "点击结束当前计时和后续循环";
            Theme.ChromeInteractive(focusChip);
            focusChip.Click += delegate {
                if (focusStopAction != null) focusStopAction();
            };
            rightActions.Children.Add(focusChip);

            var readBtn = BuildReadabilityButton(this);
            readBtn.Margin = new Thickness(0, 0, 2, 0);
            Theme.ChromeInteractive(readBtn);
            rightActions.Children.Add(readBtn);

            var guideBtn = Theme.IconBtn("help", "功能使用说明与示例", delegate { Ui.ShowGuide(this); }, false, 28, 13.5);
            guideBtn.Margin = new Thickness(0, 0, 2, 0);
            Theme.ChromeInteractive(guideBtn);
            rightActions.Children.Add(guideBtn);

            pinTopBtn = Theme.IconBtn("pin", "切换聊天窗口置顶（默认不遮挡记事本等程序）", delegate { ToggleTopmost(); }, false, 28, 13);
            pinTopBtn.Margin = new Thickness(0, 0, 2, 0);
            SyncPinButton();
            Theme.ChromeInteractive(pinTopBtn);
            rightActions.Children.Add(pinTopBtn);

            var settingsBtn = BuildSettingsButton(this, delegate { return selected; });
            settingsBtn.Margin = new Thickness(0, 0, 6, 0);
            Theme.ChromeInteractive(settingsBtn);
            rightActions.Children.Add(settingsBtn);

            var minBtn = Theme.IconBtn("minimize", "最小化", delegate { WindowState = WindowState.Minimized; }, false, 30, 12);
            var maxBtn = Theme.IconBtn("maximize", "最大化 / 还原", delegate {
                WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
            }, false, 30, 11);
            var closeBtn = Theme.IconBtn("close", "隐藏窗口（桌宠仍在桌面运行）", delegate { Close(); }, true, 30, 12);
            Theme.ChromeInteractive(minBtn);
            Theme.ChromeInteractive(maxBtn);
            Theme.ChromeInteractive(closeBtn);
            rightActions.Children.Add(minBtn);
            rightActions.Children.Add(maxBtn);
            rightActions.Children.Add(closeBtn);

            var leftTop = new DockPanel { VerticalAlignment = VerticalAlignment.Center };
            topRow.Children.Add(leftTop);

            var toggleSideBtn = Theme.IconBtn("sidebar", "收起 / 展开对话侧栏", delegate { ToggleSidebar(); }, false, 30, 14);
            Theme.ChromeInteractive(toggleSideBtn);
            DockPanel.SetDock(toggleSideBtn, Dock.Left);
            leftTop.Children.Add(toggleSideBtn);

            selectedRoleBadge = BuildRoleBadge();
            selectedRoleBadge.Container.Margin = new Thickness(8, 0, 0, 0);
            DockPanel.SetDock(selectedRoleBadge.Container, Dock.Left);
            leftTop.Children.Add(selectedRoleBadge.Container);

            currentTitle.FontFamily = Theme.SerifFont;
            currentTitle.FontSize = 15;
            currentTitle.FontWeight = FontWeights.SemiBold;
            currentTitle.Foreground = Theme.Ink;
            currentTitle.TextTrimming = TextTrimming.CharacterEllipsis;
            currentTitle.VerticalAlignment = VerticalAlignment.Center;
            currentTitle.Margin = new Thickness(8, 0, 12, 0);
            leftTop.Children.Add(currentTitle);

            mainDock.Children.Add(page);

            Theme.OutfitChanged += OnOutfitChanged;
            Theme.ThemeChanged += OnThemeChanged;
            files.Changed += Reload;
            if (files.Items.Count == 0) files.Create("新对话");
            Reload();

            if (store.Ui.SidebarCollapsed) {
                sidebarCollapsed = true;
                sidePanel.Visibility = Visibility.Collapsed;
                MinWidth = 380;
            }

            Activated += delegate {
                if (selected != null && !detached.ContainsKey(selected)) {
                    AssistantDesk.ActiveConversationId = selected.Id;
                    if (ConversationViewed != null) ConversationViewed(selected);
                }
            };

            Closing += delegate(object s, System.ComponentModel.CancelEventArgs e) {
                SaveWindowBounds();
                if (!shuttingDown) {
                    e.Cancel = true;
                    Hide();
                }
            };
            Closed += delegate {
                Theme.OutfitChanged -= OnOutfitChanged;
                Theme.ThemeChanged -= OnThemeChanged;
                files.Changed -= Reload;
            };
        }

        public void ShutdownClose() {
            shuttingDown = true;
            foreach (var w in detached.Values.ToArray()) {
                try { w.Close(); } catch (Exception) { }
            }
            SaveWindowBounds();
            Close();
        }

        void ToggleTopmost() {
            bool next = !Topmost;
            Topmost = next;
            store.Ui.ChatTopmost = next;
            store.SaveUi();
            SyncPinButton();
            foreach (var w in detached.Values) w.Topmost = next;
        }

        void SyncPinButton() {
            if (pinTopBtn == null) return;
            pinTopBtn.Background = Topmost ? Theme.AccentSoft : Brushes.Transparent;
            pinTopBtn.Content = Theme.Icon("pin", 13, Topmost ? Theme.AccentInk : Theme.Muted);
            pinTopBtn.ToolTip = Topmost ? "当前已置顶（点击取消置顶）" : "切换聊天窗口置顶（默认不遮挡其他窗口）";
        }

        Button BuildReadabilityButton(Window owner) {
            readBtnLabel = new TextBlock {
                Text = "Aa",
                FontFamily = Theme.SerifFont,
                FontSize = 13,
                FontWeight = FontWeights.SemiBold,
                Foreground = Theme.Ink
            };
            readBtn = new Button {
                Content = readBtnLabel,
                Style = Theme.StyleOf("GhostButtonStyle"),
                Padding = new Thickness(7, 4, 7, 4),
                ToolTip = "调整阅读字号与高对比度"
            };
            var btn = readBtn;
            SyncReadabilityButton();
            var menu = new ContextMenu();
            string[] scaleNames = { "字号 · 标准", "字号 · 大号", "字号 · 特大" };
            var scaleItems = new List<MenuItem>();
            for (int i = 0; i < 3; i++) {
                int level = i;
                var mi = Theme.MenuEntry(scaleNames[i]);
                mi.IsCheckable = true;
                mi.Click += delegate {
                    store.Ui.FontScale = level;
                    store.SaveUi();
                    Theme.ApplyReadability(level, store.Ui.HighContrast);
                };
                scaleItems.Add(mi);
                menu.Items.Add(mi);
            }
            menu.Items.Add(new Separator());
            var contrastItem = Theme.MenuEntry("高对比度模式");
            contrastItem.IsCheckable = true;
            contrastItem.Click += delegate {
                store.Ui.HighContrast = !store.Ui.HighContrast;
                store.SaveUi();
                Theme.ApplyReadability(store.Ui.FontScale, store.Ui.HighContrast);
            };
            menu.Items.Add(contrastItem);
            menu.Opened += delegate {
                for (int i = 0; i < scaleItems.Count; i++) scaleItems[i].IsChecked = Theme.FontScaleLevel == i;
                contrastItem.IsChecked = Theme.HighContrast;
            };
            btn.ContextMenu = menu;
            btn.Click += delegate {
                menu.PlacementTarget = btn;
                menu.Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom;
                menu.IsOpen = true;
            };
            return btn;
        }

        void RestoreWindowBounds() {
            if (!store.Ui.HasDeskBounds) return;
            double w = Math.Max(380, store.Ui.DeskWidth);
            double h = Math.Max(460, store.Ui.DeskHeight);
            double minX = SystemParameters.VirtualScreenLeft - w * 0.5;
            double maxX = SystemParameters.VirtualScreenLeft + SystemParameters.VirtualScreenWidth - 80;
            double minY = SystemParameters.VirtualScreenTop;
            double maxY = SystemParameters.VirtualScreenTop + SystemParameters.VirtualScreenHeight - 60;
            if (store.Ui.DeskLeft >= minX && store.Ui.DeskLeft <= maxX && store.Ui.DeskTop >= minY && store.Ui.DeskTop <= maxY) {
                WindowStartupLocation = WindowStartupLocation.Manual;
                Left = store.Ui.DeskLeft;
                Top = store.Ui.DeskTop;
                Width = w;
                Height = h;
            }
        }

        void SaveWindowBounds() {
            if (WindowState == WindowState.Normal) {
                store.Ui.HasDeskBounds = true;
                store.Ui.DeskLeft = Left;
                store.Ui.DeskTop = Top;
                store.Ui.DeskWidth = Width;
                store.Ui.DeskHeight = Height;
            }
            store.Ui.SidebarCollapsed = sidebarCollapsed;
            store.SaveUi();
        }

        void SyncReadabilityButton() {
            if (readBtn == null || readBtnLabel == null) return;
            if (Theme.FontScaleLevel > 0 || Theme.HighContrast) {
                readBtn.Background = Theme.AccentSoft;
                readBtnLabel.Foreground = Theme.AccentInk;
                readBtnLabel.Text = Theme.FontScaleLevel > 0 ? "Aa+" : "Aa";
                string scaleLabel = Theme.FontScaleLevel == 2 ? "特大字" : (Theme.FontScaleLevel == 1 ? "大号字" : "标准字");
                string mode = Theme.HighContrast ? (scaleLabel + " · 高对比度") : scaleLabel;
                readBtn.ToolTip = "阅读设置：" + mode + "（点击调整）";
            } else {
                readBtn.Background = Brushes.Transparent;
                readBtnLabel.Foreground = Theme.Ink;
                readBtnLabel.Text = "Aa";
                readBtn.ToolTip = "调整阅读字号与高对比度";
            }
        }

        void OnThemeChanged() {
            if (!Dispatcher.CheckAccess()) {
                Dispatcher.BeginInvoke(new Action(OnThemeChanged));
                return;
            }
            sidePanel.Background = Theme.SidebarGradient();
            searchBox.FontSize = 12.5 * Theme.UiScale;
            searchHint.FontSize = 12.5 * Theme.UiScale;
            SyncPinButton();
            SyncReadabilityButton();
            PopulateList();
            UpdateSelectedHeader();
            UpdateAllDetachedHeaders();
        }

        void OnOutfitChanged() {
            if (!Dispatcher.CheckAccess()) {
                Dispatcher.BeginInvoke(new Action(OnOutfitChanged));
                return;
            }
            // 手动切角色或刷新资源包时，仅同步侧栏新建提示与各会话自身角色的展示，不改绑已有对话。
            SyncActiveBrand();
            if (presenceHalo != null) presenceHalo.Fill = Theme.RadialGlow(Theme.Accent.Color, 0.45);
            PopulateList();
            UpdateSelectedHeader();
            UpdateAllDetachedHeaders();
        }

        static string ResolveCharacterName(string id) {
            string normalized = Conversation.NormalizeCharacterId(id);
            string name = CharacterCatalog.Name(normalized);
            if (!String.IsNullOrWhiteSpace(name)) return name;
            return String.Equals(normalized, Conversation.DefaultCharacterId, StringComparison.Ordinal) ? "小丝侑" : normalized;
        }

        static string ResolveCharacterLabel(string id, out bool missing) {
            string normalized = Conversation.NormalizeCharacterId(id);
            missing = !CharacterCatalog.Available(normalized);
            string name = ResolveCharacterName(normalized);
            return missing ? (name + "（未安装）") : name;
        }

        static ImageSource ResolveCharacterHead(string id) {
            string normalized = Conversation.NormalizeCharacterId(id);
            return CharacterCatalog.Head(normalized) ?? Theme.AvatarHead;
        }

        static string FormatDetachedTitle(Conversation c) {
            bool missing;
            return ResolveCharacterLabel(c.CharacterId, out missing) + " · " + c.ToString();
        }

        static RoleBadgeControls BuildRoleBadge() {
            var avatarBox = Theme.AvatarBadge(18, Theme.AvatarHead);
            avatarBox.Margin = new Thickness(0, 0, 5, 0);
            var label = new TextBlock {
                FontSize = 11.5 * Theme.UiScale,
                FontWeight = FontWeights.Medium,
                VerticalAlignment = VerticalAlignment.Center,
                MaxWidth = 110,
                TextTrimming = TextTrimming.CharacterEllipsis
            };
            var row = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            row.Children.Add(avatarBox);
            row.Children.Add(label);
            var container = new Border {
                CornerRadius = new CornerRadius(11),
                BorderThickness = new Thickness(1),
                Padding = new Thickness(4, 2, 8, 2),
                VerticalAlignment = VerticalAlignment.Center,
                Child = row
            };
            return new RoleBadgeControls {
                Container = container,
                Avatar = avatarBox.Child as Image,
                Label = label
            };
        }

        static void ApplyRoleBadge(RoleBadgeControls badge, string characterId) {
            if (badge == null) return;
            string normalized = Conversation.NormalizeCharacterId(characterId);
            bool missing;
            string label = ResolveCharacterLabel(normalized, out missing);
            bool isBuiltIn = String.Equals(normalized, Conversation.DefaultCharacterId, StringComparison.Ordinal);
            if (badge.Avatar != null) badge.Avatar.Source = ResolveCharacterHead(normalized);
            badge.Label.Text = label;
            badge.Label.FontSize = 11.5 * Theme.UiScale;
            if (missing) {
                badge.Container.Background = Theme.DangerSoft;
                badge.Container.BorderBrush = Theme.Danger;
                badge.Label.Foreground = Theme.Danger;
                badge.Container.ToolTip = "该对话绑定的角色包当前未安装（角色 ID：" + normalized + "）";
            } else if (isBuiltIn) {
                badge.Container.Background = Theme.Sidebar;
                badge.Container.BorderBrush = Theme.Border;
                badge.Label.Foreground = Theme.Ink;
                badge.Container.ToolTip = "当前对话角色：" + label;
            } else {
                badge.Container.Background = Theme.AccentSoft;
                badge.Container.BorderBrush = Theme.AccentSoftBorder;
                badge.Label.Foreground = Theme.AccentInk;
                badge.Container.ToolTip = "当前对话角色：" + label + "（" + normalized + "）";
            }
        }

        void SyncActiveBrand() {
            string activeId = Conversation.NormalizeCharacterId(CharacterCatalog.ActiveId);
            string activeName = ResolveCharacterName(activeId);
            if (brandAvatar != null) brandAvatar.Source = ResolveCharacterHead(activeId);
            if (brandNameText != null) brandNameText.Text = activeName;
            if (addBtn != null) addBtn.ToolTip = "以当前角色「" + activeName + "」新建对话";
        }

        void UpdateSelectedHeader() {
            if (selected == null) {
                currentTitle.Text = "新对话";
                if (selectedRoleBadge != null) selectedRoleBadge.Container.Visibility = Visibility.Collapsed;
                Title = ResolveCharacterName(CharacterCatalog.ActiveId) + " · 对话";
                return;
            }
            currentTitle.Text = selected.ToString();
            if (selectedRoleBadge != null) {
                selectedRoleBadge.Container.Visibility = Visibility.Visible;
                ApplyRoleBadge(selectedRoleBadge, selected.CharacterId);
            }
            Title = ResolveCharacterName(selected.CharacterId) + " · 对话";
        }

        void UpdateDetachedHeader(Conversation c) {
            if (c == null) return;
            Window w;
            if (detached.TryGetValue(c, out w)) {
                w.Title = FormatDetachedTitle(c);
            }
            DetachedHeader header;
            if (detachedHeaders.TryGetValue(c, out header)) {
                header.TitleText.Text = c.ToString();
                ApplyRoleBadge(header.RoleBadge, c.CharacterId);
            }
        }

        void UpdateAllDetachedHeaders() {
            foreach (var c in detached.Keys) UpdateDetachedHeader(c);
        }

        void OpenPersonaFile(Window owner, Conversation conv) {
            string roleId = conv != null
                ? Conversation.NormalizeCharacterId(conv.CharacterId)
                : Conversation.NormalizeCharacterId(CharacterCatalog.ActiveId);
            if (String.Equals(roleId, Conversation.DefaultCharacterId, StringComparison.Ordinal)) {
                Process.Start("notepad.exe", "\"" + store.PersonaPath + "\"");
                return;
            }
            if (!Regex.IsMatch(roleId, "^[a-z][a-z0-9_-]{0,47}$")) {
                Ui.Alert(owner, "无法编辑人物设定", "角色标识无效：" + roleId);
                return;
            }
            string dir = System.IO.Path.Combine(store.DataDirectory, "Characters", roleId);
            string path = System.IO.Path.Combine(dir, "Memory.md");
            if (!System.IO.File.Exists(path)) {
                SkinPack main = CharacterCatalog.Main(roleId);
                if (main == null) {
                    Ui.Alert(owner, "无法编辑人物设定", "该角色包当前未安装，且没有已保存的个人人设文件。");
                    return;
                }
                System.IO.Directory.CreateDirectory(dir);
                System.IO.File.WriteAllText(path, main.Persona ?? "", new System.Text.UTF8Encoding(false));
            }
            Process.Start("notepad.exe", "\"" + path + "\"");
        }

        Button BuildSettingsButton(Window owner, Func<Conversation> currentConversation) {
            var sp = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            var ic = Theme.Icon("settings", 13, Theme.Muted);
            ic.Margin = new Thickness(0, 0, 5, 0);
            sp.Children.Add(ic);
            sp.Children.Add(new TextBlock { Text = "设置与记录", FontSize = 12.5, Foreground = Theme.Ink, VerticalAlignment = VerticalAlignment.Center });
            var chev = Theme.Icon("chevron-down", 10, Theme.Muted);
            chev.Margin = new Thickness(4, 1, 0, 0);
            sp.Children.Add(chev);

            var btn = new Button {
                Content = sp,
                Style = Theme.StyleOf("GhostButtonStyle"),
                Padding = new Thickness(9, 5, 8, 5)
            };

            var menu = new ContextMenu();
            AddMenuItem(owner, menu, "API 设置", "settings", delegate {
                Ui.Settings(owner, store);
                foreach (var p in panels.Values) p.Sync();
            });
            AddMenuItem(owner, menu, "专注账本与本周统计", "clock", delegate { FocusLog.Show(owner, store); });
            var personaItem = Theme.MenuEntry("编辑人物设定 · Memory.md", "edit");
            personaItem.Click += delegate {
                try { OpenPersonaFile(owner, currentConversation != null ? currentConversation() : null); }
                catch (Exception ex) { Ui.Alert(owner, "操作失败", ex.Message); }
            };
            menu.Items.Add(personaItem);
            AddMenuItem(owner, menu, "查看或删除长期记忆", "list", delegate {
                Ui.Memories(owner, store);
            });
            AddMenuItem(owner, menu, "功能使用说明与示例", "help", delegate {
                Ui.ShowGuide(owner);
            });
            menu.Items.Add(new Separator());
            var enterToggle = Theme.MenuEntry("按 Enter 直接发送");
            enterToggle.IsCheckable = true;
            enterToggle.IsChecked = store.Ui.EnterToSend;
            enterToggle.Click += delegate {
                store.Ui.EnterToSend = !store.Ui.EnterToSend;
                store.SaveUi();
            };
            menu.Items.Add(enterToggle);
            var summaryToggle = Theme.MenuEntry("长对话自动摘要（本地摘录）");
            summaryToggle.IsCheckable = true;
            summaryToggle.Click += delegate {
                store.Ui.DisableSummary = !summaryToggle.IsChecked;
                store.SaveUi();
            };
            menu.Items.Add(summaryToggle);
            AddMenuItem(owner, menu, "切换日间 / 夜间风格", "sun", delegate {
                store.Ui.ThemeMode = Theme.CycleMode();
                store.SaveUi();
            });
            menu.Items.Add(new Separator());
            AddMenuItem(owner, menu, "打开对话文件夹", "folder", delegate {
                try { Process.Start("explorer.exe", "\"" + files.Folder + "\""); } catch (Exception) { }
            });

            menu.Opened += delegate {
                summaryToggle.IsChecked = !store.Ui.DisableSummary;
                enterToggle.IsChecked = store.Ui.EnterToSend;
                Conversation conv = currentConversation != null ? currentConversation() : null;
                string roleId = conv != null ? conv.CharacterId : CharacterCatalog.ActiveId;
                var row = personaItem.Header as StackPanel;
                var label = row != null ? row.Children.OfType<TextBlock>().FirstOrDefault() : null;
                if (label != null) label.Text = "编辑人物设定 · " + ResolveCharacterName(roleId);
            };

            btn.ContextMenu = menu;
            btn.Click += delegate {
                menu.PlacementTarget = btn;
                menu.Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom;
                menu.IsOpen = true;
            };
            return btn;
        }

        static void AddMenuItem(Window owner, ContextMenu menu, string label, string iconName, Action action) {
            var item = Theme.MenuEntry(label, iconName);
            item.Click += delegate {
                try { action(); } catch (Exception ex) { Ui.Alert(owner, "操作失败", ex.Message); }
            };
            menu.Items.Add(item);
        }

        void ToggleSidebar() {
            sidebarCollapsed = !sidebarCollapsed;
            if (sidebarCollapsed) {
                sidePanel.Visibility = Visibility.Collapsed;
                MinWidth = 380;
                if (WindowState == WindowState.Normal) {
                    Width = Math.Max(420, Width - SidebarWidth);
                }
            } else {
                sidePanel.Visibility = Visibility.Visible;
                MinWidth = 600;
                if (WindowState == WindowState.Normal) {
                    Width = Math.Max(640, Width + SidebarWidth);
                }
            }
            SaveWindowBounds();
        }

        public bool HasConversation(Conversation c) {
            return c != null && files.Items.Contains(c);
        }

        public bool IsDetached(Conversation c) {
            return c != null && detached.ContainsKey(c);
        }

        public void OpenConversation(Conversation c) {
            if (c != null && files.Items.Contains(c)) {
                Select(c);
            }
        }

        public void SetFocusStatus(string label, Action onStop) {
            focusStopAction = onStop;
            if (String.IsNullOrEmpty(label)) {
                focusChip.Visibility = Visibility.Collapsed;
            } else {
                focusLabel.Text = label;
                focusChip.Visibility = Visibility.Visible;
            }
        }

        public void PrefillActiveQuestion(string text) {
            if (selected == null) {
                if (files.Items.Count == 0) files.Create("新对话");
                if (files.Items.Count > 0) Select(files.Items[0]);
            }
            if (selected != null) {
                if (detached.ContainsKey(selected)) {
                    var w = detached[selected];
                    if (w.WindowState == WindowState.Minimized) w.WindowState = WindowState.Normal;
                    w.Show();
                    w.Activate();
                }
                Panel(selected).PrefillQuestion(text);
            }
        }

        void NotifyReplyReady(Conversation c, string reply) {
            bool isViewing;
            if (detached.ContainsKey(c)) {
                var w = detached[c];
                isViewing = w.IsVisible && w.IsActive && w.WindowState != WindowState.Minimized;
            } else {
                isViewing = IsVisible && IsActive && WindowState != WindowState.Minimized && selected == c;
            }
            if (!isViewing && BackgroundReplyReady != null) {
                string preview = Regex.Replace((reply ?? "").Trim(), @"\s+", " ");
                if (preview.Length > 26) preview = preview.Substring(0, 26) + "…";
                BackgroundReplyReady(c, preview);
            }
        }

        ChatWindow Panel(Conversation c) {
            ChatWindow panel;
            if (!panels.TryGetValue(c, out panel)) {
                Conversation bound = c;
                Action<string> playForConv = delegate(string signal) {
                    if (animate != null) animate(bound, signal);
                };
                panel = new ChatWindow(store, playForConv, files, c, NotifyReplyReady);
                panels.Add(c, panel);
            }
            return panel;
        }

        void Reload() {
            foreach (var c in panels.Keys.Where(c => !files.Items.Contains(c)).ToList()) {
                panels[c].Removed();
                if (detached.ContainsKey(c)) detached[c].Close();
                panels.Remove(c);
                if (ConversationRemoved != null) ConversationRemoved(c);
            }
            // 外部删除尚未打开面板的对话文件时，同样清除其内存中的 ADMIN 授权。
            var liveIds = new HashSet<string>(files.Items.Select(x => x.Id), StringComparer.Ordinal);
            foreach (string activeId in AdminSessions.ActiveConversationIds()) {
                if (!liveIds.Contains(activeId)) AssistantDesk.OnConversationDeleted(activeId);
            }
            foreach (var pair in panels) {
                pair.Value.Sync();
                UpdateDetachedHeader(pair.Key);
            }

            if (selected != null && !files.Items.Contains(selected)) {
                string oldPath = selected.FilePath;
                selected = files.Items.FirstOrDefault(x => String.Equals(x.FilePath, oldPath, StringComparison.OrdinalIgnoreCase))
                    ?? files.Items.FirstOrDefault();
            } else if (selected == null) {
                selected = files.Items.FirstOrDefault();
            }

            PopulateList();
            Display();
        }

        void PopulateList() {
            string query = (searchBox.Text ?? "").Trim();
            refreshing = true;
            list.Items.Clear();
            ListBoxItem selectedItem = null;
            int matches = 0;
            foreach (var c in files.Items) {
                if (query.Length > 0) {
                    bool missingRole;
                    bool hitTitle = c.ToString().IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0;
                    bool hitBody = (c.Body ?? "").IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0;
                    bool hitRole = ResolveCharacterLabel(c.CharacterId, out missingRole).IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0;
                    if (!hitTitle && !hitBody && !hitRole) continue;
                }
                matches++;
                var rowItem = BuildSidebarItem(c);
                list.Items.Add(rowItem);
                if (c == selected) selectedItem = rowItem;
            }
            list.SelectedItem = selectedItem;
            refreshing = false;
            searchEmpty.Visibility = (query.Length > 0 && matches == 0) ? Visibility.Visible : Visibility.Collapsed;
        }

        ListBoxItem BuildSidebarItem(Conversation c) {
            bool missingRole;
            string roleLabel = ResolveCharacterLabel(c.CharacterId, out missingRole);
            bool isBuiltIn = String.Equals(Conversation.NormalizeCharacterId(c.CharacterId), Conversation.DefaultCharacterId, StringComparison.Ordinal);

            var item = new ListBoxItem {
                Style = Theme.StyleOf("SidebarListBoxItemStyle"),
                Tag = c,
                ToolTip = c.ToString() + " · " + roleLabel + "（双击独立开窗）"
            };

            var grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            var roleAvatar = Theme.AvatarBadge(24, ResolveCharacterHead(c.CharacterId));
            roleAvatar.VerticalAlignment = VerticalAlignment.Top;
            roleAvatar.Margin = new Thickness(0, 2, 8, 0);
            if (missingRole) {
                roleAvatar.BorderBrush = Theme.Danger;
                roleAvatar.Opacity = 0.65;
            }
            Grid.SetColumn(roleAvatar, 0);
            Grid.SetRow(roleAvatar, 0);
            Grid.SetRowSpan(roleAvatar, 2);
            grid.Children.Add(roleAvatar);

            var titleRow = new DockPanel { VerticalAlignment = VerticalAlignment.Center };
            if (c.Pinned) {
                var pinIc = Theme.Icon("pin", 11, Theme.AccentInk);
                pinIc.Margin = new Thickness(0, 0, 5, 0);
                DockPanel.SetDock(pinIc, Dock.Left);
                titleRow.Children.Add(pinIc);
            }
            var title = new TextBlock {
                Text = c.ToString(),
                TextTrimming = TextTrimming.CharacterEllipsis,
                VerticalAlignment = VerticalAlignment.Center,
                FontSize = 13 * Theme.UiScale
            };
            titleRow.Children.Add(title);
            Grid.SetColumn(titleRow, 1);
            Grid.SetRow(titleRow, 0);
            grid.Children.Add(titleRow);

            var metaRow = new DockPanel {
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 2, 0, 0)
            };
            if (c.Live != null) {
                var liveDot = new Ellipse {
                    Width = 6,
                    Height = 6,
                    Fill = Theme.Accent,
                    VerticalAlignment = VerticalAlignment.Center,
                    Margin = new Thickness(0, 0, 5, 0)
                };
                DockPanel.SetDock(liveDot, Dock.Left);
                metaRow.Children.Add(liveDot);
            }
            var roleTag = new Border {
                CornerRadius = new CornerRadius(4),
                BorderThickness = new Thickness(1),
                Padding = new Thickness(4, 0, 4, 1),
                Margin = new Thickness(0, 0, 5, 0),
                VerticalAlignment = VerticalAlignment.Center,
                Background = missingRole ? Theme.DangerSoft : (isBuiltIn ? Theme.Paper : Theme.AccentSoft),
                BorderBrush = missingRole ? Theme.Danger : (isBuiltIn ? Theme.Border : Theme.AccentSoftBorder),
                Child = new TextBlock {
                    Text = roleLabel,
                    FontSize = 10 * Theme.UiScale,
                    Foreground = missingRole ? Theme.Danger : (isBuiltIn ? (Theme.HighContrast ? Theme.Ink : Theme.Muted) : Theme.AccentInk),
                    MaxWidth = 72,
                    TextTrimming = TextTrimming.CharacterEllipsis,
                    VerticalAlignment = VerticalAlignment.Center
                }
            };
            DockPanel.SetDock(roleTag, Dock.Left);
            metaRow.Children.Add(roleTag);

            int turns = (c.Lines.Count + 1) / 2;
            string metaSummary = FormatRelativeTime(c.UpdatedUtc) + " · " + (turns > 0 ? turns + " 轮" : "新对话");
            metaRow.Children.Add(new TextBlock {
                Text = metaSummary,
                FontSize = 11 * Theme.UiScale,
                Foreground = Theme.HighContrast ? Theme.Ink : Theme.Muted,
                TextTrimming = TextTrimming.CharacterEllipsis,
                VerticalAlignment = VerticalAlignment.Center
            });
            Grid.SetColumn(metaRow, 1);
            Grid.SetRow(metaRow, 1);
            grid.Children.Add(metaRow);

            string curQuery = (searchBox.Text ?? "").Trim();
            if (curQuery.Length > 0) {
                var snippet = BuildSearchSnippet(c.Body, curQuery);
                if (snippet != null) {
                    Grid.SetColumn(snippet, 1);
                    Grid.SetRow(snippet, 2);
                    grid.Children.Add(snippet);
                }
            }

            var hoverActions = new StackPanel {
                Orientation = Orientation.Horizontal,
                VerticalAlignment = VerticalAlignment.Center,
                Visibility = Visibility.Collapsed,
                Margin = new Thickness(4, 0, 0, 0)
            };
            var editBtn = Theme.IconBtn("edit", "重命名", delegate(object s, RoutedEventArgs e) {
                e.Handled = true;
                Rename(c);
            }, false, 22, 11);
            var delBtn = Theme.IconBtn("trash", "删除对话", delegate(object s, RoutedEventArgs e) {
                e.Handled = true;
                Delete(c);
            }, true, 22, 11);
            hoverActions.Children.Add(editBtn);
            hoverActions.Children.Add(delBtn);
            Grid.SetColumn(hoverActions, 2);
            Grid.SetRow(hoverActions, 0);
            Grid.SetRowSpan(hoverActions, 3);
            grid.Children.Add(hoverActions);

            item.MouseEnter += delegate { hoverActions.Visibility = Visibility.Visible; };
            item.MouseLeave += delegate { hoverActions.Visibility = Visibility.Collapsed; };
            item.MouseDoubleClick += delegate(object s, MouseButtonEventArgs e) {
                Detach(c);
                e.Handled = true;
            };

            var menu = new ContextMenu();
            var pop = Theme.MenuEntry("独立窗口打开", "external");
            pop.Click += delegate { Detach(c); };
            var ren = Theme.MenuEntry("重命名", "edit");
            ren.Click += delegate { Rename(c); };
            var del = Theme.MenuEntry("删除对话", "trash", true);
            del.Click += delegate { Delete(c); };
            var pin = Theme.MenuEntry(c.Pinned ? "取消置顶" : "置顶对话", "pin");
            pin.Click += delegate {
                try { files.TogglePin(c); }
                catch (Exception ex) { Ui.Alert(this, "置顶失败", ex.Message); }
            };
            menu.Items.Add(pin);
            menu.Items.Add(pop);
            menu.Items.Add(ren);
            menu.Items.Add(new Separator());
            menu.Items.Add(del);
            item.ContextMenu = menu;

            item.Content = grid;
            return item;
        }

        static TextBlock BuildSearchSnippet(string body, string query) {
            if (String.IsNullOrEmpty(body) || String.IsNullOrEmpty(query)) return null;
            string clean = Regex.Replace(body, @"(?m)^## (你|小丝侑)\r?$", " ");
            clean = Regex.Replace(clean, @"!\[[^\]]*\]\(附件/[^)]+\)", "[图片]");
            clean = Regex.Replace(clean, @"\s+", " ").Trim();
            int idx = clean.IndexOf(query, StringComparison.OrdinalIgnoreCase);
            if (idx < 0) return null;
            int start = Math.Max(0, idx - 12);
            int end = Math.Min(clean.Length, idx + query.Length + 20);
            string pre = (start > 0 ? "…" : "") + clean.Substring(start, idx - start);
            string hit = clean.Substring(idx, query.Length);
            string post = clean.Substring(idx + query.Length, end - (idx + query.Length)) + (end < clean.Length ? "…" : "");

            var tb = new TextBlock {
                FontSize = 11.5 * Theme.UiScale,
                Foreground = Theme.HighContrast ? Theme.Ink : Theme.Muted,
                TextTrimming = TextTrimming.CharacterEllipsis,
                Margin = new Thickness(0, 3, 0, 0)
            };
            if (pre.Length > 0) tb.Inlines.Add(new System.Windows.Documents.Run(pre));
            tb.Inlines.Add(new System.Windows.Documents.Run(hit) {
                Background = Theme.AccentSoft,
                Foreground = Theme.AccentInk,
                FontWeight = FontWeights.SemiBold
            });
            if (post.Length > 0) tb.Inlines.Add(new System.Windows.Documents.Run(post));
            return tb;
        }

        static string FormatRelativeTime(DateTime utc) {
            if (utc == DateTime.MinValue) return "刚才";
            var localTime = utc.ToLocalTime();
            var now = DateTime.Now;
            var span = now - localTime;
            if (span.TotalMinutes < 1) return "刚刚";
            if (span.TotalMinutes < 60) return ((int)span.TotalMinutes) + " 分钟前";
            if (localTime.Date == now.Date) return localTime.ToString("HH:mm");
            if (localTime.Date == now.Date.AddDays(-1)) return "昨天 " + localTime.ToString("HH:mm");
            return localTime.ToString("M/d");
        }

        void Display() {
            UpdateSelectedHeader();
            if (selected == null) {
                page.Content = null;
                return;
            }
            object prev = page.Content;
            FrameworkElement next = detached.ContainsKey(selected)
                ? BuildDetachedPlaceholder(selected)
                : (FrameworkElement)Panel(selected);
            page.Content = next;
            if (next != null && next != prev && IsLoaded) {
                AmbientEffects.AnimateFadeSlideIn(next, 6, 0.17, 0);
            }
        }

        FrameworkElement BuildDetachedPlaceholder(Conversation c) {
            bool missingRole;
            string roleLabel = ResolveCharacterLabel(c.CharacterId, out missingRole);
            var card = new Border {
                Background = Theme.Surface,
                BorderBrush = Theme.Border,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(14),
                Padding = new Thickness(24, 20, 24, 20),
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            };
            var stack = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center };
            stack.Children.Add(new TextBlock {
                Text = "「" + c.ToString() + "」（" + roleLabel + "）正在独立窗口中打开",
                FontSize = 15,
                FontWeight = FontWeights.SemiBold,
                Foreground = Theme.Ink,
                HorizontalAlignment = HorizontalAlignment.Center
            });
            stack.Children.Add(new TextBlock {
                Text = "你可以直接切换到该窗口继续聊天，或将它收回主窗口。",
                FontSize = 13,
                Foreground = Theme.Muted,
                Margin = new Thickness(0, 6, 0, 14),
                HorizontalAlignment = HorizontalAlignment.Center
            });
            var row = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center };
            var focusBtn = Theme.ActionBtn("切换到该窗口", "external", delegate {
                if (detached.ContainsKey(c)) {
                    var w = detached[c];
                    if (w.WindowState == WindowState.Minimized) w.WindowState = WindowState.Normal;
                    if (!w.IsVisible) w.Show();
                    w.Activate();
                }
            }, true);
            focusBtn.Margin = new Thickness(0, 0, 8, 0);
            var dockBtn = Theme.ActionBtn("收回主窗口", null, delegate {
                if (detached.ContainsKey(c)) detached[c].Close();
            }, false);
            row.Children.Add(focusBtn);
            row.Children.Add(dockBtn);
            stack.Children.Add(row);
            card.Child = stack;
            return card;
        }

        void Select(Conversation c) {
            selected = c;
            AssistantDesk.ActiveConversationId = c != null ? c.Id : null;
            refreshing = true;
            foreach (ListBoxItem item in list.Items) {
                if (item.Tag == c) {
                    list.SelectedItem = item;
                    break;
                }
            }
            refreshing = false;
            Display();
            if (c != null) {
                string q = (searchBox.Text ?? "").Trim();
                Panel(c).ApplySearchQuery(q);
            }
            if (c != null && detached.ContainsKey(c)) {
                var w = detached[c];
                if (w.WindowState == WindowState.Minimized) w.WindowState = WindowState.Normal;
                if (!w.IsVisible) w.Show();
                w.Activate();
            } else if (c != null && IsVisible && IsActive && ConversationViewed != null) {
                ConversationViewed(c);
            }
        }

        void Detach(Conversation c) {
            if (detached.ContainsKey(c)) {
                detached[c].Activate();
                return;
            }
            if (selected == c) page.Content = null;

            var w = new Window {
                Title = FormatDetachedTitle(c),
                Width = 560,
                MinWidth = 400,
                Height = Height,
                MinHeight = 440,
                Topmost = store.Ui.ChatTopmost,
                WindowStartupLocation = WindowStartupLocation.CenterScreen
            };
            var shell = Theme.AttachChrome(w, 42, true);
            w.Content = shell;

            var dock = new DockPanel();
            shell.Child = dock;

            var topBar = new Border {
                Height = 42,
                Background = Theme.Paper,
                BorderBrush = Theme.Border,
                BorderThickness = new Thickness(0, 0, 0, 1),
                Padding = new Thickness(14, 0, 8, 0)
            };
            DockPanel.SetDock(topBar, Dock.Top);
            dock.Children.Add(topBar);

            var topRow = new DockPanel { VerticalAlignment = VerticalAlignment.Center };
            topBar.Child = topRow;

            var right = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            DockPanel.SetDock(right, Dock.Right);
            topRow.Children.Add(right);

            var dockBackBtn = new Button {
                Content = "收回主窗口",
                Style = Theme.StyleOf("GhostButtonStyle"),
                FontSize = 12,
                Padding = new Thickness(8, 4, 8, 4),
                Margin = new Thickness(0, 0, 4, 0)
            };
            dockBackBtn.Click += delegate { w.Close(); };
            Theme.ChromeInteractive(dockBackBtn);
            right.Children.Add(dockBackBtn);

            var pinWinBtn = Theme.IconBtn("pin", "切换独立窗口置顶", null, false, 28, 12);
            pinWinBtn.Background = w.Topmost ? Theme.AccentSoft : Brushes.Transparent;
            pinWinBtn.Content = Theme.Icon("pin", 12, w.Topmost ? Theme.AccentInk : Theme.Muted);
            pinWinBtn.Click += delegate {
                w.Topmost = !w.Topmost;
                pinWinBtn.Background = w.Topmost ? Theme.AccentSoft : Brushes.Transparent;
                pinWinBtn.Content = Theme.Icon("pin", 12, w.Topmost ? Theme.AccentInk : Theme.Muted);
            };
            Theme.ChromeInteractive(pinWinBtn);
            right.Children.Add(pinWinBtn);

            var settingsBtn = BuildSettingsButton(w, delegate { return c; });
            settingsBtn.Margin = new Thickness(0, 0, 4, 0);
            Theme.ChromeInteractive(settingsBtn);
            right.Children.Add(settingsBtn);

            var minBtn = Theme.IconBtn("minimize", "最小化", delegate { w.WindowState = WindowState.Minimized; }, false, 28, 12);
            var closeBtn = Theme.IconBtn("close", "关闭并收回主窗口", delegate { w.Close(); }, true, 28, 12);
            Theme.ChromeInteractive(minBtn);
            Theme.ChromeInteractive(closeBtn);
            right.Children.Add(minBtn);
            right.Children.Add(closeBtn);

            var roleBadge = BuildRoleBadge();
            roleBadge.Container.Margin = new Thickness(0, 0, 8, 0);
            ApplyRoleBadge(roleBadge, c.CharacterId);
            DockPanel.SetDock(roleBadge.Container, Dock.Left);
            topRow.Children.Add(roleBadge.Container);

            var titleTb = new TextBlock {
                Text = c.ToString(),
                FontFamily = Theme.SerifFont,
                FontSize = 14.5,
                FontWeight = FontWeights.SemiBold,
                Foreground = Theme.Ink,
                TextTrimming = TextTrimming.CharacterEllipsis,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 10, 0)
            };
            topRow.Children.Add(titleTb);

            var host = new ContentControl { Content = Panel(c) };
            dock.Children.Add(host);

            detached.Add(c, w);
            detachedHeaders.Add(c, new DetachedHeader { TitleText = titleTb, RoleBadge = roleBadge });

            w.Activated += delegate {
                AssistantDesk.ActiveConversationId = c.Id;
                if (ConversationViewed != null) ConversationViewed(c);
            };
            w.Closed += delegate {
                host.Content = null;
                detached.Remove(c);
                detachedHeaders.Remove(c);
                if (files.Items.Contains(c)) Display();
            };
            w.Show();
            Display();
        }

        void Delete(Conversation c) {
            if (c == null) return;
            if (Ui.Confirm(this, "删除对话", "确定将「" + c.ToString() + "」的 Markdown 文件移入回收站吗？", "移入回收站", true)) {
                try {
                    AssistantDesk.OnConversationDeleted(c.Id);
                    files.Delete(c);
                } catch (Exception e) { Ui.Alert(this, "删除失败", e.Message); }
            }
        }

        void Rename(Conversation c) {
            if (c == null) return;
            string next = Ui.Rename(this, c.ToString());
            if (!String.IsNullOrWhiteSpace(next)) {
                try { files.Rename(c, next); } catch (Exception e) { Ui.Alert(this, "重命名失败", e.Message); }
            }
        }
    }
}
