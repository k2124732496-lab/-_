// 按真实经过时间播放动作，统一接入 PetLife 节律、角色运动门控、专属动作调度与表面物理协同。
using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;

namespace Xiaosiyou {
    partial class Pet {
        bool followLanding;
        bool inFollowUp;
        bool pendingPeekInvite;
        string queuedAction;
        int releaseOffset;
        double cruiseAccelAt;

        void Settle() {
            if (!automaticMotion || queuedAction != null) return;
            if (walk != null) QueueAfterStep("idle");
            else if (gesture != null) ReleaseGesture("idle");
        }

        void QueueAfterStep(string next) {
            if (walk == null) return;
            cruiseAccelAt = 0;
            walk.StopAfterStride(travel.Elapsed.TotalMilliseconds);
            duration = walk.Duration;
            queuedAction = next;
        }

        void ReleaseGesture(string next) {
            // 坐姿和睡姿跳过中段的停留，保留起身过程。
            if (action == "坐下" || action == "睡觉") {
                var delays = timings[action];
                int rise = delays.TakeWhile(ms => ms == delays[0]).Count();
                int endPose = Math.Max(frame, delays.Length - 1 - Math.Min(frame, rise));
                releaseOffset = Math.Max(0, delays.Take(endPose).Sum() - (int)travel.ElapsedMilliseconds);
            }
            queuedAction = next;
        }

        static readonly string[] RoleIdleCandidates = {
            "慢走", "小跑", "jumping", "靠近探头",
            "专属道具", "吃糕点", "伸懒腰", "坐下", "睡觉",
            "微笑", "开心", "害羞", "打哈欠", "鞠躬", "挥手告别"
        };

        bool IsRoleGated() {
            return activeSkin != null && activeSkin.IsRole;
        }

        // 新角色静态/原地动作需实存图集，旧包与内置角色保持原行为。
        bool HasRoleClip(PetGesture clip) {
            return !IsRoleGated() || (clip != null && activeSkin.Has(clip));
        }

        // 新角色走跑跳爬等位移/物理动作需实存合规整图，禁止单帧滑行或漂浮。
        bool HasRoleAnimation(PetGesture clip) {
            return !IsRoleGated() || (clip != null && activeSkin.HasAnimation(clip));
        }

        static bool IsCustomAction(string name) {
            return !String.IsNullOrEmpty(name) && name.StartsWith("custom:", StringComparison.Ordinal);
        }

        bool CanPlayAction(string name) {
            if (String.IsNullOrEmpty(name) || name == "idle" || name == "running") return true;
            if (IsCustomAction(name)) return true;
            if (!IsRoleGated()) return true;
            if (name == "stroll" || name == PetGesture.Walk.Name) return HasRoleAnimation(PetGesture.Walk);
            if (name == "run" || name == "running-left" || name == "running-right" || name == PetGesture.Run.Name)
                return HasRoleAnimation(PetGesture.Run);
            if (name == "jumping" || name == "hop" || name == PetGesture.Jump.Name)
                return HasRoleAnimation(PetGesture.Jump);
            PetGesture found = PetGesture.FindAny(name);
            if (found == null) return false;
            if (found == PetGesture.Walk || found == PetGesture.Run || found == PetGesture.Jump ||
                found == PetGesture.EdgeGrab || found == PetGesture.Climb || found == PetGesture.Vault ||
                found == PetGesture.TopHang || found == PetGesture.DangleSit) {
                return HasRoleAnimation(found);
            }
            return HasRoleClip(found);
        }

        bool CanUseIdleCandidate(string name, bool allowLocomotion) {
            if (String.IsNullOrEmpty(name)) return false;
            if (!allowLocomotion && IsLocomotionAction(name)) return false;
            if (name == PetGesture.Peek.Name && !HasRoleClip(PetGesture.Peek)) return false;
            return CanPlayAction(name);
        }

