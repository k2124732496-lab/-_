// 所有对话共用的任务队列、独立悬浮条、ADMIN 降级协调、统一影响确认与急停逻辑。
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using Forms = System.Windows.Forms;

namespace Xiaosiyou {
    static partial class AssistantDesk {
        public static volatile DeskJob Current;
        public static volatile string ActiveConversationId;
        static readonly Queue<DeskJob> queue = new Queue<DeskJob>();
        static readonly List<DeskJob> parallel = new List<DeskJob>();
        static readonly object stateLock = new object();
        static volatile bool hold, emergency;
        static AssistantInput input;
        static Window bar, question;
        static TextBlock status;
        static Button resume, closeAdminBtn;
        static string last = "";
        static bool running;

        internal const string NoAdminOffShortcutText = "未注册（请用按钮关闭）";
        internal static Func<DeskJob, string, string, bool> ConfirmHandlerForTest;
        // 专注免打扰收纳回调：仅用于正常完成的任务报告；返回 true 表示延后到未读标记。
        internal static Func<DeskJob, Action, bool> DeferResultHandler;

        public static bool Stopped { get { return emergency; } }
        public static bool Busy { get { return Current != null; } }
        public static string EmergencyShortcut { get { return input != null && input.Shortcut != null ? input.Shortcut : "Ctrl + Alt + Esc"; } }

        internal static string FormatAdminOffShortcut(bool inputInitialized, string registeredShortcut) {
            if (inputInitialized && !String.IsNullOrWhiteSpace(registeredShortcut)) {
                return registeredShortcut.Trim();
            }
            return NoAdminOffShortcutText;
        }

        public static string AdminOffShortcut {
            get { return FormatAdminOffShortcut(input != null, input != null ? input.AdminOffShortcut : null); }
        }

        static void Dispatch(Action action) {
            var app = Application.Current;
            if (app != null && !app.Dispatcher.HasShutdownStarted)
                app.Dispatcher.BeginInvoke(DispatcherPriority.Send, action);
        }

        // 其他物理用户输入：立即暂停当前任务并取消可控运行中的命令，需手动恢复。
        public static void UserInput() {
            var job = Current;
            if (job == null || job.Paused || job.Asking || job.Ended) return;
            job.Paused = true;
            hold = true;
            bool hadCommand = job.CommandRunning;
            job.CancelControllableCommand();
            if (job.Request != null) {
                try { job.Request.Cancel(); } catch (ObjectDisposedException) { }
            }
            Dispatch(delegate {
                if (Current == job && job.Paused) {
                    string msg = hadCommand
                        ? "已手动接管并尝试停止正在运行的命令；无法确认外部工作是否完全停止，请核对后手动点继续。"
                        : "已手动接管，检查当前窗口后点继续。";
                    Help(job, msg);
                }
            });
        }

        // 独立快捷键关闭当前对话 ADMIN：仅针对当前执行中的 ADMIN 任务或当前活跃对话，绝不任意降级其他排队对话，不触发普通接管，不误杀正在运行的命令。
        public static void CloseCurrentAdminByHotkey() {
            string targetConv = null;
            var cur = Current;
            if (cur != null && cur.IsAdminEffective) {
                targetConv = cur.Record.Conversation;
            } else if (!String.IsNullOrEmpty(ActiveConversationId) && AdminSessions.IsEnabled(ActiveConversationId)) {
                targetConv = ActiveConversationId;
            }
            if (!String.IsNullOrEmpty(targetConv)) {
                RevokeConversationAdmin(targetConv, "快捷键关闭");
            }
        }

        // 关闭指定对话的 ADMIN 授权：永久降级该对话当前和排队中的任务，不改队列顺序，不影响其他对话，不终止已启动命令。
        public static int RevokeConversationAdmin(string conversationId, string reason) {
            if (String.IsNullOrEmpty(conversationId)) return 0;
            AdminSessions.Disable(conversationId);
            int downgraded = 0;
            var cur = Current;
            if (cur != null && String.Equals(cur.Record.Conversation, conversationId, StringComparison.Ordinal)) {
                if (cur.DowngradeToNormal(reason)) downgraded++;
            }
            List<DeskJob> queuedSnapshot;
            lock (stateLock) { queuedSnapshot = queue.ToList(); }
            foreach (var item in queuedSnapshot) {
                if (String.Equals(item.Record.Conversation, conversationId, StringComparison.Ordinal)) {
                    if (item.DowngradeToNormal(reason)) downgraded++;
                }
            }
            if (downgraded > 0) {
                last = "已关闭该对话 ADMIN，对应任务已永久降级为普通流程";
            }
            Refresh();
            return downgraded;
        }

