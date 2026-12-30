// 处理连续摸头循环、拨呆毛、按住脸颊戳脸、中键道具、右键投喂与拖拽阈值分流。
using System;
using System.Diagnostics;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;

namespace Xiaosiyou {
    partial class Pet {
        readonly DispatcherTimer cheekHoldTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(260) };
        bool pressPending;
        bool cheekHolding;
        bool cheekTriggered;
        bool patLoopActive;
        bool patCountedInSession;
        DateTime patLastMoveUtc = DateTime.MinValue;
        DateTime lastAhogeUtc = DateTime.MinValue;
        double ahogeStartX;
        double ahogeLastX;
        readonly Stopwatch ahogeWindow = new Stopwatch();
        string pendingDragLine;

        void InitInteraction() {
            cheekHoldTimer.Tick += OnCheekHoldElapsed;
            Closed += delegate { cheekHoldTimer.Stop(); };
        }

        void StopInteractionTimers() {
            cheekHoldTimer.Stop();
            cheekHolding = false;
            patWindow.Reset();
            ahogeWindow.Reset();
            patLoopActive = false;
            patCountedInSession = false;
        }

        void StopHeadpatLoop() {
            patLoopActive = false;
            patCountedInSession = false;
        }

        bool IsAhogePoint(Point pos) {
            return pos.Y <= Height * 0.24 && pos.X >= Width * 0.22 && pos.X <= Width * 0.78;
        }

        bool IsHeadpatPoint(Point pos) {
            return pos.Y > Height * 0.24 && pos.Y <= Height * 0.56 && pos.X >= Width * 0.16 && pos.X <= Width * 0.84;
        }

        bool IsCheekPoint(Point pos) {
            return pos.Y >= Height * 0.34 && pos.Y <= Height * 0.54 && pos.X >= Width * 0.24 && pos.X <= Width * 0.76;
        }

        void TriggerInteractionFeedback(string interactionKind, string fallbackLine, int durationMs) {
            string line = life != null ? life.Interact(interactionKind) : null;
            if (String.IsNullOrEmpty(line)) line = fallbackLine;
            if (!String.IsNullOrEmpty(line) && !quietMode) {
                bubble.Say(line, durationMs);
            }
        }

        // 连续摸头整轮仅计一次好感与台词，持续抚摸中段循环不重启、不重复记账。
        void CommitHeadpatInteraction() {
            if (patCountedInSession) return;
            patCountedInSession = true;
            TriggerInteractionFeedback("连续摸头", null, 3000);
        }

        void TriggerFeedFromMenu() {
            if (dragging || waiting > 0) return;
            StopHeadpatLoop();
            Play(PetGesture.Feed.Name);
            TriggerInteractionFeedback("投喂", "啊呜，吃一口！", 3000);
        }

        void TriggerPropFromUser() {
            if (dragging || waiting > 0) return;
            StopHeadpatLoop();
            Play(PetGesture.Prop.Name);
            TriggerInteractionFeedback("专属道具", PetGesture.Prop.Reply, 2700);
        }

        void OnPetMouseDown(object sender, MouseButtonEventArgs e) {
            if (e.ChangedButton != MouseButton.Middle || dragging || waiting > 0) return;
            TriggerPropFromUser();
            e.Handled = true;
        }

        // 按下不硬切 idle：脸颊停留触发戳脸（并消费单击），越过阈值则转拖动。
        void OnPetMouseLeftButtonDown(object sender, MouseButtonEventArgs e) {
            Rest();
            patWindow.Reset();
            ahogeWindow.Reset();
            StopHeadpatLoop();
            Point localPos = e.GetPosition(this);
            start = PointToScreen(localPos);
            pressPending = true;
            cheekTriggered = false;
            dragging = false;
            cheekHoldTimer.Stop();
            cheekHolding = false;
            if (IsCheekPoint(localPos) && waiting == 0 && !IsSurfaceBusy && (action == "idle" || walk != null)) {
                cheekHolding = true;
                cheekHoldTimer.Start();
            }
            CaptureMouse();
        }

        void OnCheekHoldElapsed(object sender, EventArgs e) {
            cheekHoldTimer.Stop();
            if (!cheekHolding || dragging || !IsMouseCaptured || Mouse.LeftButton != MouseButtonState.Pressed) {
                cheekHolding = false;
                return;
            }
            cheekHolding = false;
            cheekTriggered = true;
            // 戳脸成功后消费本次按下，松手不再弹出聊天；若继续拉动超阈值仍可转拖动。
            pressPending = false;
            Play(PetGesture.PokeCheek.Name);
            TriggerInteractionFeedback("戳脸", "唔，被戳到脸颊啦。", 3000);
        }

        void OnPetLostMouseCapture(object sender, MouseEventArgs e) {
            cheekHoldTimer.Stop();
            cheekHolding = false;
            if (!dragging) {
                pressPending = false;
                cheekTriggered = false;
            }
        }