        // 新角色自主待机只从已具备资源的动作中选择，无可用项返回 null 保持原地闲置。
        string ChooseRoleIdleAction() {
            bool allowLocomotion = !AssistantDesk.Busy && CanExploreDesktop();
            var pool = new List<string>();
            bool night = CompanionCare.Night(DateTime.Now);
            for (int i = 0; i < RoleIdleCandidates.Length; i++) {
                string name = RoleIdleCandidates[i];
                if (!CanUseIdleCandidate(name, allowLocomotion)) continue;
                if (name == "睡觉" && !night && life.Energy >= 35) continue;
                pool.Add(name);
            }
            if (pool.Count == 0) return null;
            for (int attempt = 0; attempt < 4; attempt++) {
                string pick = life.ChooseAction(random, lastIdleAction, focus.Resting);
                if (CanUseIdleCandidate(pick, allowLocomotion)) return pick;
            }
            if (pool.Count > 1 && !String.IsNullOrEmpty(lastIdleAction)) {
                pool.Remove(lastIdleAction);
            }
            return pool[random.Next(pool.Count)];
        }

        bool CanWander() {
            return !quietMode && !focus.Focusing && !IsMouseOver && !IsMouseCaptured &&
                !dragging && !IsSurfaceBusy && !ContextMenu.IsOpen && !chat.InUse &&
                !chat.IsBusy && !patLoopActive && !cheekHolding && IsVisible;
        }

        bool CanExploreDesktop() {
            return !AssistantDesk.Busy && life.CanExplore(focus.Resting);
        }

        static bool IsLocomotionAction(string name) {
            return name == PetGesture.Walk.Name || name == PetGesture.Run.Name ||
                name == "stroll" || name == "run" || name == "running-left" ||
                name == "running-right" || name == "jumping" || name == "hop" ||
                name == PetGesture.Peek.Name;
        }

        void GetWorkAreaBounds(out Point min, out Point max) {
            var bounds = System.Windows.Forms.Screen.FromHandle(new WindowInteropHelper(this).Handle).WorkingArea;
            var source = PresentationSource.FromVisual(this);
            Matrix toDip = source != null && source.CompositionTarget != null
                ? source.CompositionTarget.TransformFromDevice
                : Matrix.Identity;
            min = toDip.Transform(new Point(bounds.Left, bounds.Top));
            max = toDip.Transform(new Point(bounds.Right, bounds.Bottom));
            double safeLeft, safeRight;
            if (surfacePhysics != null && surfacePhysics.AttachedSurface == SurfaceKind.WindowTop &&
                surfacePhysics.AttachedWindow != IntPtr.Zero &&
                surfacePhysics.TryGetWalkBounds(toDip, out safeLeft, out safeRight)) {
                min.X = safeLeft;
                max.X = safeRight + Width;
            }
        }

        static bool ParseGaitRequest(string name, out bool targetRun, out int direction) {
            targetRun = false;
            direction = 0;
            if (name == "stroll" || name == PetGesture.Walk.Name) return true;
            if (name == "run" || name == PetGesture.Run.Name) { targetRun = true; return true; }
            if (name == "running-left") { targetRun = true; direction = -1; return true; }
            if (name == "running-right") { targetRun = true; direction = 1; return true; }
            return false;
        }

        bool TrySwitchWalkGait(bool targetRun, bool auto, int requestedDir, string rawName) {
            if (walk == null) return false;
            if (!HasRoleAnimation(targetRun ? PetGesture.Run : PetGesture.Walk)) return false;
            Point min, max;
            GetWorkAreaBounds(out min, out max);
            double roomFromOrigin = walk.Direction > 0
                ? Math.Max(0, max.X - Width - originX)
                : Math.Max(0, originX - min.X);
            double elapsed = travel.Elapsed.TotalMilliseconds;
            if (walk.SwitchGait(elapsed, targetRun, roomFromOrigin, timings[PetGesture.Walk.Name], timings[PetGesture.Run.Name])) {
                duration = walk.Duration;
                queuedAction = null;
                cruiseAccelAt = 0;
                if (!auto) automaticMotion = false;
                return true;
            }
            if (auto) return false;
            if (walk.InTail(elapsed)) {
                queuedAction = rawName;
                return false;
            }
            // 同向剩余空间不足：未限定方向且反向宽敞时先收步回正再转身，否则安全收步。
            if (targetRun && requestedDir == 0) {
                double oppRoom = walk.Direction > 0 ? Math.Max(0, Left - min.X) : Math.Max(0, max.X - Width - Left);
                if (PetWalk.HasRoom(outfit + "-run", oppRoom, Width / 192)) {
                    QueueAfterStep(walk.Direction > 0 ? "running-left" : "running-right");
                    return false;
                }
            }
            walk.StopAfterStride(elapsed);
            duration = walk.Duration;
            return false;
        }

