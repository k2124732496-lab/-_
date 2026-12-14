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
            MenuItem breakItem;
            readonly string[] restActions = { "坐下", "睡觉", "专属道具" };
            void StartBreak() {
                if (Active) return;
                resting = true;
                StartFocus(new FocusConfig { Minutes = 5, Goal = "休息", MaxIntervalSec = 0 });
            }
            void PlayRestAction() {
                if (pet.waiting == 0 && !pet.quietMode && !pet.dragging)
                    pet.Play(restActions[pet.random.Next(restActions.Length)], true);
            }
            public bool Active { get { return focusSecondsLeft > 0; } }
            public FocusController(Pet pet) {
                this.pet = pet;
                focusPlaque = new FocusPlaque(pet);
                focusPlaque.OnTogglePause = ToggleFocusPause;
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
            }
            public void AddTray(System.Windows.Forms.ContextMenu trayMenu) {
                trayMenu.MenuItems.Add("开启专注番茄钟…", delegate { pet.Dispatcher.BeginInvoke(new Action(delegate { OpenFocusStartDialog(25); })); });
                trayFocusStop = new System.Windows.Forms.MenuItem("结束专注", delegate { pet.Dispatcher.BeginInvoke(new Action(RequestStopFocus)); }) {
                    Enabled = false
                };
                trayMenu.MenuItems.Add(trayFocusStop);
            }
            void OpenFocusStartDialog(int defaultMinutes) {
                if (focusSecondsLeft > 0 && !resting) {
                    if (Ui.Confirm(pet, "番茄钟正在运行", "当前还有一轮专注正在进行，要先结束它并开启新的一轮吗？")) {
                        StopFocus(false);
                    } else {
                        return;
                    }
                }
                bool hasVision = FocusGuard.HasEndpoint(pet.local.Settings.Vision);
                bool hasText = FocusGuard.HasEndpoint(pet.local.Settings.Text);
                var cfg = Ui.StartFocusDialog(pet, lastFocusGoal, defaultMinutes, hasVision, hasText);
                if (cfg == null) return;
                if (resting) StopFocus(false);
                StartFocus(cfg);
            }

            void StartFocus(FocusConfig cfg) {
                if (focusCts != null) { focusCts.Cancel(); focusCts.Dispose(); focusCts = null; }
                focusCts = new CancellationTokenSource();
                activeFocus = cfg;
                inspectionPaused = false;
                if (!resting && !String.IsNullOrWhiteSpace(cfg.Goal)) lastFocusGoal = cfg.Goal;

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
                focusPlaque.StartSession(cfg.Goal, focusSecondsLeft, canInspect);
                UpdateFocusUi();
                focusTimer.Start();

                if (resting) {
                    PlayRestAction();
                    pet.bubble.Say("休息五分钟吧，这段时间不巡检。");
                    return;
                }
                if (pet.waiting == 0) pet.Play("微笑");
                string tip = canInspect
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
                if (focusSecondsLeft <= 0 || resting) return;
                if (!focusPaused) {
                    focusPaused = true;
                    if (inspection != null) inspection.Cancel();
                    pauseSecondsLeft = 180;
                    pet.bubble.Say("暂离缓冲开始，最多暂停 3 分钟哦。", 2800);
                } else {
                    focusPaused = false;
                    pauseSecondsLeft = 0;
                    pet.bubble.Say("欢迎回来，继续专心冲刺！", 2400);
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
                        pet.bubble.Say("3 分钟缓冲到啦，我把番茄钟继续走起来了哦。", 3000);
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
                if (resting && focusSecondsLeft % 30 == 0 && pet.action == "idle") PlayRestAction();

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
                    FocusVerdict verdict = await FocusGuard.InspectAsync(pet.local, cfg, cts.Token);
                    if (focusSecondsLeft <= 0 || (cts != null && cts.IsCancellationRequested)) return;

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
                        if (pet.waiting == 0) pet.Play("微笑");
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
                if (Ui.ConfirmStopFocus(pet, goal, clock)) {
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
                    if (pet.quietMode && !pet.IsMouseOver) pet.Opacity = 0.45;
                }

                UpdateFocusUi();
                if (wasRest) {
                    if (pet.automaticMotion) pet.Play("idle");
                    if (completed) {
                        pet.Notify(Cue.Rested);
                        pet.bubble.Say("休息结束啦，点我开下一轮。", 12000, delegate { if (!Active) OpenFocusStartDialog(25); });
                    }
                    return;
                }
                if (completed) {
                    try { FocusLog.Record(pet.local, goal, mins, checks, focused); }
                    catch (Exception error) { Ui.Alert(pet, "专注记录未保存", error.Message); }
                    pet.Notify(Cue.Complete);
                    if (pet.waiting == 0) pet.Play("开心");
                    string report = checks > 0
                        ? mins + " 分钟专注达成！巡检 " + checks + " 次，专注率 " + ((int)Math.Round(focused * 100.0 / checks)) + "%。"
                        : mins + " 分钟专注完成啦！起来喝口水、活动一下吧。";
                    pet.bubble.Say(report + " 点我休息 5 分钟。", 15000, StartBreak);
                } else {
                    pet.bubble.Say("好，这次专注先到这里。", 2600);
                }
            }

            void UpdateFocusUi() {
                bool active = Active;
                breakItem.IsEnabled = !active;
                focusStopMenu.Header = trayFocusStop.Text = resting ? "结束休息" : "结束当前专注";
                if (focusPauseMenu != null) {
                    focusPauseMenu.IsEnabled = active && !resting;
                    focusPauseMenu.Header = focusPaused ? "继续专注" : "暂停专注（3 分钟缓冲）";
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
                focusPlaque.SetSuspended(inspectionPaused, focusPaused, resting);
                focusPlaque.UpdateState(focusSecondsLeft, Math.Max(1, focusMinutesTotal * 60), focusPaused, pauseSecondsLeft, focusPlaqueAlert);
                pet.sprite.ToolTip = (resting ? "休息中：" : focusPaused ? "专注已暂停：" : "专注进行中：") + clock + "（右击可暂停或结束）";
                pet.chat.SetFocusStatus((resting ? "休息 " : focusPaused ? "已暂停 " : "专注 ") + clock, RequestStopFocus);
            }
        }
    }
}
