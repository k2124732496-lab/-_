// 桌宠入口，使用现有图集与动作时长播放动画，支持拖动和点击聊天。
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Windows.Interop;
using System.IO;
using System.Reflection;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace Xiaosiyou {
    partial class Pet : Window {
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
        readonly FocusController focus;
        readonly Stopwatch travel = new Stopwatch();
        readonly Stopwatch idleTime = new Stopwatch();
        readonly Random random = new Random();
        int idleDelay;
        bool automaticMotion;
        double originX, originY, distance;
        int duration;
        readonly Dictionary<string, int[]> timings = new Dictionary<string, int[]>();
        readonly LocalChat local;
        internal readonly PetLife life;
        readonly ChatDesk chat;
        readonly PetBubble bubble;
        System.Windows.Forms.NotifyIcon tray;
        int waiting;
        readonly Dictionary<string, int> waitingByCharacter = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        readonly Dictionary<PetGesture, BitmapSource[]> clips = new Dictionary<PetGesture, BitmapSource[]>();
        readonly LinkedList<PetGesture> warmClipLru = new LinkedList<PetGesture>();
        readonly Dictionary<PetGesture, LinkedListNode<PetGesture>> warmClipNodes = new Dictionary<PetGesture, LinkedListNode<PetGesture>>();
        readonly Queue<PetGesture> preloadQueue = new Queue<PetGesture>();
        readonly HashSet<PetGesture> preloadPending = new HashSet<PetGesture>();
        bool preloadRunning;
        int warmClipFrames;
        PetGesture lastMotionClip;
        const int MaxWarmClips = 6;
        const int MaxWarmClipFrames = 180;
        static readonly PetGesture[] HotPreloadClips = { PetGesture.Walk, PetGesture.Run, PetGesture.Drag, PetGesture.Landing };
        static readonly PetGesture[] JumpFollowups = { PetGesture.Fall, PetGesture.DangleSit, PetGesture.EdgeGrab };
        static readonly PetGesture[] EdgeGrabFollowups = { PetGesture.Climb, PetGesture.Vault, PetGesture.DangleSit, PetGesture.Fall };
        static readonly PetGesture[] ClimbFollowups = { PetGesture.Vault, PetGesture.DangleSit, PetGesture.Fall };
        static readonly PetGesture[] VaultFollowups = { PetGesture.DangleSit, PetGesture.Fall };
        static readonly PetGesture[] TopHangFollowups = { PetGesture.Fall, PetGesture.Dizzy };
        static readonly PetGesture[] DragFollowups = { PetGesture.ShakePanic, PetGesture.Fall, PetGesture.EdgeGrab, PetGesture.Dizzy };
        static readonly PetGesture[] FallFollowups = { PetGesture.Dizzy, PetGesture.EdgeGrab };
        static readonly PetGesture[] DangleSitFollowups = { PetGesture.Fall };
        string outfit;
        SkinPack activeSkin;
        PetGesture gesture;
        PetWalk walk;
        string action = "idle";
        int frame;
        Point start;
        bool dragging;
        volatile int outfitGeneration;
        string lastIdleAction, afterThinking;
        int gaze = 4;
        readonly ScaleTransform gazeBreathScale = new ScaleTransform(1, 1);
        readonly RotateTransform gazeBreathRotate = new RotateTransform(0);
        readonly TranslateTransform gazeBreathShift = new TranslateTransform(0, 0);
        readonly TransformGroup gazeBreathTransform = new TransformGroup();
        readonly Stopwatch dragTime = new Stopwatch();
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
            string dataDirectory = AppDomain.CurrentDomain.BaseDirectory;
#if INSTALLED
            dataDirectory = Directory.CreateDirectory(Path.Combine(dataDirectory, "Data")).FullName;
#endif
            local = new LocalChat(dataDirectory);
            life = new PetLife(local);
            local.Life = life;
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
            Theme.ApplyReadability(local.Ui.FontScale, local.Ui.HighContrast);

            timings["idle"] = PetGesture.Breath.Delays;
            timings["小跑"] = PetGesture.Run.Delays;
            timings["jumping"] = PetGesture.Jump.Delays;
            timings["落地"] = PetGesture.Landing.Delays;
            timings["running"] = PetGesture.Thinking.Delays;
            if (PetGesture.BuiltIn != null) {
                foreach (var entry in PetGesture.BuiltIn) timings[entry.Name] = entry.Delays;
            }
            InitSkins(dataDirectory);

            gazeBreathTransform.Children.Add(gazeBreathScale);
            gazeBreathTransform.Children.Add(gazeBreathRotate);
            gazeBreathTransform.Children.Add(gazeBreathShift);

            Content = Theme.PetStage(sprite, petScale);
            bubble = new PetBubble(this);
            focus = new FocusController(this);
            InitTray();

            KeyDown += delegate(object sender, KeyEventArgs e) {
                if (e.Key == Key.Enter) { ShowChat(); e.Handled = true; }
            };
            sprite.ToolTip = DefaultToolTip;
            chat = new ChatDesk(local, OnChatSignal);
            InitInbox();
            chat.BackgroundReplyReady += delegate(Conversation conv, string preview) {
                if (TryDeferReply(conv)) return;
                Notify(Cue.Reply);
                string cid = CharacterCatalog.NormalizeId(conv != null ? conv.CharacterId : null);
                string prefix = "[" + CharacterCatalog.Name(cid) + "] 回完啦：";
                bubble.Say(prefix + preview, 5500, delegate {
                    ShowChat();
                    chat.OpenConversation(conv);
                });
            };
            chat.Activated += delegate { Settle(); };
            chat.Deactivated += delegate { Rest(); };
            MouseEnter += delegate {
                Rest();
                patWindow.Reset();
                ahogeWindow.Reset();
                if (quietMode) Opacity = 1.0;
            };
            MouseLeave += delegate {
                patWindow.Reset();
                ahogeWindow.Reset();
                StopHeadpatLoop();
                if (quietMode && !focus.Active) Opacity = 0.45;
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
                timer.Stop();
                CompositionTarget.Rendering -= MoveFrame;
                ResetClipCache();
                AssistantDesk.Shutdown();
                chat.ShutdownClose();
                focus.Close();
                if (bubble != null) bubble.Close();
                if (tray != null) { tray.Visible = false; tray.Dispose(); tray = null; }
            };
            var menu = new ContextMenu();
            var open = Theme.MenuEntry("打开聊天", "chat"); open.FontWeight = FontWeights.SemiBold; open.Click += delegate { ShowChat(); };
            var feed = Theme.MenuEntry("投喂小点心", "sparkle"); feed.Click += delegate { TriggerFeedFromMenu(); };
            var exit = Theme.MenuEntry("退出小丝侑", "exit", true); exit.Click += delegate { Close(); };
            menu.Items.Add(open);
            menu.Items.Add(feed);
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
                if (entry == PetGesture.Prop) {
                    UpdatePropMenuItem(item);
                    actions.SubmenuOpened += delegate { UpdatePropMenuItem(item); };
                    item.Click += delegate { TriggerPropFromMenu(); };
                } else {
                    item.Click += delegate { Play(entry.Name); };
                }
                actions.Items.Add(item);
            }
            var jump = Theme.MenuEntry("跳一下", "jump"); jump.Click += delegate { Play("jumping"); };
            var run = Theme.MenuEntry("跑一段", "run"); run.Click += delegate { Play("run"); };
            actions.Items.Add(jump); actions.Items.Add(run);
            actions.Items.Add(new Separator());
            var randomPlay = Theme.MenuEntry("随机来一个");
            randomPlay.Click += delegate {
                var pool = PetGesture.All
                    .Where(g => g != PetGesture.Prop || activeSkin == null || !activeSkin.IsRole || activeSkin.Has(PetGesture.Prop))
                    .Select(g => g.Name).Concat(new[] { "jumping", "run" }).ToArray();
                Play(pool[random.Next(pool.Length)]);
            };
            actions.Items.Add(randomPlay);
            AddCustomMenu(menu);
            AddSkinMenu(menu);
            focus.AddMenu(menu);
            life.AddMenu(menu, this);
            InitSurfaces(menu);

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
                Opacity = (quietMode && !focus.Active && !IsMouseOver) ? 0.45 : 1.0;
                if (quietMode) {
                    gaze = 4;
                    if (automaticMotion) Play("idle");
                    else if (action == "idle") Display();
                }
            };
            menu.Items.Add(quietItem);
            var audio = Theme.MenuEntry("提示音");
            string[] modes = { "静音", "轻提示音", "本地中文语音" };
            for (int i = 0; i < modes.Length; i++) {
                int mode = i;
                var choice = Theme.MenuEntry(modes[i]);
                choice.IsCheckable = true;
                choice.IsChecked = local.Ui.SoundMode == mode;
                choice.Click += delegate {
                    local.Ui.SoundMode = mode;
                    local.SaveUi();
                    foreach (MenuItem item in audio.Items) item.IsChecked = item == choice;
                };
                audio.Items.Add(choice);
            }
            menu.Items.Add(audio);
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
                life.Tick(action, focus.Resting);
                bool available = IsVisible && action == "idle" && !chat.IsBusy && !chat.InUse &&
                    !dragging && !IsSurfaceBusy && !IsMouseCaptured && !menu.IsOpen && !bubble.IsVisible &&
                    !patLoopActive && !cheekHolding;
                string tip = care.Tick(!quietMode && !local.Ui.DisableCare && !focus.Focusing, available);
                if (tip != null) {
                    bubble.Say(tip, 5500);
                    Play(CompanionCare.Night(DateTime.Now) ? "打哈欠" : "微笑", true);
                }
            };
            careTimer.Start();
            Closed += delegate { careTimer.Stop(); };

            menu.Items.Add(new Separator());
            menu.Items.Add(exit); ContextMenu = menu;
            InitInteraction();
            MouseDown += OnPetMouseDown;
            var pointer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(100) };
            MouseLeftButtonDown += OnPetMouseLeftButtonDown;
            LostMouseCapture += OnPetLostMouseCapture;
            MouseMove += delegate(object sender, MouseEventArgs e) { OnPetMouseMove(sender, e, pointer, menu); };
            MouseLeftButtonUp += OnPetMouseLeftButtonUp;
            timer.Tick += MoveFrame;
            pointer.Tick += OnPetPointerTick;
            pointer.Start();
            Closed += delegate { pointer.Stop(); };
            // 首次显示窗口后再开始计时，启动和资源加载不会跳过抬手阶段。
            Play("idle");
            ContentRendered += StartGreeting;
        }
        void Notify(Cue cue) {
            if (!quietMode) PetSound.Play(local.Ui.SoundMode, cue);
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
            InterruptSurface();
            StopInteractionTimers();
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
            focus.AddTray(trayMenu);
            trayMenu.MenuItems.Add("-");
            trayMenu.MenuItems.Add("退出小丝侑", delegate { Dispatcher.BeginInvoke(new Action(Close)); });

            tray = new System.Windows.Forms.NotifyIcon {
                Icon = ico,
                Text = FormatTrayTitle(),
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
            Settle();
            if (!chat.IsVisible) chat.Show();
            if (chat.WindowState == WindowState.Minimized) chat.WindowState = WindowState.Normal;
            chat.Activate();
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
            InterruptSurface();
            StopInteractionTimers();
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

        void SavePetPosition() {
            local.Ui.HasPetPos = true;
            local.Ui.PetLeft = Left;
            local.Ui.PetTop = Top;
            local.SaveUi();
        }

        void Wear(string key) {
            ApplySkin(key, null);
        }

        // 按会话所属角色分别统计思考中数量，后台角色不驱动当前桌宠动作也不代演表情。
        void OnChatSignal(Conversation conv, string signal) {
            if (String.IsNullOrEmpty(signal)) return;
            string cid = CharacterCatalog.NormalizeId(conv != null ? conv.CharacterId : null);
            bool isCurrent = String.Equals(cid, CharacterCatalog.ActiveId, StringComparison.OrdinalIgnoreCase);

            if (signal == "running") {
                int next = WaitingCountFor(cid) + 1;
                waitingByCharacter[cid] = next;
                if (isCurrent) {
                    waiting = next;
                    if (waiting == 1 && !dragging && action != "落地") Play("running");
                }
                return;
            }
            if (signal == "finished") {
                int prev = WaitingCountFor(cid);
                int next = prev > 0 ? prev - 1 : 0;
                if (next > 0) waitingByCharacter[cid] = next;
                else waitingByCharacter.Remove(cid);
                if (isCurrent) waiting = next;
                return;
            }
            if (!isCurrent) return;
            if (waiting == 0 && (action == "running" || dragging || action == "落地")) afterThinking = signal;
            else if (waiting == 0) Play(signal);
        }

        int WaitingCountFor(string characterId) {
            int count;
            return waitingByCharacter.TryGetValue(CharacterCatalog.NormalizeId(characterId), out count) ? count : 0;
        }

        string FormatTrayTitle() {
            string title = CharacterCatalog.Name(CharacterCatalog.ActiveId) + " · 桌宠";
            return title.Length > 63 ? title.Substring(0, 63) : title;
        }

        // 新版角色按主包 PropName 刷新专属道具菜单项，当前装无道具图则隐藏；非角色包沿用原逻辑。
        void UpdatePropMenuItem(MenuItem item) {
            if (item == null) return;
            if (activeSkin == null || !activeSkin.IsRole) {
                item.Header = PetGesture.Prop.Title;
                item.Visibility = Visibility.Visible;
                return;
            }
            if (!activeSkin.Has(PetGesture.Prop)) {
                item.Visibility = Visibility.Collapsed;
                return;
            }
            SkinPack main = CharacterCatalog.Main(activeSkin.CharacterId);
            item.Header = main != null
                ? (!String.IsNullOrWhiteSpace(main.PropName) ? main.PropName.Trim() : PetGesture.Prop.Name)
                : PetGesture.Prop.Title;
            item.Visibility = Visibility.Visible;
        }

        // 菜单触发专属道具：新版角色优先读取主包 PropReply 且无图不触发，非角色包保持原样。
        void TriggerPropFromMenu() {
            if (activeSkin == null || !activeSkin.IsRole) {
                TriggerPropFromUser();
                return;
            }
            if (!activeSkin.Has(PetGesture.Prop)) return;
            SkinPack main = CharacterCatalog.Main(activeSkin.CharacterId);
            if (main == null) {
                TriggerPropFromUser();
                return;
            }
            if (dragging || waiting > 0) return;
            StopHeadpatLoop();
            Play(PetGesture.Prop.Name);
            string customReply = !String.IsNullOrWhiteSpace(main.PropReply) ? main.PropReply.Trim() : null;
            if (!String.IsNullOrEmpty(customReply)) {
                if (life != null) life.Interact("专属道具");
                if (!quietMode) bubble.Say(customReply, 2700);
                return;
            }
            TriggerInteractionFeedback("专属道具", null, 2700);
        }

        void UpdateCharacterChrome() {
            string title = CharacterCatalog.Name(CharacterCatalog.ActiveId) + " · 桌宠";
            Title = title;
            if (tray != null) tray.Text = title.Length > 63 ? title.Substring(0, 63) : title;
        }

        // 应用内置基底、旧版皮肤或新角色/服装包，同步目录、独立养成态与头像且不改动只读宿主引用。
        void ApplySkin(string baseKey, SkinPack pack) {
            string key = !String.IsNullOrEmpty(baseKey) ? baseKey : (pack != null ? pack.BaseOutfit : "original");
            if (String.IsNullOrEmpty(key) || !SkinPack.BaseNames.ContainsKey(key)) key = "original";
            BitmapSource costume;
            BitmapSource avatar = null;
            var thumbs = new Dictionary<string, ImageSource>();
            if (pack != null && pack.Idle != null) {
                costume = pack.Idle;
                avatar = pack.Avatar;
                foreach (var g in PetGesture.All) thumbs[g.Name] = pack.Idle;
                thumbs["jumping"] = pack.Idle;
                thumbs["run"] = pack.Idle;
            } else {
                var previews = LoadSheet(key + "-preview.png");
                costume = LoadSheet(key + ".png");
                foreach (var g in PetGesture.All) thumbs[g.Name] = Cell(previews, g.PreviewFrame);
                thumbs["jumping"] = Cell(previews, PetGesture.Jump.PreviewFrame);
                thumbs["run"] = Cell(previews, PetGesture.Run.PreviewFrame);
            }

            string prevCharacterId = CharacterCatalog.ActiveId;
            outfit = key;
            activeSkin = pack;
            if (pack == null) {
                lastBuiltInOutfit = key;
                CharacterCatalog.SetBuiltInSheet(key, costume);
            }
            ResetCustom();
            ResetClipCache();
            ResetSurfacePoseState();
            CharacterCatalog.Select(pack);
            string nextCharacterId = CharacterCatalog.ActiveId;
            if (life != null) life.SwitchCharacter(nextCharacterId);
            if (!String.Equals(prevCharacterId, nextCharacterId, StringComparison.OrdinalIgnoreCase)) {
                afterThinking = null;
                waiting = WaitingCountFor(nextCharacterId);
            }
            Theme.SetGestureThumbnails(thumbs);
            Theme.ApplyOutfit(key, costume, avatar);
            UpdateCharacterChrome();
            PreloadHotMotionClips();
        }
        static BitmapImage LoadSheet(string name){
            using(var stream=Assembly.GetExecutingAssembly().GetManifestResourceStream(name)){
                var image=new BitmapImage();image.BeginInit();image.CacheOption=BitmapCacheOption.OnLoad;
                image.StreamSource=stream;image.EndInit();image.Freeze();return image;
            }
        }
        static BitmapSource Cell(BitmapSource sheet, int index) {
            int columns = sheet.PixelWidth / 192;
            var cell = new CroppedBitmap(sheet, new Int32Rect(index % columns * 192, index / columns * 208, 192, 208));
            cell.Freeze();
            return cell;
        }

        static BitmapSource[] SliceSheet(BitmapSource sheet, int count) {
            var frames = new BitmapSource[count];
            for (int i = 0; i < count; i++) frames[i] = Cell(sheet, i);
            return frames;
        }

        static bool IsHotClip(PetGesture clip) {
            return clip == PetGesture.Breath || clip == PetGesture.Gaze ||
                clip == PetGesture.Walk || clip == PetGesture.Run ||
                clip == PetGesture.Drag || clip == PetGesture.Landing;
        }

        // 按 SkinPack 优先加载外部单帧静态或 8 列图集，返回 null 时回退基底内嵌资源。
        static BitmapSource[] DecodeClipFrames(string outfitKey, SkinPack pack, PetGesture clip) {
            int count = SkinPack.FrameCount(clip);
            BitmapSource sheet = pack != null ? pack.LoadSheet(clip) : null;
            if (sheet != null) {
                if (sheet.PixelWidth == 192 && sheet.PixelHeight == 208) {
                    var repeated = new BitmapSource[count];
                    for (int i = 0; i < count; i++) repeated[i] = sheet;
                    return repeated;
                }
                return SliceSheet(sheet, count);
            }
            var baseSheet = LoadSheet(outfitKey + "-" + clip.Frames[0] + ".png");
            return SliceSheet(baseSheet, count);
        }

        // 切装或退出时递增代数并清空缓存与待解码队列，防止旧服装结果回填污染。
        void ResetClipCache() {
            outfitGeneration++;
            clips.Clear();
            warmClipLru.Clear();
            warmClipNodes.Clear();
            warmClipFrames = 0;
            lastMotionClip = null;
            preloadQueue.Clear();
            preloadPending.Clear();
        }

        // 后台预解码走跑与拖拽落地等高频冻结图集，避免同向走跑切换时同步卡顿。
        void PreloadHotMotionClips() {
            EnqueuePreload(HotPreloadClips);
        }

        // 按动作连续路径后台预热后续片段，减少起跳、抓边攀爬翻窗与拖拽下落切换卡顿。
        void PreloadFollowupClips(PetGesture clip) {
            if (clip == PetGesture.Jump) EnqueuePreload(JumpFollowups);
            else if (clip == PetGesture.EdgeGrab) EnqueuePreload(EdgeGrabFollowups);
            else if (clip == PetGesture.Climb) EnqueuePreload(ClimbFollowups);
            else if (clip == PetGesture.Vault) EnqueuePreload(VaultFollowups);
            else if (clip == PetGesture.TopHang || clip == PetGesture.ShakePanic) EnqueuePreload(TopHangFollowups);
            else if (clip == PetGesture.Drag) EnqueuePreload(DragFollowups);
            else if (clip == PetGesture.Fall) EnqueuePreload(FallFollowups);
            else if (clip == PetGesture.DangleSit) EnqueuePreload(DangleSitFollowups);
        }

        void EnqueuePreload(PetGesture[] targets) {
            if (targets == null || targets.Length == 0 || String.IsNullOrEmpty(outfit)) return;
            for (int i = 0; i < targets.Length; i++) {
                PetGesture clip = targets[i];
                if (clip == null || clips.ContainsKey(clip)) continue;
                if (preloadPending.Add(clip)) {
                    preloadQueue.Enqueue(clip);
                }
            }
            PumpPreload();
        }

        // UI 线程串行派发单次后台解码，后台不触碰任何 UI 字段，始终最多一个 worker。
        void PumpPreload() {
            if (preloadRunning || preloadQueue.Count == 0 || String.IsNullOrEmpty(outfit) ||
                Dispatcher.HasShutdownStarted || Dispatcher.HasShutdownFinished) return;
            while (preloadQueue.Count > 0) {
                PetGesture clip = preloadQueue.Dequeue();
                if (clips.ContainsKey(clip)) {
                    preloadPending.Remove(clip);
                    continue;
                }
                preloadRunning = true;
                int generation = outfitGeneration;
                string targetOutfit = outfit;
                SkinPack targetSkin = activeSkin;
                PetGesture targetClip = clip;
                Dispatcher ui = Dispatcher;
                ThreadPool.QueueUserWorkItem(delegate {
                    BitmapSource[] decoded = null;
                    try {
                        decoded = DecodeClipFrames(targetOutfit, targetSkin, targetClip);
                    } catch (Exception) { }
                    if (!ui.HasShutdownStarted && !ui.HasShutdownFinished) {
                        ui.BeginInvoke(new Action(delegate { CompletePreload(generation, targetClip, decoded); }));
                    }
                });
                return;
            }
        }

        void CompletePreload(int generation, PetGesture clip, BitmapSource[] frames) {
            preloadRunning = false;
            if (generation == outfitGeneration) {
                preloadPending.Remove(clip);
                if (frames != null && !clips.ContainsKey(clip)) {
                    StoreClip(clip, frames);
                }
            }
            PumpPreload();
        }

        void TouchWarmClip(PetGesture clip) {
            LinkedListNode<PetGesture> node;
            if (warmClipNodes.TryGetValue(clip, out node) && node != warmClipLru.Last) {
                warmClipLru.Remove(node);
                warmClipLru.AddLast(node);
            }
        }

        // 核心热集常驻，非热点动作按组数与总帧数双上限做 LRU 淘汰。
        void StoreClip(PetGesture clip, BitmapSource[] frames) {
            if (clips.ContainsKey(clip)) return;
            clips.Add(clip, frames);
            if (IsHotClip(clip)) return;
            warmClipNodes[clip] = warmClipLru.AddLast(clip);
            warmClipFrames += frames.Length;
            TrimWarmClips(clip);
        }

        void TrimWarmClips(PetGesture preserve) {
            var node = warmClipLru.First;
            while (node != null && (warmClipLru.Count > MaxWarmClips || warmClipFrames > MaxWarmClipFrames)) {
                var next = node.Next;
                PetGesture victim = node.Value;
                if (victim != preserve && victim != lastMotionClip) {
                    warmClipLru.Remove(node);
                    warmClipNodes.Remove(victim);
                    BitmapSource[] removed;
                    if (clips.TryGetValue(victim, out removed)) {
                        warmClipFrames -= removed.Length;
                        clips.Remove(victim);
                    }
                }
                node = next;
            }
        }

        BitmapSource MotionFrame(PetGesture clip, int index) {
            bool switched = clip != lastMotionClip;
            if (switched) lastMotionClip = clip;
            BitmapSource[] frames;
            if (!clips.TryGetValue(clip, out frames)) {
                frames = DecodeClipFrames(outfit, activeSkin, clip);
                StoreClip(clip, frames);
            } else if (switched && !IsHotClip(clip)) {
                TouchWarmClip(clip);
            }
            if (switched) PreloadFollowupClips(clip);
            return frames[index];
        }

        void ShowDragStartFrame() {
            sprite.RenderTransformOrigin = new Point(0.5, 0.5);
            sprite.RenderTransform = Transform.Identity;
            sprite.Source = MotionFrame(PetGesture.Drag, 0);
        }

        int ComputeGaze() {
            if (quietMode || !IsVisible) return 4;
            Point p = Mouse.GetPosition(this);
            double dx = p.X - Width * 0.5, dy = p.Y - Height * 0.39;
            int next = 4;
            if (dx * dx + dy * dy < Width * Width * 9)
                next += (Math.Abs(dx) > Width * 0.11 ? Math.Sign(dx) : 0)
                    + (Math.Abs(dy) > Height * 0.1 ? 3 * Math.Sign(dy) : 0);
            return next;
        }

        static readonly ScaleTransform Mirror = new ScaleTransform(-1, 1);
        void Display() {
            if (dragging) return;
            if (DisplayCustom()) return;
            if (gesture != null || action == "jumping" || action == "running") {
                sprite.RenderTransformOrigin = new Point(0.5, 0.5);
                int index = frame;
                bool flip = false;
                if (walk != null && walk.Direction < 0 && gesture != null) {
                    // 左转时只镜像侧身，正面转身帧附在步态图集末尾。
                    int count = gesture.Frames.Length;
                    if (frame == 1 || frame == 2) index = count + frame - 1;
                    else if (frame == count - 3 || frame == count - 2) index = count + 2 + (frame - (count - 3));
                    else flip = frame > 2 && frame < count - 3;
                }
                sprite.RenderTransform = flip ? Mirror : Transform.Identity;
                if (gesture != null) sprite.Source = MotionFrame(gesture, index);
                else if (action == "jumping") sprite.Source = MotionFrame(PetGesture.Jump, frame);
                else sprite.Source = MotionFrame(PetGesture.Thinking, frame);
                return;
            }

            // 待机注视期间保持呼吸微起伏与第 23 帧自然眨眼，防止注视时定格卡住。
            if (gaze != 4) {
                double phase = (double)frame / Math.Max(1, timings["idle"].Length);
                double breath = Math.Sin(Math.PI * phase);
                double sway = Math.Sin(2 * Math.PI * phase);
                int gazeX = gaze % 3 - 1;
                int gazeY = gaze / 3 - 1;
                sprite.RenderTransformOrigin = new Point(0.5, 0.96);
                gazeBreathScale.ScaleY = 1.0 + 0.012 * breath * breath;
                gazeBreathRotate.Angle = 0.45 * sway + (frame == 23 ? gazeX * 1.6 : 0);
                gazeBreathShift.X = frame == 23 ? gazeX * 0.8 : 0;
                gazeBreathShift.Y = frame == 23 ? gazeY * 0.6 : 0;
                sprite.RenderTransform = gazeBreathTransform;
                sprite.Source = frame == 23 ? MotionFrame(PetGesture.Breath, 23) : MotionFrame(PetGesture.Gaze, gaze);
                return;
            }

            sprite.RenderTransformOrigin = new Point(0.5, 0.5);
            sprite.RenderTransform = Transform.Identity;
            sprite.Source = MotionFrame(PetGesture.Breath, frame);
        }
        void Rest() {
            idleDelay = life.IdleDelay(random, focus.Resting);
            idleTime.Restart();
        }
    }
}