        // 低频主动靠近探头：允许走位且光标较远时先朝光标挪近一步再探头邀请，否则原地探头。
        void StartPeekMotion(bool withInvite) {
            if (!HasRoleClip(PetGesture.Peek)) {
                Rest();
                if (action != "idle") Play("idle");
                return;
            }
            if (!AssistantDesk.Busy && life.CanExplore(focus.Resting) && walk == null && HasRoleAnimation(PetGesture.Walk)) {
                Point cursor = Mouse.GetPosition(this);
                double dx = cursor.X - Width * 0.5;
                if (Math.Abs(dx) > Width * 1.4) {
                    Point min, max;
                    GetWorkAreaBounds(out min, out max);
                    int dir = dx > 0 ? 1 : -1;
                    double room = dir > 0 ? Math.Max(0, max.X - Width - Left) : Math.Max(0, Left - min.X);
                    if (PetWalk.HasRoom(outfit, room, Width / 192)) {
                        StartDirectedApproachWalk(dir, PetGesture.Peek.Name, withInvite);
                        return;
                    }
                }
            }
            pendingPeekInvite = withInvite;
            Play(PetGesture.Peek.Name, true);
        }

        void StartDirectedApproachWalk(int dir, string afterAction, bool withInvite) {
            if (dragging || TryLeaveSurface(PetGesture.Walk.Name)) return;
            if (!HasRoleAnimation(PetGesture.Walk)) {
                if (CanPlayAction(afterAction)) {
                    pendingPeekInvite = withInvite && afterAction == PetGesture.Peek.Name;
                    Play(afterAction, true);
                } else {
                    Rest();
                    if (action != "idle") Play("idle");
                }
                return;
            }
            Point min, max;
            GetWorkAreaBounds(out min, out max);
            var approach = PetWalk.Create(outfit, Math.Max(0, Left - min.X), Math.Max(0, max.X - Width - Left),
                Width / 192, timings[PetGesture.Walk.Name], random, dir);
            if (approach == null) {
                pendingPeekInvite = withInvite;
                Play(afterAction, true);
                return;
            }
            // 凑近仅保留一步与收步段，避免走过头。
            approach.StopAfterStride(approach.FirstCycleTime + 1);
            queuedAction = afterAction;
            pendingPeekInvite = withInvite;
            releaseOffset = 0;
            cruiseAccelAt = 0;
            timer.Stop();
            CompositionTarget.Rendering -= MoveFrame;
            if (action == "jumping") Top = originY;
            followLanding = false;
            automaticMotion = true;
            gesture = PetGesture.Walk;
            action = PetGesture.Walk.Name;
            frame = 0;
            originX = Left;
            originY = Top;
            walk = approach;
            duration = walk.Duration;
            PreloadHotMotionClips();
            Display();
            travel.Restart();
            CompositionTarget.Rendering += MoveFrame;
        }

        // 拖动超过阈值时才中断当前动作，保留窗口当前高度并直接呈现拎起首帧。
        void BeginDragMotion() {
            InterruptSurface();
            StopInteractionTimers();
            timer.Stop();
            CompositionTarget.Rendering -= MoveFrame;
            walk = null;
            gesture = null;
            queuedAction = null;
            releaseOffset = 0;
            followLanding = false;
            inFollowUp = false;
            pendingPeekInvite = false;
            pendingDragLine = null;
            automaticMotion = false;
            cruiseAccelAt = 0;
            action = "dragging";
            frame = 0;
            dragging = true;
            dragTime.Restart();
            ShowDragStartFrame();
            StartSurfaceDrag();
        }

        void EndDragMotion(double fromX, double fromY) {
            dragging = false;
            dragTime.Reset();
            Rest();
            focus.OnDragged();
            double moved = Math.Sqrt(Math.Pow(Left - fromX, 2) + Math.Pow(Top - fromY, 2));
            string dragLine = life.Interact("拖动");
            if (EndSurfaceDrag()) {
                if (moved >= 100 && !String.IsNullOrEmpty(dragLine)) pendingDragLine = dragLine;
                return;
            }
            if (moved >= 100 && !String.IsNullOrEmpty(dragLine)) pendingDragLine = dragLine;
            CompleteLandingAfterDrop(moved >= 100);
        }

