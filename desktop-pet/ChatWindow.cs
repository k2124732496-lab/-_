// 桌宠的本地聊天界面：气泡富文本流、欢迎引导、浮动陪读条与一体化输入舱。
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using System.Windows.Threading;

namespace Xiaosiyou {
    partial class ChatWindow : UserControl {
        static readonly Dictionary<string,string> Shortcuts = new Dictionary<string,string> {
            { "/总结当前窗口", "请总结当前窗口的主要内容，列出关键结论和待办。" },
            { "/解释代码", "请解释这段代码的用途、执行流程和容易出错的地方。" },
            { "/润色", "请保留原意和事实，润色下面的文字，直接给出修改稿。" }
        };
        readonly LocalChat chat;
        readonly Action<string> animate;
        readonly Conversations files;
        readonly Conversation conversation;
        readonly Action<Conversation, string> onReplyReady;

        readonly StackPanel turns = new StackPanel();
        readonly ScrollViewer scroll = new ScrollViewer();
        readonly FrameworkElement scrollDownFloat;
        readonly TextBox input = new TextBox();
        readonly TextBlock placeholder = new TextBlock();
        readonly Border composerCard = new Border();

        readonly Border readingBar = new Border();
        readonly Ellipse readingDot = new Ellipse();
        readonly TextBlock sourceText = new TextBlock();
        readonly CheckBox forceOcr = new CheckBox();
        readonly Button resumeBtn, switchWinBtn, stopWatchBtn;

        readonly Border statusBanner = new Border();
        readonly TextBlock statusText = new TextBlock();
        readonly Button retryBtn;

        readonly Border attachmentBar = new Border();
        readonly StackPanel attachmentRow = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        readonly Border dropOverlay = new Border();
        byte[] attachedImage;
        string attachedImageName;
        string attachedFileText;
        string attachedFileName;

        readonly CheckBox deep = new CheckBox();
        readonly Button watchBtn, visionBtn, gestureBtn, presetBtn, sendBtn;
        readonly TextBlock presetLabel = new TextBlock { VerticalAlignment = VerticalAlignment.Center };
        readonly StackPanel sendContent = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        readonly ContentControl sendIconHost = new ContentControl { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 5, 0) };
        readonly TextBlock sendLabel = new TextBlock { Text = "发送", VerticalAlignment = VerticalAlignment.Center };

        readonly List<Image> headAvatars = new List<Image>();
        readonly List<Image> fullAvatars = new List<Image>();

        Popup gesturePopup;
        DispatcherTimer statusClearTimer;
        DateTime lastAutoEmotion = DateTime.MinValue;
        Ellipse portraitGlow;
        readonly List<Line> renderedLines = new List<Line>();
        bool showingWelcome;
        bool initialLoad;

        Border thinkingCard;
        TextBlock thinkingStage;
        readonly List<Ellipse> thinkingDots = new List<Ellipse>();
        readonly List<TranslateTransform> thinkingDotMoves = new List<TranslateTransform>();

        Border streamCard;
        Border streamReasonBox;
        TextBlock streamReasonHeader;
        TextBlock streamReasonText;
        TextBlock streamBodyText;
        bool streamReasonExpanded;
        readonly StringBuilder streamContentBuf = new StringBuilder();
        readonly StringBuilder streamReasonBuf = new StringBuilder();
        DispatcherTimer streamFlushTimer;
        bool streamDirty;
        Stopwatch thinkWatch;

        Window Host { get { return Window.GetWindow(this); } }
        CancellationTokenSource pending;
        int requestRevision;
        IList<Line> prior;
        string fallback;
        bool removed;
        bool busy;
        bool stoppedByUser, retryPicture;
        string requiredAttachment;
        TargetWindow target { get { return conversation.Live; } set { conversation.Live = value; } }

        public bool IsBusy { get { return busy; } }

