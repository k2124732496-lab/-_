// 桌宠入口，使用现有图集与动作时长播放动画，支持拖动和点击聊天。
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Windows.Interop;
using System.IO;
using System.Reflection;
using System.Threading;
using System.Web.Script.Serialization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace Xiaosiyou {
    class Pet : Window {
        // 桌宠整体缩放：窗口与图集单帧同比例，图片会跟着窗口等比缩放；
        // 跑跳位移与摸头阈值按同一比例缩，动作幅度和手感才和体型匹配。
        double petScale = 2.0 / 3.0;
        bool quietMode;
        const string DefaultToolTip = "点我聊天 · 摸头互动 · 拖动换位置 · 中键玩道具 · 右键菜单";
        const int WM_HOTKEY = 0x0312;
        const int HOTKEY_TOGGLE_CHAT = 9001;
        const int HOTKEY_PREFILL_CLIP = 9002;
        const uint MOD_ALT = 0x0001;
        const uint VK_SPACE = 0x20;
        const uint VK_Q = 0x51;

        [System.Runtime.InteropServices.DllImport("user32.dll")]
        static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);

        [System.Runtime.InteropServices.DllImport("user32.dll")]
        static extern bool UnregisterHotKey(IntPtr hWnd, int id);

        readonly Image sprite = new Image();
        readonly DispatcherTimer timer = new DispatcherTimer();
        DispatcherTimer focusTimer;
        int focusSecondsLeft;
        int focusMinutesTotal;
        FocusConfig activeFocus;
        string lastFocusGoal = "";
        CancellationTokenSource focusCts;
        bool focusPaused;
        int pauseSecondsLeft;
        int nextInspectInSec;
        bool inspectingNow, inspectionPaused;
        CancellationTokenSource inspection;
        MenuItem inspectionToggle;
        int focusCheckCount;
        int focusFocusedCount;
        int focusSlackCount;
        int consecutiveSlacks;
        bool focusPlaqueAlert;
        bool quietOverriddenByFocus;
        bool petMovedForCatch;
        double preCatchLeft;
        double preCatchTop;
        MenuItem focusPauseMenu;
        MenuItem focusInspectMenu;
        MenuItem focusStopMenu;
        System.Windows.Forms.MenuItem trayFocusStop;
        readonly Dictionary<string, int> rows = new Dictionary<string, int> {
            {"idle", 0}, {"running-right", 1}, {"running-left", 2}, {"jumping", 4}, {"failed", 5}, {"running", 7}, {"review", 8} };
        readonly Stopwatch travel = new Stopwatch();
        readonly Stopwatch idleTime = new Stopwatch();
        readonly Random random = new Random();
        int idleDelay;
        bool automaticMotion;
        double originX, originY, distance;
        int cycle, duration;
        readonly BitmapImage atlas = new BitmapImage();
        readonly Dictionary<string, int[]> timings = new Dictionary<string, int[]>();
        readonly LocalChat local;
        readonly ChatDesk chat;
        readonly PetBubble bubble;
        readonly FocusPlaque focusPlaque;
        readonly FocusCatchBanner focusBanner;
        System.Windows.Forms.NotifyIcon tray;
        int waiting;
        BitmapImage costume;
        BitmapSource[] gestureFrames;
        string outfit;
        PetGesture gesture;
        PetWalk walk;
        string action = "idle";
        int frame;
        Point start;
        bool dragging;
        string lastIdleAction, afterThinking;
        int dragFrame, gaze = 4;
        readonly Stopwatch patWindow = new Stopwatch();
        DateTime lastPat = DateTime.MinValue;
        double patLastX;
        int patDir;
        int patReversals;
        double patTravel;
        [STAThread] public static void Main() {
            bool first;
            using (var mutex = new Mutex(true, "Local\\XiaosiyouDesktopPet", out first)) {
                if (!first) { MessageBox.Show("小丝侑已经在桌面上了。", "小丝侑"); return; }
                try {
                    var app = new Application { ShutdownMode = ShutdownMode.OnMainWindowClose };
                    var pet = new Pet();
                    app.MainWindow = pet;
                    app.Run(pet);
                } catch (Exception error) { MessageBox.Show(error.GetBaseException().Message, "小丝侑启动失败"); }
            }
        }
        public Pet() {
            local = new LocalChat(AppDomain.CurrentDomain.BaseDirectory);
            petScale = NormalizeScale(local.Ui.PetScale);
            quietMode = local.Ui.PetQuiet;

            Title = "小丝侑 · 桌宠";
            Width = 150 * petScale;
            Height = 162.5 * petScale;
            WindowStyle = WindowStyle.None; AllowsTransparency = true; Background = Brushes.Transparent;
            ResizeMode = ResizeMode.NoResize; Topmost = true;
            Opacity = quietMode ? 0.45 : 1.0;

            RestorePetPosition();
            Theme.Initialize(Application.Current, local.Ui.ThemeMode);

            var assembly = Assembly.GetExecutingAssembly();
            using (var image = assembly.GetManifestResourceStream("atlas.png")) {
                atlas.BeginInit(); atlas.CacheOption = BitmapCacheOption.OnLoad; atlas.StreamSource = image; atlas.EndInit(); atlas.Freeze();
            }
            using (var reader = new StreamReader(assembly.GetManifestResourceStream("motion.json"))) {
                var profile = new JavaScriptSerializer().Deserialize<Motion>(reader.ReadToEnd());
                foreach (string name in rows.Keys) timings[name] = profile.animations[name].durations_ms;
            }
            timings["jumping"] = PetGesture.Jump.Delays;
            timings["落地"] = PetGesture.Landing.Delays;
            timings["running"] = PetGesture.Thinking.Delays;
            string setting = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "outfit.txt");
            string saved = File.Exists(setting) ? File.ReadAllText(setting).Trim() : "original";
            var outfits = new Dictionary<string, string> { { "original", "原装" }, { "white", "白花礼裙" }, { "navy", "海军蓝学院装" }, { "star", "星夜紫短斗篷" } };
            Wear(outfits.ContainsKey(saved) ? saved : "original");

            Content = Theme.PetStage(sprite, petScale);
            bubble = new PetBubble(this);
            focusPlaque = new FocusPlaque(this);
            focusPlaque.OnTogglePause = ToggleFocusPause;
            focusPlaque.OnManualInspect = TriggerManualInspect;
            focusPlaque.OnRequestStop = RequestStopFocus;
            focusBanner = new FocusCatchBanner(this);
            InitTray();

            KeyDown += delegate(object sender, KeyEventArgs e) {
                if (e.Key == Key.Enter) { ShowChat(); e.Handled = true; }
            };
            sprite.ToolTip = DefaultToolTip;
            chat = new ChatDesk(local, delegate(string signal){
                if(signal=="running"){if(++waiting==1)Play("running");}
                else if(signal=="finished"){if(waiting>0)waiting--;}
                else if (waiting == 0 && action == "running") afterThinking = signal;
                else if(waiting==0)Play(signal);
            });
            chat.BackgroundReplyReady += delegate(Conversation conv, string preview) {
                bubble.Say("回完啦：" + preview, 5500, delegate {
                    ShowChat();
                    chat.OpenConversation(conv);
                });
            };
            chat.Activated += delegate { if (automaticMotion) Play("idle"); };
            chat.Deactivated += delegate { Rest(); };
            MouseEnter += delegate {
                Rest();
                patWindow.Reset();
                if (quietMode) Opacity = 1.0;
            };
            MouseLeave += delegate {
                patWindow.Reset();
                if (quietMode && focusSecondsLeft <= 0) Opacity = 0.45;
            };
            if (String.IsNullOrEmpty(local.Settings.Text.ProtectedKey))
                ContentRendered += delegate { if (!chat.IsVisible) ShowChat(); };
            SourceInitialized += delegate {
                var hwnd = new WindowInteropHelper(this).Handle;
                var source = HwndSource.FromHwnd(hwnd);
                if (source != null) source.AddHook(HotkeyHook);
                RegisterHotKey(hwnd, HOTKEY_TOGGLE_CHAT, MOD_ALT, VK_SPACE);
                RegisterHotKey(hwnd, HOTKEY_PREFILL_CLIP, MOD_ALT, VK_Q);
            };
            Closed += delegate {
                try {
                    var hwnd = new WindowInteropHelper(this).Handle;
                    if (hwnd != IntPtr.Zero) {
                        UnregisterHotKey(hwnd, HOTKEY_TOGGLE_CHAT);
                        UnregisterHotKey(hwnd, HOTKEY_PREFILL_CLIP);
                    }
                } catch (Exception) { }
                if (focusCts != null) { focusCts.Cancel(); focusCts.Dispose(); focusCts = null; }
                if (focusTimer != null) { focusTimer.Stop(); focusTimer = null; }
                if (focusBanner != null) focusBanner.Close();
                if (focusPlaque != null) focusPlaque.Close();
                if (bubble != null) bubble.Close();
                if (tray != null) { tray.Visible = false; tray.Dispose(); tray = null; }
            };
            var menu = new ContextMenu();
            var open = Theme.MenuEntry("打开聊天", "chat"); open.FontWeight = FontWeights.SemiBold; open.Click += delegate { ShowChat(); };
            var exit = Theme.MenuEntry("退出小丝侑", "exit", true); exit.Click += delegate { Close(); };
            menu.Items.Add(open);
            menu.Items.Add(new Separator());
            var actions=Theme.MenuEntry("动作与表情","sparkle");menu.Items.Add(actions);
            foreach(var entry in PetGesture.All){
                timings[entry.Name]=entry.Delays;
            }
            foreach(var entry in PetGesture.All.Where(g=>g.IsExpression)){
                var item=Theme.MenuEntry(entry.Name);
                item.Click+=delegate{Play(entry.Name);};actions.Items.Add(item);
            }
            actions.Items.Add(new Separator());
            foreach(var entry in PetGesture.All.Where(g=>!g.IsExpression)){
                var item=Theme.MenuEntry(entry.Title);
                if (entry == PetGesture.Prop)
                    actions.SubmenuOpened += delegate { item.Header = entry.Title; };
                item.Click+=delegate{Play(entry.Name);};actions.Items.Add(item);
            }
            var jump = Theme.MenuEntry("跳一下", "jump"); jump.Click += delegate { Play("jumping"); };
            var run = Theme.MenuEntry("跑一段", "run"); run.Click += delegate { Play("run"); };
            actions.Items.Add(jump); actions.Items.Add(run);
            actions.Items.Add(new Separator());
            var randomPlay = Theme.MenuEntry("随机来一个");
            randomPlay.Click += delegate {
                var pool = PetGesture.All.Select(g => g.Name).Concat(new[] { "jumping", "run" }).ToArray();
                Play(pool[random.Next(pool.Length)]);
            };
            actions.Items.Add(randomPlay);
            var wardrobe=Theme.MenuEntry("换装","shirt");menu.Items.Add(wardrobe);
            foreach(var pair in outfits){
                string key=pair.Key;var item=Theme.MenuEntry(pair.Value);item.IsCheckable=true;item.IsChecked=outfit==key;wardrobe.Items.Add(item);
                item.Click+=delegate{if(walk!=null || gesture==PetGesture.Prop)Play("idle");Wear(key);File.WriteAllText(setting,key);foreach(MenuItem choice in wardrobe.Items)choice.IsChecked=choice==item;Display();};
            }
            var focusMenu = Theme.MenuEntry("专注计时", "clock");
            menu.Items.Add(focusMenu);
            var openFocus = Theme.MenuEntry("开启专注番茄钟…");
            openFocus.FontWeight = FontWeights.SemiBold;
            openFocus.Click += delegate { OpenFocusStartDialog(25); };
            focusMenu.Items.Add(openFocus);
            int[] focusDurations = { 15, 25, 45 };
            foreach (int mins in focusDurations) {
                int m = mins;
                var fm = Theme.MenuEntry(m == 25 ? "快速 25 分钟（番茄钟）" : "快速 " + m + " 分钟");
                fm.Click += delegate { OpenFocusStartDialog(m); };
                focusMenu.Items.Add(fm);
            }
            focusMenu.Items.Add(new Separator());
            focusPauseMenu = Theme.MenuEntry("暂停专注（3 分钟缓冲）");
            focusPauseMenu.IsEnabled = false;
            focusPauseMenu.Click += delegate { ToggleFocusPause(); };
            focusMenu.Items.Add(focusPauseMenu);
            inspectionToggle = Theme.MenuEntry("暂停巡检与截图");
            inspectionToggle.IsEnabled = false;
            inspectionToggle.Click += delegate {
                inspectionPaused = !inspectionPaused;
                if (inspectionPaused && inspection != null) inspection.Cancel();
                UpdateFocusUi();
            };
            focusMenu.Items.Add(inspectionToggle);

            focusInspectMenu = Theme.MenuEntry("立即抽查一次");
            focusInspectMenu.IsEnabled = false;
            focusInspectMenu.Click += delegate { TriggerManualInspect(); };
            focusMenu.Items.Add(focusInspectMenu);

            focusStopMenu = Theme.MenuEntry("结束当前专注");
            focusStopMenu.IsEnabled = false;
            focusStopMenu.Click += delegate { RequestStopFocus(); };
            focusMenu.Items.Add(focusStopMenu);

            var sizeMenu = Theme.MenuEntry("体型大小");
            menu.Items.Add(sizeMenu);
            var sizeOptions = new[] {
                new { Label = "小号（紧凑）", Scale = 0.54 },
                new { Label = "标准（默认）", Scale = 2.0 / 3.0 },
                new { Label = "大号（清晰）", Scale = 0.85 }
            };
            foreach (var opt in sizeOptions) {
                double sVal = opt.Scale;
                var sItem = Theme.MenuEntry(opt.Label);
                sItem.IsCheckable = true;
                sItem.IsChecked = Math.Abs(petScale - sVal) < 0.03;
                sItem.Click += delegate {
                    ApplyScale(sVal);
                    foreach (MenuItem mi in sizeMenu.Items) mi.IsChecked = mi == sItem;
                };
                sizeMenu.Items.Add(sItem);
            }

            var quietItem = Theme.MenuEntry("贴边安静模式");
            quietItem.IsCheckable = true;
            quietItem.IsChecked = quietMode;
            quietItem.Click += delegate {
                quietMode = !quietMode;
                quietItem.IsChecked = quietMode;
                local.Ui.PetQuiet = quietMode;
                local.SaveUi();
                Opacity = (quietMode && focusSecondsLeft <= 0 && !IsMouseOver) ? 0.45 : 1.0;
                if (quietMode && automaticMotion) Play("idle");
            };
            menu.Items.Add(quietItem);
            var careItem = Theme.MenuEntry("主动问候与休息提醒");
            careItem.IsCheckable = true;
            careItem.IsChecked = !local.Ui.DisableCare;
            careItem.Click += delegate {
                local.Ui.DisableCare = !careItem.IsChecked;
                local.SaveUi();
            };
            menu.Items.Add(careItem);
            var care = new CompanionCare();
            var careTimer = new DispatcherTimer { Interval = TimeSpan.FromMinutes(1) };
            careTimer.Tick += delegate {
                bool available = IsVisible && action == "idle" && !chat.IsBusy && !chat.InUse &&
                    !dragging && !IsMouseCaptured && !menu.IsOpen && !bubble.IsVisible;
                string tip = care.Tick(!quietMode && !local.Ui.DisableCare && focusSecondsLeft == 0, available);
                if (tip != null) {
                    bubble.Say(tip, 5500);
                    Play(CompanionCare.Night(DateTime.Now) ? "打哈欠" : "微笑", true);
                }
            };
            careTimer.Start();
            Closed += delegate { careTimer.Stop(); };

            menu.Items.Add(new Separator());
            menu.Items.Add(exit); ContextMenu = menu;
            MouseDown += delegate(object sender, MouseButtonEventArgs e) {
                if (e.ChangedButton != MouseButton.Middle || dragging || waiting > 0) return;
                Play(PetGesture.Prop.Name);
                bubble.Say(PetGesture.Prop.Reply, 2700);
                e.Handled = true;
            };
            MouseLeftButtonDown += delegate(object sender, MouseButtonEventArgs e) {
                Rest();
                patWindow.Reset();
                if (travel.IsRunning) Play("idle");
                start = PointToScreen(e.GetPosition(this)); dragging = false; CaptureMouse();
            };
            MouseMove += delegate(object sender, MouseEventArgs e) {
                if (IsMouseCaptured && e.LeftButton == MouseButtonState.Pressed) {
                    var delta = PointToScreen(e.GetPosition(this)) - start;
                    if (delta.Length > 5) {
                        dragging = true; dragFrame = 0; ReleaseMouseCapture();
                        double fromX = Left, fromY = Top;
                        try { DragMove(); } finally {
                            dragging = false; Rest(); Display();
                            petMovedForCatch = false;
                            local.Ui.HasPetPos = true;
                            local.Ui.PetLeft = Left;
                            local.Ui.PetTop = Top;
                            local.SaveUi();
                            double moved = Math.Sqrt(Math.Pow(Left - fromX, 2) + Math.Pow(Top - fromY, 2));
                            if (waiting == 0) {
                                Play("落地");
                            }
                            if (moved >= 100 && waiting == 0) {
                                bool smile = random.Next(10) < 7;
                                bubble.Say(smile ? "换个新地方坐着啦！" : "哇，飞起来啦！", 2600);
                            }
                        }
                    }
                    return;
                }
                if (!IsMouseCaptured && !dragging && waiting == 0 && action == "idle" && !menu.IsOpen) {
                    Point pos = e.GetPosition(this);
                    if (pos.Y <= Height * 0.58) {
                        if (!patWindow.IsRunning || patWindow.ElapsedMilliseconds > 950) {
                            patWindow.Restart();
                            patLastX = pos.X; patDir = 0; patReversals = 0; patTravel = 0;
                        } else {
                            double dx = pos.X - patLastX;
                            if (Math.Abs(dx) >= 2) {
                                int dir = dx > 0 ? 1 : -1;
                                if (patDir != 0 && dir != patDir) patReversals++;
                                patDir = dir;
                                patTravel += Math.Abs(dx);
                                patLastX = pos.X;
                                if (patReversals >= 2 && patTravel >= 17 * (petScale / (2.0 / 3.0)) && (DateTime.UtcNow - lastPat).TotalSeconds >= 6) {
                                    lastPat = DateTime.UtcNow;
                                    patWindow.Reset();
                                    if (pos.Y <= Height * 0.24) {
                                        Play("生气");
                                        string[] ahogeLines = {
                                            "喂，别老按我头顶的呆毛啦……反正一松手还是会弹回去的。",
                                            "再戳呆毛的话，我真要鼓脸了哦。"
                                        };
                                        bubble.Say(ahogeLines[random.Next(ahogeLines.Length)], 3200);
                                    } else {
                                        string[] pats = { "害羞", "微笑", "开心" };
                                        string[] patLines = { "嗯……有点不好意思。", "嘿嘿，再摸一下也可以～", "心情一下子变好了！" };
                                        int pick = random.Next(pats.Length);
                                        Play(pats[pick]);
                                        bubble.Say(patLines[pick], 3000);
                                    }
                                }
                            }
                        }
                    } else {
                        patWindow.Reset();
                    }
                }
            };
            MouseLeftButtonUp += delegate { ReleaseMouseCapture(); if (!dragging) ShowChat(); };
            timer.Tick += delegate {
                frame++;
                if (frame >= timings[action].Length) {
                    frame = 0;
                    if (action == "idle" && !quietMode && focusSecondsLeft <= 0 &&
                        idleTime.ElapsedMilliseconds >= idleDelay && !IsMouseOver &&
                        !IsMouseCaptured && !dragging && !menu.IsOpen && !chat.InUse && !chat.IsBusy && IsVisible) {
                        string idleAct = ChooseIdleAction();
                        Play(idleAct, true);
                        if (!local.Ui.DisableCare && !bubble.IsVisible && idleAct == "吃糕点" && random.Next(4) == 0)
                            bubble.Say("偷偷吃一口小点心～", 3000);
                        return;
                    }
                    if (action == "running" && waiting == 0 && afterThinking != null) {
                        string next = afterThinking;
                        afterThinking = null;
                        Play(next);
                        return;
                    }
                    if ((action == "running" && waiting==0) || (action != "running" && action != "idle")) { action = "idle"; gesture=null; Rest(); }
                }
                Display();
            };
            // 拖动期间仍由窗口消息循环驱动。待机只在鼠标方向改变时切换眼神。
            var pointer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(60) };
            pointer.Tick += delegate {
                if (!IsVisible) return;
                if (dragging) {
                    sprite.Source = gestureFrames[PetGesture.Drag.Frames[dragFrame++ % PetGesture.Drag.Frames.Length]];
                } else if (action == "idle" && frame != 2 && frame != 3) {
                    Point p = Mouse.GetPosition(this);
                    double dx = p.X-Width*.5, dy = p.Y-Height*.39;
                    int next = 4;
                    if (!quietMode && dx*dx + dy*dy < Width*Width*9)
                        next += (Math.Abs(dx)>Width*.11 ? Math.Sign(dx) : 0)
                            + (Math.Abs(dy)>Height*.1 ? 3*Math.Sign(dy) : 0);
                    if (gaze != next) { gaze = next; Display(); }
                }
            };
            pointer.Start();
            Closed += delegate { pointer.Stop(); };
            // 首次显示窗口后再开始计时，启动和资源加载不会跳过抬手阶段。
            Play("idle");
            ContentRendered += StartGreeting;
        }
        void StartGreeting(object sender, EventArgs args) {
            ContentRendered -= StartGreeting;
            if (quietMode || action != "idle") return;
            Play("挥手告别");
            var now = DateTime.Now;
            string today = now.ToString("yyyy-MM-dd");
            if (!local.Ui.DisableCare && local.Ui.GreetingDate != today) {
                bubble.Say(CompanionCare.Greeting(now), 4200);
                local.Ui.GreetingDate = today;
                local.SaveUi();
            }
        }
        void RestorePetPosition() {
            double defLeft = SystemParameters.WorkArea.Right - Width - 32;
            double defTop = SystemParameters.WorkArea.Bottom - Height - 20;
            if (local.Ui.HasPetPos) {
                double minX = SystemParameters.VirtualScreenLeft - Width * 0.5;
                double maxX = SystemParameters.VirtualScreenLeft + SystemParameters.VirtualScreenWidth - Width * 0.5;
                double minY = SystemParameters.VirtualScreenTop;
                double maxY = SystemParameters.VirtualScreenTop + SystemParameters.VirtualScreenHeight - Height * 0.5;
                if (local.Ui.PetLeft >= minX && local.Ui.PetLeft <= maxX && local.Ui.PetTop >= minY && local.Ui.PetTop <= maxY) {
                    Left = local.Ui.PetLeft;
                    Top = local.Ui.PetTop;
                    return;
                }
            }
            Left = defLeft;
            Top = defTop;
        }

        void ResetPetPosition() {
            Left = SystemParameters.WorkArea.Right - Width - 32;
            Top = SystemParameters.WorkArea.Bottom - Height - 20;
            local.Ui.HasPetPos = true;
            local.Ui.PetLeft = Left;
            local.Ui.PetTop = Top;
            local.SaveUi();
            if (!IsVisible) Show();
            Activate();
        }

        void InitTray() {
            System.Drawing.Icon ico = null;
            try { ico = System.Drawing.Icon.ExtractAssociatedIcon(Assembly.GetExecutingAssembly().Location); } catch (Exception) { }
            if (ico == null) ico = System.Drawing.SystemIcons.Application;

            var trayMenu = new System.Windows.Forms.ContextMenu();
            trayMenu.MenuItems.Add("打开聊天", delegate { Dispatcher.BeginInvoke(new Action(ShowChat)); });
            trayMenu.MenuItems.Add("唤回桌宠到右下角", delegate { Dispatcher.BeginInvoke(new Action(ResetPetPosition)); });
            trayMenu.MenuItems.Add("切换日间 / 夜间", delegate {
                Dispatcher.BeginInvoke(new Action(delegate {
                    local.Ui.ThemeMode = Theme.CycleMode();
                    local.SaveUi();
                }));
            });
            trayMenu.MenuItems.Add("-");
            trayMenu.MenuItems.Add("开启专注番茄钟…", delegate { Dispatcher.BeginInvoke(new Action(delegate { OpenFocusStartDialog(25); })); });
            trayFocusStop = new System.Windows.Forms.MenuItem("结束专注", delegate { Dispatcher.BeginInvoke(new Action(RequestStopFocus)); }) {
                Enabled = false
            };
            trayMenu.MenuItems.Add(trayFocusStop);
            trayMenu.MenuItems.Add("-");
            trayMenu.MenuItems.Add("退出小丝侑", delegate { Dispatcher.BeginInvoke(new Action(Close)); });

            tray = new System.Windows.Forms.NotifyIcon {
                Icon = ico,
                Text = "小丝侑 · 桌宠",
                ContextMenu = trayMenu,
                Visible = true
            };
            tray.MouseClick += delegate(object s, System.Windows.Forms.MouseEventArgs e) {
                if (e.Button == System.Windows.Forms.MouseButtons.Left) {
                    Dispatcher.BeginInvoke(new Action(delegate {
                        if (!IsVisible) Show();
                        Activate();
                        ShowChat();
                    }));
                }
            };
        }

        void ShowChat() {
            if (!IsVisible) Show();
            if (automaticMotion) Play("idle");
            if (!chat.IsVisible) { chat.Owner = this; chat.Show(); }
            chat.WindowState = WindowState.Normal; chat.Activate();
        }

        void ToggleChatWindow() {
            if (chat.IsVisible) {
                if (chat.IsActive) chat.Hide();
                else ShowChat();
            } else {
                ShowChat();
            }
        }

        void PrefillFromClipboardHotkey() {
            string text = "";
            try {
                if (Clipboard.ContainsText()) text = (Clipboard.GetText() ?? "").Trim();
            } catch (Exception) { }
            ShowChat();
            if (!String.IsNullOrEmpty(text)) {
                chat.PrefillActiveQuestion(text);
            }
        }

        IntPtr HotkeyHook(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled) {
            if (msg == WM_HOTKEY) {
                int id = wParam.ToInt32();
                if (id == HOTKEY_TOGGLE_CHAT) {
                    ToggleChatWindow();
                    handled = true;
                } else if (id == HOTKEY_PREFILL_CLIP) {
                    PrefillFromClipboardHotkey();
                    handled = true;
                }
            }
            return IntPtr.Zero;
        }

        static double NormalizeScale(double scale) {
            if (Math.Abs(scale - 0.54) < 0.03) return 0.54;
            if (Math.Abs(scale - 0.85) < 0.03) return 0.85;
            return 2.0 / 3.0;
        }

        void ApplyScale(double scale) {
            double nextScale = NormalizeScale(scale);
            double bottom = Top + Height;
            double centerX = Left + Width * 0.5;
            petScale = nextScale;
            double newWidth = 150 * petScale;
            double newHeight = 162.5 * petScale;
            var oldHost = Content as Grid;
            if (oldHost != null) oldHost.Children.Remove(sprite);
            Width = newWidth;
            Height = newHeight;
            Content = Theme.PetStage(sprite, petScale);
            Left = centerX - newWidth * 0.5;
            Top = bottom - newHeight;
            local.Ui.PetScale = petScale;
            local.Ui.HasPetPos = true;
            local.Ui.PetLeft = Left;
            local.Ui.PetTop = Top;
            local.SaveUi();
            Display();
        }

        void OpenFocusStartDialog(int defaultMinutes) {
            if (focusSecondsLeft > 0) {
                if (Ui.Confirm(this, "番茄钟正在运行", "当前还有一轮专注正在进行，要先结束它并开启新的一轮吗？")) {
                    StopFocus(false);
                } else {
                    return;
                }
            }
            bool hasVision = FocusGuard.HasEndpoint(local.Settings.Vision);
            bool hasText = FocusGuard.HasEndpoint(local.Settings.Text);
            var cfg = Ui.StartFocusDialog(this, lastFocusGoal, defaultMinutes, hasVision, hasText);
            if (cfg != null) StartFocus(cfg);
        }

        void StartFocus(FocusConfig cfg) {
            if (focusCts != null) { focusCts.Cancel(); focusCts.Dispose(); focusCts = null; }
            focusCts = new CancellationTokenSource();
            activeFocus = cfg;
            inspectionPaused = false;
            if (!String.IsNullOrWhiteSpace(cfg.Goal)) lastFocusGoal = cfg.Goal;

            focusMinutesTotal = cfg.Minutes;
            focusSecondsLeft = cfg.Minutes * 60;
            focusPaused = false;
            pauseSecondsLeft = 0;
            inspectingNow = false;
            focusCheckCount = 0;
            focusFocusedCount = 0;
            focusSlackCount = 0;
            consecutiveSlacks = 0;
            focusPlaqueAlert = false;
            petMovedForCatch = false;

            if (quietMode) {
                quietOverriddenByFocus = true;
                Opacity = 1.0;
            }

            if (focusTimer == null) {
                focusTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
                focusTimer.Tick += OnFocusTick;
            }
            if (automaticMotion) Play("idle");

            bool canInspect = cfg.MaxIntervalSec > 0 && (FocusGuard.HasEndpoint(local.Settings.Vision) || FocusGuard.HasEndpoint(local.Settings.Text));
            ScheduleNextInspection(cfg, 0);
            focusPlaque.StartSession(cfg.Goal, focusSecondsLeft, canInspect);
            UpdateFocusUi();
            focusTimer.Start();

            if (waiting == 0) Play("微笑");
            string tip = canInspect
                ? "专注开始！我会每隔几分钟悄悄检查一下你有没有摸鱼哦。"
                : "开始 " + cfg.Minutes + " 分钟倒计时啦，我会安静陪在旁边。";
            bubble.Say(tip, 3600);
        }

        void ScheduleNextInspection(FocusConfig cfg, int overrideSeconds) {
            if (cfg == null || cfg.MaxIntervalSec <= 0) {
                nextInspectInSec = 0;
                return;
            }
            if (overrideSeconds > 0) {
                nextInspectInSec = overrideSeconds;
                return;
            }
            int min = Math.Max(60, cfg.MinIntervalSec);
            int max = Math.Max(min, cfg.MaxIntervalSec);
            nextInspectInSec = random.Next(min, max + 1);
        }

        void ToggleFocusPause() {
            if (focusSecondsLeft <= 0) return;
            if (!focusPaused) {
                focusPaused = true;
                if (inspection != null) inspection.Cancel();
                pauseSecondsLeft = 180;
                bubble.Say("暂离缓冲开始，最多暂停 3 分钟哦。", 2800);
            } else {
                focusPaused = false;
                pauseSecondsLeft = 0;
                bubble.Say("欢迎回来，继续专心冲刺！", 2400);
            }
            UpdateFocusUi();
        }

        void TriggerManualInspect() {
            if (focusSecondsLeft <= 0 || inspectingNow) return;
            if (focusPaused || inspectionPaused) return;
            RunFocusInspectionAsync(true);
        }

        void OnFocusTick(object sender, EventArgs e) {
            if (focusPaused) {
                if (pauseSecondsLeft <= 1) {
                    focusPaused = false;
                    pauseSecondsLeft = 0;
                    bubble.Say("3 分钟缓冲到啦，我把番茄钟继续走起来了哦。", 3000);
                } else {
                    pauseSecondsLeft--;
                    UpdateFocusUi();
                    return;
                }
            }

            if (focusSecondsLeft <= 1) {
                StopFocus(true);
                return;
            }
            focusSecondsLeft--;

            if (activeFocus != null && activeFocus.MaxIntervalSec > 0 && !inspectionPaused && !inspectingNow && nextInspectInSec > 0) {
                nextInspectInSec--;
                if (nextInspectInSec <= 0) {
                    RunFocusInspectionAsync(false);
                }
            }
            UpdateFocusUi();
        }

        async void RunFocusInspectionAsync(bool manual) {
            if (focusSecondsLeft <= 0 || inspectingNow || focusPaused || inspectionPaused ||
                activeFocus == null || activeFocus.MaxIntervalSec <= 0) return;
            // 即使本次超时或中途暂停，也保留下一次调度。
            ScheduleNextInspection(activeFocus, 180);

            inspectingNow = true;
            var cts = CancellationTokenSource.CreateLinkedTokenSource(focusCts.Token);
            inspection = cts;
            var cfg = activeFocus;
            focusPlaque.SetInspecting(true);
            UpdateFocusUi();

            try {
                FocusVerdict verdict = await FocusGuard.InspectAsync(local, cfg, cts.Token);
                if (focusSecondsLeft <= 0 || (cts != null && cts.IsCancellationRequested)) return;

                if (!verdict.Checked) {
                    if (verdict.SkippedSelf) {
                        if (manual) bubble.Say("当前窗口已跳过，本次不计入统计。", 2800);
                        ScheduleNextInspection(cfg, 90);
                    } else if (verdict.Method == "error") {
                        if (manual) bubble.Say("抽查出错：" + verdict.Comment, 3600);
                        ScheduleNextInspection(cfg, 180);
                    } else {
                        ScheduleNextInspection(cfg, 180);
                    }
                    return;
                }

                focusCheckCount++;
                if (!verdict.IsSlacking) {
                    focusFocusedCount++;
                    consecutiveSlacks = 0;
                    focusPlaqueAlert = false;
                    focusBanner.Dismiss();
                    RestoreFromCatchPosition();
                    if (waiting == 0) Play(random.Next(2) == 0 ? "微笑" : "开心");
                    bubble.Say(verdict.Comment, 2500);
                    ScheduleNextInspection(cfg, 0);
                } else {
                    focusSlackCount++;
                    consecutiveSlacks++;
                    focusPlaqueAlert = true;
                    ScheduleNextInspection(cfg, 60);
                    bubble.HideImmediate();

                    if (consecutiveSlacks == 1) {
                        if (waiting == 0) Play("生气");
                        bubble.Say("抓到摸鱼啦！" + verdict.Comment, 6000);
                    } else if (consecutiveSlacks == 2) {
                        MoveToCatchCenter();
                        if (waiting == 0) Play("生气");
                        ShowCatchAlert(verdict, false);
                    } else {
                        bool minimized = cfg.AllowMinimize && FocusGuard.MinimizeWindow(verdict.WindowHandle);
                        MoveToCatchCenter();
                        if (waiting == 0) Play("生气");
                        ShowCatchAlert(verdict, minimized);
                    }
                }
            } catch (OperationCanceledException) {
                if (manual && !cts.IsCancellationRequested) bubble.Say("巡检请求超时，稍后再试。", 3200);
            } catch (Exception ex) {
                if (manual && !cts.IsCancellationRequested) bubble.Say("抽查暂时不可用：" + ex.Message, 3200);
            } finally {
                cts.Dispose();
                if (inspection == cts && activeFocus == cfg) {
                    inspection = null;
                    inspectingNow = false;
                    focusPlaque.SetInspecting(false);
                    UpdateFocusUi();
                }
            }
        }

        void ShowCatchAlert(FocusVerdict verdict, bool minimized) {
            focusBanner.ShowCatch(
                consecutiveSlacks,
                verdict.Comment,
                verdict.WindowTitle,
                minimized,
                delegate {
                    RestoreFromCatchPosition();
                },
                delegate {
                    RestoreFromCatchPosition();
                    consecutiveSlacks = 0;
                    if (focusSlackCount > 0) focusSlackCount--;
                    focusFocusedCount++;
                    focusPlaqueAlert = false;
                    ScheduleNextInspection(activeFocus, 0);
                    UpdateFocusUi();
                    if (waiting == 0) Play("微笑");
                    bubble.Say("原来是在查正经资料呀，那我放过你这一次～", 2600);
                });
        }

        void MoveToCatchCenter() {
            if (!petMovedForCatch) {
                preCatchLeft = Left;
                preCatchTop = Top;
                petMovedForCatch = true;
            }
            var screen = System.Windows.Forms.Screen.FromHandle(new WindowInteropHelper(this).Handle);
            var area = screen.WorkingArea;
            var source = PresentationSource.FromVisual(this);
            var toDip = source != null && source.CompositionTarget != null
                ? source.CompositionTarget.TransformFromDevice
                : Matrix.Identity;
            var min = toDip.Transform(new Point(area.Left, area.Top));
            var max = toDip.Transform(new Point(area.Right, area.Bottom));
            Left = min.X + ((max.X - min.X) - Width) * 0.5;
            Top = min.Y + (max.Y - min.Y) * 0.22;
            if (!IsVisible) Show();
            Topmost = true;
            Activate();
        }

        void RestoreFromCatchPosition() {
            if (!petMovedForCatch) return;
            petMovedForCatch = false;
            Left = preCatchLeft;
            Top = preCatchTop;
        }

        void RequestStopFocus() {
            if (focusSecondsLeft <= 0) return;
            int mm = focusSecondsLeft / 60;
            int ss = focusSecondsLeft % 60;
            string clock = mm.ToString("00") + ":" + ss.ToString("00");
            string goal = activeFocus != null ? activeFocus.Goal : "";
            if (Ui.ConfirmStopFocus(this, goal, clock)) {
                StopFocus(false);
            }
        }

        void StopFocus(bool completed) {
            if (focusCts != null) { focusCts.Cancel(); focusCts.Dispose(); focusCts = null; }
            if (focusTimer != null) focusTimer.Stop();
            int mins = focusMinutesTotal;
            int checks = focusCheckCount;
            int focused = focusFocusedCount;

            focusSecondsLeft = 0;
            focusMinutesTotal = 0;
            focusPaused = false;
            pauseSecondsLeft = 0;
            nextInspectInSec = 0;
            inspectingNow = false;
            focusPlaqueAlert = false;
            consecutiveSlacks = 0;
            activeFocus = null;
            inspection = null;

            focusBanner.Dismiss();
            focusPlaque.HidePlaque();
            RestoreFromCatchPosition();

            if (quietOverriddenByFocus) {
                quietOverriddenByFocus = false;
                if (quietMode && !IsMouseOver) Opacity = 0.45;
            }

            UpdateFocusUi();
            if (completed) {
                if (waiting == 0) Play("开心");
                string report = checks > 0
                    ? mins + " 分钟专注达成！巡检 " + checks + " 次，专注率 " + ((int)Math.Round(focused * 100.0 / checks)) + "%。"
                    : mins + " 分钟专注完成啦！起来喝口水、活动一下吧。";
                bubble.Say(report, 6000, delegate { ShowChat(); });
            } else {
                bubble.Say("好，这次专注先到这里。", 2600);
            }
        }

        void UpdateFocusUi() {
            bool active = focusSecondsLeft > 0;
            if (focusPauseMenu != null) {
                focusPauseMenu.IsEnabled = active;
                focusPauseMenu.Header = focusPaused ? "继续专注" : "暂停专注（3 分钟缓冲）";
            }
            inspectionToggle.IsEnabled = active && activeFocus.MaxIntervalSec > 0;
            inspectionToggle.Header = inspectionPaused ? "恢复巡检与截图" : "暂停巡检与截图";
            if (focusInspectMenu != null) {
                bool canInspect = active && activeFocus != null && activeFocus.MaxIntervalSec > 0
                    && !inspectingNow
                    && (FocusGuard.HasEndpoint(local.Settings.Vision) || FocusGuard.HasEndpoint(local.Settings.Text));
                focusInspectMenu.IsEnabled = canInspect && !inspectionPaused && !focusPaused;
            }
            if (focusStopMenu != null) focusStopMenu.IsEnabled = active;
            if (trayFocusStop != null) trayFocusStop.Enabled = active;
            if (!active) {
                sprite.ToolTip = DefaultToolTip;
                chat.SetFocusStatus(null, null);
                return;
            }
            int mm = focusSecondsLeft / 60;
            int ss = focusSecondsLeft % 60;
            string clock = mm.ToString("00") + ":" + ss.ToString("00");
            focusPlaque.SetSuspended(inspectionPaused, focusPaused);
            focusPlaque.UpdateState(focusSecondsLeft, Math.Max(1, focusMinutesTotal * 60), focusPaused, pauseSecondsLeft, focusPlaqueAlert);
            sprite.ToolTip = (focusPaused ? "专注已暂停：" : "专注进行中：") + clock + "（右击可暂停或结束）";
            chat.SetFocusStatus((focusPaused ? "已暂停 " : "专注 ") + clock, RequestStopFocus);
        }
        void Wear(string key){
            var sheet = LoadSheet(key+"-motion.png");
            int columns = sheet.PixelWidth / 192;
            gestureFrames = new BitmapSource[columns * (sheet.PixelHeight / 208)];
            for (int i = 0; i < gestureFrames.Length; i++) {
                var cell = new CroppedBitmap(sheet, new Int32Rect(i % columns * 192, i / columns * 208, 192, 208));
                cell.Freeze();
                gestureFrames[i] = cell;
            }
            costume=key=="original"?null:LoadSheet(key+".png");
            outfit=key;

            var thumbs = new Dictionary<string, ImageSource>();
            foreach (var g in PetGesture.All) {
                if (g.PreviewFrame >= 0 && g.PreviewFrame < gestureFrames.Length) {
                    thumbs[g.Name] = gestureFrames[g.PreviewFrame];
                }
            }
            var jumpThumb = gestureFrames[PetGesture.Jump.PreviewFrame];
            thumbs["jumping"] = jumpThumb;

            var runThumb = costume != null
                ? new CroppedBitmap(costume, new Int32Rect(8 % 4 * 192, 8 / 4 * 208, 192, 208))
                : new CroppedBitmap(atlas, new Int32Rect(0, 208, 192, 208));
            runThumb.Freeze();
            thumbs["run"] = runThumb;

            Theme.SetGestureThumbnails(thumbs);
            Theme.ApplyOutfit(key, costume ?? atlas);
        }
        static BitmapImage LoadSheet(string name){
            using(var stream=Assembly.GetExecutingAssembly().GetManifestResourceStream(name)){
                var image=new BitmapImage();image.BeginInit();image.CacheOption=BitmapCacheOption.OnLoad;
                image.StreamSource=stream;image.EndInit();image.Freeze();return image;
            }
        }
        void Display() {
            sprite.RenderTransformOrigin=new Point(.5,.5);
            sprite.RenderTransform=Transform.Identity;
            if(gesture!=null){
                int pose=gesture.Frames[frame];
                if (walk != null && walk.Direction < 0 && frame != 0 && frame != gesture.Frames.Length - 1)
                    sprite.RenderTransform = new ScaleTransform(-1, 1);
                sprite.Source=gestureFrames[pose];
            } else if (action == "jumping") {
                sprite.Source = gestureFrames[PetGesture.Jump.Frames[frame]];
            } else if (action == "running") {
                sprite.Source = gestureFrames[PetGesture.Thinking.Frames[frame]];
            } else if (action == "idle" && gaze != 4 && frame != 2 && frame != 3) {
                sprite.Source = gestureFrames[PetGesture.Gaze.Frames[gaze]];
            }else if(costume!=null){
                int pose=0;
                switch(action){
                    case "idle":pose=frame==2||frame==3?1:0;break;
                    case "running-right":
                    case "running-left":
                        // 衣服图集的后两行按落脚顺序存放完整的八帧跑步周期。
                        pose = 8 + frame;
                        if (action == "running-left") sprite.RenderTransform = new ScaleTransform(-1, 1);
                        break;
                    case "failed":pose=1;break;
                    case "review":pose=frame<2?6:7;break;
                }
                sprite.Source=new CroppedBitmap(costume,new Int32Rect(pose%4*192,pose/4*208,192,208));
            }else sprite.Source = new CroppedBitmap(atlas, new Int32Rect(frame * 192, rows[action] * 208, 192, 208));
            timer.Interval = TimeSpan.FromMilliseconds(timings[action][frame]);
        }
        void Rest() {
            idleDelay = random.Next(22000, 46001);
            idleTime.Restart();
        }
        string ChooseIdleAction() {
            bool night = CompanionCare.Night(DateTime.Now);
            var choices = new List<string>();
            var weights = new List<int>();
            foreach (var g in PetGesture.All) {
                int w = night ? g.NightWeight : g.DayWeight;
                if (w > 0) {
                    choices.Add(g.Name);
                    weights.Add(w);
                }
            }
            choices.Add("jumping");
            weights.Add(night ? 4 : 14);

            int total = 0;
            for (int i = 0; i < choices.Count; i++) {
                if (choices.Count > 1 && choices[i] == lastIdleAction) continue;
                total += weights[i];
            }
            if (total <= 0) return PetGesture.Walk.Name;

            int roll = random.Next(total);
            for (int i = 0; i < choices.Count; i++) {
                if (choices.Count > 1 && choices[i] == lastIdleAction) continue;
                roll -= weights[i];
                if (roll < 0) {
                    lastIdleAction = choices[i];
                    return choices[i];
                }
            }
            return PetGesture.Walk.Name;
        }
        void Play(string name, bool auto = false) {
            if(waiting>0 && name!="running")return;
            timer.Stop();
            if (travel.IsRunning) {
                CompositionTarget.Rendering -= MoveFrame; travel.Reset();
                if (action == "jumping") Top = originY;
            }
            walk = null;
            Rest();
            automaticMotion = auto || name == "stroll" || name == "hop";
            if (name == "stroll") name = PetGesture.Walk.Name;
            else if (name == "hop") name = "jumping";
            gesture = name == "落地" ? PetGesture.Landing : PetGesture.All.FirstOrDefault(g=>g.Name==name);
            if (name == "running") afterThinking = null;
            bool walking=gesture==PetGesture.Walk;
            action = name; frame = 0;
            // 原地表演也按实际经过的时间选帧，避免逐帧等待累积延迟。
            if (gesture != null && !walking) {
                duration = cycle = timings[action].Sum();
                Display();
                travel.Restart();
                CompositionTarget.Rendering += MoveFrame;
                return;
            }
            if (walking || name == "run" || name == "running-right" || name == "running-left" || name == "jumping") {
                originX = Left; originY = Top;
                var bounds = System.Windows.Forms.Screen.FromHandle(new WindowInteropHelper(this).Handle).WorkingArea;
                var toDip = PresentationSource.FromVisual(this).CompositionTarget.TransformFromDevice;
                var min = toDip.Transform(new Point(bounds.Left, bounds.Top));
                var max = toDip.Transform(new Point(bounds.Right, bounds.Bottom));
                double leftRoom = Math.Max(0, Left - min.X), rightRoom = Math.Max(0, max.X - Width - Left);
                if (walking) {
                    walk = PetWalk.Create(outfit, leftRoom, rightRoom, Width / 192, timings[action], random);
                    if (walk == null) { Play("idle"); return; }
                    duration = walk.Duration;
                    Display(); travel.Restart(); CompositionTarget.Rendering += MoveFrame; return;
                }
                double stride = (automaticMotion ? random.Next(44, 81) : 240) * petScale;
                if (name == "run") action = rightRoom >= leftRoom ? "running-right" : "running-left";
                distance = action == "jumping" ? Math.Min((automaticMotion ? random.Next(18, 31) : 60) * petScale, Math.Max(0, Top - min.Y)) :
                    action == "running-right" ? Math.Min(stride, rightRoom) : -Math.Min(stride, leftRoom);
                cycle = timings[action].Sum(); duration = action == "jumping" ? cycle : cycle * 2;
                Display(); travel.Restart(); CompositionTarget.Rendering += MoveFrame; return;
            }
            Display(); timer.Start();
        }
        void MoveFrame(object sender, EventArgs args) {
            if (walk != null) {
                double time = Math.Min(duration, travel.Elapsed.TotalMilliseconds);
                int pose;
                Left = originX + walk.Sample(time, out pose);
                if (time == duration) { Play("idle"); return; }
                if (pose != frame) { frame = pose; Display(); }
                return;
            }
            int elapsed = (int)Math.Min(duration, travel.ElapsedMilliseconds);
            if (action == "jumping") {
                // 蓄力结束后起跳，在落地帧之前回到原高度。
                double phase = Math.Max(0, Math.Min(1, (elapsed - 200) / 400.0));
                Top = originY - distance * 4 * phase * (1 - phase);
            } else if (gesture == null) {
                double phase = elapsed / (double)duration;
                double progress = phase * phase * (3 - 2 * phase);
                Left = originX + distance * progress;
            }
            if (elapsed == duration) { Play("idle"); return; }
            int position = elapsed % cycle, next = 0;
            while (position >= timings[action][next]) position -= timings[action][next++];
            if (next != frame) { frame = next; Display(); }
        }
        public class Motion { public Dictionary<string, Animation> animations { get; set; } }
        public class Animation { public int[] durations_ms { get; set; } }
    }
}