        // 供自由放置与物理着地共同调用：直入落地缓冲，落盘延后不阻塞首帧。
        internal void CompleteLandingAfterDrop(bool startled) {
            string remark = pendingDragLine;
            pendingDragLine = null;
            bool showRemark = startled && waiting == 0 && afterThinking == null;
            if (HasRoleClip(PetGesture.Landing)) {
                Play("落地");
                followLanding = showRemark;
            } else if (waiting > 0) {
                Play("running");
            } else if (afterThinking != null) {
                string replyAction = afterThinking;
                afterThinking = null;
                Play(replyAction);
            } else if (showRemark && !quietMode && CanPlayAction("被吓一跳")) {
                Play("被吓一跳");
            } else {
                Play("idle");
            }
            SavePetPosition();
            if (showRemark && !quietMode) {
                if (String.IsNullOrEmpty(remark)) {
                    bool smile = random.Next(10) < 7;
                    remark = smile ? "换个新地方坐着啦！" : "哇，飞起来啦！";
                }
                bubble.Say(remark, 2600);
            }
        }

        void FinishMotion() {
            string completed = action;
            bool wasAutomatic = automaticMotion;
            bool wasWalk = gesture == PetGesture.Walk;
            bool wasFollowUp = inFollowUp;
            walk = null;
            gesture = null;
            cruiseAccelAt = 0;
            inFollowUp = false;

            if (completed == PetGesture.Headpat.Name) {
                StopHeadpatLoop();
            }

            if (completed == "落地") {
                if (waiting > 0) {
                    Play("running");
                    return;
                }
                if (afterThinking != null) {
                    string replyAction = afterThinking;
                    afterThinking = null;
                    Play(replyAction);
                    return;
                }
                if (followLanding && !quietMode && CanPlayAction("被吓一跳")) {
                    Play("被吓一跳");
                    return;
                }
                Play("idle");
                return;
            }
            if (queuedAction != null) {
                string nextAction = queuedAction;
                queuedAction = null;
                if (nextAction == "running" && waiting == 0) {
                    Play("idle");
                } else {
                    Play(nextAction, wasAutomatic);
                }
                return;
            }
            if (waiting > 0) {
                Play("running");
                return;
            }
            if (afterThinking != null) {
                string pendingReply = afterThinking;
                afterThinking = null;
                Play(pendingReply);
                return;
            }
            // 好感解锁的额外一步连贯表演（每次最多 1 段，避免循环），助手忙碌时不走位。
            if (!wasFollowUp && CanWander()) {
                string bonus = life.FollowUp(completed, random, focus.Resting);
                if (bonus != null && !(AssistantDesk.Busy && IsLocomotionAction(bonus)) && CanPlayAction(bonus)) {
                    inFollowUp = true;
                    lastIdleAction = bonus;
                    if (bonus == PetGesture.Peek.Name) {
                        StartPeekMotion(true);
                    } else {
                        Play(bonus, true);
                    }
                    return;
                }
            }
            if (wasAutomatic && CanWander()) {
                string next = null;
                if (wasWalk && random.Next(3) != 0) next = "坐下";
                else if (completed == "坐下") next = CompanionCare.Night(DateTime.Now) ? "打哈欠" : "伸懒腰";
                else if (completed == "打哈欠") next = "睡觉";
                if (next != null && CanPlayAction(next)) {
                    lastIdleAction = next;
                    Play(next, true);
                    return;
                }
            }
            Play("idle");
        }

