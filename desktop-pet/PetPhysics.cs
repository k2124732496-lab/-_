// 桌宠二维物理与表面附着状态机：重力开关、拖放惯性、窗口外沿跳爬跟随、四边悬挂滑落与失支撑下落。
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Windows;
using System.Windows.Media;

namespace Xiaosiyou {
    enum PetPhysicsState {
        Grounded,
        DangleSit,
        FreeFloat,
        Dragging,
        Airborne,
        JumpingToSurface,
        EdgeHang,
        EdgeSlide,
        Climbing,
        Vaulting
    }

    // 翻上窗沿内部四段子阶段：短翻窗 -> 侧步走至安全区 -> 独立回正转身 -> 专用屈膝落座（仅带落座意图时）。
    enum VaultSubPhase {
        None,
        CornerVault,
        WalkToSafe,
        TurnToFront,
        SitDown
    }

    enum PetPhysicsPose {
        Idle,
        Walk,
        JumpUp,
        Fall,
        Land,
        EdgeGrab,
        Climb,
        Vault,
        DangleSit,
        TopHang,
        Drag,
        ShakePanic,
        Dizzy
    }

    struct PhysicsStepResult {
        public double Left;
        public double Top;
        public bool PositionChanged;
        public PetPhysicsState State;
        public SurfaceKind AttachedSurface;
        public IntPtr AttachedWindow;
        public int FacingDirection;
        public bool FlipHorizontal;
        public PetPhysicsPose SuggestedPose;
        public bool JustLanded;
        public bool HardImpact;
        public bool SupportLost;
        public bool TargetReached;
        public bool NeedsTick;
    }

    class PetPhysicsConfig {
        public double GravityDipPerSec2 { get; set; }
        public double MaxFallSpeed { get; set; }
        public double MaxThrowSpeed { get; set; }
        public double ThrowSpeedThreshold { get; set; }
        public double HardImpactSpeed { get; set; }
        public double AirDragPerSec { get; set; }
        public double SlideSpeed { get; set; }
        public double ClimbSpeed { get; set; }
        public double EdgeSnapDistance { get; set; }
        public double TopHangMinSec { get; set; }
        public double TopHangMaxSec { get; set; }
        public double EdgeHoldSec { get; set; }
        public double VaultDurationSec { get; set; }
        public double DizzyDurationSec { get; set; }

        public PetPhysicsConfig() {
            GravityDipPerSec2 = 1650.0;
            MaxFallSpeed = 1280.0;
            MaxThrowSpeed = 1320.0;
            ThrowSpeedThreshold = 230.0;
            HardImpactSpeed = 660.0;
            AirDragPerSec = 0.88;
            SlideSpeed = 135.0;
            // 默认攀爬均速使单周期（50 源像素）约 0.58s，仍完全响应外部自定义 ClimbSpeed。
            ClimbSpeed = 45.0;
            EdgeSnapDistance = 22.0;
            TopHangMinSec = 1.4;
            TopHangMaxSec = 2.3;
            EdgeHoldSec = 0.30;
            VaultDurationSec = 0.60;
            DizzyDurationSec = 1.35;
        }
    }

    class PetPhysicsEngine {
        // 统一右向 192x208 格子锚点比例：脚底 y=198，垂腿坐臀 y=158，顶挂手/吊带锚 y=14，抓边近手掌心 x=168、y=108。
        const double FootYRatio = 198.0 / 208.0;
        const double DangleHipYRatio = 158.0 / 208.0;
        const double TopHandYRatio = 14.0 / 208.0;
        const double RightHandXRatio = 168.0 / 192.0;
        const double LeftHandXRatio = (192.0 - 168.0) / 192.0;
        // 屏幕左右边界专用掌缘比例（右 175/192、左 17/192），避免抓屏边时最外侧手掌像素被裁切；窗口边仍用掌心 168/192。
        const double ScreenRightHandXRatio = 175.0 / 192.0;
        const double ScreenLeftHandXRatio = 17.0 / 192.0;
        const double EdgeContactYRatio = 108.0 / 208.0;
        // 侧身攀爬完整双步周期上升源像素（单次发力 25px × 2），与 ledge_frames.CLIMB_CYCLE_PX 严格同步。
        const double ClimbCycleSourcePx = 50.0;
        // 短翻窗横向跨距比例与侧步/转身/落座节奏参数。
        const double VaultCornerShiftRatio = 0.48;
        const double VaultWalkSpeedDipPerSec = 72.0;
        const double VaultTurnDurationSec = 0.24;
        const double VaultSitDurationSec = 0.28;
        const double PositionEpsilon = 0.25;

        struct DragSample {
            public double X;
            public double Y;
            public double Age;
        }

        readonly WindowSurfaceTracker tracker;
        readonly PetPhysicsConfig config;
        readonly List<DragSample> dragSamples = new List<DragSample>();
        readonly Stopwatch dragClock = new Stopwatch();
        readonly Stopwatch dragMoveClock = new Stopwatch();

        double posX;
        double posY;
        double lastReportedX = double.NaN;
        double lastReportedY = double.NaN;
        double width = 100.0;
        double height = 108.33;
        double scale = 2.0 / 3.0;
        double vx;
        double vy;

        PetPhysicsState state = PetPhysicsState.Grounded;
        SurfaceKind attachedSurface = SurfaceKind.ScreenBottom;
        IntPtr attachedWindow = IntPtr.Zero;
        Rect attachedWindowBounds = Rect.Empty;
        double attachedSpanStart;
        double attachedSpanEnd;
        int facingDirection = 1;

        // 即使 GravityEnabled=false，窗关失支撑或主动跳爬仍受重力直到落稳。
        bool forceGravityUntilLand;
        double stateTimer;
        double stateDuration;
        double climbPhase;
        double windowClimbCycleDip;
        int windowClimbTargetCycles;
        double panicTimer;
        double dizzyTimer;
        bool dizzyPending;

        // 拖拽晃动检测。
        int dragDir;
        int dragReversals;
        double dragShakeWindow;

        // 跳向目标与翻上窗沿插值参数。
        SurfaceKind targetSurface;
        IntPtr targetWindow;
        Rect targetWindowBounds;
        double targetStartX, targetStartY;
        double targetEndX, targetEndY;
        double targetArcHeight;
        double vaultSafeEndX;
        double vaultWalkPhase;
        VaultSubPhase vaultSubPhase = VaultSubPhase.None;
        bool targetClimbOnArrive;
        bool targetSitOnArrive;
        bool hangThenClimb;

        public bool GravityEnabled { get; set; }
        public bool WindowClimbEnabled { get; set; }
        public bool SurfaceJumpEnabled { get; set; }
        public bool EdgeGrabEnabled { get; set; }
        public bool TopHangEnabled { get; set; }
        public bool ClimbEnabled { get; set; }
        public bool VaultEnabled { get; set; }
        public bool WalkEnabled { get; set; }
        public bool DangleSitEnabled { get; set; }
        public bool DizzyEnabled { get; set; }
        public string WalkTrackName { get; set; }

        public PetPhysicsState State { get { return state; } }
        public SurfaceKind AttachedSurface { get { return attachedSurface; } }
        public IntPtr AttachedWindow { get { return attachedWindow; } }
        public double CurrentLeft { get { return posX; } }
        public double CurrentTop { get { return posY; } }
        public int FacingDirection { get { return facingDirection; } }
        public bool IsDizzy { get { return dizzyTimer > 0.0; } }
        public bool IsPanicking { get { return panicTimer > 0.0; } }
        public double VelocityX { get { return vx; } }
        public double VelocityY { get { return vy; } }
        public double LastDeltaX { get; private set; }
        public double LastDeltaY { get; private set; }
        // 翻上窗沿子阶段与归一化进度（0..1），供视图层分别映射短翻窗/侧步走/回正转身/屈膝落座帧段。
        public VaultSubPhase CurrentVaultPhase {
            get { return state == PetPhysicsState.Vaulting ? vaultSubPhase : VaultSubPhase.None; }
        }
        public double VaultProgress {
            get {
                if (state != PetPhysicsState.Vaulting) return 0.0;
                return stateDuration > 0.01 ? Clamp(stateTimer / stateDuration, 0.0, 1.0) : 1.0;
            }
        }
        public double VaultWalkProgress {
            get {
                if (state != PetPhysicsState.Vaulting || vaultSubPhase != VaultSubPhase.WalkToSafe) return 0.0;
                return vaultWalkPhase - Math.Floor(vaultWalkPhase);
            }
        }
        // 跳向目标表面的顶点对齐飞行相位（0..0.5 为上升段，0.5..1 为下落段），非跳跃态返回 0。
        public double JumpProgress {
            get {
                if (state != PetPhysicsState.JumpingToSurface) return 0.0;
                double t = stateDuration > 0.01 ? Clamp(stateTimer / stateDuration, 0.0, 1.0) : 1.0;
                double tApex = targetArcHeight > 0.01
                    ? Clamp(0.5 - (targetEndY - targetStartY) / (8.0 * targetArcHeight), 0.01, 0.99)
                    : 0.5;
                if (t <= tApex) {
                    return Clamp(0.5 * (t / tApex), 0.0, 0.5);
                }
                return Clamp(0.5 + 0.5 * ((t - tApex) / (1.0 - tApex)), 0.5, 1.0);
            }
        }
        // 攀爬周期归一化相位（0..1），供视图层选取最接近物理相位的动作帧实现手脚锁墙。
        public double ClimbProgress {
            get {
                if (state != PetPhysicsState.Climbing) return 0.0;
                return climbPhase - Math.Floor(climbPhase);
            }
        }