        public ChatWindow(LocalChat store, Action<string> play, Conversations library, Conversation item, Action<Conversation, string> replyReady = null) {
            chat = store;
            animate = play;
            files = library;
            conversation = item;
            onReplyReady = replyReady;

            Background = Theme.Paper;
            Foreground = Theme.Ink;
            FontFamily = Theme.UiFont;
            FontSize = 14;

            var layout = new DockPanel();
            // 装饰层垫在对话内容之下：柔光与光晕负责层次，不拦截鼠标。
            var stage = new Grid();
            stage.Children.Add(Theme.Ambient());
            stage.Children.Add(layout);

            dropOverlay.Background = new SolidColorBrush(Color.FromArgb(185, 250, 246, 240));
            dropOverlay.BorderBrush = Theme.Accent;
            dropOverlay.BorderThickness = new Thickness(2);
            dropOverlay.CornerRadius = new CornerRadius(14);
            dropOverlay.Margin = new Thickness(14);
            dropOverlay.Visibility = Visibility.Collapsed;
            dropOverlay.IsHitTestVisible = false;
            dropOverlay.Child = new TextBlock {
                Text = "松开以添加图片或文本附件",
                FontSize = 15,
                FontWeight = FontWeights.SemiBold,
                Foreground = Theme.AccentInk,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            };
            stage.Children.Add(dropOverlay);

            AllowDrop = true;
            DragEnter += OnDragEnterOver;
            DragOver += OnDragEnterOver;
            DragLeave += delegate { dropOverlay.Visibility = Visibility.Collapsed; };
            Drop += OnFileDrop;

            Content = stage;

            // 底部交互区域：浮动陪读条 + 轻提示条 + 一体化圆角输入舱
            var bottomDock = new StackPanel { Margin = new Thickness(18, 4, 18, 14) };
            DockPanel.SetDock(bottomDock, Dock.Bottom);
            layout.Children.Add(bottomDock);

            // 1) 浮动陪读状态条（未开启且无历史窗口时完全折叠）
            readingBar.Background = Theme.Sidebar;
            readingBar.BorderBrush = Theme.Border;
            readingBar.BorderThickness = new Thickness(1);
            readingBar.CornerRadius = new CornerRadius(10);
            readingBar.Padding = new Thickness(10, 6, 8, 6);
            readingBar.Margin = new Thickness(0, 0, 0, 8);
            readingBar.Visibility = Visibility.Collapsed;

            var readingRow = new DockPanel();
            readingBar.Child = readingRow;

            var readingActions = new StackPanel {
                Orientation = Orientation.Horizontal,
                VerticalAlignment = VerticalAlignment.Center
            };
            DockPanel.SetDock(readingActions, Dock.Right);
            readingRow.Children.Add(readingActions);

            forceOcr.Content = "本地 OCR";
            forceOcr.Style = Theme.StyleOf("PillCheckBoxStyle");
            forceOcr.Margin = new Thickness(6, 0, 0, 0);
            forceOcr.Padding = new Thickness(8, 3, 8, 3);
            forceOcr.FontSize = 12;
            forceOcr.IsChecked = item.Ocr;
            forceOcr.Click += delegate { item.Ocr = forceOcr.IsChecked == true; files.Write(item); };
            readingActions.Children.Add(forceOcr);

            resumeBtn = new Button {
                Content = "继续一起看",
                Style = Theme.StyleOf("PrimaryButtonStyle"),
                Padding = new Thickness(10, 4, 10, 4),
                FontSize = 12,
                Margin = new Thickness(6, 0, 0, 0)
            };
            resumeBtn.Click += delegate { ResumeWatching(); };
            readingActions.Children.Add(resumeBtn);

            switchWinBtn = new Button {
                Content = "切换",
                Style = Theme.StyleOf("GhostButtonStyle"),
                Padding = new Thickness(8, 4, 8, 4),
                FontSize = 12,
                Margin = new Thickness(4, 0, 0, 0)
            };
            switchWinBtn.Click += delegate { ChooseTarget(); };
            readingActions.Children.Add(switchWinBtn);

            stopWatchBtn = Theme.IconBtn("close", "停止一起看", delegate { StopWatching(); }, false, 24, 11);
            stopWatchBtn.Margin = new Thickness(2, 0, 0, 0);
            readingActions.Children.Add(stopWatchBtn);

            var readingInfo = new DockPanel { VerticalAlignment = VerticalAlignment.Center };
            readingDot.Width = 7;
            readingDot.Height = 7;
            readingDot.Fill = Theme.Accent;
            readingDot.VerticalAlignment = VerticalAlignment.Center;
            readingDot.Margin = new Thickness(2, 0, 7, 0);
            DockPanel.SetDock(readingDot, Dock.Left);
            readingInfo.Children.Add(readingDot);

            var winIcon = Theme.Icon("window", 13, Theme.Muted);
            winIcon.Margin = new Thickness(0, 0, 6, 0);
            DockPanel.SetDock(winIcon, Dock.Left);
            readingInfo.Children.Add(winIcon);

            sourceText.Foreground = Theme.Ink;
            sourceText.FontSize = 12.5;
            sourceText.TextTrimming = TextTrimming.CharacterEllipsis;
            sourceText.VerticalAlignment = VerticalAlignment.Center;
            readingInfo.Children.Add(sourceText);
            readingRow.Children.Add(readingInfo);

            bottomDock.Children.Add(readingBar);

            // 2) 状态 / 错误轻提示条（无文案时自动收起）
            statusBanner.Background = Theme.Sidebar;
            statusBanner.BorderBrush = Theme.Border;
            statusBanner.BorderThickness = new Thickness(1);
            statusBanner.CornerRadius = new CornerRadius(9);
            statusBanner.Padding = new Thickness(10, 6, 8, 6);
            statusBanner.Margin = new Thickness(0, 0, 0, 8);
            statusBanner.Visibility = Visibility.Collapsed;

            var statusRow = new DockPanel();
            statusBanner.Child = statusRow;

            var retryRow = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            var retryIc = Theme.Icon("refresh", 12, Theme.Ink);
            retryIc.Margin = new Thickness(0, 0, 4, 0);
            retryRow.Children.Add(retryIc);
            retryRow.Children.Add(new TextBlock { Text = "重新回答", VerticalAlignment = VerticalAlignment.Center });
            retryBtn = new Button {
                Content = retryRow,
                Style = Theme.StyleOf("PillButtonStyle"),
                Padding = new Thickness(9, 3, 9, 3),
                FontSize = 12,
                Visibility = Visibility.Collapsed,
                Margin = new Thickness(8, 0, 0, 0)
            };
            retryBtn.Click += async delegate {
                var last = item.Lines.LastOrDefault(l => l.role == "user");
                if (requiredAttachment != null && requiredAttachment != (attachedImageName ?? attachedFileName)) {
                    SetStatus("请重新添加附件再重试：" + requiredAttachment, false);
                    return;
                }
                if (last != null) await Send(retryPicture, last.content);
            };
            DockPanel.SetDock(retryBtn, Dock.Right);
            statusRow.Children.Add(retryBtn);

            statusText.Foreground = Theme.Muted;
            statusText.FontSize = 12.5;
            statusText.TextWrapping = TextWrapping.Wrap;
            statusText.VerticalAlignment = VerticalAlignment.Center;
            statusRow.Children.Add(statusText);

            bottomDock.Children.Add(statusBanner);

            // 2.5) 附件预览条（图片缩略图或文本附件，无附件时折叠）
            attachmentBar.Background = Theme.Sidebar;
            attachmentBar.BorderBrush = Theme.Border;
            attachmentBar.BorderThickness = new Thickness(1);
            attachmentBar.CornerRadius = new CornerRadius(10);
            attachmentBar.Padding = new Thickness(9, 6, 8, 6);
            attachmentBar.Margin = new Thickness(0, 0, 0, 8);
            attachmentBar.Visibility = Visibility.Collapsed;
            var attachDock = new DockPanel();
            var clearAttach = Theme.IconBtn("close", "移除附件", delegate { ClearAttachment(); }, false, 24, 11);
            DockPanel.SetDock(clearAttach, Dock.Right);
            attachDock.Children.Add(clearAttach);
            attachDock.Children.Add(attachmentRow);
            attachmentBar.Child = attachDock;
            bottomDock.Children.Add(attachmentBar);

            // 3) 一体化圆角输入舱
            composerCard.Background = Theme.Surface;
            composerCard.BorderBrush = Theme.Border;
            composerCard.BorderThickness = new Thickness(1);
            composerCard.CornerRadius = new CornerRadius(14);
            composerCard.Padding = new Thickness(12, 10, 10, 8);
            // 阴影不直接挂在输入舱上：特效会让舱内文字失去 ClearType。加入容器时由 Theme.Shadowed 垫到底层。

            var composerStack = new StackPanel();
            var rimLine = new Border {
                Height = 1,
                Background = Theme.TopRimBrush(),
                Margin = new Thickness(4, -9, 4, 8),
                IsHitTestVisible = false
            };
            composerStack.Children.Add(rimLine);
            composerCard.Child = composerStack;

            var inputGrid = new Grid();
            SyncComposerShortcut();
            placeholder.Foreground = Theme.Muted;
            placeholder.FontSize = 14;
            placeholder.IsHitTestVisible = false;
            placeholder.Margin = new Thickness(2, 1, 0, 0);
            inputGrid.Children.Add(placeholder);

            input.Style = Theme.StyleOf("BorderlessTextBoxStyle");
            input.AcceptsReturn = true;
            input.TextWrapping = TextWrapping.Wrap;
            input.MinHeight = 44;
            input.MaxHeight = 132;
            input.FontSize = 14;
            input.FontFamily = Theme.UiFont;
            input.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
            input.TextChanged += delegate {
                placeholder.Visibility = input.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
            };
            input.GotKeyboardFocus += delegate { composerCard.BorderBrush = Theme.Accent; };
            input.LostKeyboardFocus += delegate { composerCard.BorderBrush = Theme.Border; };
            input.PreviewKeyDown += async delegate(object sender, KeyEventArgs e) {
                if (e.Key == Key.V && Keyboard.Modifiers == ModifierKeys.Control && !Clipboard.ContainsText()) {
                    byte[] img = RegionCapture.ClipboardImagePng();
                    if (img != null) {
                        e.Handled = true;
                        AttachImage(img, "剪贴板截图");
                        return;
                    }
                }
                if (e.Key == Key.Enter) {
                    bool sendNow = chat.Ui.EnterToSend
                        ? (Keyboard.Modifiers == ModifierKeys.None)
                        : (Keyboard.Modifiers == ModifierKeys.Control);
                    if (sendNow) {
                        e.Handled = true;
                        if (!busy) await Send(false);
                    }
                }
            };
            inputGrid.Children.Add(input);
            composerStack.Children.Add(inputGrid);

            var toolbar = new DockPanel { Margin = new Thickness(0, 8, 0, 0) };
            composerStack.Children.Add(toolbar);

            sendContent.Children.Add(sendIconHost);
            sendContent.Children.Add(sendLabel);
            sendBtn = new Button {
                Content = sendContent,
                Style = Theme.StyleOf("PrimaryButtonStyle"),
                Padding = new Thickness(13, 6, 13, 6),
                FontSize = 13
            };
            sendBtn.Click += async delegate {
                if (busy) StopGeneration();
                else await Send(false);
            };
            DockPanel.SetDock(sendBtn, Dock.Right);
            toolbar.Children.Add(sendBtn);

            var pills = new WrapPanel { VerticalAlignment = VerticalAlignment.Center };
            deep.Content = PillLabel("sparkle", "深入思考", Theme.Ink);
            deep.Style = Theme.StyleOf("PillCheckBoxStyle");
            deep.Margin = new Thickness(0, 2, 6, 2);
            deep.IsChecked = item.Deep;
            deep.Click += delegate { item.Deep = deep.IsChecked == true; files.Write(item); };
            pills.Children.Add(deep);

            watchBtn = new Button {
                Content = PillLabel("window", "一起看", Theme.Ink),
                Style = Theme.StyleOf("PillButtonStyle"),
                Margin = new Thickness(0, 2, 6, 2),
                ToolTip = "选择一起看的窗口"
            };
            watchBtn.Click += delegate { ChooseTarget(); };
            pills.Children.Add(watchBtn);

            visionBtn = new Button {
                Content = PillLabel("camera", "看图提问", Theme.Ink),
                Style = Theme.StyleOf("PillButtonStyle"),
                Margin = new Thickness(0, 2, 6, 2),
                ToolTip = "框选屏幕区域或截取所选窗口"
            };
            visionBtn.Click += delegate {
                if (busy) return;
                if (target == null) {
                    PickRegionAttachment();
                    return;
                }
                var vmenu = new ContextMenu();
                var cropItem = Theme.MenuEntry("框选屏幕区域", "crop");
                cropItem.Click += delegate { PickRegionAttachment(); };
                var winItem = Theme.MenuEntry("截取陪读窗口并提问", "window");
                winItem.Click += async delegate { if (!busy) await Send(true); };
                vmenu.Items.Add(cropItem);
                vmenu.Items.Add(winItem);
                vmenu.PlacementTarget = visionBtn;
                vmenu.Placement = PlacementMode.Top;
                vmenu.IsOpen = true;
            };
            pills.Children.Add(visionBtn);

            gestureBtn = new Button {
                Content = PillLabel("smile", "动作", Theme.Ink),
                Style = Theme.StyleOf("PillButtonStyle"),
                Margin = new Thickness(0, 2, 6, 2),
                ToolTip = "让小丝侑做表情或动作"
            };
            gestureBtn.Click += delegate { ToggleGesturePopup(); };
            pills.Children.Add(gestureBtn);
            var phrases = new Button { Content="/ 短语", Style=Theme.StyleOf("PillButtonStyle"), Margin=new Thickness(0,2,6,2) };
            var phraseMenu = new ContextMenu { PlacementTarget=phrases, Placement=PlacementMode.Top };
            foreach (var phrase in Shortcuts.Keys) {
                var entry = Theme.MenuEntry(phrase);
                entry.Click += delegate {
                    string text = input.Text;
                    foreach (var prefix in Shortcuts.Keys)
                        if (text.StartsWith(prefix+" ")) { text = text.Substring(prefix.Length+1); break; }
                    input.Text = phrase+" "+text;
                    input.Focus();
                    input.CaretIndex = input.Text.Length;
                };
                phraseMenu.Items.Add(entry);
            }
            phrases.Click += delegate { phraseMenu.IsOpen = true; };
            pills.Children.Add(phrases);
            var assistant = Ui.Button("电脑助手", delegate {
                AssistantDesk.Open(Window.GetWindow(this), chat, conversation, input.Text);
            });
            assistant.Style = Theme.StyleOf("PillButtonStyle");
            assistant.Padding = new Thickness(9, 4, 9, 4);
            assistant.ToolTip = "预览任务并授权，查看任务历史";
            pills.Children.Add(assistant);

            var presetRow = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            var presetChev = Theme.Icon("chevron-down", 10, Theme.Muted);
            presetChev.Margin = new Thickness(4, 1, 0, 0);
            presetRow.Children.Add(presetLabel);
            presetRow.Children.Add(presetChev);
            presetBtn = new Button {
                Content = presetRow,
                Style = Theme.StyleOf("PillButtonStyle"),
                Margin = new Thickness(0, 2, 6, 2),
                ToolTip = "快速切换文字模型预设",
                Visibility = Visibility.Collapsed
            };
            presetBtn.Click += delegate { OpenPresetMenu(); };
            pills.Children.Add(presetBtn);

            toolbar.Children.Add(pills);
            bottomDock.Children.Add(Theme.Shadowed(composerCard, 16, 3, 0.09));

            // 中部对话消息滚动流 + 悬浮「回到底部」圆钮
            turns.Margin = new Thickness(20, 14, 20, 12);
            scroll.Content = turns;
            scroll.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
            scroll.HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled;

            var scrollDownBtn = Theme.IconBtn("arrow-down", "回到底部", delegate { scroll.ScrollToEnd(); }, false, 34, 15);
            scrollDownBtn.Width = 34;
            scrollDownBtn.Height = 34;
            var scrollDownCard = new Border {
                Width = 34,
                Height = 34,
                CornerRadius = new CornerRadius(17),
                Background = Theme.Surface,
                BorderBrush = Theme.Border,
                BorderThickness = new Thickness(1),
                HorizontalAlignment = HorizontalAlignment.Right,
                VerticalAlignment = VerticalAlignment.Bottom,
                Margin = new Thickness(0, 0, 18, 12),
                Child = scrollDownBtn
            };
            scrollDownFloat = Theme.Shadowed(scrollDownCard, 12, 2, 0.14);
            scrollDownFloat.Visibility = Visibility.Collapsed;

            scroll.ScrollChanged += delegate {
                bool atBottom = scroll.ScrollableHeight <= 4 || scroll.VerticalOffset >= scroll.ScrollableHeight - 40;
                bool shouldShow = !atBottom && scroll.ScrollableHeight > 80;
                if (shouldShow && scrollDownFloat.Visibility != Visibility.Visible) {
                    scrollDownFloat.Visibility = Visibility.Visible;
                    AmbientEffects.AnimateFadeSlideIn(scrollDownFloat, 6, 0.15, 0);
                } else if (!shouldShow && scrollDownFloat.Visibility == Visibility.Visible) {
                    scrollDownFloat.Visibility = Visibility.Collapsed;
                }
            };

            var chatArea = new Grid();
            chatArea.Children.Add(scroll);
            chatArea.Children.Add(scrollDownFloat);
            layout.Children.Add(chatArea);

            if (String.IsNullOrEmpty(chat.Settings.Text.ProtectedKey)) {
                SetStatus("右上角「设置与记录 → API 设置」填入 DeepSeek 密钥，即可开始文字聊天。", false);
            }

            Theme.OutfitChanged += OnOutfitChanged;
            chat.UiChanged += OnUiChanged;
            chat.SettingsChanged += OnSettingsChanged;
            SyncPresetButton();
            UpdateSendButton();
            UpdateReadingBar();
            initialLoad = true;
            Sync();
            initialLoad = false;

            Loaded += delegate {
                scroll.ScrollToEnd();
                input.Focus();
            };
        }