        // 删除对话时清除该对话的 ADMIN 授权并降级其未完成任务。
        public static void OnConversationDeleted(string conversationId) {
            if (String.IsNullOrEmpty(conversationId)) return;
            AdminSessions.ClearConversation(conversationId);
            RevokeConversationAdmin(conversationId, "对话已删除");
        }

        // 终止当前任务但保留排队中的其他任务。
        public static void TerminateCurrent() {
            hold = true;
            var cur = Current;
            if (cur != null) Stop(cur);
            if (question != null) {
                try { question.Close(); } catch (Exception) { }
            }
            last = "当前任务已终止，排队任务已保留";
            Refresh();
        }

        // 全局急停：撤销全部对话 ADMIN 授权、递增纪元拒绝迟到回调、取消当前与全部排队及后台任务。
        public static void Emergency() {
            emergency = true;
            AdminSessions.ClearAll(true);
            var job = Current;
            if (job != null) {
                job.Ended = true;
                job.CancelControllableCommand();
            }
            if (Application.Current != null && !Application.Current.Dispatcher.CheckAccess()) {
                Dispatch(CancelAll);
            } else {
                CancelAll();
            }
        }

        static void CancelAll() {
            hold = true;
            List<DeskJob> queuedItems = new List<DeskJob>();
            List<DeskJob> parallelItems;
            lock (stateLock) {
                while (queue.Count > 0) queuedItems.Add(queue.Dequeue());
                parallelItems = parallel.ToList();
                parallel.Clear();
            }
            foreach (var q in queuedItems) Stop(q);
            foreach (var p in parallelItems) Stop(p);
            if (Current != null) Stop(Current);
            if (question != null) {
                try { question.Close(); } catch (Exception) { }
            }
            last = "已急停 · 全部任务与 ADMIN 授权已撤销";
            Refresh();
        }

        public static void Reject(DeskJob job) {
            hold = true;
            last = "已拒绝并终止当前任务，队列已暂停";
            Stop(job);
        }

        static void Stop(DeskJob job) {
            job.Ended = true;
            job.CancelControllableCommand();
            if (job.Request != null) {
                try { job.Request.Cancel(); } catch (ObjectDisposedException) { }
            }
            job.Forget();
            job.Record.State = "已终止";
            Save(job);
            if (job == Current && !running) Current = null;
        }

        public static void Shutdown() {
            emergency = true;
            AdminSessions.ClearAll(true);
            CancelAll();
            if (bar != null) bar.Close();
            else if (input != null) input.Close();
        }

        public static void Help(DeskJob job, string why) {
            if (job.Ended) return;
            job.Paused = true;
            hold = true;
            job.CancelControllableCommand();
            if (job.Request != null) {
                try { job.Request.Cancel(); } catch (ObjectDisposedException) { }
            }
            job.Status = why ?? "请接管";
            job.Record.State = "已暂停";
            Save(job);
            Refresh();
        }