        bool ignoreWindowsUntilFloor;

        // 为 false 时外部无需高频订阅 Rendering，避免空闲耗电与枚举。
        public bool NeedsTick {
            get {
                if (attachedWindow != IntPtr.Zero) return true;
                if (dizzyTimer > 0.0 || panicTimer > 0.0) return true;
                return state != PetPhysicsState.Grounded &&
                    state != PetPhysicsState.FreeFloat &&
                    state != PetPhysicsState.Dragging;
            }
        }

        public PetPhysicsEngine(WindowSurfaceTracker surfaceTracker, PetPhysicsConfig physicsConfig) {
            tracker = surfaceTracker ?? new WindowSurfaceTracker();
            config = physicsConfig ?? new PetPhysicsConfig();
            GravityEnabled = true;
            WindowClimbEnabled = true;
            SurfaceJumpEnabled = true;
            EdgeGrabEnabled = true;
            TopHangEnabled = true;
            ClimbEnabled = true;
            VaultEnabled = true;
            WalkEnabled = true;
            DangleSitEnabled = true;
            DizzyEnabled = true;
            WalkTrackName = "original";
        }

        public PetPhysicsEngine(WindowSurfaceTracker surfaceTracker)
            : this(surfaceTracker, null) {
        }

        double ScaleRatio {
            get { return Math.Max(0.5, scale / (2.0 / 3.0)); }
        }

        double FootYOffset { get { return height * FootYRatio; } }
        double HipYOffset { get { return height * DangleHipYRatio; } }
        double TopHandYOffset { get { return height * TopHandYRatio; } }
        double HandXOffset(int dir) { return dir >= 0 ? width * RightHandXRatio : width * LeftHandXRatio; }
        double ScreenHandXOffset(int dir) { return dir >= 0 ? width * ScreenRightHandXRatio : width * ScreenLeftHandXRatio; }

        // 同步位置与体型（启动、缩放、唤回或外部水平步态移动后调用）。
        public void SyncGeometry(double left, double top, double petWidth, double petHeight, double petScale) {
            posX = left;
            posY = top;
            if (petWidth > 10.0) width = petWidth;
            if (petHeight > 10.0) height = petHeight;
            if (petScale > 0.1) scale = petScale;
            lastReportedX = posX;
            lastReportedY = posY;
        }

        // 外部水平行走期间同步 X；走出窗顶可见范围时返回 true 并转为失支撑下落。
        public bool SyncWalkX(double left, int walkDirection) {
            posX = left;
            lastReportedX = left;
            if (attachedSurface == SurfaceKind.WindowTop && attachedWindow != IntPtr.Zero) {
                double cx = posX + width * 0.5;
                if (cx < attachedSpanStart - 16.0 || cx > attachedSpanEnd + 16.0) {
                    TriggerSupportLossFall();
                    vx = walkDirection * 95.0 * ScaleRatio;
                    if (walkDirection != 0) facingDirection = walkDirection;
                    return true;
                }
            }
            return false;
        }

        // 清理攀爬、翻窗与跳向目标的进行中状态。
        void ClearMotionProgress() {
            climbPhase = 0.0;
            windowClimbCycleDip = 0.0;
            windowClimbTargetCycles = 0;
            vaultSubPhase = VaultSubPhase.None;
            vaultWalkPhase = 0.0;
            targetSurface = SurfaceKind.None;
            targetWindow = IntPtr.Zero;
            targetWindowBounds = Rect.Empty;
            targetClimbOnArrive = false;
            targetSitOnArrive = false;
            stateTimer = 0.0;
            stateDuration = 0.0;
        }

        // 静默解除旧的窗口/边缘跟随与物理状态（用于主动换位、缩放、切衣）。
        public void DetachQuietly(double left, double top, double petWidth, double petHeight, double petScale) {
            SyncGeometry(left, top, petWidth, petHeight, petScale);
            vx = 0.0;
            vy = 0.0;
            forceGravityUntilLand = false;
            ignoreWindowsUntilFloor = false;
            attachedWindow = IntPtr.Zero;
            attachedWindowBounds = Rect.Empty;
            attachedSurface = GravityEnabled ? SurfaceKind.ScreenBottom : SurfaceKind.None;
            state = GravityEnabled ? PetPhysicsState.Grounded : PetPhysicsState.FreeFloat;
            ClearMotionProgress();
            panicTimer = 0.0;
            dizzyTimer = 0.0;
            dizzyPending = false;
            LastDeltaX = 0.0;
            LastDeltaY = 0.0;
        }

        // 重置到桌面底边或自由悬浮静息态（用于唤回按钮等）。
        public void ResetToRest(double left, double top, Matrix toDip) {
            posX = left;
            posY = top;
            vx = 0.0;
            vy = 0.0;
            forceGravityUntilLand = false;
            ignoreWindowsUntilFloor = false;
            attachedWindow = IntPtr.Zero;
            attachedWindowBounds = Rect.Empty;
            ClearMotionProgress();
            panicTimer = 0.0;
            dizzyTimer = 0.0;
            dizzyPending = false;

            Rect work = tracker.GetWorkAreaDip(CenterPoint(), toDip);
            if (!GravityEnabled || posY + FootYOffset < work.Bottom - config.EdgeSnapDistance) {
                state = GravityEnabled ? PetPhysicsState.Airborne : PetPhysicsState.FreeFloat;
                attachedSurface = SurfaceKind.None;
            } else {
                posY = work.Bottom - FootYOffset;
                state = PetPhysicsState.Grounded;
                attachedSurface = SurfaceKind.ScreenBottom;
            }
            lastReportedX = posX;
            lastReportedY = posY;
        }

        public void BeginDrag(double left, double top) {
            posX = left;
            posY = top;
            vx = 0.0;
            vy = 0.0;
            forceGravityUntilLand = false;
            ignoreWindowsUntilFloor = false;
            attachedWindow = IntPtr.Zero;
            attachedWindowBounds = Rect.Empty;
            attachedSurface = SurfaceKind.None;
            state = PetPhysicsState.Dragging;
            ClearMotionProgress();
            panicTimer = 0.0;
            dizzyTimer = 0.0;
            dizzyPending = false;
            dragDir = 0;
            dragReversals = 0;
            dragShakeWindow = 0.0;
            dragSamples.Clear();
            dragSamples.Add(new DragSample { X = left, Y = top, Age = 0.0 });
            dragClock.Restart();
            dragMoveClock.Restart();
        }

        // 便捷重载：自动按真实耗时采样拖动位置。
        public PetPhysicsPose SampleDrag(double left, double top) {
            double dt = dragClock.IsRunning ? dragClock.Elapsed.TotalSeconds : 0.016;
            if (dt < 0.004 && Math.Abs(left - posX) + Math.Abs(top - posY) < 0.5) {
                return panicTimer > 0.0 ? PetPhysicsPose.ShakePanic : PetPhysicsPose.Drag;
            }
            dragClock.Restart();
            return SampleDrag(left, top, dt);
        }

        // 拖动期间由 LocationChanged 或 33ms 计时器喂入坐标，返回当前拖动姿态建议。
        public PetPhysicsPose SampleDrag(double left, double top, double dtSeconds) {
            double dt = Clamp(dtSeconds, 0.001, 0.12);
            double dx = left - posX;
            double dy = top - posY;
            posX = left;
            posY = top;
            if (Math.Abs(dx) + Math.Abs(dy) >= 1.5) dragMoveClock.Restart();

            for (int i = dragSamples.Count - 1; i >= 0; i--) {
                DragSample s = dragSamples[i];
                s.Age += dt;
                if (s.Age > 0.14) dragSamples.RemoveAt(i);
                else dragSamples[i] = s;
            }
            dragSamples.Add(new DragSample { X = left, Y = top, Age = 0.0 });

            double instVx = dx / dt;
            if (Math.Abs(dx) >= 3.0) {
                facingDirection = dx > 0.0 ? 1 : -1;
            }

            // 连续高频左右甩动触发慌张与松手后晕眩。
            dragShakeWindow += dt;
            if (dragShakeWindow > 0.55) {
                dragShakeWindow = 0.0;
                dragReversals = 0;
                dragDir = 0;
            }
            if (Math.Abs(instVx) > 420.0 * ScaleRatio) {
                int dir = instVx > 0.0 ? 1 : -1;
                if (dragDir != 0 && dir != dragDir) {
                    dragReversals++;
                    if (dragReversals >= 3) {
                        panicTimer = 0.45;
                        dizzyPending = true;
                    }
                }
                dragDir = dir;
            } else if (panicTimer > 0.0) {
                panicTimer = Math.Max(0.0, panicTimer - dt);
            }

            vx = instVx;
            vy = dy / dt;
            return panicTimer > 0.0 ? PetPhysicsPose.ShakePanic : PetPhysicsPose.Drag;
        }

