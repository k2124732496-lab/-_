// 按本轮选定的范围采集专注信息，只有明确的判断才计入统计。
using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace Xiaosiyou {
    class FocusConfig {
        public bool TitleOnly, FullScreen, AllowMinimize;
        public string[] Excluded = new string[0];
        public int Minutes = 25;
        public int ShortBreak = 5, LongBreak = 15;

        public FocusConfig BreakAfter(int round) {
            bool longer = round % 4 == 0;
            return new FocusConfig {
                Minutes = longer ? LongBreak : ShortBreak,
                Goal = longer ? "长休息" : "短休息",
                MinIntervalSec = 0, MaxIntervalSec = 0
            };
        }
        public string Goal = "";
        public int MinIntervalSec = 300;
        public int MaxIntervalSec = 600;
    }

    class FocusVerdict {
        public bool Checked;
        public bool SkippedSelf;
        public bool IsSlacking;
        public IntPtr WindowHandle;
        public string ProcessName = "";
        public string WindowTitle = "";
        public string Comment = "";
        public string Method = "";
    }

    static class FocusGuard {
        [DllImport("user32.dll")]
        static extern IntPtr GetForegroundWindow();

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        static extern int GetWindowText(IntPtr hWnd, StringBuilder text, int count);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        static extern int GetClassName(IntPtr hWnd, StringBuilder text, int count);

        [DllImport("user32.dll")]
        static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint pid);

        [DllImport("user32.dll")]
        static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);

        const int SW_MINIMIZE = 6;

        public static bool HasEndpoint(Endpoint ep) {
            return ep != null
                && !String.IsNullOrEmpty(ep.ProtectedKey)
                && !String.IsNullOrWhiteSpace(ep.Model)
                && !String.IsNullOrWhiteSpace(ep.BaseUrl);
        }

        public static bool MinimizeWindow(IntPtr hwnd) {
            if (hwnd == IntPtr.Zero || hwnd != GetForegroundWindow()) return false;
            try {
                uint pid;
                GetWindowThreadProcessId(hwnd, out pid);
                if (pid == 0 || pid == (uint)Process.GetCurrentProcess().Id) return false;
                string cls = ReadClassName(hwnd);
                if (cls == "Progman" || cls == "WorkerW" || cls == "Shell_TrayWnd") return false;
                return ShowWindow(hwnd, SW_MINIMIZE);
            } catch (Exception) {
                return false;
            }
        }

        static string ReadWindowText(IntPtr hwnd) {
            var sb = new StringBuilder(512);
            try {
                if (GetWindowText(hwnd, sb, sb.Capacity) > 0) return sb.ToString().Trim();
            } catch (Exception) { }
            return "";
        }

        static string ReadClassName(IntPtr hwnd) {
            var sb = new StringBuilder(256);
            try {
                if (GetClassName(hwnd, sb, sb.Capacity) > 0) return sb.ToString().Trim();
            } catch (Exception) { }
            return "";
        }

        static string ReadProcessName(uint pid) {
            if (pid == 0) return "";
            try {
                using (var proc = Process.GetProcessById((int)pid)) {
                    return proc.ProcessName ?? "";
                }
            } catch (Exception) {
                return "";
            }
        }

        static byte[] CaptureActiveMonitorPng(IntPtr fgHwnd) {
            var screen = fgHwnd != IntPtr.Zero
                ? System.Windows.Forms.Screen.FromHandle(fgHwnd)
                : System.Windows.Forms.Screen.PrimaryScreen;
            Rectangle bounds = screen.Bounds;
            if (bounds.Width <= 0 || bounds.Height <= 0) return null;

            using (var raw = new Bitmap(bounds.Width, bounds.Height, PixelFormat.Format32bppArgb)) {
                using (var g = Graphics.FromImage(raw)) {
                    g.CopyFromScreen(bounds.Left, bounds.Top, 0, 0, bounds.Size, CopyPixelOperation.SourceCopy);
                }
                int maxSide = Math.Max(bounds.Width, bounds.Height);
                double scale = maxSide > 1024 ? 1024.0 / maxSide : 1.0;
                int dstW = Math.Max(1, (int)Math.Round(bounds.Width * scale));
                int dstH = Math.Max(1, (int)Math.Round(bounds.Height * scale));

                using (var scaled = scale < 0.999 ? new Bitmap(dstW, dstH, PixelFormat.Format32bppArgb) : null) {
                    Bitmap target = raw;
                    if (scaled != null) {
                        using (var gs = Graphics.FromImage(scaled)) {
                            gs.InterpolationMode = InterpolationMode.HighQualityBicubic;
                            gs.PixelOffsetMode = PixelOffsetMode.HighQuality;
                            gs.DrawImage(raw, 0, 0, dstW, dstH);
                        }
                        target = scaled;
                    }
                    using (var ms = new MemoryStream()) {
                        target.Save(ms, ImageFormat.Png);
                        return ms.ToArray();
                    }
                }
            }
        }

        public static async Task<FocusVerdict> InspectAsync(LocalChat chat, FocusConfig config, CancellationToken token) {
            IntPtr fg = GetForegroundWindow();
            uint pid = 0;
            if (fg != IntPtr.Zero) GetWindowThreadProcessId(fg, out pid);
            string cls = fg != IntPtr.Zero ? ReadClassName(fg) : "";

            int selfPid = Process.GetCurrentProcess().Id;
            if (fg == IntPtr.Zero || pid == (uint)selfPid || cls == "Progman" || cls == "WorkerW" || cls == "Shell_TrayWnd") {
                return new FocusVerdict {
                    Checked = false,
                    SkippedSelf = true,
                    WindowHandle = fg
                };
            }

            string procName = ReadProcessName(pid);
            if (Array.Exists(config.Excluded, name => String.Equals(name, procName, StringComparison.OrdinalIgnoreCase)))
                return new FocusVerdict { SkippedSelf = true };
            string goal = config.Goal;
            string winTitle = ReadWindowText(fg);

            string goalDesc = String.IsNullOrWhiteSpace(goal)
                ? "未填写具体任务（请按常规判断：编程/IDE/文档/论文/笔记/办公/学习课程/搜索技术资料视为专注；娱乐短视频、直播、游戏、购物、社交闲聊、无关八卦视为摸鱼）。"
                : "本轮专注目标：「" + goal.Trim() + "」（查与该目标相关的资料、文档或课程教程视为专注，其余娱乐/聊天/无关网页视为摸鱼）。";

            string sysPrompt = "你是桌面宠物“小丝侑”（高中生感、略傲娇但认真负责的监督员）。"
                + "现在是用户的专注番茄钟期间，请你根据截图或前台窗口信息判断用户是在认真专注还是在摸鱼。\n"
                + goalDesc + "\n"
                + "请严格只输出两行：\n"
                + "STATUS: FOCUS 或 SLACK\n"
                + "COMMENT: 一句不超过35字的小丝侑口吻评价（如果判定为 SLACK，要具体点出画面或窗口在干嘛，略带督促/吐槽；如果是 FOCUS，轻声夸一句继续加油即可）。";

            string baseInfo = "当前前台程序：" + (String.IsNullOrEmpty(procName) ? "未知" : procName)
                + "\n窗口标题：" + (String.IsNullOrEmpty(winTitle) ? "（无标题）" : winTitle);

            bool vision = config.FullScreen;
            var endpoint = vision ? chat.Settings.Vision : chat.Settings.Text;
            if (HasEndpoint(endpoint)) {
                string method = "title";
                byte[] picture = null;
                if (vision) {
                    picture = await Task.Run(() => CaptureActiveMonitorPng(fg), token);
                    method = "vision";
                } else if (!config.TitleOnly) {
                    var target = new TargetWindow { Handle = fg, ProcessId = pid, Title = winTitle };
                    byte[] window = await Task.Run(() => WindowReader.Capture(target), token);
                    token.ThrowIfCancellationRequested();
                    string text = await WindowReader.Recognize(window);
                    baseInfo += "\n前台窗口文字：\n" + text.Substring(0, Math.Min(1400, text.Length));
                    method = "ocr";
                }
                token.ThrowIfCancellationRequested();
                if (fg != GetForegroundWindow() || winTitle != ReadWindowText(fg))
                    return new FocusVerdict { SkippedSelf = true };
                string reply = await chat.AskRaw(endpoint, sysPrompt, baseInfo, picture, token);
                if (fg != GetForegroundWindow() || winTitle != ReadWindowText(fg))
                    return new FocusVerdict { SkippedSelf = true };
                return BuildVerdict(fg, procName, winTitle, method, reply);
            }

            return new FocusVerdict {
                Checked = false,
                WindowHandle = fg,
                ProcessName = procName,
                WindowTitle = winTitle,
                Method = "none"
            };
        }

        static FocusVerdict Unknown() {
            return new FocusVerdict { Method = "error", Comment = "模型未给出明确判断，本次不计入统计。" };
        }

        internal static FocusVerdict BuildVerdict(IntPtr fg, string procName, string winTitle, string method, string rawReply) {
            bool? slacking = null;
            string comment = "";
            string[] lines = (rawReply ?? "").Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
            foreach (string rawLine in lines) {
                string line = rawLine.Trim();
                if (line.StartsWith("STATUS:", StringComparison.OrdinalIgnoreCase) || line.StartsWith("STATUS：", StringComparison.OrdinalIgnoreCase)) {
                    string val = line.Substring(7).Trim().ToUpperInvariant();
                    if (slacking.HasValue || (val != "SLACK" && val != "FOCUS")) return Unknown();
                    slacking = val == "SLACK";
                } else if (line.StartsWith("COMMENT:", StringComparison.OrdinalIgnoreCase) || line.StartsWith("COMMENT：", StringComparison.OrdinalIgnoreCase)) {
                    comment = line.Substring(8).Trim();
                } else if (String.IsNullOrEmpty(comment)) {
                    comment = line;
                }
            }
            if (!slacking.HasValue) return Unknown();
            if (String.IsNullOrWhiteSpace(comment)) {
                comment = slacking.Value ? "被我抓到啦，快把视线挪回正事上去！" : "很专注嘛，继续保持这个节奏～";
            }
            return new FocusVerdict {
                Checked = true,
                IsSlacking = slacking.Value,
                WindowHandle = fg,
                ProcessName = procName,
                WindowTitle = winTitle,
                Method = method,
                Comment = comment
            };
        }
    }
}
