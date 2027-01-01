// 桌宠物理与窗口外沿交互接线层：负责菜单入口、拖放接管、按需渲染驱动、姿态绘制与窗口跟随恢复。
using System;
using System.Diagnostics;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace Xiaosiyou {
    partial class Pet {
        WindowSurfaceTracker surfaceTracker;
        PetPhysicsEngine surfacePhysics;
        readonly Stopwatch surfaceFrameClock = new Stopwatch();
        readonly Stopwatch surfacePoseClock = new Stopwatch();

        bool surfaceTicking;
        bool surfaceInitialized;
        string deferredSurfaceAction;
        double dangleSitElapsed;
        double dangleSitLimit;

        PetGesture surfacePoseClip;
        int surfacePoseTotalMs;
        int surfacePoseFrame = -1;
        bool surfacePoseFlipped;

        // 物理动画、垂腿坐或晕眩恢复期间为真，外部不应覆盖当前姿态。
        bool IsSurfaceBusy {
            get {
                if (surfacePhysics == null) return false;
                if (surfacePhysics.IsDizzy) return true;
                PetPhysicsState st = surfacePhysics.State;
                return st == PetPhysicsState.Airborne ||
                    st == PetPhysicsState.JumpingToSurface ||
                    st == PetPhysicsState.EdgeHang ||
                    st == PetPhysicsState.EdgeSlide ||
                    st == PetPhysicsState.Climbing ||
                    st == PetPhysicsState.Vaulting ||
                    st == PetPhysicsState.DangleSit;
            }
        }

        // 是否处于下落/跳跃/攀爬/悬挂/晕眩等必须延后新请求的强物理阶段。
        bool IsHardSurfaceTransition {
            get {
                if (surfacePhysics == null) return false;
                if (surfacePhysics.IsDizzy) return true;
                PetPhysicsState st = surfacePhysics.State;
                return st == PetPhysicsState.Airborne ||
                    st == PetPhysicsState.JumpingToSurface ||
                    st == PetPhysicsState.EdgeHang ||
                    st == PetPhysicsState.EdgeSlide ||
                    st == PetPhysicsState.Climbing ||
                    st == PetPhysicsState.Vaulting;
            }
        }

        // 同步当前角色的表面物理能力，缺图时逐步禁攀爬/吸墙/跳窗但保留重力落地。
        void SyncSurfaceCapabilities() {
            if (surfacePhysics == null) return;
            surfacePhysics.WalkTrackName = outfit;
            surfacePhysics.SurfaceJumpEnabled = HasRoleAnimation(PetGesture.Jump);
            surfacePhysics.EdgeGrabEnabled = HasRoleAnimation(PetGesture.EdgeGrab);
            surfacePhysics.TopHangEnabled = HasRoleAnimation(PetGesture.TopHang);
            surfacePhysics.ClimbEnabled = HasRoleAnimation(PetGesture.Climb);
            surfacePhysics.VaultEnabled = HasRoleAnimation(PetGesture.Vault);
            surfacePhysics.WalkEnabled = HasRoleAnimation(PetGesture.Walk);
            surfacePhysics.DangleSitEnabled = HasRoleAnimation(PetGesture.DangleSit);
            surfacePhysics.DizzyEnabled = HasRoleClip(PetGesture.Dizzy);
        }

        bool CanRoleClimbWindow() {
            return HasRoleAnimation(PetGesture.Jump) && HasRoleAnimation(PetGesture.EdgeGrab) &&
                HasRoleAnimation(PetGesture.Climb) && HasRoleAnimation(PetGesture.Vault) &&
                HasRoleAnimation(PetGesture.Walk);
        }

        bool CanRoleClimbScreenEdge() {
            return HasRoleAnimation(PetGesture.Jump) && HasRoleAnimation(PetGesture.EdgeGrab) &&
                HasRoleAnimation(PetGesture.Climb) && HasRoleAnimation(PetGesture.TopHang);
        }

        bool CanRoleTopHang() {
            return HasRoleAnimation(PetGesture.Jump) && HasRoleAnimation(PetGesture.TopHang);
        }

        bool CanRoleJumpSit() {
            return HasRoleAnimation(PetGesture.Jump) && HasRoleAnimation(PetGesture.Vault) &&
                HasRoleAnimation(PetGesture.DangleSit);
        }

        bool CanRoleExploreSurface() {
            if (!IsRoleGated()) return true;
            if (HasRoleAnimation(PetGesture.Jump)) return true;
            return surfacePhysics != null && surfacePhysics.AttachedSurface == SurfaceKind.WindowTop &&
                HasRoleAnimation(PetGesture.DangleSit);
        }

        // 初始化物理引擎、事件监听、清理钩子与右键“窗口互动”子菜单。
        void InitSurfaces(ContextMenu menu) {
            if (surfaceInitialized) return;
            surfaceInitialized = true;

            surfaceTracker = new WindowSurfaceTracker();
            surfacePhysics = new PetPhysicsEngine(surfaceTracker, new PetPhysicsConfig());
            surfacePhysics.GravityEnabled = IsGravityOn();
            SyncSurfaceCapabilities();
            surfacePhysics.SyncGeometry(Left, Top, Width, Height, petScale);

            LocationChanged += OnSurfaceLocationChanged;
            IsVisibleChanged += OnSurfaceVisibleChanged;
            Closed += OnSurfaceClosed;

            if (menu != null) {
                AddSurfaceMenu(menu);
            }
        }

        // 在 BeginDragMotion 设置拖动状态后调用，开始采样拖拽速度与晃动。
        void StartSurfaceDrag() {
            if (surfacePhysics == null) return;
            StopSurfaceTick();
            deferredSurfaceAction = null;
            ResetSurfacePoseState();
            surfacePhysics.GravityEnabled = IsGravityOn();
            SyncSurfaceCapabilities();
            surfacePhysics.SyncGeometry(Left, Top, Width, Height, petScale);
            surfacePhysics.BeginDrag(Left, Top);
        }

        // 在 EndDragMotion 的 focus.OnDragged 与 life.Interact 之后调用；
        // 返回 true 表示由物理层接管（下落/吸附上窗/悬挂/晕眩），false 走原自由放置与落盘逻辑。
        bool EndSurfaceDrag() {
            if (surfacePhysics == null) return false;
            bool gravityOn = IsGravityOn();
            surfacePhysics.GravityEnabled = gravityOn;
            SyncSurfaceCapabilities();
            Matrix toDip = GetSurfaceToDip();
            PhysicsStepResult res = surfacePhysics.EndDrag(Left, Top, toDip);

            // 手动重力关闭时不强占自由放置；若剧烈甩动触发晕眩则播完晕眩后再交回待机。
            if (!gravityOn) {
                if (surfacePhysics.IsDizzy) {
                    TakeOverForSurface(false);
                    ApplySurfacePosition(res.Left, res.Top);
                    RenderSurfacePose(PetPhysicsPose.Dizzy, res.FlipHorizontal);
                    return true;
                }
                StopSurfaceTick();
                return false;
            }

            // 轻放已直接落在桌面底边且无晕眩，交回原逻辑执行落地缓冲并保存。
            if (res.JustLanded && res.AttachedSurface == SurfaceKind.ScreenBottom &&
                res.SuggestedPose != PetPhysicsPose.Dizzy) {
                ApplySurfacePosition(res.Left, res.Top);
                StopSurfaceTick();
                return false;
            }

            // 已轻放上窗且无晕眩：开启被动窗口跟随，立即落地并持久化位置。
            if (res.JustLanded && res.AttachedSurface == SurfaceKind.WindowTop &&
                res.SuggestedPose != PetPhysicsPose.Dizzy) {
                ApplySurfacePosition(res.Left, res.Top);
                StartSurfaceTick();
                CompleteLandingAfterDrop(false);
                return true;
            }

            // 空中抛体、抓边悬挂/滑落或甩动晕眩：完全接管，待落稳后再保存位置。
            TakeOverForSurface(false);
            ApplySurfacePosition(res.Left, res.Top);
            RenderSurfacePose(res.SuggestedPose, res.FlipHorizontal);
            return true;
        }

        // 指针拖动刷新前调用；返回 true 表示已绘制晃动慌张帧，无需再画普通 Drag 帧。
        bool PanicDragFrame() {
            if (!dragging || surfacePhysics == null) return false;
            PetPhysicsPose pose = surfacePhysics.SampleDrag(Left, Top);
            if (pose == PetPhysicsPose.ShakePanic && HasRoleClip(PetGesture.ShakePanic)) {
                DrawLoopingSurfaceClip(PetGesture.ShakePanic, surfacePhysics.FacingDirection < 0, dragTime.ElapsedMilliseconds);
                return true;
            }
            if (surfacePoseClip == PetGesture.ShakePanic) {
                ResetSurfacePoseState();
                sprite.RenderTransformOrigin = new Point(0.5, 0.5);
                sprite.RenderTransform = Transform.Identity;
            }
            return false;
        }

        // 主动换位、缩放、切衣或外部强制重置时停止旧窗口跟随与物理动画。
        void InterruptSurface() {
            if (surfacePhysics == null) return;
            StopSurfaceTick();
            deferredSurfaceAction = null;
            ResetSurfacePoseState();
            surfacePhysics.GravityEnabled = IsGravityOn();
            surfacePhysics.DetachQuietly(Left, Top, Width, Height, petScale);
            sprite.RenderTransformOrigin = new Point(0.5, 0.5);
            sprite.RenderTransform = Transform.Identity;
        }

        // 从 idle 自主探索入口调用；返回 true 表示本轮由窗口/四边物理探索接管。
        bool TryExploreSurface() {
            if (surfacePhysics == null || dragging || waiting > 0 || quietMode || !IsVisible) return false;
            if (focus != null && focus.Focusing) return false;
            if (IsSurfaceBusy) return true;
            if (!CanRoleExploreSurface()) return false;

            bool resting = focus != null && focus.Resting;
            if (life != null && !life.CanExplore(resting)) return false;

            // 留出比例给常规表情与慢走，不让上窗独占全部自主生活。
            bool onWindow = surfacePhysics.AttachedSurface == SurfaceKind.WindowTop;
            int chance = onWindow ? 45 : 36;
            if (random.Next(100) >= chance) return false;

            surfacePhysics.GravityEnabled = IsGravityOn();
            SyncSurfaceCapabilities();
            surfacePhysics.SyncGeometry(Left, Top, Width, Height, petScale);
            if (!surfacePhysics.TryStartAutonomousAction(GetSurfaceToDip(), random)) return false;

            EnterActiveSurfaceAction(true);
            return true;
        }

        // 在 Play(name, auto) 最前面调用；返回 true 表示当前处于强物理阶段已延后该请求。
        bool TryLeaveSurface(string requested) {
            if (surfacePhysics == null) return false;

            if (IsHardSurfaceTransition) {
                if (!String.IsNullOrEmpty(requested) && requested != "idle") {
                    if (requested == "running") {
                        deferredSurfaceAction = "running";
                    } else if (waiting == 0) {
                        deferredSurfaceAction = requested;
                    }
                    // 收到聊天/思考或显式指令时，悬挂态尽快松手着陆以便响应。
                    if (surfacePhysics.State == PetPhysicsState.EdgeHang) {
                        surfacePhysics.ReleaseSupport();
                    }
                }
                return true;
            }

            // 垂腿坐时收到新动作/思考/聊天：顺滑起身留在窗沿并放行 Play，不吞聊天。
            if (surfacePhysics.State == PetPhysicsState.DangleSit) {
                if (surfacePhysics.TryStandUp()) {
                    ApplySurfacePosition(surfacePhysics.CurrentLeft, surfacePhysics.CurrentTop);
                }
                ResetSurfacePoseState();
                dangleSitElapsed = 0.0;
                return false;
            }

            return false;
        }

        void AddSurfaceMenu(ContextMenu menu) {
            var sub = Theme.MenuEntry("窗口互动");

            var jumpWin = Theme.MenuEntry("跳到窗口上");
            jumpWin.Click += delegate { TriggerJumpToWindow(false); };
            sub.Items.Add(jumpWin);

            var climbWin = Theme.MenuEntry("爬上窗口边");
            climbWin.Click += delegate { TriggerClimbWindow(); };
            sub.Items.Add(climbWin);

            var sitWin = Theme.MenuEntry("在窗沿垂腿坐");
            sitWin.Click += delegate { TriggerDangleSitOnWindow(); };
            sub.Items.Add(sitWin);

            sub.Items.Add(new Separator());

            var climbLeft = Theme.MenuEntry("爬屏幕左侧");
            climbLeft.Click += delegate { TriggerScreenEdge(SurfaceKind.ScreenLeft, true); };
            sub.Items.Add(climbLeft);

            var climbRight = Theme.MenuEntry("爬屏幕右侧");
            climbRight.Click += delegate { TriggerScreenEdge(SurfaceKind.ScreenRight, true); };
            sub.Items.Add(climbRight);

            var topHang = Theme.MenuEntry("屏幕顶部悬挂");
            topHang.Click += delegate { TriggerScreenEdge(SurfaceKind.ScreenTop, false); };
            sub.Items.Add(topHang);

            sub.Items.Add(new Separator());

            var toFloor = Theme.MenuEntry("回到地面");
            toFloor.Click += delegate { TriggerReturnToFloor(); };
            sub.Items.Add(toFloor);

            sub.SubmenuOpened += delegate {
                jumpWin.IsEnabled = HasRoleAnimation(PetGesture.Jump);
                climbWin.IsEnabled = CanRoleClimbWindow();
                bool onWin = surfacePhysics != null && surfacePhysics.AttachedSurface == SurfaceKind.WindowTop;
                sitWin.IsEnabled = onWin ? HasRoleAnimation(PetGesture.DangleSit) : CanRoleJumpSit();
                bool canClimbEdge = CanRoleClimbScreenEdge();
                climbLeft.IsEnabled = canClimbEdge;
                climbRight.IsEnabled = canClimbEdge;
                topHang.IsEnabled = CanRoleTopHang();
            };

            int insertAt = menu.Items.Count;
            if (insertAt >= 2) {
                var last = menu.Items[insertAt - 1] as MenuItem;
                if (last != null && String.Equals(last.Header as string, "退出小丝侑", StringComparison.Ordinal)) {
                    insertAt -= (menu.Items[insertAt - 2] is Separator) ? 2 : 1;
                }
            }
            menu.Items.Insert(insertAt, sub);
        }

        void TriggerJumpToWindow(bool sitAfterLand) {
            if (!PrepareManualSurfaceTrigger()) return;
            if (!HasRoleAnimation(PetGesture.Jump) || (sitAfterLand && !CanRoleJumpSit())) return;
            if (!surfacePhysics.TryJumpToWindow(GetSurfaceToDip(), random, sitAfterLand)) {
                bubble.Say("附近没有合适的普通窗口可以跳上去哦。", 2800);
                return;
            }
            EnterActiveSurfaceAction(true);
        }

        void TriggerClimbWindow() {
            if (!PrepareManualSurfaceTrigger()) return;
            if (!CanRoleClimbWindow()) return;
            if (!surfacePhysics.TryClimbWindow(GetSurfaceToDip(), random)) {
                bubble.Say("没有找到留出外沿空间的普通窗口呢。", 2800);
                return;
            }
            EnterActiveSurfaceAction(true);
        }

        void TriggerDangleSitOnWindow() {
            if (!PrepareManualSurfaceTrigger()) return;
            if (surfacePhysics.AttachedSurface == SurfaceKind.WindowTop &&
                HasRoleAnimation(PetGesture.DangleSit) && surfacePhysics.TryDangleSit()) {
                EnterActiveSurfaceAction(true);
                return;
            }
            if (!CanRoleJumpSit()) return;
            TriggerJumpToWindow(true);
        }

        void TriggerScreenEdge(SurfaceKind edge, bool climbAfterHang) {
            if (!PrepareManualSurfaceTrigger()) return;
            if (edge == SurfaceKind.ScreenTop ? !CanRoleTopHang()
                : (climbAfterHang ? !CanRoleClimbScreenEdge() : !(HasRoleAnimation(PetGesture.Jump) && HasRoleAnimation(PetGesture.EdgeGrab)))) {
                return;
            }
            if (!surfacePhysics.TryHangScreenEdge(edge, GetSurfaceToDip(), climbAfterHang)) return;
            EnterActiveSurfaceAction(true);
        }

        void TriggerReturnToFloor() {
            if (!PrepareManualSurfaceTrigger()) return;
            Matrix toDip = GetSurfaceToDip();
            Rect work = surfaceTracker.GetWorkAreaDip(new Point(Left + Width * 0.5, Top + Height * 0.5), toDip);
            double footY = Top + Height * (198.0 / 208.0);
            if (surfacePhysics.AttachedSurface == SurfaceKind.ScreenBottom &&
                Math.Abs(footY - work.Bottom) < 8.0 && !IsSurfaceBusy) {
                bubble.Say("我已经稳稳站在地面上啦。", 2200);
                return;
            }
            surfacePhysics.ReleaseToFloor();
            EnterActiveSurfaceAction(true);
        }

        bool PrepareManualSurfaceTrigger() {
            if (surfacePhysics == null || dragging || waiting > 0) return false;
            surfacePhysics.GravityEnabled = IsGravityOn();
            SyncSurfaceCapabilities();
            surfacePhysics.SyncGeometry(Left, Top, Width, Height, petScale);
            return true;
        }

        void EnterActiveSurfaceAction(bool clearDeferred) {
            TakeOverForSurface(clearDeferred);
            if (surfacePhysics.State == PetPhysicsState.DangleSit) {
                StartDangleSitClock();
            }
            PhysicsStepResult snap = surfacePhysics.Step(0.0, GetSurfaceToDip(), false);
            ApplySurfacePosition(snap.Left, snap.Top);
            RenderSurfacePose(snap.SuggestedPose, snap.FlipHorizontal);
        }

        void TakeOverForSurface(bool clearDeferred) {
            timer.Stop();
            CompositionTarget.Rendering -= MoveFrame;
            walk = null;
            gesture = null;
            queuedAction = null;
            releaseOffset = 0;
            cruiseAccelAt = 0;
            followLanding = false;
            automaticMotion = false;
            action = "surface";
            frame = 0;
            if (clearDeferred) deferredSurfaceAction = null;
            if (surfacePhysics != null) surfacePhysics.WalkTrackName = outfit;
            ResetSurfacePoseState();
            StartSurfaceTick();
        }

        void OnSurfaceLocationChanged(object sender, EventArgs e) {
            if (dragging && surfacePhysics != null) {
                surfacePhysics.SampleDrag(Left, Top);
            }
        }

        void OnSurfaceVisibleChanged(object sender, DependencyPropertyChangedEventArgs e) {
            if (!IsVisible) {
                StopSurfaceTick();
            }
        }

        void OnSurfaceClosed(object sender, EventArgs e) {
            StopSurfaceTick();
            LocationChanged -= OnSurfaceLocationChanged;
            IsVisibleChanged -= OnSurfaceVisibleChanged;
            Closed -= OnSurfaceClosed;
        }

        void StartSurfaceTick() {
            if (surfaceTicking) return;
            surfaceTicking = true;
            surfaceFrameClock.Restart();
            CompositionTarget.Rendering += OnSurfaceRendering;
        }

        void StopSurfaceTick() {
            if (!surfaceTicking) return;
            surfaceTicking = false;
            surfaceFrameClock.Stop();
            CompositionTarget.Rendering -= OnSurfaceRendering;
        }

        void OnSurfaceRendering(object sender, EventArgs e) {
            if (!surfaceTicking || surfacePhysics == null || dragging || !IsVisible) {
                StopSurfaceTick();
                return;
            }

            double dt = surfaceFrameClock.Elapsed.TotalSeconds;
            surfaceFrameClock.Restart();
            if (dt <= 0.0) return;

            Matrix toDip = GetSurfaceToDip();
            surfacePhysics.GravityEnabled = IsGravityOn();
            SyncSurfaceCapabilities();

            bool wasHard = IsHardSurfaceTransition;
            bool wasBusy = IsSurfaceBusy;
            bool passiveWindowFollow = !wasBusy &&
                surfacePhysics.AttachedSurface == SurfaceKind.WindowTop &&
                surfacePhysics.AttachedWindow != IntPtr.Zero;

            // 被动停留在窗顶时同步步态水平位置；若走出窗沿直接失支撑下落。
            if (passiveWindowFollow && walk != null) {
                if (surfacePhysics.SyncWalkX(Left, walk.Direction)) {
                    HandleSupportLossTakeover(toDip);
                    return;
                }
            }

            PhysicsStepResult res = surfacePhysics.Step(dt, toDip, true);

            if (res.SupportLost) {
                HandleSupportLossTakeover(toDip);
                return;
            }

            // 被动窗口跟随：不动常规精灵帧，仅随窗口平移并兼容正在播放的步态/小跳。
            if (passiveWindowFollow) {
                if (walk != null) {
                    originX += surfacePhysics.LastDeltaX;
                    Top = res.Top;
                } else if (action == "jumping") {
                    originX += surfacePhysics.LastDeltaX;
                    originY += surfacePhysics.LastDeltaY;
                    Left += surfacePhysics.LastDeltaX;
                } else if (res.PositionChanged) {
                    ApplySurfacePosition(res.Left, res.Top);
                }
                if (!res.NeedsTick) StopSurfaceTick();
                return;
            }

            if (res.PositionChanged) {
                ApplySurfacePosition(res.Left, res.Top);
            }

            // 垂腿坐：随窗稳定跟随，计时结束后恢复窗顶正常自主生活。
            if (res.State == PetPhysicsState.DangleSit) {
                if (res.JustLanded || res.TargetReached) {
                    SavePetPosition();
                    StartDangleSitClock();
                    if (waiting > 0 || deferredSurfaceAction != null) {
                        StandUpAndResume(toDip);
                        return;
                    }
                }
                RenderSurfacePose(PetPhysicsPose.DangleSit, res.FlipHorizontal);
                dangleSitElapsed += dt;
                if (dangleSitElapsed >= dangleSitLimit && CanResumeFromDangleSit()) {
                    StandUpAndResume(toDip);
                }
                return;
            }

            // 刚着陆到桌面底边或窗顶。
            if (res.JustLanded) {
                HandleSurfaceLanded(res);
                return;
            }

            // 翻上站稳、晕眩等非着陆强状态自然结束。
            if (wasHard && !IsHardSurfaceTransition) {
                if (!res.NeedsTick) StopSurfaceTick();
                SavePetPosition();
                ResumeDeferredOrIdle();
                return;
            }

            RenderSurfacePose(res.SuggestedPose, res.FlipHorizontal);

            if (!res.NeedsTick && !IsSurfaceBusy) {
                StopSurfaceTick();
            }
        }

        void HandleSupportLossTakeover(Matrix toDip) {
            if (waiting > 0) deferredSurfaceAction = "running";
            else if (afterThinking != null && deferredSurfaceAction == null) deferredSurfaceAction = afterThinking;

            TakeOverForSurface(false);
            PhysicsStepResult snap = surfacePhysics.Step(0.0, toDip, false);
            ApplySurfacePosition(snap.Left, snap.Top);
            RenderSurfacePose(PetPhysicsPose.Fall, snap.FlipHorizontal);
        }

        void HandleSurfaceLanded(PhysicsStepResult res) {
            ApplySurfacePosition(res.Left, res.Top);

            if (res.SuggestedPose == PetPhysicsPose.Dizzy && HasRoleClip(PetGesture.Dizzy)) {
                SavePetPosition();
                RenderSurfacePose(PetPhysicsPose.Dizzy, res.FlipHorizontal);
                return;
            }

            if (res.AttachedSurface == SurfaceKind.ScreenBottom) {
                StopSurfaceTick();
            }

            if (deferredSurfaceAction != null) {
                if (deferredSurfaceAction != "running" && waiting == 0 && afterThinking == null) {
                    afterThinking = deferredSurfaceAction;
                }
                deferredSurfaceAction = null;
            }

            ResetSurfacePoseState();
            CompleteLandingAfterDrop(res.HardImpact);
        }

        void StandUpAndResume(Matrix toDip) {
            if (surfacePhysics.TryStandUp()) {
                ApplySurfacePosition(surfacePhysics.CurrentLeft, surfacePhysics.CurrentTop);
            }
            dangleSitElapsed = 0.0;
            ResetSurfacePoseState();
            Rest();
            ResumeDeferredOrIdle();
        }

        void ResumeDeferredOrIdle() {
            ResetSurfacePoseState();
            if (waiting > 0) {
                deferredSurfaceAction = null;
                Play("running");
                return;
            }
            if (deferredSurfaceAction != null) {
                string next = deferredSurfaceAction;
                deferredSurfaceAction = null;
                Play(next == "running" ? "idle" : next);
                return;
            }
            if (afterThinking != null) {
                string reply = afterThinking;
                afterThinking = null;
                Play(reply);
                return;
            }
            Play("idle");
        }

        bool CanResumeFromDangleSit() {
            return IsVisible && !dragging && waiting == 0 && !IsMouseOver && !IsMouseCaptured &&
                (ContextMenu == null || !ContextMenu.IsOpen) && !chat.InUse && !chat.IsBusy;
        }

        void StartDangleSitClock() {
            dangleSitElapsed = 0.0;
            if (life != null) {
                double ms = life.IdleDelay(random, focus != null && focus.Resting);
                dangleSitLimit = Math.Max(10.0, Math.Min(24.0, ms / 1000.0));
            } else {
                dangleSitLimit = 12.0 + random.NextDouble() * 10.0;
            }
        }

        bool IsGravityOn() {
            return life == null || life.GravityEnabled;
        }

        Matrix GetSurfaceToDip() {
            var source = PresentationSource.FromVisual(this);
            return source != null && source.CompositionTarget != null
                ? source.CompositionTarget.TransformFromDevice
                : Matrix.Identity;
        }

        void ApplySurfacePosition(double left, double top) {
            if (Math.Abs(Left - left) >= 0.2) Left = left;
            if (Math.Abs(Top - top) >= 0.2) Top = top;
        }

        void ResetSurfacePoseState() {
            surfacePoseClip = null;
            surfacePoseTotalMs = 0;
            surfacePoseFrame = -1;
            surfacePoseFlipped = false;
            surfacePoseClock.Reset();
            SyncSurfaceCapabilities();
        }

        void RenderSurfacePose(PetPhysicsPose pose, bool flipHorizontal) {
            PetGesture clip = MapPhysicsPose(pose);
            if (clip == null) return;
            bool effectiveFlip = (!IsRoleGated() || HasRoleClip(clip)) && flipHorizontal;
            int idx;

            if (pose == PetPhysicsPose.Vault && surfacePhysics != null && surfacePhysics.State == PetPhysicsState.Vaulting) {
                // 翻窗四段映射：短翻窗(镜像) -> 慢走循环(镜像) -> 右/左回正转身(不镜像防刘海跳变) -> 屈膝落座。
                VaultSubPhase sub = surfacePhysics.CurrentVaultPhase;
                if (sub == VaultSubPhase.WalkToSafe) {
                    clip = PetGesture.Walk;
                    int cycleStart = PetWalk.CycleStart(outfit);
                    int cycleCount = PetWalk.CycleCount(outfit);
                    int cycleIdx = cycleCount > 0 ? ((int)Math.Floor(surfacePhysics.VaultWalkProgress * cycleCount)) % cycleCount : 0;
                    if (cycleIdx < 0) cycleIdx += cycleCount;
                    idx = cycleStart + cycleIdx;
                } else if (sub == VaultSubPhase.TurnToFront) {
                    idx = clip.Segment(flipHorizontal ? "turnLeft" : "turnRight").FrameAt(surfacePhysics.VaultProgress);
                    effectiveFlip = false;
                } else if (sub == VaultSubPhase.SitDown) {
                    idx = clip.Segment("sit").FrameAt(surfacePhysics.VaultProgress);
                    effectiveFlip = false;
                } else {
                    idx = clip.Segment("vault").FrameAt(surfacePhysics.VaultProgress);
                }
                if (clip != surfacePoseClip) {
                    surfacePoseClip = clip;
                    surfacePoseTotalMs = Math.Max(1, clip.Delays.Sum());
                    surfacePoseFrame = -1;
                    surfacePoseClock.Restart();
                }
                if (idx >= clip.Frames.Length) idx = clip.Frames.Length - 1;
                if (idx < 0) idx = 0;
            } else {
                bool oneShot = pose == PetPhysicsPose.Vault || pose == PetPhysicsPose.Land;
                if (clip != surfacePoseClip) {
                    surfacePoseClip = clip;
                    surfacePoseTotalMs = Math.Max(1, clip.Delays.Sum());
                    surfacePoseFrame = -1;
                    surfacePoseClock.Restart();
                }

                if (pose == PetPhysicsPose.JumpUp) {
                    // 目标跳跃按飞行相位播完整 air 段；普通上抛仅播 air 上升段并在顶点钳位。
                    PetGesture.MotionSegment air = clip.Segment("air");
                    double progress;
                    if (surfacePhysics != null && surfacePhysics.State == PetPhysicsState.JumpingToSurface) {
                        progress = surfacePhysics.JumpProgress;
                    } else {
                        progress = air.DurationMs > 0
                            ? Math.Min(0.5, surfacePoseClock.ElapsedMilliseconds / (double)air.DurationMs)
                            : 0.5;
                    }
                    idx = air.FrameAt(progress);
                } else if (pose == PetPhysicsPose.Climb && surfacePhysics != null && surfacePhysics.State == PetPhysicsState.Climbing) {
                    // 按物理攀爬周期相位取最接近帧，实现侧身抓蹬与位移共相位锁墙。
                    int count = clip.Delays.Length;
                    idx = count > 0 ? ((int)Math.Floor(surfacePhysics.ClimbProgress * count + 0.5) % count) : 0;
                    if (idx < 0) idx += count;
                } else {
                    long rawMs = surfacePoseClock.ElapsedMilliseconds;
                    int elapsed = oneShot
                        ? (int)Math.Min(surfacePoseTotalMs - 1, rawMs)
                        : (int)(rawMs % surfacePoseTotalMs);
                    int remaining;
                    idx = PoseAt(clip.Delays, elapsed, out remaining);
                }
            }

            if (idx != surfacePoseFrame || effectiveFlip != surfacePoseFlipped) {
                surfacePoseFrame = idx;
                surfacePoseFlipped = effectiveFlip;
                sprite.RenderTransformOrigin = new Point(0.5, 0.5);
                sprite.RenderTransform = effectiveFlip ? Mirror : Transform.Identity;
                sprite.Source = MotionFrame(clip, idx);
            }
        }

        void DrawLoopingSurfaceClip(PetGesture clip, bool flipHorizontal, long elapsedMs) {
            if (clip == null) return;
            if (clip != surfacePoseClip) {
                surfacePoseClip = clip;
                surfacePoseTotalMs = Math.Max(1, clip.Delays.Sum());
                surfacePoseFrame = -1;
            }
            int remaining;
            int idx = PoseAt(clip.Delays, (int)(elapsedMs % surfacePoseTotalMs), out remaining);
            if (idx != surfacePoseFrame || flipHorizontal != surfacePoseFlipped) {
                surfacePoseFrame = idx;
                surfacePoseFlipped = flipHorizontal;
                sprite.RenderTransformOrigin = new Point(0.5, 0.5);
                sprite.RenderTransform = flipHorizontal ? Mirror : Transform.Identity;
                sprite.Source = MotionFrame(clip, idx);
            }
        }

        static PetGesture MapPhysicsPose(PetPhysicsPose pose) {
            switch (pose) {
                case PetPhysicsPose.EdgeGrab: return PetGesture.EdgeGrab;
                case PetPhysicsPose.Climb: return PetGesture.Climb;
                case PetPhysicsPose.Vault: return PetGesture.Vault;
                case PetPhysicsPose.DangleSit: return PetGesture.DangleSit;
                case PetPhysicsPose.TopHang: return PetGesture.TopHang;
                case PetPhysicsPose.Fall: return PetGesture.Fall;
                case PetPhysicsPose.JumpUp: return PetGesture.Jump;
                case PetPhysicsPose.Land: return PetGesture.Landing;
                case PetPhysicsPose.Drag: return PetGesture.Drag;
                case PetPhysicsPose.ShakePanic: return PetGesture.ShakePanic;
                case PetPhysicsPose.Dizzy: return PetGesture.Dizzy;
                default: return PetGesture.Breath;
            }
        }
    }
}