        // 松手结算：重力关闭时完全自由放置；重力开启时按末段速度决定轻放吸附或甩出抛体。
        public PhysicsStepResult EndDrag(double left, double top, Matrix toDip) {
            posX = left;
            posY = top;
            Rect work = tracker.GetWorkAreaDip(CenterPoint(), toDip);
            ComputeReleaseVelocity(out vx, out vy);
            dragSamples.Clear();

            bool justLanded = false;
            if (!GravityEnabled) {
                // 关重力：手动完全自由放置，仅保证主体留在当前屏幕工作区内。
                posX = Clamp(posX, work.Left - width * 0.2, work.Right - width * 0.8);
                posY = Clamp(posY, work.Top - TopHandYOffset, work.Bottom - FootYOffset);
                vx = 0.0;
                vy = 0.0;
                state = PetPhysicsState.FreeFloat;
                attachedSurface = SurfaceKind.None;
                attachedWindow = IntPtr.Zero;
                forceGravityUntilLand = false;
                if (dizzyPending) {
                    if (DizzyEnabled) dizzyTimer = config.DizzyDurationSec;
                    dizzyPending = false;
                }
                return BuildResult(true, false, false, false, false);
            }

            double speed = Math.Sqrt(vx * vx + vy * vy);
            double throwLimit = config.ThrowSpeedThreshold * ScaleRatio;
            double maxThrow = config.MaxThrowSpeed * ScaleRatio;
            if (speed > maxThrow && speed > 0.01) {
                double k = maxThrow / speed;
                vx *= k;
                vy *= k;
                speed = maxThrow;
            }

            if (speed >= throwLimit) {
                state = PetPhysicsState.Airborne;
                attachedSurface = SurfaceKind.None;
                attachedWindow = IntPtr.Zero;
                forceGravityUntilLand = true;
                if (Math.Abs(vx) > 30.0) facingDirection = vx > 0.0 ? 1 : -1;
                if (speed >= 620.0 * ScaleRatio) panicTimer = Math.Max(panicTimer, 0.55);
                return BuildResult(true, false, false, false, false);
            }

            // 轻放：优先吸附附近屏幕边或可见窗口外沿，否则轻柔下落。
            if (TrySnapGentleDrop(work, toDip, out justLanded)) {
                if (dizzyPending && (state == PetPhysicsState.Grounded || state == PetPhysicsState.DangleSit)) {
                    if (DizzyEnabled) dizzyTimer = config.DizzyDurationSec;
                    dizzyPending = false;
                }
                return BuildResult(true, justLanded, false, false, false);
            }

            vx *= 0.30;
            vy = Math.Max(0.0, vy * 0.25);
            state = PetPhysicsState.Airborne;
            attachedSurface = SurfaceKind.None;
            attachedWindow = IntPtr.Zero;
            forceGravityUntilLand = true;
            return BuildResult(true, false, false, false, false);
        }

        // 显式测试/菜单入口：以指定初速度甩出。
        public PhysicsStepResult Throw(double velocityX, double velocityY, Matrix toDip) {
            double maxThrow = config.MaxThrowSpeed * ScaleRatio;
            double speed = Math.Sqrt(velocityX * velocityX + velocityY * velocityY);
            if (speed > maxThrow && speed > 0.01) {
                double k = maxThrow / speed;
                velocityX *= k;
                velocityY *= k;
            }
            vx = velocityX;
            vy = velocityY;
            attachedWindow = IntPtr.Zero;
            attachedWindowBounds = Rect.Empty;
            attachedSurface = SurfaceKind.None;
            state = PetPhysicsState.Airborne;
            forceGravityUntilLand = true;
            ignoreWindowsUntilFloor = false;
            if (Math.Abs(vx) > 25.0) facingDirection = vx > 0.0 ? 1 : -1;
            if (speed >= 620.0 * ScaleRatio) panicTimer = 0.55;
            return BuildResult(true, false, false, false, false);
        }

        // 显式入口：主动松手下落（即便关闭重力也会落稳到下一个可见平台）。
        public void ReleaseSupport() {
            if (state == PetPhysicsState.Dragging) return;
            attachedWindow = IntPtr.Zero;
            attachedWindowBounds = Rect.Empty;
            attachedSurface = SurfaceKind.None;
            vx = 0.0;
            vy = 40.0;
            state = PetPhysicsState.Airborne;
            forceGravityUntilLand = true;
            ignoreWindowsUntilFloor = false;
        }

        // 显式入口：直接落回屏幕工作区底边（跳过中间窗口）。
        public void ReleaseToFloor() {
            if (state == PetPhysicsState.Dragging) return;
            attachedWindow = IntPtr.Zero;
            attachedWindowBounds = Rect.Empty;
            attachedSurface = SurfaceKind.None;
            vx = 0.0;
            vy = 60.0;
            state = PetPhysicsState.Airborne;
            forceGravityUntilLand = true;
            ignoreWindowsUntilFloor = true;
        }

        // 显式入口：在窗口顶边切换垂腿坐（臀部 y=158 对齐窗沿）。
        public bool TryDangleSit() {
            if (!DangleSitEnabled) return false;
            if (attachedSurface != SurfaceKind.WindowTop || attachedWindow == IntPtr.Zero) return false;
            if (state != PetPhysicsState.Grounded && state != PetPhysicsState.DangleSit) return false;
            state = PetPhysicsState.DangleSit;
            posY = attachedWindowBounds.Top - HipYOffset;
            return true;
        }

        // 显式入口：从垂腿坐起身回到站立（脚底 y=198 对齐窗沿）。
        public bool TryStandUp() {
            if (state != PetPhysicsState.DangleSit) return false;
            state = PetPhysicsState.Grounded;
            if (attachedSurface == SurfaceKind.WindowTop && !attachedWindowBounds.IsEmpty) {
                posY = attachedWindowBounds.Top - FootYOffset;
            }
            return true;
        }

        // 显式入口：主动跳上当前屏幕一个可见普通窗口顶边（不依赖重力开关）。
        public bool TryJumpToWindow(Matrix toDip, Random random, bool sitAfterLand) {
            if (!WindowClimbEnabled || !SurfaceJumpEnabled || state == PetPhysicsState.Dragging) return false;
            if (sitAfterLand && (!DangleSitEnabled || !VaultEnabled)) return false;
            Random rng = random ?? new Random();
            Rect work = tracker.GetWorkAreaDip(CenterPoint(), toDip);
            IList<SurfaceSpan> spans = tracker.QueryVisibleSurfaces(toDip, work, width, height, true);

            var candidates = new List<SurfaceSpan>();
            for (int i = 0; i < spans.Count; i++) {
                SurfaceSpan s = spans[i];
                if (s.Kind != SurfaceKind.WindowTop) continue;
                if (s.WindowHandle == attachedWindow && attachedSurface == SurfaceKind.WindowTop) continue;
                candidates.Add(s);
            }
            if (candidates.Count == 0) return false;

            SurfaceSpan chosen = PickWeightedSurface(candidates, rng);
            double spanMargin = Math.Min(18.0, (chosen.SpanEnd - chosen.SpanStart) * 0.2);
            double landCenterX = chosen.SpanStart + spanMargin +
                rng.NextDouble() * Math.Max(1.0, chosen.SpanEnd - chosen.SpanStart - spanMargin * 2.0);
            double endX = landCenterX - width * 0.5;
            double endY = chosen.EdgeCoord - FootYOffset;

            StartBallisticJump(SurfaceKind.WindowTop, chosen.WindowHandle, chosen.WindowBoundsDip,
                endX, endY, false, sitAfterLand);
            return true;
        }

        public bool TryJumpToWindow(Matrix toDip, Random random) {
            Random rng = random ?? new Random();
            bool sit = DangleSitEnabled && VaultEnabled && rng.Next(2) == 0;
            return TryJumpToWindow(toDip, rng, sit);
        }

        // 显式入口：主动跳向并攀爬普通窗口左右外沿，爬顶后翻上窗沿。
        public bool TryClimbWindow(Matrix toDip, Random random) {
            if (!WindowClimbEnabled || !SurfaceJumpEnabled || !EdgeGrabEnabled ||
                !ClimbEnabled || !VaultEnabled || !WalkEnabled || state == PetPhysicsState.Dragging) return false;
            Random rng = random ?? new Random();
            Rect work = tracker.GetWorkAreaDip(CenterPoint(), toDip);
            IList<SurfaceSpan> spans = tracker.QueryVisibleSurfaces(toDip, work, width, height, true);

            var candidates = new List<SurfaceSpan>();
            for (int i = 0; i < spans.Count; i++) {
                SurfaceSpan s = spans[i];
                if (s.Kind != SurfaceKind.WindowLeft && s.Kind != SurfaceKind.WindowRight) continue;
                Rect b; double sl, sr;
                if (!tracker.TryGetWindowSafeTop(s.WindowHandle, toDip, work, out b, out sl, out sr)) continue;
                candidates.Add(s);
            }
            if (candidates.Count == 0) return false;

            SurfaceSpan chosen = PickWeightedSurface(candidates, rng);
            int grabDir = chosen.Kind == SurfaceKind.WindowLeft ? 1 : -1;
            double endX = chosen.EdgeCoord - HandXOffset(grabDir);
            double grabY = chosen.SpanStart + (chosen.SpanEnd - chosen.SpanStart) * (0.55 + rng.NextDouble() * 0.30);
            double endY = Clamp(grabY - height * EdgeContactYRatio, work.Top, work.Bottom - FootYOffset);

            StartBallisticJump(chosen.Kind, chosen.WindowHandle, chosen.WindowBoundsDip,
                endX, endY, true, DangleSitEnabled && rng.Next(2) == 0);
            return true;
        }

