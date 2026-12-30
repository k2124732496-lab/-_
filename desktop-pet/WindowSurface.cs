// 桌面普通窗口外沿与屏幕工作区查询器（纯几何与样式过滤，不读取窗口标题或内容）。
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Media;

namespace Xiaosiyou {
    enum SurfaceKind {
        None,
        ScreenBottom,
        ScreenTop,
        ScreenLeft,
        ScreenRight,
        WindowTop,
        WindowLeft,
        WindowRight
    }

    struct SurfaceSpan {
        public SurfaceKind Kind;
        public IntPtr WindowHandle;
        public Rect WindowBoundsDip;
        public double EdgeCoord;
        public double SpanStart;
        public double SpanEnd;
        public int ZOrder;
    }

    struct SupportTrackResult {
        public bool IsSupported;
        public bool LostByMinimizeOrClose;
        public bool LostByOcclusion;
        public double DeltaX;
        public double DeltaY;
        public double SpanStart;
        public double SpanEnd;
    }

    class WindowSurfaceTracker {
        const int GWL_STYLE = -16;
        const int GWL_EXSTYLE = -20;
        const int DWMWA_EXTENDED_FRAME_BOUNDS = 9;
        const int DWMWA_CLOAKED = 14;
        const uint GW_HWNDPREV = 3;

        const uint WS_CHILD = 0x40000000;
        const uint WS_DISABLED = 0x08000000;
        const uint WS_EX_TOOLWINDOW = 0x00000080;
        const uint WS_EX_TRANSPARENT = 0x00000020;
        const uint WS_EX_NOACTIVATE = 0x08000000;

        [StructLayout(LayoutKind.Sequential)]
        struct NativeRect {
            public int Left;
            public int Top;
            public int Right;
            public int Bottom;
        }

        struct Segment {
            public double Start;
            public double End;
            public Segment(double start, double end) { Start = start; End = end; }
        }

        delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);

        [DllImport("user32.dll")]
        static extern bool EnumWindows(EnumWindowsProc lpEnumFunc, IntPtr lParam);

        [DllImport("user32.dll")]
        static extern bool IsWindow(IntPtr hWnd);

        [DllImport("user32.dll")]
        static extern bool IsWindowVisible(IntPtr hWnd);

        [DllImport("user32.dll")]
        static extern bool IsIconic(IntPtr hWnd);

        [DllImport("user32.dll")]
        static extern bool IsZoomed(IntPtr hWnd);

        [DllImport("user32.dll")]
        static extern int GetWindowLong(IntPtr hWnd, int nIndex);