        void OnPetMouseMove(object sender, MouseEventArgs e, DispatcherTimer pointer, ContextMenu menu) {
            if (IsMouseCaptured && e.LeftButton == MouseButtonState.Pressed) {
                var delta = PointToScreen(e.GetPosition(this)) - start;
                if (delta.Length > 5) {
                    cheekHoldTimer.Stop();
                    cheekHolding = false;
                    pressPending = false;
                    cheekTriggered = false;
                    double fromX = Left, fromY = Top;
                    BeginDragMotion();
                    ReleaseMouseCapture();
                    pointer.Interval = TimeSpan.FromMilliseconds(33);
                    try { DragMove(); } finally {
                        pointer.Interval = TimeSpan.FromMilliseconds(100);
                        EndDragMotion(fromX, fromY);
                    }
                }
                return;
            }

            if (IsMouseCaptured || dragging || IsSurfaceBusy || waiting > 0 || menu.IsOpen) return;
            Point pos = e.GetPosition(this);
            double scaleFactor = petScale / (2.0 / 3.0);

            // 正在连续摸头中段循环或收步过渡期间，只要手在头顶继续轻划即维持循环不重启。
            if (patLoopActive) {
                if (IsHeadpatPoint(pos)) {
                    double dxLoop = pos.X - patLastX;
                    if (Math.Abs(dxLoop) >= 1.5) {
                        patLastMoveUtc = DateTime.UtcNow;
                        patLastX = pos.X;
                    }
                    return;
                }
                if (pos.Y > Height * 0.58) {
                    StopHeadpatLoop();
                }
            }

            if (action != "idle" && walk == null) {
                patWindow.Reset();
                ahogeWindow.Reset();
                return;
            }

            // 顶部呆毛区横向轻拨触发拨呆毛；与中下头冠区的来回顺毛区分开。
            if (IsAhogePoint(pos)) {
                patWindow.Reset();
                if (!ahogeWindow.IsRunning || ahogeWindow.ElapsedMilliseconds > 320) {
                    ahogeWindow.Restart();
                    ahogeStartX = pos.X;
                    ahogeLastX = pos.X;
                } else {
                    double step = pos.X - ahogeLastX;
                    if (Math.Abs(step) >= 1.5) ahogeLastX = pos.X;
                    if (Math.Abs(pos.X - ahogeStartX) >= 13 * scaleFactor && (DateTime.UtcNow - lastAhogeUtc).TotalSeconds >= 3.5) {
                        lastAhogeUtc = DateTime.UtcNow;
                        ahogeWindow.Reset();
                        Play(PetGesture.FlickAhoge.Name);
                        TriggerInteractionFeedback("拨呆毛", "喂，别老拨我头顶的呆毛啦……", 3200);
                    }
                }
                return;
            }
            ahogeWindow.Reset();

            if (IsHeadpatPoint(pos)) {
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
                        if (patReversals >= 2 && patTravel >= 16 * scaleFactor && (DateTime.UtcNow - lastPat).TotalSeconds >= 4) {
                            lastPat = DateTime.UtcNow;
                            patWindow.Reset();
                            patLoopActive = true;
                            patCountedInSession = false;
                            patLastMoveUtc = DateTime.UtcNow;
                            if (walk != null) {
                                QueueAfterStep(PetGesture.Headpat.Name);
                            } else {
                                Play(PetGesture.Headpat.Name);
                            }
                            CommitHeadpatInteraction();
                        }
                    }
                }
            } else {
                patWindow.Reset();
            }
        }

        void OnPetMouseLeftButtonUp(object sender, MouseButtonEventArgs e) {
            cheekHoldTimer.Stop();
            cheekHolding = false;
            bool clicked = pressPending && !dragging && !cheekTriggered;
            pressPending = false;
            cheekTriggered = false;
            if (IsMouseCaptured) ReleaseMouseCapture();
            if (clicked) {
                if (walk != null && queuedAction == null) QueueAfterStep("idle");
                ShowChat();
            }
        }

        void OnPetPointerTick(object sender, EventArgs e) {
            if (!IsVisible) return;
            if (dragging) {
                if (PanicDragFrame()) return;
                int remaining;
                var drag = PetGesture.Drag;
                int index = PoseAt(drag.Delays, (int)(dragTime.ElapsedMilliseconds % drag.Delays.Sum()), out remaining);
                sprite.Source = MotionFrame(drag, index);
            } else if (action == "idle" && !IsSurfaceBusy) {
                int next = ComputeGaze();
                if (gaze != next) { gaze = next; Display(); }
            }
        }

        static void GetHeadpatLoopBounds(int[] delays, out int startMs, out int endMs) {
            startMs = 0;
            endMs = 0;
            if (delays == null || delays.Length < 4) return;
            int startIdx = Math.Max(1, delays.Length * 28 / 100);
            int endIdx = Math.Max(startIdx + 1, delays.Length * 72 / 100);
            for (int i = 0; i < startIdx; i++) startMs += delays[i];
            endMs = startMs;
            for (int i = startIdx; i < endIdx; i++) endMs += delays[i];
        }
    }
}