        // 显式入口：跳向屏幕顶边或左右边进行悬挂、滑落或攀爬。
        public bool TryHangScreenEdge(SurfaceKind edge, Matrix toDip, bool climbAfterHang) {
            if (!SurfaceJumpEnabled || state == PetPhysicsState.Dragging) return false;
            if (edge != SurfaceKind.ScreenTop && edge != SurfaceKind.ScreenLeft && edge != SurfaceKind.ScreenRight) {
                return false;
            }
            if (edge == SurfaceKind.ScreenTop) {
                if (!TopHangEnabled) return false;
            } else {
                if (!EdgeGrabEnabled) return false;
                if (climbAfterHang && (!ClimbEnabled || !TopHangEnabled)) return false;
            }
            Rect work = tracker.GetWorkAreaDip(CenterPoint(), toDip);
            double endX = posX;
            double endY = posY;
            if (edge == SurfaceKind.ScreenTop) {
                endX = Clamp(posX, work.Left + 24.0, work.Right - width - 24.0);
                endY = work.Top - TopHandYOffset;
                climbAfterHang = false;
            } else if (edge == SurfaceKind.ScreenLeft) {
                endX = work.Left - ScreenHandXOffset(-1);
                endY = Clamp(work.Top + work.Height * (climbAfterHang ? 0.62 : 0.30), work.Top + 20.0, work.Bottom - FootYOffset - 40.0);
            } else {
                endX = work.Right - ScreenHandXOffset(1);
                endY = Clamp(work.Top + work.Height * (climbAfterHang ? 0.62 : 0.30), work.Top + 20.0, work.Bottom - FootYOffset - 40.0);
            }

            StartBallisticJump(edge, IntPtr.Zero, Rect.Empty, endX, endY, climbAfterHang, false);
            return true;
        }

        // 自主闲逛统一入口：在跳上窗口、攀爬窗沿、垂腿坐、屏幕边悬挂或跳回底边之间择一执行。
        public bool TryStartAutonomousAction(Matrix toDip, Random random) {
            if (state == PetPhysicsState.Dragging || state == PetPhysicsState.Airborne ||
                state == PetPhysicsState.JumpingToSurface || state == PetPhysicsState.Climbing ||
                state == PetPhysicsState.Vaulting) {
                return false;
            }
            Random rng = random ?? new Random();

            if (attachedSurface == SurfaceKind.WindowTop && state == PetPhysicsState.Grounded && DangleSitEnabled && rng.Next(3) == 0) {
                return TryDangleSit();
            }
            if (state == PetPhysicsState.DangleSit) {
                if (rng.Next(2) == 0) return TryStandUp();
                ReleaseSupport();
                return true;
            }

            int roll = rng.Next(100);
            if (WindowClimbEnabled && SurfaceJumpEnabled && roll < 42) {
                if (TryJumpToWindow(toDip, rng)) return true;
            }
            if (WindowClimbEnabled && SurfaceJumpEnabled && EdgeGrabEnabled && ClimbEnabled && VaultEnabled && WalkEnabled && roll < 76) {
                if (TryClimbWindow(toDip, rng)) return true;
            }
            if (SurfaceJumpEnabled && (TopHangEnabled || EdgeGrabEnabled) && roll < 90) {
                var edges = new List<SurfaceKind>(3);
                if (TopHangEnabled) edges.Add(SurfaceKind.ScreenTop);
                if (EdgeGrabEnabled) {
                    edges.Add(SurfaceKind.ScreenLeft);
                    edges.Add(SurfaceKind.ScreenRight);
                }
                SurfaceKind pick = edges[rng.Next(edges.Count)];
                bool climb = pick != SurfaceKind.ScreenTop && ClimbEnabled && TopHangEnabled && rng.Next(2) == 0;
                return TryHangScreenEdge(pick, toDip, climb);
            }
            if (attachedSurface == SurfaceKind.WindowTop && SurfaceJumpEnabled) {
                ReleaseSupport();
                return true;
            }
            return WindowClimbEnabled && SurfaceJumpEnabled && TryJumpToWindow(toDip, rng);
        }

        // 给 PetWalk 提供当前可水平行走的 Left 范围（窗口顶边自动避开标题栏按钮）。
        public bool TryGetWalkBounds(Matrix toDip, out double minLeft, out double maxLeft) {
            minLeft = 0.0;
            maxLeft = 0.0;
            if (state != PetPhysicsState.Grounded) return false;

            if (attachedSurface == SurfaceKind.WindowTop && attachedWindow != IntPtr.Zero) {
                minLeft = attachedSpanStart - width * 0.5;
                maxLeft = attachedSpanEnd - width * 0.5;
                return maxLeft - minLeft >= 16.0;
            }
            if (attachedSurface == SurfaceKind.ScreenBottom) {
                Rect work = tracker.GetWorkAreaDip(CenterPoint(), toDip);
                minLeft = work.Left;
                maxLeft = work.Right - width;
                return maxLeft > minLeft;
            }
            return false;
        }

        // 逐帧步进：返回最新 DIP 位置、姿态、朝向和落地/失支撑事件。
        public PhysicsStepResult Step(double dtSeconds, Matrix toDip, bool allowWindowFollow) {
            LastDeltaX = 0.0;
            LastDeltaY = 0.0;
            double dt = Clamp(dtSeconds, 0.0, 0.05);
            if (panicTimer > 0.0) panicTimer = Math.Max(0.0, panicTimer - dt);
            if (dizzyTimer > 0.0) dizzyTimer = Math.Max(0.0, dizzyTimer - dt);

            if (state == PetPhysicsState.Dragging || dt <= 0.0) {
                return BuildResult(false, false, false, false, false);
            }

            // 空闲落在屏幕底边或关闭重力自由悬浮：不做任何 Win32 窗口枚举。
            if (state == PetPhysicsState.FreeFloat ||
                (state == PetPhysicsState.Grounded && attachedSurface == SurfaceKind.ScreenBottom)) {
                return BuildResult(false, false, false, false, false);
            }

            Rect work = tracker.GetWorkAreaDip(CenterPoint(), toDip);

            if (state == PetPhysicsState.Grounded || state == PetPhysicsState.DangleSit) {
                return StepWindowRiding(work, toDip, allowWindowFollow);
            }
            if (state == PetPhysicsState.Airborne) {
                return StepAirborne(dt, work, toDip);
            }
            if (state == PetPhysicsState.JumpingToSurface) {
                return StepJumpToSurface(dt, work, toDip);
            }
            if (state == PetPhysicsState.EdgeHang) {
                return StepEdgeHang(dt, work, toDip);
            }
            if (state == PetPhysicsState.EdgeSlide) {
                return StepEdgeSlide(dt, work, toDip);
            }
            if (state == PetPhysicsState.Climbing) {
                return StepClimbing(dt, work, toDip);
            }
            if (state == PetPhysicsState.Vaulting) {
                return StepVaulting(dt, work, toDip);
            }

            return BuildResult(false, false, false, false, false);
        }

        PhysicsStepResult StepWindowRiding(Rect work, Matrix toDip, bool allowWindowFollow) {
            if (attachedWindow == IntPtr.Zero || attachedSurface != SurfaceKind.WindowTop) {
                return BuildResult(false, false, false, false, false);
            }

            double contactX = posX + width * 0.5;
            double contactY = attachedWindowBounds.Top;
            Rect nextBounds;
            SupportTrackResult track = tracker.TrackAttachedWindow(
                attachedWindow, SurfaceKind.WindowTop, contactX, contactY,
                attachedWindowBounds, toDip, work, out nextBounds);

            if (!track.IsSupported) {
                TriggerSupportLossFall();
                return BuildResult(true, false, false, true, false);
            }

            attachedWindowBounds = nextBounds;
            attachedSpanStart = track.SpanStart;
            attachedSpanEnd = track.SpanEnd;
            LastDeltaX = track.DeltaX;
            LastDeltaY = track.DeltaY;

            if (allowWindowFollow) {
                posX += track.DeltaX;
                double minX = attachedSpanStart - width * 0.5;
                double maxX = attachedSpanEnd - width * 0.5;
                if (maxX >= minX) posX = Clamp(posX, minX, maxX);
                posY = attachedWindowBounds.Top - (state == PetPhysicsState.DangleSit ? HipYOffset : FootYOffset);
                // 若窗口被拖到屏幕顶部挤压出界，自动失去支撑下落。
                if (posY < work.Top - TopHandYOffset - 16.0 || posY + FootYOffset > work.Bottom + 12.0) {
                    TriggerSupportLossFall();
                    return BuildResult(true, false, false, true, false);
                }
            }
            return BuildResult(false, false, false, false, false);
        }

