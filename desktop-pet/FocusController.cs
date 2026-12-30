// 管理专注与休息计时、巡检、警示和菜单状态。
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
    partial class Pet {
        sealed class FocusController {
            DispatcherTimer focusTimer;
            int focusSecondsLeft;
            int focusMinutesTotal;
            FocusConfig activeFocus;
            string lastFocusGoal = "";
            CancellationTokenSource focusCts;
            bool focusPaused;
            FocusConfig plan;
            int round;
            int DefaultMinutes { get { return pet.local.Ui.FocusMinutes > 0 ? pet.local.Ui.FocusMinutes : 25; } }
            string RoundLabel { get { return plan == null ? "" : "第 " + round + " 轮 · "; } }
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
            public void OnDragged() { petMovedForCatch = false; }
            double preCatchLeft;
            double preCatchTop;
            MenuItem focusPauseMenu;
            MenuItem focusInspectMenu;
            MenuItem focusStopMenu;
            System.Windows.Forms.MenuItem trayFocusStop;
            readonly FocusPlaque focusPlaque;
            readonly FocusCatchBanner focusBanner;

            readonly Pet pet;
            bool resting;
            MenuItem breakItem, skipItem;
            readonly string[] restActions = { "坐下", "睡觉", "专属道具" };
            void SkipBreak() {
                if (resting && plan != null && !focusPaused) StopFocus(true);
            }
            void StartBreak() {
                if (Active) return;
                resting = true;
                StartFocus(new FocusConfig { Minutes = 5, Goal = "休息", MaxIntervalSec = 0 });
            }
            void PlayRestAction() {
                if (!pet.IsVisible || pet.waiting != 0 || pet.quietMode || pet.dragging || pet.IsSurfaceBusy ||
                    pet.IsMouseCaptured || pet.action != "idle" || (pet.ContextMenu != null && pet.ContextMenu.IsOpen) ||
                    (pet.chat != null && (pet.chat.InUse || pet.chat.IsBusy))) return;
                string next = null;
                if (pet.life != null) {
                    string candidate = pet.life.ChooseAction(pet.random, pet.lastIdleAction, true);
                    if (!String.IsNullOrEmpty(candidate) && pet.timings.ContainsKey(candidate)) {
                        next = candidate;
                    }
                }
                if (String.IsNullOrEmpty(next)) {
                    next = restActions[pet.random.Next(restActions.Length)];
                }
                pet.lastIdleAction = next;
                pet.Play(next, true);
            }
            public bool Active { get { return focusSecondsLeft > 0; } }
            public bool Resting { get { return Active && resting; } }
            // 专注期间（含暂停）保持安静；进入休息阶段时切换为休息活跃。
            public bool Focusing { get { return Active && !resting; } }
            public FocusController(Pet pet) {
                this.pet = pet;
                focusPlaque = new FocusPlaque(pet);
                focusPlaque.OnTogglePause = ToggleFocusPause;
                focusPlaque.OnSkipBreak = SkipBreak;
                focusPlaque.OnManualInspect = TriggerManualInspect;
                focusPlaque.OnRequestStop = RequestStopFocus;
                focusBanner = new FocusCatchBanner(pet);
            }
            public void Close() {
                    if (focusCts != null) { focusCts.Cancel(); focusCts.Dispose(); focusCts = null; }
                    if (focusTimer != null) { focusTimer.Stop(); focusTimer = null; }
                    if (focusBanner != null) focusBanner.Close();
                    if (focusPlaque != null) focusPlaque.Close();
            }
            public void AddMenu(ContextMenu menu) {
                var focusMenu = Theme.MenuEntry("专注计时", "clock");
                menu.Items.Add(focusMenu);
                var log = Theme.MenuEntry("专注账本与本周统计");
                log.Click += delegate { FocusLog.Show(pet, pet.local); };
                focusMenu.Items.Add(log);
                breakItem = Theme.MenuEntry("休息 5 分钟");
                breakItem.Click += delegate { StartBreak(); };
                focusMenu.Items.Add(breakItem);
                var openFocus = Theme.MenuEntry("开启专注番茄钟…");
                openFocus.FontWeight = FontWeights.SemiBold;
                openFocus.Click += delegate { OpenFocusStartDialog(DefaultMinutes); };
                focusMenu.Items.Add(openFocus);
                int[] focusDurations = { 15, 25, 45 };
                foreach (int mins in focusDurations) {
                    int m = mins;
                    var fm = Theme.MenuEntry(m == 25 ? "快速 25 分钟（番茄钟）" : "快速 " + m + " 分钟");
                    fm.Click += delegate { OpenFocusStartDialog(m); };
                    focusMenu.Items.Add(fm);
                }
                focusMenu.Items.Add(new Separator());
                focusPauseMenu = Theme.MenuEntry("暂停计时");
                focusPauseMenu.IsEnabled = false;
                focusPauseMenu.Click += delegate { ToggleFocusPause(); };
                focusMenu.Items.Add(focusPauseMenu);
                skipItem = Theme.MenuEntry("跳过休息，进入下一轮");
                skipItem.IsEnabled = false;
                skipItem.Click += delegate { SkipBreak(); };
                focusMenu.Items.Add(skipItem);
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
            }
            public void AddTray(System.Windows.Forms.ContextMenu trayMenu) {
                trayMenu.MenuItems.Add("开启专注番茄钟…", delegate { pet.Dispatcher.BeginInvoke(new Action(delegate { OpenFocusStartDialog(DefaultMinutes); })); });
                trayFocusStop = new System.Windows.Forms.MenuItem("结束专注", delegate { pet.Dispatcher.BeginInvoke(new Action(RequestStopFocus)); }) {
                    Enabled = false
                };
                trayMenu.MenuItems.Add(trayFocusStop);
            }
            void OpenFocusStartDialog(int defaultMinutes) {
                if (Active && !Ui.Confirm(pet, "番茄钟正在运行", "开始新循环会结束当前计时，继续设置吗？")) return;
                bool hasVision = FocusGuard.HasEndpoint(pet.local.Settings.Vision);
                bool hasText = FocusGuard.HasEndpoint(pet.local.Settings.Text);
                var cfg = Ui.StartFocusDialog(pet, lastFocusGoal, defaultMinutes, pet.local.Ui, hasVision, hasText);
                if (cfg == null) return;
                if (Active) StopFocus(false);
                pet.local.Ui.FocusMinutes = cfg.Minutes;
                pet.local.Ui.ShortBreak = cfg.ShortBreak;
                pet.local.Ui.LongBreak = cfg.LongBreak;
                pet.local.SaveUi();
                StartFocus(cfg);
            }

            void StartFocus(FocusConfig cfg) {
                if (focusCts != null) {
                    focusCts.Cancel();
                    focusCts.Dispose();
                }
                focusCts = new CancellationTokenSource();
                activeFocus = cfg;
                // 休息只替换当前阶段，保留专注配置和用户暂停巡检的选择。
                if (!resting && plan == null) {
                    plan = cfg;
                    round = 1;
                    inspectionPaused = false;
                }
                if (!resting && !String.IsNullOrWhiteSpace(cfg.Goal)) lastFocusGoal = cfg.Goal;

                focusMinutesTotal = cfg.Minutes;
                focusSecondsLeft = cfg.Minutes * 60;
                focusPaused = false;
                inspectingNow = false;
                focusCheckCount = 0;
                focusFocusedCount = 0;
                focusSlackCount = 0;
                consecutiveSlacks = 0;
                focusPlaqueAlert = false;
                petMovedForCatch = false;

                if (pet.quietMode) {
                    quietOverriddenByFocus = true;
                    pet.Opacity = 1.0;
                }

                if (focusTimer == null) {
                    focusTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
                    focusTimer.Tick += OnFocusTick;
                }
                if (pet.automaticMotion) pet.Play("idle");

                bool canInspect = cfg.MaxIntervalSec > 0 && (FocusGuard.HasEndpoint(pet.local.Settings.Vision) || FocusGuard.HasEndpoint(pet.local.Settings.Text));
                ScheduleNextInspection(cfg, 0);
                focusPlaque.StartSession(RoundLabel + (String.IsNullOrEmpty(cfg.Goal) ? "专注" : cfg.Goal), focusSecondsLeft, canInspect);
                UpdateFocusUi();
                focusTimer.Start();

                if (resting) {
                    PlayRestAction();
                    if (plan == null) pet.bubble.Say("休息 " + cfg.Minutes + " 分钟吧，这段时间不巡检。");
                    return;
                }
                if (pet.waiting == 0 && !pet.dragging) pet.Play("微笑");
                string tip = canInspect && !inspectionPaused
                    ? "专注开始！我会每隔几分钟悄悄检查一下你有没有摸鱼哦。"
                    : "开始 " + cfg.Minutes + " 分钟倒计时啦，我会安静陪在旁边。";
                pet.bubble.Say(tip, 3600);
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
                nextInspectInSec = pet.random.Next(min, max + 1);
            }

            void ToggleFocusPause() {
                if (!Active) return;
                focusPaused = !focusPaused;
                if (focusPaused) {
                    focusTimer.Stop();
                    if (inspection != null) inspection.Cancel();
                } else focusTimer.Start();
                pet.bubble.Say(focusPaused ? "已暂停，等你点继续。" : "继续计时啦。", 2400);
                UpdateFocusUi();
            }

            void TriggerManualInspect() {
                if (focusSecondsLeft <= 0 || inspectingNow) return;
                if (focusPaused || inspectionPaused) return;
                RunFocusInspectionAsync(true);
            }

            void OnFocusTick(object sender, EventArgs e) {
                if (focusPaused || !Active) return;
                if (focusSecondsLeft <= 1) {
                    StopFocus(true);
                    return;
                }
                focusSecondsLeft--;
                if (resting && focusSecondsLeft % 30 == 0 && pet.action == "idle") PlayRestAction();

                if (!AssistantDesk.Busy && activeFocus != null && activeFocus.MaxIntervalSec > 0 && !inspectionPaused && !inspectingNow && nextInspectInSec > 0) {
                    nextInspectInSec--;
                    if (nextInspectInSec <= 0) {
                        RunFocusInspectionAsync(false);
                    }
                }
                UpdateFocusUi();
            }

            async void RunFocusInspectionAsync(bool manual) {
                if (AssistantDesk.Busy || focusSecondsLeft <= 0 || inspectingNow || focusPaused || inspectionPaused ||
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
                    FocusVerdict verdict = await FocusGuard.InspectAsync(pet.local, cfg, cts.Token);
                    if (AssistantDesk.Busy || focusSecondsLeft <= 0 || (cts != null && cts.IsCancellationRequested)) return;

                    if (!verdict.Checked) {
                        if (verdict.SkippedSelf) {
                            if (manual) pet.bubble.Say("当前窗口已跳过，本次不计入统计。", 2800);
                            ScheduleNextInspection(cfg, 90);
                        } else if (verdict.Method == "error") {
                            if (manual) pet.bubble.Say("抽查出错：" + verdict.Comment, 3600);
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
                        if (pet.waiting == 0) pet.Play(pet.random.Next(2) == 0 ? "微笑" : "开心");
                        pet.bubble.Say(verdict.Comment, 2500);
                        ScheduleNextInspection(cfg, 0);
                    } else {
                        pet.Notify(Cue.Distracted);
                        focusSlackCount++;
                        consecutiveSlacks++;
                        focusPlaqueAlert = true;
                        ScheduleNextInspection(cfg, 60);
                        pet.bubble.HideImmediate();

                        if (consecutiveSlacks == 1) {
                            if (pet.waiting == 0) pet.Play("生气");
                            pet.bubble.Say("抓到摸鱼啦！" + verdict.Comment, 6000);
                        } else if (consecutiveSlacks == 2) {
                            MoveToCatchCenter();
                            if (pet.waiting == 0) pet.Play("生气");
                            ShowCatchAlert(verdict, false);
                        } else {
                            bool minimized = cfg.AllowMinimize && FocusGuard.MinimizeWindow(verdict.WindowHandle);
                            MoveToCatchCenter();
                            if (pet.waiting == 0) pet.Play("生气");
                            ShowCatchAlert(verdict, minimized);
                        }
                    }
                } catch (OperationCanceledException) {
                    if (manual && !cts.IsCancellationRequested) pet.bubble.Say("巡检请求超时，稍后再试。", 3200);
                } catch (Exception ex) {
                    if (manual && !cts.IsCancellationRequested) pet.bubble.Say("抽查暂时不可用：" + ex.Message, 3200);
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
                        if (pet.waiting == 0 && !pet.dragging) pet.Play("微笑");
                        pet.bubble.Say("原来是在查正经资料呀，那我放过你这一次～", 2600);
                    });
            }

            void MoveToCatchCenter() {
                if (!petMovedForCatch) {
                    preCatchLeft = pet.Left;
                    preCatchTop = pet.Top;
                    petMovedForCatch = true;
                }
                var screen = System.Windows.Forms.Screen.FromHandle(new WindowInteropHelper(pet).Handle);
                var area = screen.WorkingArea;
                var source = PresentationSource.FromVisual(pet);
                var toDip = source != null && source.CompositionTarget != null
                    ? source.CompositionTarget.TransformFromDevice
                    : Matrix.Identity;
                var min = toDip.Transform(new Point(area.Left, area.Top));
                var max = toDip.Transform(new Point(area.Right, area.Bottom));
                pet.Left = min.X + ((max.X - min.X) - pet.Width) * 0.5;
                pet.Top = min.Y + (max.Y - min.Y) * 0.22;
                if (!pet.IsVisible) pet.Show();
                pet.Topmost = true;
                pet.Activate();
            }

            void RestoreFromCatchPosition() {
                if (!petMovedForCatch) return;
                petMovedForCatch = false;
                pet.Left = preCatchLeft;
                pet.Top = preCatchTop;
            }

            void RequestStopFocus() {
                if (focusSecondsLeft <= 0) return;
                int mm = focusSecondsLeft / 60;
                int ss = focusSecondsLeft % 60;
                string clock = mm.ToString("00") + ":" + ss.ToString("00");
                string goal = activeFocus != null ? activeFocus.Goal : "";
                if (resting) { StopFocus(false); return; }
                var current = focusCts;
                if (Ui.ConfirmStopFocus(pet, goal, clock) && current == focusCts) {
                    StopFocus(false);
                }
            }

            void StopFocus(bool completed) {
                if (focusCts != null) { focusCts.Cancel(); focusCts.Dispose(); focusCts = null; }
                if (focusTimer != null) focusTimer.Stop();
                string goal = activeFocus.Goal;
                bool wasRest = resting;
                resting = false;
                int mins = focusMinutesTotal;
                int checks = focusCheckCount;
                int focused = focusFocusedCount;

                focusSecondsLeft = 0;
                focusMinutesTotal = 0;
                focusPaused = false;
                nextInspectInSec = 0;
                inspectingNow = false;
                focusPlaqueAlert = false;
                consecutiveSlacks = 0;
                activeFocus = null;
                inspection = null;

                focusBanner.Dismiss();
                if (!completed || plan == null) {
                    focusPlaque.HidePlaque();
                    plan = null;
                    inspectionPaused = false;
                }
                RestoreFromCatchPosition();

                if (quietOverriddenByFocus || plan == null) {
                    quietOverriddenByFocus = false;
                    if (pet.quietMode && !pet.IsMouseOver) pet.Opacity = 0.45;
                }

                if (plan == null) UpdateFocusUi();
                if (wasRest) {
                    if (pet.automaticMotion && (!completed || plan == null)) pet.Play("idle");
                    if (completed) {
                        pet.Notify(Cue.Rested);
                        if (plan != null) {
                            round++;
                            StartFocus(plan);
                        } else pet.bubble.Say("休息结束啦。", 3500);
                    }
                    return;
                }
                string inboxHint = pet.InboxSummaryHint();
                if (completed) {
                    string saveWarning = "";
                    try { FocusLog.Record(pet.local, goal, mins, checks, focused); }
                    catch (Exception error) { saveWarning = "本轮记录未保存：" + error.Message; }
                    // 仅对真实完成的专注轮次发放奖励（含无巡检），不重复奖励休息、暂停或取消。
                    string lifeBonus = (pet.life != null && mins > 0) ? pet.life.OnFocusCompleted(mins) : null;
                    pet.Notify(Cue.Complete);
                    string report = checks > 0
                        ? mins + " 分钟专注达成！巡检 " + checks + " 次，专注率 " + ((int)Math.Round(focused * 100.0 / checks)) + "%。"
                        : mins + " 分钟专注完成啦！起来喝口水、活动一下吧。";
                    if (!String.IsNullOrEmpty(lifeBonus)) report += " " + lifeBonus;
                    if (!String.IsNullOrEmpty(inboxHint)) report += " " + inboxHint;
                    resting = true;
                    StartFocus(plan.BreakAfter(round));
                    // 写盘失败时也继续计时，避免无人值守时停在弹窗上。
                    if (saveWarning.Length > 0) pet.bubble.Say(saveWarning, 15000);
                    else pet.bubble.Say(report + " " + activeFocus.Goal + " " + activeFocus.Minutes + " 分钟后自动继续。", 6500);
                } else {
                    string stopMsg = String.IsNullOrEmpty(inboxHint)
                        ? "好，这次专注先到这里。"
                        : "好，这次专注先到这里。" + inboxHint;
                    pet.bubble.Say(stopMsg, String.IsNullOrEmpty(inboxHint) ? 2600 : 4500);
                }
            }

            void UpdateFocusUi() {
                bool active = Active;
                breakItem.IsEnabled = !active;
                focusStopMenu.Header = trayFocusStop.Text = resting && plan == null ? "结束休息" : "结束循环";
                if (focusPauseMenu != null) {
                    focusPauseMenu.IsEnabled = active;
                    skipItem.IsEnabled = resting && plan != null && !focusPaused;
                    focusPauseMenu.Header = focusPaused ? "继续计时" : "暂停计时";
                }
                inspectionToggle.IsEnabled = active && activeFocus.MaxIntervalSec > 0;
                inspectionToggle.Header = inspectionPaused ? "恢复巡检与截图" : "暂停巡检与截图";
                if (focusInspectMenu != null) {
                    bool canInspect = active && activeFocus != null && activeFocus.MaxIntervalSec > 0
                        && !inspectingNow
                        && (FocusGuard.HasEndpoint(pet.local.Settings.Vision) || FocusGuard.HasEndpoint(pet.local.Settings.Text));
                    focusInspectMenu.IsEnabled = canInspect && !inspectionPaused && !focusPaused;
                }
                if (focusStopMenu != null) focusStopMenu.IsEnabled = active;
                if (trayFocusStop != null) trayFocusStop.Enabled = active;
                if (!active) {
                    pet.sprite.ToolTip = DefaultToolTip;
                    pet.chat.SetFocusStatus(null, null);
                    return;
                }
                int mm = focusSecondsLeft / 60;
                int ss = focusSecondsLeft % 60;
                string clock = mm.ToString("00") + ":" + ss.ToString("00");
                focusPlaque.SetSuspended(inspectionPaused && !resting, focusPaused, resting && plan != null);
                focusPlaque.UpdateState(focusSecondsLeft, Math.Max(1, focusMinutesTotal * 60), focusPaused, focusPlaqueAlert);
                string status = RoundLabel + (resting ? activeFocus.Goal : "专注") + (focusPaused ? " 已暂停 " : " ") + clock;
                pet.sprite.ToolTip = status + "（右击可暂停或结束）";
                pet.chat.SetFocusStatus(status, RequestStopFocus);
            }
        }
    }
}