        static StackPanel PillLabel(string iconName, string text, Brush color) {
            var sp = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            var ic = Theme.Icon(iconName, 13, color);
            ic.Margin = new Thickness(0, 0, 5, 0);
            sp.Children.Add(ic);
            sp.Children.Add(new TextBlock { Text = text, VerticalAlignment = VerticalAlignment.Center });
            return sp;
        }

        void OnOutfitChanged() {
            if (!Dispatcher.CheckAccess()) {
                Dispatcher.BeginInvoke(new Action(OnOutfitChanged));
                return;
            }
            foreach (var img in headAvatars) img.Source = Theme.AvatarHead;
            foreach (var img in fullAvatars) img.Source = Theme.AvatarFull;
            // 道具名称和点击回应也跟随服装，下次展开时重建。
            if (gesturePopup != null) {
                gesturePopup.IsOpen = false;
                gesturePopup = null;
            }
            if (portraitGlow != null) {
                portraitGlow.Fill = Theme.RadialGlow(Theme.Accent.Color, Theme.IsNight ? 0.30 : 0.24);
            }
        }

        void ToggleGesturePopup() {
            if (gesturePopup == null) gesturePopup = BuildGesturePopup();
            gesturePopup.IsOpen = !gesturePopup.IsOpen;
        }