        PhysicsStepResult StepAirborne(double dt, Rect work, Matrix toDip) {
            bool applyGravity = GravityEnabled || forceGravityUntilLand;
            double sRatio = ScaleRatio;
            double prevFootY = posY + FootYOffset;

            if (applyGravity) {
                vy = Math.Min(config.MaxFallSpeed * sRatio, vy + config.GravityDipPerSec2 * sRatio * dt);
            }
            double dragFactor = Math.Pow(config.AirDragPerSec, dt);
            vx *= dragFactor;

            double nextX = posX + vx * dt;
            double nextY = posY + vy * dt;
            if (Math.Abs(vx) > 25.0) facingDirection = vx > 0.0 ? 1 : -1;

            // 撞上屏幕顶边：高速抛上时直接顶部悬挂，否则轻弹。
            if (vy < 0.0 && nextY + TopHandYOffset <= work.Top) {
                posX = Clamp(nextX, work.Left + 8.0, work.Right - width - 8.0);
                posY = work.Top - TopHandYOffset;
                if (TopHangEnabled && Math.Abs(vy) >= 160.0 * sRatio) {
                    AttachEdgeHang(SurfaceKind.ScreenTop, IntPtr.Zero, Rect.Empty, false);
                    return BuildResult(true, false, false, false, false);
                }
                vy = Math.Abs(vy) * 0.2;
                nextY = posY;
            }

            // 撞上屏幕左右边：离地足够高时抓边悬挂并滑落。
            if (vx < 0.0 && nextX + ScreenHandXOffset(-1) <= work.Left) {
                posX = work.Left - ScreenHandXOffset(-1);
                posY = Clamp(nextY, work.Top - TopHandYOffset, work.Bottom - FootYOffset);
                if (EdgeGrabEnabled && work.Bottom - (posY + FootYOffset) >= height * 0.35) {
                    facingDirection = -1;
                    AttachEdgeHang(SurfaceKind.ScreenLeft, IntPtr.Zero, Rect.Empty, false);
                    return BuildResult(true, false, false, false, false);
                }
                vx = -vx * 0.25;
                nextX = posX;
            } else if (vx > 0.0 && nextX + ScreenHandXOffset(1) >= work.Right) {
                posX = work.Right - ScreenHandXOffset(1);
                posY = Clamp(nextY, work.Top - TopHandYOffset, work.Bottom - FootYOffset);
                if (EdgeGrabEnabled && work.Bottom - (posY + FootYOffset) >= height * 0.35) {
                    facingDirection = 1;
                    AttachEdgeHang(SurfaceKind.ScreenRight, IntPtr.Zero, Rect.Empty, false);
                    return BuildResult(true, false, false, false, false);
                }
                vx = -vx * 0.25;
                nextX = posX;
            }

            posX = nextX;
            posY = nextY;
            double nextFootY = posY + FootYOffset;

            // 下落扫描：优先落稳在脚下第一个可见普通窗口顶边（回到地面模式跳过窗口）。
            if (vy >= 0.0 && !ignoreWindowsUntilFloor) {
                IList<SurfaceSpan> spans = tracker.QueryVisibleSurfaces(toDip, work, width, height, false);
                SurfaceSpan hit;
                if (FindLandingWindowTop(spans, posX + width * 0.5, prevFootY, nextFootY, out hit)) {
                    bool hard = vy >= config.HardImpactSpeed * sRatio;
                    LandOnWindowTop(hit, false);
                    return BuildResult(true, true, hard, false, false);
                }
            }

            // 兜底落稳在屏幕工作区底边。
            if (nextFootY >= work.Bottom) {
                bool hard = vy >= config.HardImpactSpeed * sRatio;
                posX = Clamp(posX, work.Left, work.Right - width);
                posY = work.Bottom - FootYOffset;
                vx = 0.0;
                vy = 0.0;
                state = PetPhysicsState.Grounded;
                attachedSurface = SurfaceKind.ScreenBottom;
                attachedWindow = IntPtr.Zero;
                attachedWindowBounds = Rect.Empty;
                forceGravityUntilLand = false;
                ignoreWindowsUntilFloor = false;
                if (dizzyPending) {
                    if (DizzyEnabled) dizzyTimer = config.DizzyDurationSec;
                    dizzyPending = false;
                }
                return BuildResult(true, true, hard, false, false);
            }

            return BuildResult(false, false, false, false, false);
        }

        PhysicsStepResult StepJumpToSurface(double dt, Rect work, Matrix toDip) {
            // 若目标窗口在跳跃途中移动则动态修正落点，最小化/关闭则转为失支撑下落。
            if (targetWindow != IntPtr.Zero) {
                Rect curBounds;
                double safeL, safeR;
                if (!tracker.TryGetWindowSafeTop(targetWindow, toDip, work, out curBounds, out safeL, out safeR)) {
                    TriggerSupportLossFall();
                    return BuildResult(true, false, false, true, false);
                }
                double refDeltaX = targetSurface == SurfaceKind.WindowRight
                    ? (curBounds.Right - targetWindowBounds.Right)
                    : (curBounds.Left - targetWindowBounds.Left);
                targetEndX += refDeltaX;
                targetEndY += curBounds.Top - targetWindowBounds.Top;
                targetWindowBounds = curBounds;
            }

            stateTimer += dt;
            double t = stateDuration > 0.01 ? Clamp(stateTimer / stateDuration, 0.0, 1.0) : 1.0;
            posX = targetStartX + (targetEndX - targetStartX) * t;
            posY = targetStartY + (targetEndY - targetStartY) * t - 4.0 * targetArcHeight * t * (1.0 - t);

            if (t < 1.0) {
                if (Math.Abs(targetEndX - posX) > 6.0) {
                    facingDirection = targetEndX > posX ? 1 : -1;
                }
                return BuildResult(false, false, false, false, false);
            }

            if (targetSurface == SurfaceKind.WindowTop) {
                Rect curBounds;
                double safeL, safeR;
                if (!tracker.TryGetWindowSafeTop(targetWindow, toDip, work, out curBounds, out safeL, out safeR)) {
                    TriggerSupportLossFall();
                    return BuildResult(true, false, false, true, false);
                }
                attachedWindow = targetWindow;
                attachedWindowBounds = curBounds;
                attachedSurface = SurfaceKind.WindowTop;
                attachedSpanStart = safeL;
                attachedSpanEnd = safeR;
                tracker.ResetOcclusionCheck();
                posX = Clamp(posX, safeL - width * 0.5, safeR - width * 0.5);
                posY = curBounds.Top - FootYOffset;
                vx = 0.0;
                vy = 0.0;
                forceGravityUntilLand = false;
                if (targetSitOnArrive) {
                    // 跳向窗顶并要求落座时先按脚底落稳，再回正朝向进入现有屈膝落座阶段。
                    facingDirection = 1;
                    state = PetPhysicsState.Vaulting;
                    vaultSubPhase = VaultSubPhase.SitDown;
                    vaultSafeEndX = posX;
                    vaultWalkPhase = 0.0;
                    stateTimer = 0.0;
                    stateDuration = VaultSitDurationSec;
                    return BuildResult(true, false, false, false, false);
                }
                state = PetPhysicsState.Grounded;
                return BuildResult(true, true, false, false, true);
            }

            // 抵达屏幕边或窗口左右边，进入抓边悬挂。
            if (targetSurface == SurfaceKind.WindowLeft || targetSurface == SurfaceKind.ScreenRight) facingDirection = 1;
            else if (targetSurface == SurfaceKind.WindowRight || targetSurface == SurfaceKind.ScreenLeft) facingDirection = -1;
            AttachEdgeHang(targetSurface, targetWindow, targetWindowBounds, targetClimbOnArrive);
            return BuildResult(true, false, false, false, true);
        }

        PhysicsStepResult StepEdgeHang(double dt, Rect work, Matrix toDip) {
            if (attachedWindow != IntPtr.Zero) {
                Rect nextBounds;
                double contactX = attachedSurface == SurfaceKind.WindowLeft ? attachedWindowBounds.Left : attachedWindowBounds.Right;
                double contactY = posY + height * EdgeContactYRatio;
                SupportTrackResult track = tracker.TrackAttachedWindow(
                    attachedWindow, attachedSurface, contactX, contactY,
                    attachedWindowBounds, toDip, work, out nextBounds);
                if (!track.IsSupported) {
                    TriggerSupportLossFall();
                    return BuildResult(true, false, false, true, false);
                }
                attachedWindowBounds = nextBounds;
                attachedSpanStart = track.SpanStart;
                attachedSpanEnd = track.SpanEnd;
                int dir = attachedSurface == SurfaceKind.WindowLeft ? 1 : -1;
                posX = (attachedSurface == SurfaceKind.WindowLeft ? nextBounds.Left : nextBounds.Right) - HandXOffset(dir);
                posY += track.DeltaY;
            }

            stateTimer += dt;
            if (stateTimer < stateDuration) {
                return BuildResult(false, false, false, false, false);
            }

            if (attachedSurface == SurfaceKind.ScreenTop) {
                // 顶部悬挂时间到，松手下落到下一个可见平台。
                ReleaseSupport();
                return BuildResult(true, false, false, false, false);
            }

            if (hangThenClimb) {
                BeginClimbingFromEdge();
                return BuildResult(false, false, false, false, false);
            }

            state = PetPhysicsState.EdgeSlide;
            stateTimer = 0.0;
            return BuildResult(false, false, false, false, false);
        }