        void Play(string name, bool auto = false) {
            if (dragging) return;
            if (waiting > 0 && name != "running" && name != "落地" && name != PetGesture.Dizzy.Name) return;
            if (action == "落地" && name == "running") return;
            if (!CanPlayAction(name)) {
                if (IsSurfaceBusy || walk != null || action == "jumping" ||
                    ((gesture != null || IsCustomAction(action)) && travel.ElapsedMilliseconds + releaseOffset < duration)) {
                    return;
                }
                name = "idle";
            }
            if (TryLeaveSurface(name)) return;

            string rawName = name;
            if (walk != null && name != "idle" && name != "落地") {
                bool targetRun;
                int reqDir;
                if (ParseGaitRequest(name, out targetRun, out reqDir)) {
                    if (reqDir != 0 && reqDir != walk.Direction) {
                        QueueAfterStep(name);
                        return;
                    }
                    if (targetRun != walk.TargetRunning) {
                        TrySwitchWalkGait(targetRun, auto, reqDir, name);
                    }
                    return;
                }
                QueueAfterStep(name);
                return;
            }
            if (gesture != null && name != "idle" && name != "落地" && travel.ElapsedMilliseconds + releaseOffset < duration &&
                (action == "坐下" || action == "睡觉" || duration - travel.ElapsedMilliseconds <= 250)) {
                ReleaseGesture(name);
                return;
            }

            queuedAction = null;
            releaseOffset = 0;
            cruiseAccelAt = 0;
            timer.Stop();
            CompositionTarget.Rendering -= MoveFrame;
            if (action == "jumping") Top = originY;
            walk = null;
            followLanding = false;
            if (!auto) inFollowUp = false;
            Rest();

            automaticMotion = auto || rawName == "stroll" || rawName == "hop";
            if (name == "stroll") name = PetGesture.Walk.Name;
            else if (name == "hop") name = "jumping";
            int direction = name == "running-left" ? -1 : name == "running-right" ? 1 : 0;
            if (direction != 0 || name == "run") name = PetGesture.Run.Name;

            if (name != PetGesture.Headpat.Name) {
                StopHeadpatLoop();
            }
            if (name != PetGesture.Peek.Name) {
                pendingPeekInvite = false;
            }

            if (IsCustomAction(name)) {
                gesture = null;
                if (!TryPrepareCustom(name) || !timings.ContainsKey(name) || timings[name] == null || timings[name].Length == 0) {
                    name = "idle";
                }
            } else if (name == "idle" || name == "jumping" || name == "running") {
                gesture = null;
            } else {
                gesture = PetGesture.FindAny(name);
                if (gesture == null) {
                    name = "idle";
                } else {
                    name = gesture.Name;
                    if (!timings.ContainsKey(name)) timings[name] = gesture.Delays;
                }
            }

            if (name == "running") afterThinking = null;
            action = name;
            frame = 0;
            duration = timings[action].Sum();
            bool moving = gesture == PetGesture.Walk || gesture == PetGesture.Run || name == "jumping";
            if (moving) {
                originX = Left;
                originY = Top;
                Point min, max;
                GetWorkAreaBounds(out min, out max);
                if (name == "jumping") {
                    distance = Math.Min((automaticMotion ? random.Next(18, 31) : 60) * petScale, Math.Max(0, Top - min.Y));
                } else {
                    string track = outfit + (gesture == PetGesture.Run ? "-run" : "");
                    walk = PetWalk.Create(track, Math.Max(0, Left - min.X), Math.Max(0, max.X - Width - Left),
                        Width / 192, timings[action], random, direction);
                    if (walk == null) { Play("idle"); return; }
                    duration = walk.Duration;
                    // 空闲慢走且允许整屏探索时，有机会中途同向自然加速成小跑。
                    if (automaticMotion && gesture == PetGesture.Walk && CanExploreDesktop() && HasRoleAnimation(PetGesture.Run)) {
                        bool night = CompanionCare.Night(DateTime.Now);
                        if (random.Next(100) < (night ? 12 : 35)) cruiseAccelAt = walk.FirstCycleTime + 120;
                    }
                    PreloadHotMotionClips();
                }
            } else if (action == "idle") {
                gaze = ComputeGaze();
            } else if (action == PetGesture.Peek.Name && pendingPeekInvite) {
                pendingPeekInvite = false;
                if (!quietMode && !focus.Focusing && !bubble.IsVisible) {
                    string invite = life.InvitationLine(random);
                    if (!String.IsNullOrEmpty(invite)) {
                        bubble.Say(invite, 4800, delegate { ShowChat(); });
                    }
                }
            }
            Display();
            travel.Restart();
            if (moving) CompositionTarget.Rendering += MoveFrame;
            else {
                timer.Interval = TimeSpan.FromMilliseconds(timings[action][0]);
                timer.Start();
            }
        }