        Popup BuildGesturePopup() {
            var pop = new Popup {
                PlacementTarget = gestureBtn,
                Placement = PlacementMode.Top,
                VerticalOffset = -6,
                StaysOpen = false,
                AllowsTransparency = true,
                PopupAnimation = PopupAnimation.Fade
            };

            var card = new Border {
                Margin = new Thickness(8),
                Background = Theme.Menu,
                BorderBrush = Theme.MenuBorder,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(12),
                Padding = new Thickness(12, 10, 12, 12),
                Width = 286
            };

            var stack = new StackPanel();
            stack.Children.Add(new TextBlock {
                Text = "情绪表情",
                FontSize = 11.5,
                FontWeight = FontWeights.SemiBold,
                Foreground = Theme.Muted,
                Margin = new Thickness(2, 0, 0, 6)
            });

            var exprGrid = new UniformGrid { Columns = 3 };
            foreach (var g in PetGesture.All.Where(x => x.IsExpression)) {
                exprGrid.Children.Add(GestureTile(g.Name, g.Title, g.Reply));
            }
            stack.Children.Add(exprGrid);

            stack.Children.Add(new TextBlock {
                Text = "日常动作",
                FontSize = 11.5,
                FontWeight = FontWeights.SemiBold,
                Foreground = Theme.Muted,
                Margin = new Thickness(2, 10, 0, 6)
            });

            var actGrid = new UniformGrid { Columns = 3 };
            foreach (var g in PetGesture.All.Where(x => !x.IsExpression)) {
                actGrid.Children.Add(GestureTile(g.Name, g.Title, g.Reply));
            }
            actGrid.Children.Add(GestureTile("jumping", "跳一下", "跳一下！"));
            actGrid.Children.Add(GestureTile("run", "跑一段", "我开跑啦！"));
            stack.Children.Add(actGrid);

            card.Child = stack;
            pop.Child = Theme.Shadowed(card, 16, 4, 0.16);
            return pop;
        }