        PhysicsStepResult StepEdgeSlide(double dt, Rect work, Matrix toDip) {
            stateTimer += dt;
            if (stateTimer > 12.0) {
                ReleaseSupport();
                return BuildResult(true, false, false, false, false);
            }
            double slideStep = config.SlideSpeed * ScaleRatio * dt;
            double prevFootY = posY + FootYOffset;

            if (attachedWindow != IntPtr.Zero) {
                Rect nextBounds;
                double contactX = attachedSurface == SurfaceKind.WindowLeft ? attachedWindowBounds.Left : attachedWindowBounds.Right;
                double contactY = posY + height * EdgeContactYRatio;
                SupportTrackResult track = tracker.TrackAttachedWindow(
                    attachedWindow, attachedSurface, contactX, contactY,
                    attachedWindowBounds, toDip, work, out nextBounds);
                if (!track.IsSupported) {
                    TriggerSupportLossFall();
                    return BuildResult(true, false, false, true, false);
                }
                attachedWindowBounds = nextBounds;
                int dir = attachedSurface == SurfaceKind.WindowLeft ? 1 : -1;
                posX = (attachedSurface == SurfaceKind.WindowLeft ? nextBounds.Left : nextBounds.Right) - HandXOffset(dir);
                posY += track.DeltaY + slideStep;

                if (posY + height * EdgeContactYRatio >= nextBounds.Bottom - 6.0) {
                    ReleaseSupport();
                    return BuildResult(true, false, false, false, false);
                }
            } else {
                posY += slideStep;
                // 沿屏幕侧边滑落时若碰到下方可见窗口顶边，可顺势落稳。
                IList<SurfaceSpan> spans = tracker.QueryVisibleSurfaces(toDip, work, width, height, false);
                SurfaceSpan hit;
                if (FindLandingWindowTop(spans, posX + width * 0.5, prevFootY, posY + FootYOffset, out hit)) {
                    LandOnWindowTop(hit, false);
                    return BuildResult(true, true, false, false, false);
                }
            }

            if (posY + FootYOffset >= work.Bottom) {
                posY = work.Bottom - FootYOffset;
                posX = Clamp(posX, work.Left, work.Right - width);
                state = PetPhysicsState.Grounded;
                attachedSurface = SurfaceKind.ScreenBottom;
                attachedWindow = IntPtr.Zero;
                attachedWindowBounds = Rect.Empty;
                forceGravityUntilLand = false;
                if (dizzyPending) {
                    if (DizzyEnabled) dizzyTimer = config.DizzyDurationSec;
                    dizzyPending = false;
                }
                return BuildResult(true, true, false, false, false);
            }

            return BuildResult(false, false, false, false, false);
        }

        void BeginClimbingFromEdge() {
            state = PetPhysicsState.Climbing;
            stateTimer = 0.0;
            climbPhase = 0.0;
            windowClimbCycleDip = 0.0;
            windowClimbTargetCycles = 0;
            // 窗口侧攀爬按剩余上升距离选最接近整周期数，令抵达窗顶角时恰好落在相位 u=0，与翻窗首帧无缝衔接。
            if (attachedWindow != IntPtr.Zero && !attachedWindowBounds.IsEmpty) {
                double baseCycleDip = Math.Max(1.0, height * (ClimbCycleSourcePx / 208.0));
                double targetY = attachedWindowBounds.Top + 6.0 - height * EdgeContactYRatio;
                double remain = posY - targetY;
                if (remain > baseCycleDip * 0.25) {
                    int cycles = Math.Max(1, (int)Math.Round(remain / baseCycleDip));
                    windowClimbTargetCycles = cycles;
                    windowClimbCycleDip = remain / cycles;
                }
            }
        }

        PhysicsStepResult StepClimbing(double dt, Rect work, Matrix toDip) {
            stateTimer += dt;
            double speedDip = Math.Max(1.0, config.ClimbSpeed * ScaleRatio);
            // 按屏幕高度与实际攀爬速度放宽安全超时，避免小尺寸或高分辨率屏中途误松手。
            double maxClimbSec = Math.Max(12.0, (work.Height / speedDip) * 1.8 + 4.0);
            if (stateTimer > maxClimbSec) {
                ReleaseSupport();
                return BuildResult(true, false, false, false, false);
            }
            double baseCycleDip = Math.Max(1.0, height * (ClimbCycleSourcePx / 208.0));

            if (attachedWindow != IntPtr.Zero) {
                Rect nextBounds;
                double contactX = attachedSurface == SurfaceKind.WindowLeft ? attachedWindowBounds.Left : attachedWindowBounds.Right;
                double contactY = posY + height * EdgeContactYRatio;
                SupportTrackResult track = tracker.TrackAttachedWindow(
                    attachedWindow, attachedSurface, contactX, contactY,
                    attachedWindowBounds, toDip, work, out nextBounds);
                if (!track.IsSupported) {
                    TriggerSupportLossFall();
                    return BuildResult(true, false, false, true, false);
                }
                attachedWindowBounds = nextBounds;
                int dir = attachedSurface == SurfaceKind.WindowLeft ? 1 : -1;
                facingDirection = dir;
                posX = (attachedSurface == SurfaceKind.WindowLeft ? nextBounds.Left : nextBounds.Right) - HandXOffset(dir);
                posY += track.DeltaY;

                double targetY = nextBounds.Top + 6.0 - height * EdgeContactYRatio;
                bool reachedTop = false;
                if (windowClimbTargetCycles > 0 && windowClimbCycleDip > 1.0) {
                    double prevLift = ClimbCycleProgress(climbPhase);
                    double nextPhase = climbPhase + (speedDip * dt) / windowClimbCycleDip;
                    if (nextPhase >= windowClimbTargetCycles) {
                        climbPhase = windowClimbTargetCycles;
                        reachedTop = true;
                    } else {
                        climbPhase = nextPhase;
                    }
                    double climbStep = (ClimbCycleProgress(climbPhase) - prevLift) * windowClimbCycleDip;
                    posY = reachedTop ? targetY : Math.Max(targetY, posY - climbStep);
                } else {
                    // 距离窗顶很短时不再强行补跑整周期，直接对齐顶角并切入翻窗，防止爬过顶造成失支撑。
                    posY = Math.Max(targetY, posY - speedDip * dt);
                    if (posY <= targetY + baseCycleDip * 0.25) reachedTop = true;
                }

                // 爬到窗口顶角：翻上窗口顶边安全区（避开标题栏按钮）。
                if (reachedTop) {
                    posY = Math.Max(targetY, Math.Min(posY, targetY + 2.0));
                    Rect b; double safeL, safeR;
                    if (tracker.TryGetWindowSafeTop(attachedWindow, toDip, work, out b, out safeL, out safeR)) {
                        BeginVaultOntoWindowTop(b, safeL, safeR, attachedSurface == SurfaceKind.WindowLeft);
                        return BuildResult(true, false, false, false, false);
                    }
                    state = PetPhysicsState.EdgeSlide;
                }
                return BuildResult(false, false, false, false, false);
            }

            // 沿屏幕左右边向上攀爬，按实际 height/208 推进周期相位，到顶后切换顶部悬挂。
            double screenPrevLift = ClimbCycleProgress(climbPhase);
            climbPhase += (speedDip * dt) / baseCycleDip;
            double screenClimbStep = (ClimbCycleProgress(climbPhase) - screenPrevLift) * baseCycleDip;
            posY -= screenClimbStep;
            if (posY <= work.Top - TopHandYOffset + 4.0) {
                posY = work.Top - TopHandYOffset;
                posX = Clamp(posX, work.Left + 16.0, work.Right - width - 16.0);
                AttachEdgeHang(SurfaceKind.ScreenTop, IntPtr.Zero, Rect.Empty, false);
                return BuildResult(true, false, false, false, true);
            }
            return BuildResult(false, false, false, false, false);
        }