        public static bool Confirm(DeskJob job, string label, string detail) {
            if (ConfirmHandlerForTest != null) return ConfirmHandlerForTest(job, label, detail);
            var panel = new StackPanel();
            var win = Ui.Dialog(null, label, 540, panel);
            question = win;
            win.Topmost = true;
            panel.Children.Add(Ui.MutedLabel("对话 · " + job.ConversationTitle + "  ·  模式 · " + job.ModeLabel));
            panel.Children.Add(Ui.MutedLabel("当前任务 · " + job.Record.Goal));
            panel.Children.Add(new TextBox {
                Text = detail,
                IsReadOnly = true,
                TextWrapping = TextWrapping.Wrap,
                MaxHeight = 360,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto
            });
            var row = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 10, 0, 0) };
            row.Children.Add(Ui.Button("拒绝并终止本任务", delegate { win.DialogResult = false; }));
            row.Children.Add(Ui.Button("仅允许这一次", delegate { win.DialogResult = true; }, true));
            panel.Children.Add(row);
            try { return win.ShowDialog() == true; }
            finally { question = null; }
        }

        // 四类实际影响统一确认弹窗：返回严格绑定该次动作签名的单次批准令牌。
        public static ImpactApproval ConfirmImpact(DeskJob job, ImpactAction action) {
            var panel = new StackPanel();
            var win = Ui.Dialog(null, "实际影响确认 · " + action.KindLabel(), 560, panel);
            question = win;
            win.Topmost = true;

            panel.Children.Add(new Border {
                Background = Theme.DangerSoft,
                BorderBrush = Theme.Danger,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(8),
                Padding = new Thickness(10, 7, 10, 7),
                Margin = new Thickness(0, 0, 0, 8),
                Child = new TextBlock {
                    Text = "涉及「" + action.KindLabel() + "」，无论普通模式还是 ADMIN 模式都必须由你逐次确认。本次批准仅绑定下述完全一致的单次动作；变更会重新确认，拒绝后禁止换工具绕过。",
                    Foreground = Theme.Danger,
                    FontSize = 12.5,
                    TextWrapping = TextWrapping.Wrap
                }
            });
            panel.Children.Add(Ui.MutedLabel("对话 · " + job.ConversationTitle + "  ·  模式 · " + job.ModeLabel));
            panel.Children.Add(Ui.MutedLabel("当前任务 · " + job.Record.Goal));
            panel.Children.Add(new TextBox {
                Text = action.FormatDetail(),
                IsReadOnly = true,
                TextWrapping = TextWrapping.Wrap,
                FontFamily = Theme.MonoFont,
                FontSize = 12,
                MaxHeight = 320,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto
            });
            var row = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 10, 0, 0) };
            row.Children.Add(Ui.Button("拒绝并禁止绕过", delegate { win.DialogResult = false; }));
            var allowBtn = Ui.Button("仅批准这一次", delegate { win.DialogResult = true; }, true);
            allowBtn.Margin = new Thickness(6, 2, 0, 2);
            row.Children.Add(allowBtn);
            panel.Children.Add(row);
            try {
                return win.ShowDialog() == true ? new ImpactApproval(action) : null;
            } finally {
                question = null;
            }
        }

        // 降级后若普通流程缺少工作目录范围，弹窗让用户补选。
        public static string RequestFolderScope(DeskJob job, string why) {
            if (Application.Current == null) return null;
            using (var pick = new Forms.FolderBrowserDialog {
                Description = "任务已处于普通流程，缺少工作目录。请补选目录以继续：" + why
            }) {
                return pick.ShowDialog() == Forms.DialogResult.OK ? pick.SelectedPath : null;
            }
        }

        public static void Refresh() {
            if (bar == null) return;
            if (!bar.Dispatcher.CheckAccess()) {
                Dispatch(Refresh);
                return;
            }
            if (bar == null) return;
            var job = Current;
            int qCount, pCount;
            lock (stateLock) { qCount = queue.Count; pCount = parallel.Count; }
            string header = job == null
                ? last
                : ("对话 · " + job.ConversationTitle + "  ·  模式 · " + job.ModeLabel +
                    "\n任务 · " + job.Record.Goal +
                    "\n进度 · " + (job.Paused ? "暂停 · " : "") + job.Status + "（第 " + job.Record.Steps.Count + " 步）");
            status.Text = header +
                "\n排队 " + qCount + "  ·  后台 " + pCount +
                "\n急停 " + EmergencyShortcut + "  ·  关ADMIN " + AdminOffShortcut;
            resume.IsEnabled = hold && !running && (Current != null || qCount > 0);
            if (closeAdminBtn != null) {
                bool canCloseAdmin = (job != null && job.IsAdminEffective) ||
                    (!String.IsNullOrEmpty(ActiveConversationId) && AdminSessions.IsEnabled(ActiveConversationId));
                closeAdminBtn.IsEnabled = canCloseAdmin;
            }
        }

        static void ShowBar() {
            if (bar == null) {
                var work = SystemParameters.WorkArea;
                var panel = new StackPanel { Margin = new Thickness(12) };
                bar = new Window {
                    Title = "小丝侑 · 电脑助手",
                    Width = 430,
                    SizeToContent = SizeToContent.Height,
                    Left = Math.Max(work.Left, work.Right - 444),
                    Top = work.Top + 12,
                    Topmost = true,
                    ShowActivated = false,
                    ResizeMode = ResizeMode.NoResize,
                    Background = Theme.Paper,
                    Content = panel
                };
                status = Ui.Label("");
                status.MaxHeight = 140;
                panel.Children.Add(status);
                var row = new WrapPanel { Margin = new Thickness(0, 6, 0, 0) };
                row.Children.Add(Ui.Button("暂停", delegate { if (Current != null) Help(Current, "等待手动继续"); }));
                resume = Ui.Button("继续", delegate {
                    if (running || emergency) return;
                    hold = false;
                    if (Current != null) {
                        Current.Paused = false;
                        Current.Forget();
                        Current.Target = null;
                        Current.Status = "重新核对目标窗口";
                    }
                    Pump();
                }, true);
                row.Children.Add(resume);
                row.Children.Add(Ui.Button("终止当前", delegate { TerminateCurrent(); }));
                closeAdminBtn = Ui.Button("关闭本对话ADMIN", delegate { CloseCurrentAdminByHotkey(); });
                closeAdminBtn.ToolTip = "仅关闭当前对话 ADMIN 并永久降级任务，不触发接管、不误杀已启动命令";
                row.Children.Add(closeAdminBtn);
                var stop = Ui.Button("全部急停", delegate { Emergency(); });
                stop.Foreground = Theme.Danger;
                row.Children.Add(stop);
                panel.Children.Add(row);
                bar.Closing += delegate(object sender, System.ComponentModel.CancelEventArgs e) {
                    bool active;
                    lock (stateLock) { active = Current != null || queue.Count > 0 || parallel.Count > 0; }
                    if (active) { e.Cancel = true; Emergency(); }
                };
                bar.Closed += delegate {
                    bar = null;
                    closeAdminBtn = null;
                    if (input != null) { input.Close(); input = null; }
                };
                bar.Show();
            }
            Refresh();
        }

        static void Pump() {
            if (hold || running || emergency) { Refresh(); return; }
            if (Current == null) {
                lock (stateLock) {
                    if (queue.Count > 0) Current = queue.Dequeue();
                }
            }
            if (Current != null) Execute(Current);
            else Refresh();
        }

        static async void Execute(DeskJob job) {
            long startEpoch = job.CreatedEpoch;
            if (!job.Background) running = true;
            job.Request = new CancellationTokenSource();
            var token = job.Request.Token;
            var clock = Stopwatch.StartNew();
            job.Record.State = "执行中";
            string reportBody = "";
            try {
                job.Report("准备执行");
                await Task.Delay(350, token);
                await job.Run(token);
                job.Check(token);
                if (!AdminSessions.IsCallbackValid(startEpoch, emergency, job.Ended)) throw new OperationCanceledException();
                job.Record.State = "已结束";
                reportBody = job.Output ?? "";
                last = reportBody;
            } catch (OperationCanceledException) {
                if (!job.Ended && !job.Paused) {
                    job.Record.State = "已取消";
                    reportBody = job.Output ?? "";
                }
            } catch (Exception ex) {
                job.Record.State = "失败";
                reportBody = ex.GetBaseException().Message;
                last = reportBody;
            } finally {
                job.Record.Seconds += (int)clock.Elapsed.TotalSeconds;
                if (job.Request != null) {
                    job.Request.Dispose();
                    job.Request = null;
                }
                if (job.Ended) job.Record.State = "已终止";
                Save(job);
                if (job.Background) {
                    lock (stateLock) { parallel.Remove(job); }
                } else {
                    running = false;
                    if (!job.Paused || job.Ended) Current = null;
                }
                if (job.Ended || !job.Paused) job.Forget();
                // 急停后迟到回调不得弹出报告或继续驱动队列。
                if (!job.Ended && !job.Paused && AdminSessions.IsCallbackValid(startEpoch, emergency, job.Ended)) {
                    // 为本次报告固化独立正文与脱敏步骤快照，避免多份延迟报告混用静态 last。
                    string finalBody = !String.IsNullOrEmpty(job.Output) ? job.Output : reportBody;
                    string finalState = job.Record.State;
                    string finalMode = job.ModeLabel;
                    int finalSeconds = job.Record.Seconds;
                    string[] finalSteps = job.Record.Steps.ToArray();
                    Action openReport = delegate {
                        ShowResult(job, finalBody, finalState, finalMode, finalSeconds, finalSteps);
                    };
                    // 仅成功结束的报告参与专注免打扰收纳；失败、取消、接管与授权仍立即弹出。
                    bool deferred = false;
                    if (String.Equals(finalState, "已结束", StringComparison.Ordinal) && DeferResultHandler != null) {
                        try { deferred = DeferResultHandler(job, openReport); }
                        catch (Exception) { deferred = false; }
                    }
                    if (!deferred) {
                        try { openReport(); } catch (Exception) { }
                    }
                }
                Pump();
            }
        }

        static void ShowResult(DeskJob job, string reportBody, string stateLabel, string modeLabel, int seconds, string[] steps) {
            var win = new Window {
                Title = "任务报告 · " + stateLabel,
                Width = 540,
                Height = 460,
                MinWidth = 380,
                MinHeight = 300,
                WindowStartupLocation = WindowStartupLocation.CenterScreen,
                ShowActivated = true
            };
            var shell = Theme.AttachChrome(win, 40, true);
            win.Content = shell;

            var dock = new DockPanel();
            shell.Child = dock;

            var topBar = new Border {
                Height = 40,
                Background = Theme.Paper,
                BorderBrush = Theme.Border,
                BorderThickness = new Thickness(0, 0, 0, 1),
                Padding = new Thickness(16, 0, 8, 0)
            };
            DockPanel.SetDock(topBar, Dock.Top);
            dock.Children.Add(topBar);

            var topRow = new DockPanel { VerticalAlignment = VerticalAlignment.Center };
            topBar.Child = topRow;

            bool userPinned = false;
            var rightBtns = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            DockPanel.SetDock(rightBtns, Dock.Right);
            topRow.Children.Add(rightBtns);

            var pinBtn = Theme.IconBtn("pin", "置顶任务报告", null, false, 28, 12);
            pinBtn.Click += delegate {
                userPinned = !userPinned;
                win.Topmost = userPinned;
                pinBtn.Background = userPinned ? Theme.AccentSoft : Brushes.Transparent;
                pinBtn.Content = Theme.Icon("pin", 12, userPinned ? Theme.AccentInk : Theme.Muted);
            };
            Theme.ChromeInteractive(pinBtn);
            rightBtns.Children.Add(pinBtn);

            var closeBtn = Theme.IconBtn("close", "关闭", delegate { win.Close(); }, true, 28, 12);
            Theme.ChromeInteractive(closeBtn);
            rightBtns.Children.Add(closeBtn);

            topRow.Children.Add(new TextBlock {
                Text = "任务报告 · " + stateLabel,
                FontFamily = Theme.SerifFont,
                FontSize = 15,
                FontWeight = FontWeights.SemiBold,
                Foreground = Theme.Ink,
                VerticalAlignment = VerticalAlignment.Center
            });

            var footer = new StackPanel {
                Orientation = Orientation.Horizontal,
                HorizontalAlignment = HorizontalAlignment.Right,
                Margin = new Thickness(16, 8, 16, 14)
            };
            DockPanel.SetDock(footer, Dock.Bottom);
            if (!String.IsNullOrEmpty(job.Record.Folder) && Directory.Exists(job.Record.Folder)) {
                footer.Children.Add(Ui.Button("打开工作目录", delegate {
                    try { Process.Start("explorer.exe", "\"" + job.Record.Folder + "\""); } catch (Exception) { }
                }));
            }
            var okBtn = Ui.Button("关闭", delegate { win.Close(); }, true);
            okBtn.Margin = new Thickness(6, 2, 0, 2);
            footer.Children.Add(okBtn);
            dock.Children.Add(footer);

            var panel = new StackPanel { Margin = new Thickness(18, 14, 18, 6) };
            panel.Children.Add(new TextBlock {
                Text = job.Record.Goal,
                FontSize = 14,
                FontWeight = FontWeights.SemiBold,
                Foreground = Theme.Ink,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 0, 0, 4)
            });
            panel.Children.Add(Ui.MutedLabel("对话 · " + job.ConversationTitle + "  ·  模式 · " + modeLabel + "  ·  " + seconds + " 秒 · " + steps.Length + " 步"));

            var bodyCard = new Border {
                Background = Theme.Surface,
                BorderBrush = Theme.Border,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(10),
                Padding = new Thickness(12, 10, 12, 10),
                Margin = new Thickness(0, 4, 0, 10),
                Child = MarkdownView.Render(reportBody ?? "", false)
            };
            panel.Children.Add(bodyCard);

            if (steps.Length > 0) {
                panel.Children.Add(Ui.MutedLabel("执行记录（已脱敏，不含原始截图与网页正文）"));
                panel.Children.Add(new TextBox {
                    Text = String.Join("\n", steps),
                    IsReadOnly = true,
                    TextWrapping = TextWrapping.Wrap,
                    FontFamily = Theme.MonoFont,
                    FontSize = 12,
                    MaxHeight = 160,
                    VerticalScrollBarVisibility = ScrollBarVisibility.Auto
                });
            }

            dock.Children.Add(new ScrollViewer {
                Content = panel,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled
            });

            win.Topmost = true;
            win.Show();
            win.Activate();
            win.Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, new Action(delegate {
                if (win.IsVisible && !userPinned) win.Topmost = false;
            }));
        }

        public static void Save(DeskJob job) { Persist(job); }
        static partial void Persist(DeskJob job);
        static partial void Options(StackPanel panel, DeskRecord record);
        static partial void History(StackPanel panel, Window win, LocalChat store, Conversation conversation);
        static partial void BackgroundOption(StackPanel panel, CheckBox box);

        // 供离线回归测试使用的队列与状态操作入口。
        internal static void ResetForTest() {
            lock (stateLock) {
                queue.Clear();
                parallel.Clear();
            }
            Current = null;
            hold = false;
            emergency = false;
            running = false;
            last = "";
            ActiveConversationId = null;
            ConfirmHandlerForTest = null;
            DeferResultHandler = null;
            AdminSessions.ClearAll(true);
        }

        internal static bool TryPrepareGoal(DeskRecord record, string rawGoal, out string error) {
            error = null;
            string text = (rawGoal ?? "").Trim();
            if (text.Length == 0) {
                error = "请输入希望小丝侑完成的任务内容。";
                return false;
            }
            var check = AssistantPrivacy.InspectTextForModel(text, "任务目标");
            if (check.HasSensitive) {
                error = check.Reason;
                return false;
            }
            record.Goal = text;
            return true;
        }

        internal static DeskJob CreateTaskJob(LocalChat store, DeskRecord record, string rawGoal, bool vision, bool background, AdminGrant grant, string conversationTitle, out string error) {
            if (!TryPrepareGoal(record, rawGoal, out error)) return null;
            return new DeskJob(store, record, vision, background, grant, conversationTitle);
        }

        internal static void EnqueueForTest(DeskJob job) {
            lock (stateLock) { queue.Enqueue(job); }
        }

        internal static void AddParallelForTest(DeskJob job) {
            lock (stateLock) { parallel.Add(job); }
        }

        internal static DeskJob[] QueuedSnapshot() {
            lock (stateLock) { return queue.ToArray(); }
        }

        internal static DeskJob[] ParallelSnapshot() {
            lock (stateLock) { return parallel.ToArray(); }
        }

        public static void EnsureInputHook() {
            if (input == null) input = new AssistantInput();
        }

        public static void Open(Window owner, LocalChat store, Conversation conversation, string goal) {
            Open(owner, store, conversation, goal, false);
        }

        public static void Open(Window owner, LocalChat store, Conversation conversation, string goal, bool fromHistory) {
            ActiveConversationId = conversation.Id;
            bool adminActive = !fromHistory && AdminSessions.IsEnabled(conversation.Id);
            var record = new DeskRecord { Conversation = conversation.Id };
            var panel = new StackPanel();
            var win = Ui.Dialog(owner, adminActive ? "电脑助手 · ADMIN 快速执行" : "电脑助手 · 单次任务", 540, panel);

            if (adminActive) {
                panel.Children.Add(new Border {
                    Background = Theme.AccentSoft,
                    BorderBrush = Theme.AccentSoftBorder,
                    BorderThickness = new Thickness(1),
                    CornerRadius = new CornerRadius(8),
                    Padding = new Thickness(10, 7, 10, 7),
                    Margin = new Thickness(0, 0, 0, 8),
                    Child = new TextBlock {
                        Text = "当前对话已开启 ADMIN（仅存内存）。点「执行（ADMIN）」直接入队并显示悬浮进度；外发消息/文件、公开发布、永久删除、付款仍会逐次弹窗确认。",
                        Foreground = Theme.AccentInk,
                        FontSize = 12,
                        TextWrapping = TextWrapping.Wrap
                    }
                });
            } else if (fromHistory && AdminSessions.IsEnabled(conversation.Id)) {
                panel.Children.Add(Ui.MutedLabel("从历史记录继续的任务不继承或恢复 ADMIN 授权，将按普通流程核对并重新授权。"));
            }

            panel.Children.Add(Ui.Label("希望小丝侑完成什么？"));
            var task = new TextBox {
                Text = goal,
                AcceptsReturn = true,
                TextWrapping = TextWrapping.Wrap,
                Height = 88,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto
            };
            panel.Children.Add(task);

            var background = new CheckBox { Content = "仅后台文字分析，不操作电脑" };
            BackgroundOption(panel, background);
            Options(panel, record);

            bool hasVision = FocusGuard.HasEndpoint(store.Settings.Vision);
            var vision = new CheckBox {
                Content = adminActive ? "允许按需自动发送目标窗口截图（受隐私隔离保护）" : "允许本次多次发送目标窗口截图",
                IsEnabled = hasVision,
                IsChecked = adminActive && hasVision
            };
            panel.Children.Add(vision);
            panel.Children.Add(Ui.MutedLabel(adminActive
                ? "ADMIN 模式可自主发现应用、跨窗口操作、访问明确指定的跨目录用户文件并运行可验证的普通命令；密码、密钥、验证码与登录窗口将自动暂停接管。"
                : "生成计划时向文字模型发送任务。授权后会发送目录路径、相关文件名与窗口文字，必要时在本地截图识字。请勿输入密码或验证码。"));

            var planHost = new ContentControl();
            var planMeta = Ui.MutedLabel("");
            planMeta.Visibility = Visibility.Collapsed;
            var planCard = new Border {
                Background = Theme.Surface,
                BorderBrush = Theme.Border,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(10),
                Padding = new Thickness(12, 9, 12, 9),
                Margin = new Thickness(0, 6, 0, 8),
                Visibility = Visibility.Collapsed,
                Child = new StackPanel {
                    Children = {
                        new ScrollViewer { Content = planHost, MaxHeight = 220, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled },
                        planMeta
                    }
                }
            };
            panel.Children.Add(planCard);

            DeskJob approved = null;
            string approvedFolder = null;

            Func<DeskJob, bool> enqueueJob = delegate(DeskJob job) {
                var goalCheck = AssistantPrivacy.InspectTextForModel(job.Record.Goal, "任务目标");
                if (goalCheck.HasSensitive) {
                    Ui.Alert(win, "任务目标包含敏感信息", goalCheck.Reason);
                    return false;
                }
                EnsureInputHook();
                if (!input.Available || input.Shortcut == null) {
                    Ui.Alert(win, "未能启用接管或急停键", "请释放 Ctrl+Alt+Esc 或 Ctrl+Alt+F11 后重启桌宠。");
                    return false;
                }
                bool anyRunning;
                int qCount;
                lock (stateLock) { anyRunning = Current != null || parallel.Count > 0; qCount = queue.Count; }
                if (emergency && anyRunning) return false;
                if (emergency || (Current == null && qCount == 0)) { emergency = false; hold = false; }
                win.DialogResult = true;
                ShowBar();
                if (job.Background) {
                    lock (stateLock) { parallel.Add(job); }
                    Execute(job);
                } else {
                    lock (stateLock) { queue.Enqueue(job); }
                    Pump();
                }
                return true;
            };

            var start = Ui.Button("授权并加入队列", delegate {
                if (approved == null || task.Text.Trim() != record.Goal || approvedFolder != record.Folder) {
                    Ui.Alert(win, "请重新预览", "任务内容已变更。");
                    return;
                }
                enqueueJob(approved);
            }, !adminActive);
            start.IsEnabled = false;

            Button adminRunBtn = null;
            if (adminActive) {
                adminRunBtn = Ui.Button("执行（ADMIN）", delegate {
                    if (background.IsChecked == true) {
                        Ui.Alert(win, "纯后台文字模式", "已勾选「仅后台文字分析」，请先点击「生成计划」再按普通后台流程执行。");
                        return;
                    }
                    // 入队前实时复核本对话 ADMIN 授权：仅开启后新入队任务获准。
                    var grant = AdminSessions.CaptureGrant(conversation.Id);
                    if (grant == null) {
                        Ui.Alert(win, "ADMIN 已关闭", "当前对话的 ADMIN 授权已关闭，请改用普通流程「生成计划 → 授权并加入队列」。");
                        return;
                    }
                    string goalError;
                    var job = CreateTaskJob(store, record, task.Text, vision.IsChecked == true, false, grant, conversation.ToString(), out goalError);
                    if (job == null) {
                        Ui.Alert(win, "无法执行任务", goalError);
                        return;
                    }
                    try {
                        store.Settings.Text.Address();
                        if (String.IsNullOrEmpty(store.Settings.Text.Key())) throw new InvalidOperationException("请先在 API 设置中填写密钥。");
                    } catch (Exception ex) {
                        Ui.Alert(win, "模型未就绪", ex.Message);
                        return;
                    }
                    enqueueJob(job);
                }, true);
            }

            RoutedEventHandler invalidate = delegate {
                start.IsEnabled = false;
                approved = null;
                if (adminRunBtn != null) {
                    adminRunBtn.IsEnabled = background.IsChecked != true && AdminSessions.IsEnabled(conversation.Id);
                }
            };
            task.TextChanged += delegate { start.IsEnabled = false; };
            vision.Click += invalidate;
            background.Click += invalidate;

            var preview = Ui.Button("生成计划", delegate { });
            preview.Click += async delegate {
                string text = task.Text.Trim();
                if (text == "") return;
                preview.IsEnabled = false;
                start.IsEnabled = false;
                approved = null;
                try {
                    var grant = (!fromHistory && background.IsChecked != true) ? AdminSessions.CaptureGrant(conversation.Id) : null;
                    string goalError;
                    var job = CreateTaskJob(store, record, text, vision.IsChecked == true, background.IsChecked == true, grant, conversation.ToString(), out goalError);
                    if (job == null) {
                        planCard.Visibility = Visibility.Visible;
                        planHost.Content = Ui.MutedLabel(goalError);
                        planMeta.Visibility = Visibility.Collapsed;
                        return;
                    }
                    var model = job.Text;
                    string folder = record.Folder;
                    planCard.Visibility = Visibility.Visible;
                    planHost.Content = Ui.MutedLabel("生成中…");
                    planMeta.Visibility = Visibility.Collapsed;
                    var result = await store.AskRaw(model, "只用中文简述预计步骤、影响范围和验收方式。不要执行。可用能力：" + job.Capabilities, text, null, CancellationToken.None, 480);
                    if (!win.IsVisible || text != task.Text.Trim() || folder != record.Folder ||
                        job.Background != (background.IsChecked == true) || (job.Vision != null) != (vision.IsChecked == true)) {
                        planHost.Content = Ui.MutedLabel("设置已变化，请重新生成计划。");
                        return;
                    }
                    planHost.Content = MarkdownView.Render(result, false);
                    planMeta.Text = "文字 · " + model.Address().Host + " / " + model.Model +
                        (job.Vision != null ? "\n视觉 · " + job.Vision.Address().Host + " / " + job.Vision.Model : "");
                    planMeta.Visibility = Visibility.Visible;
                    job.Plan = result;
                    approvedFolder = folder;
                    approved = job;
                    start.IsEnabled = !String.IsNullOrWhiteSpace(result);
                } catch (Exception ex) {
                    planCard.Visibility = Visibility.Visible;
                    planHost.Content = Ui.MutedLabel(ex.GetBaseException().Message);
                } finally {
                    preview.IsEnabled = true;
                }
            };

            var actionRow = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 6, 0, 4) };
            actionRow.Children.Add(preview);
            start.Margin = new Thickness(6, 2, 0, 2);
            actionRow.Children.Add(start);
            if (adminRunBtn != null) {
                adminRunBtn.Margin = new Thickness(6, 2, 0, 2);
                actionRow.Children.Add(adminRunBtn);
            }
            panel.Children.Add(actionRow);
            History(panel, win, store, conversation);
            win.ShowDialog();
        }
    }
}