        Button GestureTile(string actionKey, string title, string replyText) {
            var itemStack = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center };
            var lift = new TranslateTransform();
            var frame = new Border {
                Width = 44,
                Height = 44,
                CornerRadius = new CornerRadius(9),
                Background = Theme.Paper,
                BorderBrush = Theme.Border,
                BorderThickness = new Thickness(1),
                Padding = new Thickness(2),
                HorizontalAlignment = HorizontalAlignment.Center,
                RenderTransform = lift
            };
            var img = new Image { Source = Theme.GestureThumb(actionKey), Stretch = Stretch.Uniform };
            RenderOptions.SetBitmapScalingMode(img, BitmapScalingMode.HighQuality);
            frame.Child = img;
            itemStack.Children.Add(frame);
            itemStack.Children.Add(new TextBlock {
                Text = title,
                FontSize = 11.5,
                Foreground = Theme.Ink,
                HorizontalAlignment = HorizontalAlignment.Center,
                Margin = new Thickness(0, 4, 0, 0)
            });

            var btn = new Button {
                Content = itemStack,
                Style = Theme.StyleOf("GhostButtonStyle"),
                Padding = new Thickness(4, 6, 4, 6),
                Margin = new Thickness(2)
            };
            btn.MouseEnter += delegate {
                lift.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(-2.5, new Duration(TimeSpan.FromMilliseconds(130))) {
                    EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
                });
            };
            btn.MouseLeave += delegate {
                lift.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(0, new Duration(TimeSpan.FromMilliseconds(150))) {
                    EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
                });
            };
            btn.Click += delegate {
                if (gesturePopup != null) gesturePopup.IsOpen = false;
                animate(actionKey);
                ShowTransientStatus("小丝侑：" + replyText);
            };
            return btn;
        }

        void ShowTransientStatus(string message) {
            if (busy) return;
            SetStatus(message, false);
            if (statusClearTimer != null) statusClearTimer.Stop();
            statusClearTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(2500) };
            statusClearTimer.Tick += delegate {
                statusClearTimer.Stop();
                if (!busy && statusText.Text == message) SetStatus("", false);
            };
            statusClearTimer.Start();
        }

        void SyncComposerShortcut() {
            placeholder.Text = chat.Ui.EnterToSend
                ? "和小丝侑说点什么…（Enter 发送 · Shift+Enter 换行）"
                : "和小丝侑说点什么…（Ctrl+Enter 发送）";
        }

        void OnUiChanged() {
            if (!Dispatcher.CheckAccess()) {
                Dispatcher.BeginInvoke(new Action(OnUiChanged));
                return;
            }
            SyncComposerShortcut();
        }

        public void PrefillQuestion(string text) {
            if (String.IsNullOrWhiteSpace(text)) return;
            input.Text = text.Trim();
            input.Focus();
            input.CaretIndex = input.Text.Length;
        }

        void SyncPresetButton() {
            var presets = chat.Settings.Presets;
            if (presets == null || presets.Count <= 1) {
                presetBtn.Visibility = Visibility.Collapsed;
                return;
            }
            int idx = Math.Max(0, Math.Min(presets.Count - 1, chat.Settings.ActivePreset));
            presetLabel.Text = presets[idx].Name;
            presetBtn.Visibility = Visibility.Visible;
        }

        void OpenPresetMenu() {
            var presets = chat.Settings.Presets;
            if (presets == null || presets.Count == 0) return;
            var menu = new ContextMenu();
            for (int i = 0; i < presets.Count; i++) {
                int idx = i;
                var p = presets[idx];
                var item = Theme.MenuEntry(p.Name + "  ·  " + (p.Endpoint != null ? p.Endpoint.Model : ""));
                item.IsCheckable = true;
                item.IsChecked = idx == chat.Settings.ActivePreset;
                item.Click += delegate {
                    chat.Settings.ActivePreset = idx;
                    if (p.Endpoint != null) chat.Settings.Text = p.Endpoint;
                    chat.Save("settings", chat.Settings);
                    chat.NotifySettingsChanged();
                };
                menu.Items.Add(item);
            }
            menu.PlacementTarget = presetBtn;
            menu.Placement = PlacementMode.Top;
            menu.IsOpen = true;
        }

        void OnSettingsChanged() {
            if (!Dispatcher.CheckAccess()) {
                Dispatcher.BeginInvoke(new Action(OnSettingsChanged));
                return;
            }
            SyncPresetButton();
            Sync();
        }

        void OnDragEnterOver(object sender, DragEventArgs e) {
            if (e.Data.GetDataPresent(DataFormats.FileDrop)) {
                e.Effects = DragDropEffects.Copy;
                dropOverlay.Background = Theme.IsNight
                    ? new SolidColorBrush(Color.FromArgb(195, 31, 28, 27))
                    : new SolidColorBrush(Color.FromArgb(195, 250, 246, 240));
                dropOverlay.Visibility = Visibility.Visible;
            } else {
                e.Effects = DragDropEffects.None;
            }
            e.Handled = true;
        }

        void OnFileDrop(object sender, DragEventArgs e) {
            dropOverlay.Visibility = Visibility.Collapsed;
            if (!e.Data.GetDataPresent(DataFormats.FileDrop)) return;
            var paths = e.Data.GetData(DataFormats.FileDrop) as string[];
            if (paths == null || paths.Length == 0) return;
            foreach (string p in paths) {
                if (RegionCapture.IsImageFile(p)) {
                    try {
                        AttachImage(RegionCapture.FileImagePng(p), System.IO.Path.GetFileName(p));
                    } catch (Exception ex) {
                        SetStatus("无法读取图片：" + ex.Message, true);
                    }
                    return;
                }
                if (RegionCapture.IsTextFile(p)) {
                    try {
                        string body = File.ReadAllText(p, Encoding.UTF8);
                        if (body.Length > 12000) body = body.Substring(0, 12000);
                        AttachTextFile(body, System.IO.Path.GetFileName(p));
                    } catch (Exception ex) {
                        SetStatus("无法读取文件：" + ex.Message, true);
                    }
                    return;
                }
            }
            SetStatus("暂只支持拖入常见图片或纯文本/代码文件。", true);
        }

        void PickRegionAttachment() {
            var host = Host;
            bool restore = host != null && host.IsVisible && host.WindowState != WindowState.Minimized;
            if (restore) host.Hide();
            byte[] png = null;
            try {
                png = RegionCapture.CaptureRegion();
            } finally {
                if (restore) {
                    host.Show();
                    host.Activate();
                }
            }
            if (png != null) {
                AttachImage(png, "框选截图");
                input.Focus();
            }
        }

        void AttachImage(byte[] png, string name) {
            attachedImage = png;
            attachedImageName = name;
            attachedFileText = null;
            attachedFileName = null;
            attachmentRow.Children.Clear();

            var preview = new BitmapImage();
            using (var ms = new MemoryStream(png)) {
                preview.BeginInit();
                preview.CacheOption = BitmapCacheOption.OnLoad;
                preview.StreamSource = ms;
                preview.EndInit();
                preview.Freeze();
            }
            var thumb = new Border {
                Width = 38,
                Height = 38,
                CornerRadius = new CornerRadius(6),
                BorderBrush = Theme.Border,
                BorderThickness = new Thickness(1),
                ClipToBounds = true,
                Margin = new Thickness(0, 0, 8, 0),
                Child = new Image { Source = preview, Stretch = Stretch.UniformToFill }
            };
            attachmentRow.Children.Add(thumb);
            attachmentRow.Children.Add(new TextBlock {
                Text = name + "（发送时将使用视觉模型）",
                FontSize = 12.5,
                Foreground = Theme.Ink,
                VerticalAlignment = VerticalAlignment.Center
            });
            attachmentBar.Visibility = Visibility.Visible;
            AmbientEffects.AnimateFadeSlideIn(attachmentBar, 6, 0.16, 0);
        }

        void AttachTextFile(string content, string name) {
            attachedFileText = content;
            attachedFileName = name;
            attachedImage = null;
            attachedImageName = null;
            attachmentRow.Children.Clear();

            var ic = Theme.Icon("paperclip", 13, Theme.Accent);
            ic.Margin = new Thickness(0, 0, 6, 0);
            attachmentRow.Children.Add(ic);
            attachmentRow.Children.Add(new TextBlock {
                Text = name + "（" + content.Length + " 字）",
                FontSize = 12.5,
                Foreground = Theme.Ink,
                VerticalAlignment = VerticalAlignment.Center
            });
            attachmentBar.Visibility = Visibility.Visible;
            AmbientEffects.AnimateFadeSlideIn(attachmentBar, 6, 0.16, 0);
        }

        void ClearAttachment() {
            attachedImage = null;
            attachedImageName = null;
            attachedFileText = null;
            attachedFileName = null;
            attachmentRow.Children.Clear();
            attachmentBar.Visibility = Visibility.Collapsed;
        }

        public void Removed() {
            removed = true;
            Theme.OutfitChanged -= OnOutfitChanged;
            chat.UiChanged -= OnUiChanged;
            chat.SettingsChanged -= OnSettingsChanged;
            StopThinking();
            StopStreamCard();
            if (statusClearTimer != null) statusClearTimer.Stop();
            if (pending != null) pending.Cancel();
        }

        public void Sync() {
            if (conversation.Lines.Count == 0 && !busy) {
                if (!showingWelcome) {
                    turns.Children.Clear();
                    headAvatars.Clear();
                    fullAvatars.Clear();
                    renderedLines.Clear();
                    portraitGlow = null;
                    turns.Children.Add(BuildWelcomeCard());
                    showingWelcome = true;
                }
            } else {
                if (showingWelcome) {
                    turns.Children.Clear();
                    fullAvatars.Clear();
                    portraitGlow = null;
                    showingWelcome = false;
                }

                bool prefixMatch = renderedLines.Count <= conversation.Lines.Count;
                for (int i = 0; prefixMatch && i < renderedLines.Count; i++) {
                    if (renderedLines[i].role != conversation.Lines[i].role
                        || renderedLines[i].content != conversation.Lines[i].content) {
                        prefixMatch = false;
                    }
                }

                if (!prefixMatch) {
                    if (thinkingCard != null) turns.Children.Remove(thinkingCard);
                    if (streamCard != null) turns.Children.Remove(streamCard);
                    turns.Children.Clear();
                    headAvatars.Clear();
                    renderedLines.Clear();
                    for (int i = 0; i < conversation.Lines.Count; i++) {
                        var line = conversation.Lines[i];
                        Append(line, i, false);
                        renderedLines.Add(new Line { role = line.role, content = line.content });
                    }
                } else if (conversation.Lines.Count > renderedLines.Count) {
                    bool stick = ShouldStickToBottom();
                    if (thinkingCard != null) turns.Children.Remove(thinkingCard);
                    if (streamCard != null) turns.Children.Remove(streamCard);
                    for (int i = renderedLines.Count; i < conversation.Lines.Count; i++) {
                        var line = conversation.Lines[i];
                        Append(line, i, !initialLoad);
                        renderedLines.Add(new Line { role = line.role, content = line.content });
                    }
                    if (stick && !initialLoad) scroll.ScrollToEnd();
                }

                if (busy) {
                    if (streamCard != null && !turns.Children.Contains(streamCard)) turns.Children.Add(streamCard);
                    else if (streamCard == null && thinkingCard != null && !turns.Children.Contains(thinkingCard)) turns.Children.Add(thinkingCard);
                }
            }

            if (busy && conversation.Revision != requestRevision && pending != null) {
                stoppedByUser = false;
                pending.Cancel();
                SetStatus("内容已修改，可以点击「重新回答」。", false);
                retryBtn.Visibility = Visibility.Visible;
            }

            var api = chat.Settings.Text;
            bool unsupported = chat.Unsupported.Contains((api.BaseUrl ?? "").TrimEnd('/') + "/chat/completions|" + api.Model);
            deep.IsEnabled = !unsupported;
            deep.IsChecked = !unsupported && conversation.Deep;

            if (String.IsNullOrEmpty(api.ProtectedKey) && statusBanner.Visibility == Visibility.Collapsed) {
                SetStatus("右上角「设置与记录 → API 设置」填入 DeepSeek 密钥，即可开始文字聊天。", false);
            } else if (!String.IsNullOrEmpty(api.ProtectedKey) && statusText.Text.StartsWith("右上角「设置与记录", StringComparison.Ordinal)) {
                SetStatus("", false);
            }

            UpdateReadingBar();
        }

        FrameworkElement BuildWelcomeCard() {
            var wrap = new Border {
                Background = Theme.Surface,
                BorderBrush = Theme.Border,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(16),
                Padding = new Thickness(24, 22, 24, 22),
                Margin = new Thickness(0, 26, 0, 12),
                MaxWidth = 440,
                HorizontalAlignment = HorizontalAlignment.Center
            };

            var stack = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center };

            var portraitFloat = new TranslateTransform();
            var portraitBox = new Border {
                Width = 88,
                Height = 96,
                CornerRadius = new CornerRadius(16),
                Background = Theme.AccentSoft,
                BorderBrush = Theme.AccentSoftBorder,
                BorderThickness = new Thickness(1),
                Padding = new Thickness(4),
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                RenderTransform = portraitFloat,
                Effect = Theme.Shadow(10, 2, 0.14)
            };
            var portrait = new Image { Source = Theme.AvatarFull, Stretch = Stretch.Uniform };
            RenderOptions.SetBitmapScalingMode(portrait, BitmapScalingMode.HighQuality);
            fullAvatars.Add(portrait);
            portraitBox.Child = portrait;

            // 头像背后垫一层持续呼吸的强调色柔光，立绘本身轻柔悬浮。
            var glowScale = new ScaleTransform(1, 1);
            portraitGlow = new Ellipse {
                Width = 168,
                Height = 168,
                Fill = Theme.RadialGlow(Theme.Accent.Color, Theme.IsNight ? 0.30 : 0.24),
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                RenderTransformOrigin = new Point(0.5, 0.5),
                RenderTransform = glowScale,
                IsHitTestVisible = false
            };
            var portraitStage = new Grid {
                HorizontalAlignment = HorizontalAlignment.Center,
                Margin = new Thickness(0, 0, 0, 12)
            };
            portraitStage.Children.Add(portraitGlow);
            portraitStage.Children.Add(portraitBox);
            AmbientEffects.AttachVisibilityLifecycle(portraitStage, delegate {
                AmbientEffects.PulseOpacity(portraitGlow, 0.65, 1.0, 3.8, 0);
                AmbientEffects.PulseScale(glowScale, 0.90, 1.10, 3.8, 0);
                AmbientEffects.SwayTransform(portraitFloat, TranslateTransform.YProperty, 0, -3.5, 3.2, 0.2);
            }, delegate {
                portraitGlow.BeginAnimation(UIElement.OpacityProperty, null);
                glowScale.BeginAnimation(ScaleTransform.ScaleXProperty, null);
                glowScale.BeginAnimation(ScaleTransform.ScaleYProperty, null);
                portraitFloat.BeginAnimation(TranslateTransform.YProperty, null);
            });
            stack.Children.Add(portraitStage);

            stack.Children.Add(new TextBlock {
                Text = "嗨，我是小丝侑",
                FontSize = 18,
                FontWeight = FontWeights.SemiBold,
                Foreground = Theme.Ink,
                HorizontalAlignment = HorizontalAlignment.Center
            });
            stack.Children.Add(new TextBlock {
                Text = "住在桌面上的小伙伴 · 陪你看文档、写代码或聊聊天",
                FontSize = 13,
                Foreground = Theme.Muted,
                TextAlignment = TextAlignment.Center,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 5, 0, 14)
            });

            if (String.IsNullOrEmpty(chat.Settings.Text.ProtectedKey)) {
                var setupBtn = Theme.ActionBtn("填写 API 密钥开始聊天", "settings", delegate {
                    Ui.Settings(Host, chat);
                    Sync();
                }, true);
                setupBtn.HorizontalAlignment = HorizontalAlignment.Center;
                setupBtn.Margin = new Thickness(0, 0, 0, 12);
                stack.Children.Add(setupBtn);
            }

            var quickRow = new WrapPanel { HorizontalAlignment = HorizontalAlignment.Center };
            var chips = new Button[] {
                QuickChip("一起看窗口", delegate { ChooseTarget(); }),
                QuickChip("打个招呼", async delegate {
                    if (String.IsNullOrEmpty(chat.Settings.Text.ProtectedKey)) {
                        input.Text = "你好呀，小丝侑";
                        input.Focus();
                        input.CaretIndex = input.Text.Length;
                        SetStatus("填入 API 密钥后即可发送消息，或先试试「跳一下」「吃块糕点」。", false);
                    } else {
                        await Send(false, "你好呀，小丝侑");
                    }
                }),
                QuickChip("跳一下", async delegate { await Send(false, "跳一下"); }),
                QuickChip("吃块糕点", async delegate { await Send(false, "吃块糕点"); })
            };
            for (int i = 0; i < chips.Length; i++) {
                AmbientEffects.AnimateFadeSlideIn(chips[i], 8, 0.26, 0.08 + i * 0.045);
                quickRow.Children.Add(chips[i]);
            }

            stack.Children.Add(quickRow);
            wrap.Child = stack;
            var card = Theme.Shadowed(wrap, 22, 4, 0.12);
            AmbientEffects.AnimateFadeSlideIn(card, 12, 0.30, 0);
            return card;
        }

        Button QuickChip(string label, RoutedEventHandler onClick) {
            var btn = new Button {
                Content = label,
                Style = Theme.StyleOf("PillButtonStyle"),
                Margin = new Thickness(3, 4, 3, 0),
                Padding = new Thickness(11, 5, 11, 5)
            };
            btn.Click += onClick;
            return btn;
        }

        void StartThinking(string stage) {
            StopThinking();

            var row = new Grid {
                Margin = new Thickness(0, 0, 36, 14),
                HorizontalAlignment = HorizontalAlignment.Left
            };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            var badge = Theme.AvatarBadge(30, Theme.AvatarHead);
            badge.VerticalAlignment = VerticalAlignment.Top;
            badge.Margin = new Thickness(0, 2, 10, 0);
            var img = badge.Child as Image;
            if (img != null) headAvatars.Add(img);
            Grid.SetColumn(badge, 0);
            row.Children.Add(badge);

            var dotsPanel = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) };
            for (int i = 0; i < 3; i++) {
                var move = new TranslateTransform();
                var dot = new Ellipse {
                    Width = 6,
                    Height = 6,
                    Fill = Theme.Accent,
                    Margin = new Thickness(0, 0, 4, 0),
                    Opacity = 0.35,
                    RenderTransform = move
                };
                thinkingDots.Add(dot);
                thinkingDotMoves.Add(move);
                dotsPanel.Children.Add(dot);

                double delay = i * 0.14;
                var bounce = new DoubleAnimation(0, -4.5, new Duration(TimeSpan.FromSeconds(0.38))) {
                    BeginTime = TimeSpan.FromSeconds(delay),
                    AutoReverse = true,
                    RepeatBehavior = RepeatBehavior.Forever,
                    EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut }
                };
                move.BeginAnimation(TranslateTransform.YProperty, bounce);
                AmbientEffects.PulseOpacity(dot, 0.35, 1.0, 0.38, delay);
            }

            thinkingStage = new TextBlock {
                Text = stage,
                Foreground = Theme.Muted,
                FontSize = 13.5,
                VerticalAlignment = VerticalAlignment.Center
            };

            var inner = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            inner.Children.Add(dotsPanel);
            inner.Children.Add(thinkingStage);

            var card = new Border {
                Background = Theme.Surface,
                BorderBrush = Theme.Border,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(4, 14, 14, 14),
                Padding = new Thickness(13, 10, 15, 10),
                Child = inner
            };
            Grid.SetColumn(card, 1);
            row.Children.Add(card);

            thinkingCard = new Border { Child = row };
            AmbientEffects.AnimateFadeSlideIn(thinkingCard, 8, 0.20, 0);
            turns.Children.Add(thinkingCard);
            scroll.ScrollToEnd();
        }

        void SetThinkingStage(string stage) {
            if (thinkingStage != null) thinkingStage.Text = stage;
        }

        void StopThinking() {
            foreach (var dot in thinkingDots) dot.BeginAnimation(UIElement.OpacityProperty, null);
            foreach (var move in thinkingDotMoves) move.BeginAnimation(TranslateTransform.YProperty, null);
            thinkingDots.Clear();
            thinkingDotMoves.Clear();

            if (thinkingCard != null) {
                turns.Children.Remove(thinkingCard);
                thinkingCard = null;
            }
            thinkingStage = null;
        }

        void UpdateSendButton() {
            if (busy) {
                sendIconHost.Content = Theme.Icon("stop", 12, Theme.Danger);
                sendLabel.Text = "停止";
                sendLabel.Foreground = Theme.Danger;
                sendBtn.Style = Theme.StyleOf("SecondaryButtonStyle");
                sendBtn.Background = Theme.DangerSoft;
                sendBtn.BorderBrush = Theme.Danger;
            } else {
                sendBtn.ClearValue(Button.BackgroundProperty);
                sendBtn.ClearValue(Button.BorderBrushProperty);
                sendBtn.Style = Theme.StyleOf("PrimaryButtonStyle");
                sendIconHost.Content = Theme.Icon("send", 13, Brushes.White);
                sendLabel.Text = "发送";
                sendLabel.Foreground = Brushes.White;
            }
        }

        void UpdateReadingBar() {
            bool wasVisible = readingBar.Visibility == Visibility.Visible;
            if (target != null) {
                readingBar.Visibility = Visibility.Visible;
                readingDot.Fill = Theme.Accent;
                sourceText.Text = "一起看 · " + target.Title;
                forceOcr.Visibility = Visibility.Visible;
                forceOcr.IsEnabled = true;
                resumeBtn.Visibility = Visibility.Collapsed;
                switchWinBtn.Content = "切换";
                if (!wasVisible) AmbientEffects.AnimateFadeSlideIn(readingBar, 6, 0.18, 0);
            } else if (conversation.WindowTitle != null) {
                readingBar.Visibility = Visibility.Visible;
                readingDot.Fill = Theme.Muted;
                sourceText.Text = "已暂停 · " + conversation.WindowTitle;
                forceOcr.Visibility = Visibility.Collapsed;
                forceOcr.IsEnabled = false;
                resumeBtn.Visibility = Visibility.Visible;
                switchWinBtn.Content = "重选";
                if (!wasVisible) AmbientEffects.AnimateFadeSlideIn(readingBar, 6, 0.18, 0);
            } else {
                readingBar.Visibility = Visibility.Collapsed;
                forceOcr.IsEnabled = false;
            }
        }

        void SetStatus(string message, bool isError) {
            if (String.IsNullOrEmpty(message)) {
                statusText.Text = "";
                statusBanner.Visibility = Visibility.Collapsed;
                return;
            }
            bool wasVisible = statusBanner.Visibility == Visibility.Visible;
            statusText.Text = message;
            statusText.Foreground = isError ? Theme.Danger : Theme.Muted;
            statusBanner.Background = isError ? Theme.DangerSoft : Theme.Sidebar;
            statusBanner.BorderBrush = isError ? Theme.Danger : Theme.Border;
            statusBanner.Visibility = Visibility.Visible;
            if (!wasVisible) AmbientEffects.AnimateFadeSlideIn(statusBanner, 6, 0.18, 0);
        }

        void ChooseTarget() {
            var picked = Ui.ChooseWindow(Host);
            if (picked == null) return;
            target = picked;
            conversation.WindowTitle = picked.Title;
            conversation.Handle = picked.Handle.ToInt64();
            conversation.ProcessId = picked.ProcessId;
            try {
                conversation.ProcessStart = Process.GetProcessById((int)picked.ProcessId).StartTime.ToUniversalTime().Ticks;
            } catch (Exception) {
                conversation.ProcessStart = 0;
            }
            files.Write(conversation);
            UpdateReadingBar();
            SetStatus("", false);
        }

        void StopWatching() {
            target = null;
            conversation.WindowTitle = null;
            forceOcr.IsChecked = false;
            conversation.Ocr = false;
            files.Write(conversation);
            UpdateReadingBar();
        }

        void ResumeWatching() {
            var match = WindowReader.List().FirstOrDefault(w =>
                w.Handle.ToInt64() == conversation.Handle
                && w.ProcessId == conversation.ProcessId
                && w.Title == conversation.WindowTitle);
            try {
                if (match != null && Process.GetProcessById((int)match.ProcessId).StartTime.ToUniversalTime().Ticks != conversation.ProcessStart) {
                    match = null;
                }
            } catch (ArgumentException) {
                match = null;
            }
            if (match == null) {
                SetStatus("无法确认原窗口，请点击「重选」选择窗口。", true);
                return;
            }
            target = match;
            UpdateReadingBar();
            SetStatus("", false);
        }

        void StopGeneration() {
            if (!busy || pending == null) return;
            stoppedByUser = true;
            pending.Cancel();
        }

        bool ShouldStickToBottom() {
            return scroll.ScrollableHeight <= 4 || scroll.VerticalOffset >= scroll.ScrollableHeight - 60;
        }

    }
}