        PhysicsStepResult StepVaulting(double dt, Rect work, Matrix toDip) {
            Rect curBounds;
            double safeL, safeR;
            if (attachedWindow == IntPtr.Zero ||
                !tracker.TryGetWindowSafeTop(attachedWindow, toDip, work, out curBounds, out safeL, out safeR)) {
                TriggerSupportLossFall();
                return BuildResult(true, false, false, true, false);
            }

            double winDx = curBounds.Left - attachedWindowBounds.Left;
            double winDy = curBounds.Top - attachedWindowBounds.Top;
            targetStartX += winDx;
            targetStartY += winDy;
            targetEndX += winDx;
            vaultSafeEndX = Clamp(vaultSafeEndX + winDx, safeL - width * 0.5, safeR - width * 0.5);
            if (vaultSubPhase != VaultSubPhase.CornerVault) {
                posX += winDx;
                posY += winDy;
            }
            attachedWindowBounds = curBounds;
            attachedSpanStart = safeL;
            attachedSpanEnd = safeR;

            double standY = curBounds.Top - FootYOffset;
            double sitY = curBounds.Top - HipYOffset;

            if (vaultSubPhase == VaultSubPhase.CornerVault) {
                stateTimer += dt;
                double t = stateDuration > 0.01 ? Clamp(stateTimer / stateDuration, 0.0, 1.0) : 1.0;
                // 短翻窗：按实际脚底锚点两段提身，8..10 帧踏沿承重，10..14 帧伸膝起身落稳在 standY。
                double hCreep = 0.08 * SmoothStep(t / 0.34);
                double hStride = SmoothStep((t - 0.22) / 0.64);
                double hx = Clamp(hCreep + 0.92 * hStride, 0.0, 1.0);
                double u = t * 19.0;
                double stepY = curBounds.Top - height * (181.0 / 208.0);
                double lift1 = SmoothStep(u / 8.0);
                double lift2 = SmoothStep((u - 10.0) / 4.0);
                posX = targetStartX + (targetEndX - targetStartX) * hx;
                posY = targetStartY + (stepY - targetStartY) * lift1 + (standY - stepY) * lift2;
                if (t < 1.0) return BuildResult(false, false, false, false, false);

                posX = targetEndX;
                posY = standY;
                stateTimer = 0.0;
                if (Math.Abs(vaultSafeEndX - posX) >= 6.0) {
                    vaultSubPhase = VaultSubPhase.WalkToSafe;
                    facingDirection = vaultSafeEndX >= posX ? 1 : -1;
                    vaultWalkPhase = 0.0;
                } else {
                    posX = vaultSafeEndX;
                    vaultSubPhase = VaultSubPhase.TurnToFront;
                    stateDuration = VaultTurnDurationSec;
                }
                return BuildResult(true, false, false, false, false);
            }

            if (vaultSubPhase == VaultSubPhase.WalkToSafe) {
                posY = standY;
                double diff = vaultSafeEndX - posX;
                double step = VaultWalkSpeedDipPerSec * ScaleRatio * dt;
                double strideSourcePx = PetWalk.CycleStride(WalkTrackName);
                double strideDip = Math.Max(8.0, width * (strideSourcePx / 192.0));
                if (Math.Abs(diff) <= step + 0.5) {
                    if (Math.Abs(diff) > 0.5) {
                        facingDirection = diff >= 0.0 ? 1 : -1;
                        vaultWalkPhase += Math.Abs(diff) / strideDip;
                    }
                    posX = vaultSafeEndX;
                    vaultSubPhase = VaultSubPhase.TurnToFront;
                    stateTimer = 0.0;
                    stateDuration = VaultTurnDurationSec;
                    return BuildResult(true, false, false, false, false);
                }
                double move = Math.Sign(diff) * step;
                posX += move;
                facingDirection = diff >= 0.0 ? 1 : -1;
                vaultWalkPhase += Math.Abs(move) / strideDip;
                return BuildResult(false, false, false, false, false);
            }

            if (vaultSubPhase == VaultSubPhase.TurnToFront) {
                posX = Clamp(posX, safeL - width * 0.5, safeR - width * 0.5);
                posY = standY;
                stateTimer += dt;
                if (stateTimer < stateDuration) return BuildResult(false, false, false, false, false);

                // 回正后已面向正面，重置朝向为右向非镜像，避免切入坐下/垂腿坐或待机时刘海水平翻转跳变。
                facingDirection = 1;
                if (targetSitOnArrive) {
                    vaultSubPhase = VaultSubPhase.SitDown;
                    stateTimer = 0.0;
                    stateDuration = VaultSitDurationSec;
                    return BuildResult(true, false, false, false, false);
                }
                attachedSurface = SurfaceKind.WindowTop;
                tracker.ResetOcclusionCheck();
                state = PetPhysicsState.Grounded;
                vaultSubPhase = VaultSubPhase.None;
                vx = 0.0;
                vy = 0.0;
                forceGravityUntilLand = false;
                return BuildResult(true, false, false, false, true);
            }

            // SitDown：站稳面向正面后屈膝下坐至臀沿锚点（翻窗带落座意图或跳向窗顶落座共用）。
            stateTimer += dt;
            double sitT = stateDuration > 0.01 ? Clamp(stateTimer / stateDuration, 0.0, 1.0) : 1.0;
            posX = Clamp(posX, safeL - width * 0.5, safeR - width * 0.5);
            posY = standY + (sitY - standY) * SmoothStep(sitT);
            if (sitT < 1.0) return BuildResult(false, false, false, false, false);

            attachedSurface = SurfaceKind.WindowTop;
            tracker.ResetOcclusionCheck();
            posY = sitY;
            state = PetPhysicsState.DangleSit;
            vaultSubPhase = VaultSubPhase.None;
            vx = 0.0;
            vy = 0.0;
            forceGravityUntilLand = false;
            return BuildResult(true, false, false, false, true);
        }

        void BeginVaultOntoWindowTop(Rect winBounds, double safeL, double safeR, bool fromLeft) {
            state = PetPhysicsState.Vaulting;
            vaultSubPhase = VaultSubPhase.CornerVault;
            stateTimer = 0.0;
            stateDuration = config.VaultDurationSec;
            vaultWalkPhase = 0.0;
            targetStartX = posX;
            targetStartY = posY;
            double targetCenter = fromLeft
                ? Math.Min(safeR, safeL + 16.0)
                : Math.Max(safeL, safeR - 16.0);
            vaultSafeEndX = targetCenter - width * 0.5;
            // 短翻窗仅跨过窗角约 0.48 宽，避免右侧避让标题栏按钮时一次性横飞；剩余距离由侧步走平滑补齐。
            double cornerShift = width * VaultCornerShiftRatio;
            double cornerX = fromLeft ? (posX + cornerShift) : (posX - cornerShift);
            targetEndX = fromLeft ? Math.Min(cornerX, vaultSafeEndX) : Math.Max(cornerX, vaultSafeEndX);
            facingDirection = fromLeft ? 1 : -1;
            attachedSpanStart = safeL;
            attachedSpanEnd = safeR;
        }

        void StartBallisticJump(SurfaceKind surface, IntPtr hwnd, Rect winBounds, double endX, double endY, bool climbOnArrive, bool sitOnArrive) {
            attachedWindow = IntPtr.Zero;
            attachedWindowBounds = Rect.Empty;
            attachedSurface = SurfaceKind.None;
            targetSurface = surface;
            targetWindow = hwnd;
            targetWindowBounds = winBounds;
            targetStartX = posX;
            targetStartY = posY;
            targetEndX = endX;
            targetEndY = endY;
            targetClimbOnArrive = climbOnArrive;
            targetSitOnArrive = sitOnArrive;

            double dist = Math.Sqrt(Math.Pow(endX - posX, 2) + Math.Pow(endY - posY, 2));
            stateDuration = Clamp(0.36 + dist / (920.0 * ScaleRatio), 0.36, 0.88);
            double minTop = Math.Min(posY, endY);
            double extraLift = Clamp(dist * 0.20, 32.0 * ScaleRatio, 130.0 * ScaleRatio);
            targetArcHeight = Math.Max(26.0 * ScaleRatio, (posY + endY) * 0.5 - (minTop - extraLift));

            if (Math.Abs(endX - posX) > 6.0) {
                facingDirection = endX > posX ? 1 : -1;
            } else if (surface == SurfaceKind.WindowLeft || surface == SurfaceKind.ScreenRight) {
                facingDirection = 1;
            } else if (surface == SurfaceKind.WindowRight || surface == SurfaceKind.ScreenLeft) {
                facingDirection = -1;
            }
            state = PetPhysicsState.JumpingToSurface;
            stateTimer = 0.0;
            vx = 0.0;
            vy = 0.0;
            forceGravityUntilLand = true;
            ignoreWindowsUntilFloor = false;
        }

        void AttachEdgeHang(SurfaceKind surface, IntPtr hwnd, Rect winBounds, bool climbNext) {
            state = PetPhysicsState.EdgeHang;
            attachedSurface = surface;
            attachedWindow = hwnd;
            attachedWindowBounds = winBounds;
            if (hwnd != IntPtr.Zero) tracker.ResetOcclusionCheck();
            hangThenClimb = climbNext;
            stateTimer = 0.0;
            climbPhase = 0.0;
            windowClimbCycleDip = 0.0;
            windowClimbTargetCycles = 0;
            vaultSubPhase = VaultSubPhase.None;
            vaultWalkPhase = 0.0;
            vx = 0.0;
            vy = 0.0;

            if (surface == SurfaceKind.ScreenTop) {
                double span = Math.Max(0.2, config.TopHangMaxSec - config.TopHangMinSec);
                stateDuration = config.TopHangMinSec + ((Math.Abs(posX) * 0.013) % span);
            } else {
                stateDuration = config.EdgeHoldSec;
            }
        }