        [DllImport("user32.dll")]
        static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);

        [DllImport("user32.dll")]
        static extern IntPtr GetShellWindow();

        [DllImport("user32.dll")]
        static extern IntPtr GetDesktopWindow();

        [DllImport("user32.dll")]
        static extern IntPtr GetForegroundWindow();

        [DllImport("user32.dll")]
        static extern IntPtr GetWindow(IntPtr hWnd, uint uCmd);

        [DllImport("user32.dll")]
        static extern bool GetWindowRect(IntPtr hWnd, out NativeRect lpRect);

        [DllImport("dwmapi.dll")]
        static extern int DwmGetWindowAttribute(IntPtr hwnd, int dwAttribute, out int pvAttribute, int cbAttribute);

        [DllImport("dwmapi.dll")]
        static extern int DwmGetWindowAttribute(IntPtr hwnd, int dwAttribute, out NativeRect pvAttribute, int cbAttribute);

        readonly uint selfPid;
        readonly HashSet<IntPtr> excludedHandles = new HashSet<IntPtr>();
        readonly Stopwatch enumClock = new Stopwatch();
        readonly Stopwatch occlusionClock = new Stopwatch();
        readonly List<SurfaceSpan> cachedSpans = new List<SurfaceSpan>();

        IntPtr lastForeground = IntPtr.Zero;
        Rect lastQueryWorkArea;
        double lastQueryPetWidth;
        double lastQueryPetHeight;
        int fullEnumCount;

        // 可调参数：标题栏避让、窗口最小尺寸与枚举节流间隔。
        public double TitleBarLeftAvoidDip { get; set; }
        public double TitleBarRightAvoidDip { get; set; }
        public double MinWindowWidthDip { get; set; }
        public double MinWindowHeightDip { get; set; }
        public double MinTopSpanDip { get; set; }
        public double MinSideSpanDip { get; set; }
        public int MinEnumIntervalMs { get; set; }
        public int OcclusionCheckIntervalMs { get; set; }

        public int FullEnumCount {
            get { return fullEnumCount; }
        }

        public WindowSurfaceTracker() {
            selfPid = (uint)Process.GetCurrentProcess().Id;
            TitleBarLeftAvoidDip = 38.0;
            TitleBarRightAvoidDip = 156.0;
            MinWindowWidthDip = 180.0;
            MinWindowHeightDip = 120.0;
            MinTopSpanDip = 44.0;
            MinSideSpanDip = 64.0;
            MinEnumIntervalMs = 200;
            OcclusionCheckIntervalMs = 180;
        }

        public void ExcludeWindow(IntPtr hwnd) {
            if (hwnd != IntPtr.Zero) excludedHandles.Add(hwnd);
        }

        public void InvalidateCache() {
            enumClock.Reset();
            cachedSpans.Clear();
        }

        public void ResetOcclusionCheck() {
            occlusionClock.Reset();
        }

        public static Matrix SafeToDip(Matrix toDip) {
            if (toDip.M11 <= 0.01 || toDip.M22 <= 0.01) return Matrix.Identity;
            return toDip;
        }

        public static Matrix InvertToDevice(Matrix toDip) {
            Matrix safe = SafeToDip(toDip);
            if (safe.IsIdentity) return Matrix.Identity;
            Matrix inv = safe;
            inv.Invert();
            return inv;
        }

        // 获取指定 DIP 坐标点所在屏幕的工作区（已自动排除任务栏）。
        public Rect GetWorkAreaDip(Point pointDip, Matrix toDip) {
            Matrix safeDip = SafeToDip(toDip);
            Matrix toDev = InvertToDevice(safeDip);
            System.Windows.Forms.Screen screen = null;
            try {
                Point devPt = toDev.Transform(pointDip);
                screen = System.Windows.Forms.Screen.FromPoint(
                    new System.Drawing.Point((int)Math.Round(devPt.X), (int)Math.Round(devPt.Y)));
            } catch (Exception) { }
            if (screen == null) return SystemParameters.WorkArea;
            var area = screen.WorkingArea;
            Point min = safeDip.Transform(new Point(area.Left, area.Top));
            Point max = safeDip.Transform(new Point(area.Right, area.Bottom));
            return new Rect(min, max);
        }

        // 兼容三参数调用：按默认桌宠体型（100x108.33 DIP）枚举可见窗口外沿。
        public IList<SurfaceSpan> QueryVisibleSurfaces(Matrix toDip, Rect workAreaDip, bool forceRefresh) {
            return QueryVisibleSurfaces(toDip, workAreaDip, 100.0, 108.33, forceRefresh);
        }

        // 按 Z 序枚举当前工作区可见且未被上层遮挡的普通窗口外沿（带节流缓存）。
        public IList<SurfaceSpan> QueryVisibleSurfaces(Matrix toDip, Rect workAreaDip, double petWidth, double petHeight, bool forceRefresh) {
            Matrix safeDip = SafeToDip(toDip);
            if (!forceRefresh && enumClock.IsRunning &&
                enumClock.ElapsedMilliseconds < MinEnumIntervalMs &&
                RectsClose(lastQueryWorkArea, workAreaDip) &&
                Math.Abs(lastQueryPetWidth - petWidth) < 1.0 &&
                Math.Abs(lastQueryPetHeight - petHeight) < 1.0) {
                return cachedSpans;
            }

            cachedSpans.Clear();
            lastQueryWorkArea = workAreaDip;
            lastQueryPetWidth = petWidth;
            lastQueryPetHeight = petHeight;
            fullEnumCount++;

            IntPtr shellWnd = GetShellWindow();
            IntPtr desktopWnd = GetDesktopWindow();
            var occluders = new List<Rect>();
            int zOrder = 0;

            double minHeadroom = Math.Max(32.0, petHeight * 0.45);
            double minSideClearance = Math.Max(36.0, petWidth * 0.55);

            EnumWindows(delegate(IntPtr hwnd, IntPtr lParam) {
                if (hwnd == IntPtr.Zero || hwnd == shellWnd || hwnd == desktopWnd) return true;
                if (excludedHandles.Contains(hwnd)) return true;

                uint pid;
                GetWindowThreadProcessId(hwnd, out pid);
                if (pid == selfPid) return true;
                if (!IsWindowVisible(hwnd) || IsIconic(hwnd) || IsCloaked(hwnd)) return true;

                uint style = unchecked((uint)GetWindowLong(hwnd, GWL_STYLE));
                uint exStyle = unchecked((uint)GetWindowLong(hwnd, GWL_EXSTYLE));
                if ((style & WS_CHILD) != 0 || (style & WS_DISABLED) != 0) return true;
                if ((exStyle & WS_EX_TRANSPARENT) != 0) return true;

                Rect winRect;
                if (!TryGetWindowRectDip(hwnd, safeDip, out winRect)) return true;
                if (winRect.Width < 40.0 || winRect.Height < 40.0) return true;

                Rect clipped = Rect.Intersect(winRect, workAreaDip);
                if (clipped.IsEmpty || clipped.Width < 24.0 || clipped.Height < 24.0) return true;

                bool isToolOrNoAct = (exStyle & WS_EX_TOOLWINDOW) != 0 || (exStyle & WS_EX_NOACTIVATE) != 0;
                bool isMaxOrFull = IsZoomed(hwnd) ||
                    (clipped.Width >= workAreaDip.Width * 0.94 && clipped.Height >= workAreaDip.Height * 0.94);

                // 普通窗口才作为落脚/攀爬目标；最大化与全屏窗口只参与遮挡裁剪。
                if (!isToolOrNoAct && !isMaxOrFull &&
                    winRect.Width >= MinWindowWidthDip && winRect.Height >= MinWindowHeightDip) {
                    // 顶边：避开左上图标与右上标题栏控制按钮，并要求顶部有站立/坐姿空间。
                    if (winRect.Top >= workAreaDip.Top + minHeadroom &&
                        winRect.Top <= workAreaDip.Bottom - 20.0) {
                        double safeLeft, safeRight;
                        if (ComputeSafeTopSpan(winRect, workAreaDip, out safeLeft, out safeRight)) {
                            var segs = SubtractHorizontalOccluders(safeLeft, safeRight, winRect.Top, occluders);
                            for (int i = 0; i < segs.Count; i++) {
                                if (segs[i].End - segs[i].Start >= MinTopSpanDip) {
                                    cachedSpans.Add(new SurfaceSpan {
                                        Kind = SurfaceKind.WindowTop,
                                        WindowHandle = hwnd,
                                        WindowBoundsDip = winRect,
                                        EdgeCoord = winRect.Top,
                                        SpanStart = segs[i].Start,
                                        SpanEnd = segs[i].End,
                                        ZOrder = zOrder
                                    });
                                }
                            }
                        }
                    }

                    // 左侧外沿：窗外有足够攀爬空间且未被遮挡。
                    if (winRect.Left >= workAreaDip.Left + minSideClearance &&
                        winRect.Left <= workAreaDip.Right - 20.0) {
                        double vStart = Math.Max(workAreaDip.Top + 12.0, winRect.Top + 12.0);
                        double vEnd = Math.Min(workAreaDip.Bottom - 12.0, winRect.Bottom - 12.0);
                        if (vEnd - vStart >= MinSideSpanDip) {
                            var segs = SubtractVerticalOccluders(vStart, vEnd, winRect.Left, occluders);
                            for (int i = 0; i < segs.Count; i++) {
                                if (segs[i].End - segs[i].Start >= MinSideSpanDip) {
                                    cachedSpans.Add(new SurfaceSpan {
                                        Kind = SurfaceKind.WindowLeft,
                                        WindowHandle = hwnd,
                                        WindowBoundsDip = winRect,
                                        EdgeCoord = winRect.Left,
                                        SpanStart = segs[i].Start,
                                        SpanEnd = segs[i].End,
                                        ZOrder = zOrder
                                    });
                                }
                            }
                        }
                    }

                    // 右侧外沿：窗外有足够攀爬空间且未被遮挡。
                    if (winRect.Right <= workAreaDip.Right - minSideClearance &&
                        winRect.Right >= workAreaDip.Left + 20.0) {
                        double vStart = Math.Max(workAreaDip.Top + 12.0, winRect.Top + 12.0);
                        double vEnd = Math.Min(workAreaDip.Bottom - 12.0, winRect.Bottom - 12.0);
                        if (vEnd - vStart >= MinSideSpanDip) {
                            var segs = SubtractVerticalOccluders(vStart, vEnd, winRect.Right, occluders);
                            for (int i = 0; i < segs.Count; i++) {
                                if (segs[i].End - segs[i].Start >= MinSideSpanDip) {
                                    cachedSpans.Add(new SurfaceSpan {
                                        Kind = SurfaceKind.WindowRight,
                                        WindowHandle = hwnd,
                                        WindowBoundsDip = winRect,
                                        EdgeCoord = winRect.Right,
                                        SpanStart = segs[i].Start,
                                        SpanEnd = segs[i].End,
                                        ZOrder = zOrder
                                    });
                                }
                            }
                        }
                    }
                }

                // 不透明普通窗口与最大化窗口均计入上层遮挡；完整遮住工作区后提前结束枚举。
                bool countsAsOccluder = isMaxOrFull || !((exStyle & WS_EX_TOOLWINDOW) != 0 && (exStyle & WS_EX_NOACTIVATE) != 0);
                if (countsAsOccluder) {
                    occluders.Add(clipped);
                    if (clipped.Left <= workAreaDip.Left + 8.0 &&
                        clipped.Right >= workAreaDip.Right - 8.0 &&
                        clipped.Top <= workAreaDip.Top + 8.0 &&
                        clipped.Bottom >= workAreaDip.Bottom - 8.0) {
                        return false;
                    }
                }

                zOrder++;
                return true;
            }, IntPtr.Zero);

            enumClock.Restart();
            return cachedSpans;
        }

        // O(1) 跟踪已附着窗口的位移/缩放/最小化/关闭，仅节流或前台切换时向上查 Z 序遮挡。
        public SupportTrackResult TrackAttachedWindow(
            IntPtr hwnd,
            SurfaceKind surface,
            double contactX,
            double contactY,
            Rect prevBoundsDip,
            Matrix toDip,
            Rect workAreaDip,
            out Rect currentBoundsDip) {
            var res = new SupportTrackResult();
            currentBoundsDip = prevBoundsDip;

            if (hwnd == IntPtr.Zero || !IsWindow(hwnd) || !IsWindowVisible(hwnd) || IsIconic(hwnd) || IsCloaked(hwnd)) {
                res.LostByMinimizeOrClose = true;
                return res;
            }

            Matrix safeDip = SafeToDip(toDip);
            if (!TryGetWindowRectDip(hwnd, safeDip, out currentBoundsDip)) {
                res.LostByMinimizeOrClose = true;
                return res;
            }

            Rect clipped = Rect.Intersect(currentBoundsDip, workAreaDip);
            bool isMaxOrFull = IsZoomed(hwnd) ||
                (!clipped.IsEmpty && clipped.Width >= workAreaDip.Width * 0.94 && clipped.Height >= workAreaDip.Height * 0.94);
            if (isMaxOrFull || clipped.IsEmpty || currentBoundsDip.Width < MinWindowWidthDip * 0.7) {
                res.LostByMinimizeOrClose = true;
                return res;
            }

            res.DeltaX = currentBoundsDip.Left - prevBoundsDip.Left;
            res.DeltaY = currentBoundsDip.Top - prevBoundsDip.Top;

            double spanStart, spanEnd;
            if (surface == SurfaceKind.WindowTop) {
                if (!ComputeSafeTopSpan(currentBoundsDip, workAreaDip, out spanStart, out spanEnd)) {
                    res.LostByMinimizeOrClose = true;
                    return res;
                }
            } else {
                spanStart = Math.Max(workAreaDip.Top + 8.0, currentBoundsDip.Top + 8.0);
                spanEnd = Math.Min(workAreaDip.Bottom - 8.0, currentBoundsDip.Bottom - 8.0);
                if (spanEnd - spanStart < MinSideSpanDip * 0.5) {
                    res.LostByMinimizeOrClose = true;
                    return res;
                }
            }

            res.SpanStart = spanStart;
            res.SpanEnd = spanEnd;

            // 前台窗口变化或间隔到达时，只向上遍历高于当前窗口的 Z 序句柄检测遮挡。
            IntPtr fg = GetForegroundWindow();
            bool shouldCheckOcc = fg != lastForeground || !occlusionClock.IsRunning ||
                occlusionClock.ElapsedMilliseconds >= OcclusionCheckIntervalMs;
            if (shouldCheckOcc) {
                lastForeground = fg;
                occlusionClock.Restart();
                double probeX = contactX + res.DeltaX;
                double probeY = contactY + res.DeltaY;
                if (IsPointOccludedAbove(hwnd, surface, probeX, probeY, safeDip, workAreaDip)) {
                    res.LostByOcclusion = true;
                    return res;
                }
            }

            res.IsSupported = true;
            return res;
        }

        // 查询指定窗口此刻的顶部安全区（用于翻上窗沿或落点二次确认）。
        public bool TryGetWindowSafeTop(IntPtr hwnd, Matrix toDip, Rect workAreaDip, out Rect boundsDip, out double safeLeft, out double safeRight) {
            boundsDip = Rect.Empty;
            safeLeft = 0.0;
            safeRight = 0.0;
            if (hwnd == IntPtr.Zero || !IsWindow(hwnd) || !IsWindowVisible(hwnd) || IsIconic(hwnd) || IsCloaked(hwnd) || IsZoomed(hwnd)) {
                return false;
            }
            Matrix safeDip = SafeToDip(toDip);
            if (!TryGetWindowRectDip(hwnd, safeDip, out boundsDip)) return false;
            return ComputeSafeTopSpan(boundsDip, workAreaDip, out safeLeft, out safeRight);
        }

        bool IsPointOccludedAbove(IntPtr targetHwnd, SurfaceKind surface, double probeX, double probeY, Matrix safeDip, Rect workAreaDip) {
            IntPtr shellWnd = GetShellWindow();
            IntPtr desktopWnd = GetDesktopWindow();
            IntPtr cur = GetWindow(targetHwnd, GW_HWNDPREV);
            int guard = 0;

            while (cur != IntPtr.Zero && guard++ < 128) {
                if (cur != shellWnd && cur != desktopWnd && !excludedHandles.Contains(cur)) {
                    uint pid;
                    GetWindowThreadProcessId(cur, out pid);
                    if (pid != selfPid && IsWindowVisible(cur) && !IsIconic(cur) && !IsCloaked(cur)) {
                        uint style = unchecked((uint)GetWindowLong(cur, GWL_STYLE));
                        uint exStyle = unchecked((uint)GetWindowLong(cur, GWL_EXSTYLE));
                        bool ignore = (style & WS_CHILD) != 0 || (style & WS_DISABLED) != 0 ||
                            (exStyle & WS_EX_TRANSPARENT) != 0 ||
                            ((exStyle & WS_EX_TOOLWINDOW) != 0 && (exStyle & WS_EX_NOACTIVATE) != 0);
                        if (!ignore) {
                            Rect occ;
                            if (TryGetWindowRectDip(cur, safeDip, out occ) && occ.Width >= 40.0 && occ.Height >= 40.0) {
                                Rect clipped = Rect.Intersect(occ, workAreaDip);
                                if (!clipped.IsEmpty) {
                                    if (surface == SurfaceKind.WindowTop) {
                                        if (probeX >= clipped.Left - 4.0 && probeX <= clipped.Right + 4.0 &&
                                            probeY >= clipped.Top - 6.0 && probeY <= clipped.Bottom + 6.0) {
                                            return true;
                                        }
                                    } else {
                                        if (probeX >= clipped.Left - 8.0 && probeX <= clipped.Right + 8.0 &&
                                            probeY >= clipped.Top - 4.0 && probeY <= clipped.Bottom + 4.0) {
                                            return true;
                                        }
                                    }
                                }
                            }
                        }
                    }
                }
                cur = GetWindow(cur, GW_HWNDPREV);
            }
            return false;
        }

        bool ComputeSafeTopSpan(Rect winRect, Rect workAreaDip, out double safeLeft, out double safeRight) {
            double rightAvoid = Math.Min(TitleBarRightAvoidDip, winRect.Width * 0.45);
            double leftAvoid = Math.Min(TitleBarLeftAvoidDip, winRect.Width * 0.18);
            safeLeft = Math.Max(workAreaDip.Left + 8.0, winRect.Left + leftAvoid);
            safeRight = Math.Min(workAreaDip.Right - 8.0, winRect.Right - rightAvoid);
            return safeRight - safeLeft >= MinTopSpanDip;
        }

        static List<Segment> SubtractHorizontalOccluders(double start, double end, double edgeY, List<Rect> occluders) {
            var segs = new List<Segment>();
            segs.Add(new Segment(start, end));
            for (int i = 0; i < occluders.Count && segs.Count > 0; i++) {
                Rect occ = occluders[i];
                if (occ.Top <= edgeY + 6.0 && occ.Bottom >= edgeY - 6.0) {
                    SubtractInterval(segs, occ.Left - 2.0, occ.Right + 2.0);
                }
            }
            return segs;
        }

        static List<Segment> SubtractVerticalOccluders(double start, double end, double edgeX, List<Rect> occluders) {
            var segs = new List<Segment>();
            segs.Add(new Segment(start, end));
            for (int i = 0; i < occluders.Count && segs.Count > 0; i++) {
                Rect occ = occluders[i];
                if (occ.Left <= edgeX + 6.0 && occ.Right >= edgeX - 6.0) {
                    SubtractInterval(segs, occ.Top - 2.0, occ.Bottom + 2.0);
                }
            }
            return segs;
        }

        static void SubtractInterval(List<Segment> segs, double cutStart, double cutEnd) {
            for (int i = segs.Count - 1; i >= 0; i--) {
                Segment s = segs[i];
                if (cutEnd <= s.Start || cutStart >= s.End) continue;
                segs.RemoveAt(i);
                if (cutStart > s.Start) segs.Insert(i, new Segment(s.Start, cutStart));
                if (cutEnd < s.End) segs.Add(new Segment(cutEnd, s.End));
            }
        }

        static bool IsCloaked(IntPtr hwnd) {
            try {
                int cloaked;
                int hr = DwmGetWindowAttribute(hwnd, DWMWA_CLOAKED, out cloaked, Marshal.SizeOf(typeof(int)));
                return hr == 0 && cloaked != 0;
            } catch (Exception) {
                return false;
            }
        }

        static bool TryGetWindowRectDip(IntPtr hwnd, Matrix safeDip, out Rect rectDip) {
            NativeRect nr;
            bool ok = false;
            try {
                int hr = DwmGetWindowAttribute(hwnd, DWMWA_EXTENDED_FRAME_BOUNDS, out nr, Marshal.SizeOf(typeof(NativeRect)));
                ok = hr == 0 && nr.Right > nr.Left && nr.Bottom > nr.Top;
            } catch (Exception) {
                nr = new NativeRect();
            }
            if (!ok) {
                if (!GetWindowRect(hwnd, out nr) || nr.Right <= nr.Left || nr.Bottom <= nr.Top) {
                    rectDip = Rect.Empty;
                    return false;
                }
            }
            Point tl = safeDip.Transform(new Point(nr.Left, nr.Top));
            Point br = safeDip.Transform(new Point(nr.Right, nr.Bottom));
            rectDip = new Rect(tl, br);
            return rectDip.Width > 0.0 && rectDip.Height > 0.0;
        }

        static bool RectsClose(Rect a, Rect b) {
            if (a.IsEmpty || b.IsEmpty) return false;
            return Math.Abs(a.Left - b.Left) < 1.0 && Math.Abs(a.Top - b.Top) < 1.0 &&
                Math.Abs(a.Width - b.Width) < 1.0 && Math.Abs(a.Height - b.Height) < 1.0;
        }
    }
}