        internal static int PoseAt(int[] delays, int elapsed, out int remaining) {
            int index = 0;
            while (index < delays.Length - 1 && elapsed >= delays[index]) elapsed -= delays[index++];
            remaining = Math.Max(1, delays[index] - elapsed);
            return index;
        }

        void MoveFrame(object sender, EventArgs args) {
            if (walk != null) {
                double t = travel.Elapsed.TotalMilliseconds;
                int pose;
                bool poseRunning;
                Left = originX + walk.Sample(Math.Min(duration, t), out pose, out poseRunning);
                if (t >= duration) { FinishMotion(); return; }
                PetGesture activeClip = poseRunning ? PetGesture.Run : PetGesture.Walk;
                if (pose != frame || gesture != activeClip) {
                    gesture = activeClip;
                    action = activeClip.Name;
                    frame = pose;
                    Display();
                }
                if (cruiseAccelAt > 0 && t >= cruiseAccelAt) {
                    cruiseAccelAt = 0;
                    if (automaticMotion && queuedAction == null && CanWander() && CanExploreDesktop() &&
                        !walk.TargetRunning && HasRoleAnimation(PetGesture.Run)) {
                        TrySwitchWalkGait(true, true, 0, PetGesture.Run.Name);
                    }
                }
                return;
            }
            long elapsed = travel.ElapsedMilliseconds + releaseOffset;
            // 连续摸头在手仍持续抚摸时停留在中段闭眼循环，停手超过阈值后自然睁眼收尾。
            if (action == PetGesture.Headpat.Name && patLoopActive) {
                if ((DateTime.UtcNow - patLastMoveUtc).TotalMilliseconds > 520) {
                    patLoopActive = false;
                } else {
                    int loopStartMs, loopEndMs;
                    GetHeadpatLoopBounds(timings[action], out loopStartMs, out loopEndMs);
                    if (loopEndMs > loopStartMs && elapsed >= loopEndMs) {
                        int loopLen = loopEndMs - loopStartMs;
                        long wrapped = loopStartMs + ((elapsed - loopStartMs) % loopLen);
                        releaseOffset -= (int)(elapsed - wrapped);
                        elapsed = wrapped;
                    }
                }
            }
            if (elapsed >= duration) {
                if (action == "idle") {
                    if (idleTime.ElapsedMilliseconds >= idleDelay && CanWander()) {
                        CharacterAction customPick = CharacterActions.Pick(activeSkin, random);
                        if (customPick != null) {
                            lastIdleAction = customPick.Key;
                            Play(customPick.Key, true);
                            return;
                        }
                        if (CanExploreDesktop() && random.Next(100) < (focus.Resting ? 28 : 22) && TryExploreSurface()) {
                            Rest();
                            return;
                        }
                        string next = IsRoleGated()
                            ? ChooseRoleIdleAction()
                            : life.ChooseAction(random, lastIdleAction, focus.Resting);
                        if (next == null || (AssistantDesk.Busy && IsLocomotionAction(next))) {
                            Rest();
                        } else {
                            lastIdleAction = next;
                            if (next == PetGesture.Peek.Name) {
                                StartPeekMotion(true);
                                return;
                            }
                            Play(next, true);
                            if (!local.Ui.DisableCare && !bubble.IsVisible && next == "吃糕点" && random.Next(4) == 0)
                                bubble.Say("偷偷吃一口小点心～", 3000);
                            return;
                        }
                    }
                } else if (action == "running") {
                    if (waiting == 0) {
                        string replyAction = afterThinking ?? "idle";
                        afterThinking = null;
                        Play(replyAction);
                        return;
                    }
                } else { FinishMotion(); return; }
                travel.Restart();
                elapsed = 0;
            }
            if (action == "jumping") {
                PetGesture.MotionSegment air = PetGesture.Jump.Segment("air");
                double phase = air.DurationMs > 0
                    ? Math.Max(0, Math.Min(1, (elapsed - air.StartMs) / (double)air.DurationMs))
                    : 0;
                Top = originY - distance * 4 * phase * (1 - phase);
            }
            int remaining;
            int nextFrame = PoseAt(timings[action], (int)elapsed, out remaining);
            if (nextFrame != frame) { frame = nextFrame; Display(); }
            if (timer.IsEnabled) timer.Interval = TimeSpan.FromMilliseconds(remaining);
        }
    }
}