        bool TrySnapGentleDrop(Rect work, Matrix toDip, out bool justLanded) {
            justLanded = false;
            double snap = config.EdgeSnapDistance * ScaleRatio;
            double centerX = posX + width * 0.5;
            double footY = posY + FootYOffset;

            if (TopHangEnabled && posY + TopHandYOffset <= work.Top + snap) {
                posX = Clamp(posX, work.Left + 12.0, work.Right - width - 12.0);
                posY = work.Top - TopHandYOffset;
                AttachEdgeHang(SurfaceKind.ScreenTop, IntPtr.Zero, Rect.Empty, false);
                return true;
            }

            if (EdgeGrabEnabled && posX + ScreenHandXOffset(-1) <= work.Left + snap && work.Bottom - footY >= height * 0.30) {
                facingDirection = -1;
                posX = work.Left - ScreenHandXOffset(-1);
                AttachEdgeHang(SurfaceKind.ScreenLeft, IntPtr.Zero, Rect.Empty, false);
                return true;
            }

            if (EdgeGrabEnabled && posX + ScreenHandXOffset(1) >= work.Right - snap && work.Bottom - footY >= height * 0.30) {
                facingDirection = 1;
                posX = work.Right - ScreenHandXOffset(1);
                AttachEdgeHang(SurfaceKind.ScreenRight, IntPtr.Zero, Rect.Empty, false);
                return true;
            }

            IList<SurfaceSpan> spans = tracker.QueryVisibleSurfaces(toDip, work, width, height, true);
            for (int i = 0; i < spans.Count; i++) {
                SurfaceSpan s = spans[i];
                if (s.Kind == SurfaceKind.WindowTop &&
                    centerX >= s.SpanStart - 10.0 && centerX <= s.SpanEnd + 10.0 &&
                    Math.Abs(footY - s.EdgeCoord) <= snap * 1.4) {
                    LandOnWindowTop(s, false);
                    justLanded = true;
                    return true;
                }
            }

            if (EdgeGrabEnabled) {
                for (int i = 0; i < spans.Count; i++) {
                    SurfaceSpan s = spans[i];
                    if (s.Kind != SurfaceKind.WindowLeft && s.Kind != SurfaceKind.WindowRight) continue;
                    int dir = s.Kind == SurfaceKind.WindowLeft ? 1 : -1;
                    double handX = posX + HandXOffset(dir);
                    double contactY = posY + height * EdgeContactYRatio;
                    if (contactY >= s.SpanStart && contactY <= s.SpanEnd && Math.Abs(handX - s.EdgeCoord) <= snap) {
                        facingDirection = dir;
                        posX = s.EdgeCoord - HandXOffset(dir);
                        AttachEdgeHang(s.Kind, s.WindowHandle, s.WindowBoundsDip, false);
                        return true;
                    }
                }
            }

            if (footY >= work.Bottom - snap) {
                posX = Clamp(posX, work.Left, work.Right - width);
                posY = work.Bottom - FootYOffset;
                vx = 0.0;
                vy = 0.0;
                state = PetPhysicsState.Grounded;
                attachedSurface = SurfaceKind.ScreenBottom;
                attachedWindow = IntPtr.Zero;
                attachedWindowBounds = Rect.Empty;
                justLanded = true;
                return true;
            }

            return false;
        }

        void LandOnWindowTop(SurfaceSpan span, bool sit) {
            attachedSurface = SurfaceKind.WindowTop;
            attachedWindow = span.WindowHandle;
            attachedWindowBounds = span.WindowBoundsDip;
            attachedSpanStart = span.SpanStart;
            attachedSpanEnd = span.SpanEnd;
            tracker.ResetOcclusionCheck();
            posX = Clamp(posX, span.SpanStart - width * 0.5, span.SpanEnd - width * 0.5);
            posY = span.EdgeCoord - (sit ? HipYOffset : FootYOffset);
            vx = 0.0;
            vy = 0.0;
            state = sit ? PetPhysicsState.DangleSit : PetPhysicsState.Grounded;
            forceGravityUntilLand = false;
            if (dizzyPending) {
                if (DizzyEnabled) dizzyTimer = config.DizzyDurationSec;
                dizzyPending = false;
            }
        }

        void TriggerSupportLossFall() {
            attachedWindow = IntPtr.Zero;
            attachedWindowBounds = Rect.Empty;
            attachedSurface = SurfaceKind.None;
            state = PetPhysicsState.Airborne;
            vaultSubPhase = VaultSubPhase.None;
            vaultWalkPhase = 0.0;
            forceGravityUntilLand = true;
            vx *= 0.2;
            vy = Math.Max(vy, 35.0);
        }

        void ComputeReleaseVelocity(out double outVx, out double outVy) {
            outVx = 0.0;
            outVy = 0.0;
            if (dragSamples.Count < 2) return;
            DragSample newest = dragSamples[dragSamples.Count - 1];
            // 松手前已经停顿超过 120ms 视为轻放，清零惯性。
            if (newest.Age > 0.09 || (dragMoveClock.IsRunning && dragMoveClock.Elapsed.TotalSeconds > 0.12)) return;
            DragSample oldest = dragSamples[0];
            double span = oldest.Age - newest.Age;
            if (span < 0.008) return;
            outVx = (newest.X - oldest.X) / span;
            outVy = (newest.Y - oldest.Y) / span;
        }

        static bool FindLandingWindowTop(IList<SurfaceSpan> spans, double centerX, double prevFootY, double nextFootY, out SurfaceSpan best) {
            best = new SurfaceSpan();
            bool found = false;
            for (int i = 0; i < spans.Count; i++) {
                SurfaceSpan s = spans[i];
                if (s.Kind != SurfaceKind.WindowTop) continue;
                if (centerX < s.SpanStart - 6.0 || centerX > s.SpanEnd + 6.0) continue;
                if (s.EdgeCoord >= prevFootY - 6.0 && s.EdgeCoord <= nextFootY + 4.0) {
                    if (!found || s.EdgeCoord < best.EdgeCoord) {
                        best = s;
                        found = true;
                    }
                }
            }
            return found;
        }

        SurfaceSpan PickWeightedSurface(List<SurfaceSpan> candidates, Random rng) {
            // 优先选前景 Z 序靠前且距离适中的窗口。
            int limit = Math.Min(candidates.Count, 4);
            return candidates[rng.Next(limit)];
        }

        PetPhysicsPose ResolveSuggestedPose(bool justLanded) {
            if (justLanded) return dizzyTimer > 0.0 ? PetPhysicsPose.Dizzy : PetPhysicsPose.Land;
            if (panicTimer > 0.0 && (state == PetPhysicsState.Dragging || state == PetPhysicsState.Airborne)) {
                return PetPhysicsPose.ShakePanic;
            }
            if (dizzyTimer > 0.0 && (state == PetPhysicsState.Grounded || state == PetPhysicsState.DangleSit || state == PetPhysicsState.FreeFloat)) {
                return PetPhysicsPose.Dizzy;
            }
            switch (state) {
                case PetPhysicsState.Dragging: return PetPhysicsPose.Drag;
                case PetPhysicsState.DangleSit: return PetPhysicsPose.DangleSit;
                case PetPhysicsState.Airborne: return vy < -60.0 ? PetPhysicsPose.JumpUp : PetPhysicsPose.Fall;
                case PetPhysicsState.JumpingToSurface: return PetPhysicsPose.JumpUp;
                case PetPhysicsState.EdgeHang:
                    return attachedSurface == SurfaceKind.ScreenTop ? PetPhysicsPose.TopHang : PetPhysicsPose.EdgeGrab;
                case PetPhysicsState.EdgeSlide: return PetPhysicsPose.EdgeGrab;
                case PetPhysicsState.Climbing: return PetPhysicsPose.Climb;
                case PetPhysicsState.Vaulting: return PetPhysicsPose.Vault;
                default: return PetPhysicsPose.Idle;
            }
        }

        PhysicsStepResult BuildResult(bool forcePosChanged, bool justLanded, bool hardImpact, bool supportLost, bool targetReached) {
            bool moved = forcePosChanged || double.IsNaN(lastReportedX) ||
                Math.Abs(posX - lastReportedX) >= PositionEpsilon ||
                Math.Abs(posY - lastReportedY) >= PositionEpsilon;
            if (moved) {
                lastReportedX = posX;
                lastReportedY = posY;
            }
            return new PhysicsStepResult {
                Left = posX,
                Top = posY,
                PositionChanged = moved,
                State = state,
                AttachedSurface = attachedSurface,
                AttachedWindow = attachedWindow,
                FacingDirection = facingDirection,
                FlipHorizontal = facingDirection < 0,
                SuggestedPose = ResolveSuggestedPose(justLanded),
                JustLanded = justLanded,
                HardImpact = hardImpact,
                SupportLost = supportLost,
                TargetReached = targetReached,
                NeedsTick = NeedsTick
            };
        }

        Point CenterPoint() {
            return new Point(posX + width * 0.5, posY + height * 0.5);
        }

        static double Clamp(double value, double min, double max) {
            if (value < min) return min;
            if (value > max) return max;
            return value;
        }

        static double SmoothStep(double t) {
            double c = Clamp(t, 0.0, 1.0);
            return c * c * (3.0 - 2.0 * c);
        }

        // 单次发力半周期归一化上升曲线（与 ledge_frames.climb_half_lift 严格一致：前 22% 短蓄力）。
        static double ClimbHalfLift(double s) {
            double surge = SmoothStep((s - 0.22) / 0.64);
            return 0.05 * s + 0.95 * surge;
        }

        static double ClimbCycleProgress(double phase) {
            double whole = Math.Floor(phase);
            double frac = phase - whole;
            if (frac < 0.5) return whole + 0.5 * ClimbHalfLift(frac * 2.0);
            return whole + 0.5 + 0.5 * ClimbHalfLift((frac - 0.5) * 2.0);
        }
    }
}
