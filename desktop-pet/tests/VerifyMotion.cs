// 桌宠动作实机验收驱动（C#5 / .NET Framework 4.x WPF）：离线加载实际编译 EXE，校验四套动作资源并实时运行同向慢走到小跑停步场景。
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Web.Script.Serialization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace XiaosiyouVerify {
    static class Program {
        static string characterSdkDir = "";
        const int CellWidth = 192;
        const int CellHeight = 208;
        const double FootYRatio = 198.0 / 208.0;
        const double DangleHipYRatio = 158.0 / 208.0;
        const double EdgeContactYRatio = 108.0 / 208.0;
        const double RightHandXRatio = 168.0 / 192.0;
        const double ClimbCycleSourcePx = 50.0;
        const double RunRequestAtMs = 500.0;
        const double ScenarioTimeoutMs = 15000.0;
        const double JumpCheckTimeoutMs = 5000.0;
        const double ClimbCheckTimeoutMs = 10000.0;
        const double SettleHoldMs = 120.0;
        const int HotkeyToggleChat = 9001;
        const int HotkeyPrefillClip = 9002;

        static readonly string[] BaseRequiredActions = {
            "慢走", "鞠躬", "吃糕点", "微笑", "被吓一跳", "生气", "开心", "挥手告别", "害羞", "打哈欠",
            "坐下", "睡觉", "思考", "拖动", "注视", "落地", "起跳", "专属道具", "小跑", "伸懒腰", "呼吸"
        };

        static readonly string[] Stage6NewActions = {
            "抓边", "攀爬", "翻上窗沿", "垂腿坐", "顶部悬挂", "下落", "甩动慌张", "晕眩",
            "连续摸头", "戳脸", "拨呆毛", "投喂", "靠近探头"
        };

        [DllImport("user32.dll")]
        static extern bool UnregisterHotKey(IntPtr hWnd, int id);

        sealed class GestureMeta {
            public int start { get; set; }
            public int[] frames { get; set; }
            public int[] delays { get; set; }
        }

        sealed class WalkTrackMeta {
            public double[] lead { get; set; }
            public double[] cycle { get; set; }
            public double[] tail { get; set; }
        }

        sealed class ResourceAudit {
            public string Outfit;
            public bool Passed;
            public int CheckedSheets;
            public int PreviewSlotsVerified;
            public int Stage6ActionsVerified;
            public int WalkLeadFrames;
            public int RunLeadFrames;
            public int RunFirstMoveFrame;
            public List<string> Errors;
            public ResourceAudit() {
                Errors = new List<string>();
            }
        }

        sealed class FrameSample {
            public double ElapsedMs;
            public string Action;
            public int Direction;
            public int Frame;
            public bool Flipped;
            public double LeftDip;
            public double DeltaDip;
        }

        sealed class KeyframeCapture {
            public string Label;
            public string Detail;
            public BitmapSource Image;
            public int NonTransparentPixels;
        }

        sealed class ScenarioResult {
            public string Outfit;
            public bool Passed;
            public int WalkDirection;
            public int RunDirection;
            public string RunCommand;
            public double StartLeftDip;
            public double RunRequestMs;
            public double FirstRunActionMs;
            public double RequestToRunActionMs;
            public double FirstRunStrideMs;
            public double RequestToFirstRunStrideMs;
            public double FirstRunCycleMs;
            public double RequestToFirstRunCycleMs;
            public int FirstRunFrame;
            public int FirstRunStrideFrame;
            public double RunToSettledMs;
            public double TotalScenarioMs;
            public int RenderSamples;
            public double AvgFrameIntervalMs;
            public double P95FrameIntervalMs;
            public double MaxFrameIntervalMs;
            public double MaxPoseIntervalMs;
            public double WalkDisplacementDip;
            public double RunDisplacementDip;
            public double TotalDisplacementDip;
            public bool SameDirectionMonotonic;
            public bool SettledNaturally;
            public string SheetFile;
            public List<string> Errors;
            public List<FrameSample> Samples;
            public ScenarioResult() {
                FirstRunActionMs = -1;
                RequestToRunActionMs = -1;
                FirstRunStrideMs = -1;
                RequestToFirstRunStrideMs = -1;
                FirstRunCycleMs = -1;
                RequestToFirstRunCycleMs = -1;
                FirstRunFrame = -1;
                FirstRunStrideFrame = -1;
                RunToSettledMs = -1;
                Errors = new List<string>();
                Samples = new List<FrameSample>();
            }
        }

        sealed class MotionSample {
            public double ElapsedMs, LeftDip, TopDip;
            public string Action, PhysicsState, VaultPhase;
            public int Frame;
            public bool Flipped;
        }

        sealed class MotionCheckResult {
            public string Name, Outfit, FinalAction, FinalPhysicsState;
            public bool Passed;
            public double TotalMs, StartLeftDip, StartTopDip, EndLeftDip, EndTopDip, PeakLiftDip;
            public int RenderSamples, ExtraLandCount, JumpFallCount;
            public List<string> ObservedStates = new List<string>();
            public List<string> ObservedVaultPhases = new List<string>();
            public List<string> Errors = new List<string>();
            public List<MotionSample> Samples = new List<MotionSample>();
        }

        sealed class VerifyReport {
            public string GeneratedAt;
            public string SourceExe;
            public long ExeBytes;
            public bool AllPassed;
            public string FocusInboxSmoke = "not run";
            public string CharacterSdkSmoke = "not run";
            public string SurfaceTrackingSmoke = "not run";
            public List<ResourceAudit> Resources;
            public List<ScenarioResult> Scenarios;
            public List<MotionCheckResult> MotionChecks;
            public VerifyReport() {
                Resources = new List<ResourceAudit>();
                Scenarios = new List<ScenarioResult>();
                MotionChecks = new List<MotionCheckResult>();
            }
        }

        [STAThread]
        static int Main(string[] args) {
            if (args.Length < 2) {
                Console.Error.WriteLine("用法：VerifyMotionRunner.exe <隔离目录EXE路径> <输出目录> [服装列表] [原始EXE路径] [旧版输出目录]");
                return 2;
            }

            string copiedExe = Path.GetFullPath(args[0]);
            string outDir = Path.GetFullPath(args[1]);
            string[] outfits = args.Length >= 3 && !String.IsNullOrWhiteSpace(args[2])
                ? args[2].Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries).Select(s => s.Trim()).ToArray()
                : new[] { "original", "white", "navy", "star" };
            string sourceExe = args.Length >= 4 && !String.IsNullOrWhiteSpace(args[3]) ? args[3] : copiedExe;
            string compareWith = args.Length >= 5 && !String.IsNullOrWhiteSpace(args[4]) ? args[4].Trim() : "";
            characterSdkDir = args.Length >= 6 ? args[5] : "";

            Directory.CreateDirectory(outDir);

            // 离线加载待测 EXE（产品通过 Assembly.GetExecutingAssembly() 读取自身内嵌资源，不修改 Application.ResourceAssembly）。
            Assembly productAsm = Assembly.LoadFrom(copiedExe);
            AppDomain.CurrentDomain.AssemblyResolve += delegate(object sender, ResolveEventArgs e) {
                string reqName = new AssemblyName(e.Name).Name;
                if (String.Equals(reqName, productAsm.GetName().Name, StringComparison.OrdinalIgnoreCase)) return productAsm;
                return null;
            };

            var report = new VerifyReport();
            report.GeneratedAt = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture);
            report.SourceExe = sourceExe;
            report.ExeBytes = new FileInfo(copiedExe).Length;

            // 第一步：直读内嵌清单资源，校验四套动作图集与步态轨道数据。
            Dictionary<string, GestureMeta> gestures;
            Dictionary<string, WalkTrackMeta> tracks;
            if (!LoadManifestJson(productAsm, out gestures, out tracks, report)) {
                WriteOutputs(outDir, report);
                Console.WriteLine(BuildSummaryText(report));
                return 1;
            }

            var auditMap = new Dictionary<string, ResourceAudit>();
            for (int i = 0; i < outfits.Length; i++) {
                ResourceAudit audit = AuditOutfitResources(productAsm, outfits[i], gestures, tracks);
                report.Resources.Add(audit);
                auditMap[outfits[i]] = audit;
            }

            // 第二步：启动真实 WPF 消息循环，无焦点依赖运行每套服装的同向慢走->小跑->自然停稳场景。
            var app = new Application();
            app.ShutdownMode = ShutdownMode.OnExplicitShutdown;

            Type petType = productAsm.GetType("Xiaosiyou.Pet", false);
            if (petType == null) {
                Console.Error.WriteLine("待测程序集中未找到 Xiaosiyou.Pet 类型。");
                report.AllPassed = false;
                WriteOutputs(outDir, report);
                return 1;
            }

            Window pet = null;
            try {
                pet = (Window)Activator.CreateInstance(petType);
                SuppressStartupInterference(pet, petType);

                // 不抢占焦点、不置顶、不占任务栏，但保持真实 WPF 渲染管线运行。
                pet.ShowActivated = false;
                pet.Topmost = false;
                pet.ShowInTaskbar = false;

                Rect initArea = SystemParameters.WorkArea;
                pet.Left = initArea.Left + Math.Max(0, (initArea.Width - pet.Width) * 0.5);
                pet.Top = Math.Max(initArea.Top, initArea.Bottom - pet.Height * FootYRatio);

                bool started = false;
                pet.ContentRendered += delegate {
                    if (started) return;
                    started = true;
                    // 排在 StartGreeting 之后启动，确保首次问候动作不会干扰固定场景。
                    pet.Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(delegate {
                        RunAllScenarios(pet, petType, outfits, auditMap, outDir, report, app);
                    }));
                };

                pet.Show();
                app.Run();
            } catch (Exception ex) {
                Console.Error.WriteLine("实机场景执行异常：" + ex.GetBaseException().Message);
                report.AllPassed = false;
            } finally {
                if (pet != null) {
                    try { pet.Close(); } catch (Exception) { }
                }
            }

            report.AllPassed = report.Resources.Count == outfits.Length
                && report.Scenarios.Count == outfits.Length
                && report.MotionChecks.Count == 3
                && report.Resources.All(r => r.Passed)
                && report.Scenarios.All(s => s.Passed)
                && report.MotionChecks.All(m => m.Passed)
                && !report.FocusInboxSmoke.StartsWith("FAIL", StringComparison.Ordinal)
                && !report.SurfaceTrackingSmoke.StartsWith("FAIL", StringComparison.Ordinal)
                && (String.IsNullOrEmpty(characterSdkDir) || report.CharacterSdkSmoke.StartsWith("PASS", StringComparison.Ordinal));

            WriteOutputs(outDir, report);
            Console.WriteLine(BuildSummaryText(report));
            if (!String.IsNullOrEmpty(compareWith)) {
                CompareWithBaseline(compareWith, outDir, report);
            }
            return report.AllPassed ? 0 : 1;
        }

        // 启动前消除外部干扰：释放托盘图标、解绑首次挥手问候 StartGreeting，并在句柄就绪后立即撤销测试窗口热键。
        static void SuppressStartupInterference(Window pet, Type petType) {
            FieldInfo trayField = petType.GetField("tray", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
            if (trayField != null) {
                object tray = trayField.GetValue(pet);
                if (tray != null) {
                    PropertyInfo vis = tray.GetType().GetProperty("Visible");
                    if (vis != null && vis.CanWrite) vis.SetValue(tray, false, null);
                    MethodInfo disp = tray.GetType().GetMethod("Dispose", Type.EmptyTypes);
                    if (disp != null) disp.Invoke(tray, null);
                    trayField.SetValue(pet, null);
                }
            }

            MethodInfo greeting = petType.GetMethod("StartGreeting", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
            if (greeting != null) {
                try {
                    var handler = (EventHandler)Delegate.CreateDelegate(typeof(EventHandler), pet, greeting);
                    pet.ContentRendered -= handler;
                } catch (Exception) { }
            }

            pet.SourceInitialized += delegate {
                try {
                    IntPtr hwnd = new WindowInteropHelper(pet).Handle;
                    if (hwnd != IntPtr.Zero) {
                        UnregisterHotKey(hwnd, HotkeyToggleChat);
                        UnregisterHotKey(hwnd, HotkeyPrefillClip);
                    }
                } catch (Exception) { }
            };
        }

        static bool LoadManifestJson(Assembly asm, out Dictionary<string, GestureMeta> gestures, out Dictionary<string, WalkTrackMeta> tracks, VerifyReport report) {
            gestures = null;
            tracks = null;
            var json = new JavaScriptSerializer { MaxJsonLength = Int32.MaxValue };
            try {
                using (Stream gs = asm.GetManifestResourceStream("gesture-motion.json")) {
                    if (gs == null) throw new Exception("缺少内嵌资源 gesture-motion.json");
                    using (var reader = new StreamReader(gs, Encoding.UTF8)) {
                        gestures = json.Deserialize<Dictionary<string, GestureMeta>>(reader.ReadToEnd());
                    }
                }
                using (Stream ws = asm.GetManifestResourceStream("walk-motion.json")) {
                    if (ws == null) throw new Exception("缺少内嵌资源 walk-motion.json");
                    using (var reader = new StreamReader(ws, Encoding.UTF8)) {
                        tracks = json.Deserialize<Dictionary<string, WalkTrackMeta>>(reader.ReadToEnd());
                    }
                }
                if (gestures == null || tracks == null) return false;

                var manifestErrors = new List<string>();
                for (int i = 0; i < BaseRequiredActions.Length; i++) {
                    if (!gestures.ContainsKey(BaseRequiredActions[i])) {
                        manifestErrors.Add("gesture-motion.json 缺少基础动作：" + BaseRequiredActions[i]);
                    }
                }
                for (int i = 0; i < Stage6NewActions.Length; i++) {
                    if (!gestures.ContainsKey(Stage6NewActions[i])) {
                        manifestErrors.Add("gesture-motion.json 缺少六阶段新增动作：" + Stage6NewActions[i]);
                    }
                }

                var seenStarts = new Dictionary<int, string>();
                foreach (KeyValuePair<string, GestureMeta> pair in gestures) {
                    GestureMeta m = pair.Value;
                    if (m == null) {
                        manifestErrors.Add("动作元数据为空：" + pair.Key);
                        continue;
                    }
                    if (seenStarts.ContainsKey(m.start)) {
                        manifestErrors.Add("动作 start 偏移冲突：" + seenStarts[m.start] + " 与 " + pair.Key + " (" + m.start + ")");
                    } else {
                        seenStarts[m.start] = pair.Key;
                    }
                    if (m.frames != null) {
                        for (int f = 0; f < m.frames.Length; f++) {
                            if (m.frames[f] != f) {
                                manifestErrors.Add("动作帧序非连续 0..N-1：" + pair.Key);
                                break;
                            }
                        }
                    }
                }

                AuditPetGestureRegistry(asm, gestures, manifestErrors);
                if (manifestErrors.Count > 0) {
                    var fail = new ResourceAudit { Outfit = "manifest", Passed = false };
                    fail.Errors.AddRange(manifestErrors);
                    report.Resources.Add(fail);
                    return false;
                }
                return true;
            } catch (Exception ex) {
                var fail = new ResourceAudit { Outfit = "manifest", Passed = false };
                fail.Errors.Add(ex.Message);
                report.Resources.Add(fail);
                return false;
            }
        }

        static ResourceAudit AuditOutfitResources(Assembly asm, string outfit, Dictionary<string, GestureMeta> gestures, Dictionary<string, WalkTrackMeta> tracks) {
            var audit = new ResourceAudit { Outfit = outfit };

            // 1. 校验立绘与预览图集。
            BitmapImage costume = TryLoadResourceImage(asm, outfit + ".png", audit.Errors);
            if (costume != null) {
                if (costume.PixelWidth < CellWidth || costume.PixelHeight < CellHeight ||
                    costume.PixelWidth % CellWidth != 0 || costume.PixelHeight % CellHeight != 0) {
                    audit.Errors.Add(outfit + ".png 尺寸非 192x208 整数倍");
                }
            }

            BitmapImage preview = TryLoadResourceImage(asm, outfit + "-preview.png", audit.Errors);
            if (preview != null) {
                if (preview.PixelWidth % CellWidth != 0 || preview.PixelHeight % CellHeight != 0) {
                    audit.Errors.Add(outfit + "-preview.png 尺寸非 192x208 整数倍");
                } else {
                    int previewCols = preview.PixelWidth / CellWidth;
                    int slots = previewCols * (preview.PixelHeight / CellHeight);
                    if (slots < gestures.Count) {
                        audit.Errors.Add(String.Format(CultureInfo.InvariantCulture, "{0}-preview.png 格数不足（{1} < {2}）", outfit, slots, gestures.Count));
                    } else {
                        for (int s = 0; s < gestures.Count; s++) {
                            if (CountCellOpaquePixels(preview, previewCols, s) == 0) {
                                audit.Errors.Add(String.Format(CultureInfo.InvariantCulture, "{0}-preview.png 预览格 #{1} 完全透明", outfit, s));
                            } else {
                                audit.PreviewSlotsVerified++;
                            }
                        }
                    }
                }
            }

            var stage6Set = new HashSet<string>(Stage6NewActions);

            // 2. 校验每个动作图集的可解码性、尺寸、总格数及首/中/末帧非空像素。
            foreach (KeyValuePair<string, GestureMeta> pair in gestures) {
                string name = pair.Key;
                GestureMeta meta = pair.Value;
                if (meta == null || meta.frames == null || meta.delays == null || meta.frames.Length == 0 || meta.frames.Length != meta.delays.Length) {
                    audit.Errors.Add(name + " 帧表或时长表无效");
                    continue;
                }
                if (meta.delays.Any(d => d <= 0)) {
                    audit.Errors.Add(name + " 存在非正帧时长");
                }

                string resName = outfit + "-" + meta.start + ".png";
                BitmapImage sheet = TryLoadResourceImage(asm, resName, audit.Errors);
                if (sheet == null) continue;
                audit.CheckedSheets++;

                if (sheet.PixelWidth % CellWidth != 0 || sheet.PixelHeight % CellHeight != 0) {
                    audit.Errors.Add(resName + " 尺寸非 192x208 整数倍");
                    continue;
                }

                int cols = sheet.PixelWidth / CellWidth;
                int capacity = cols * (sheet.PixelHeight / CellHeight);
                bool hasTurns = name == "慢走" || name == "小跑";
                int needed = meta.frames.Length + (hasTurns ? 4 : 0);
                if (capacity < needed) {
                    audit.Errors.Add(String.Format(CultureInfo.InvariantCulture, "{0}（{1}）格数不足（{2} < {3}）", resName, name, capacity, needed));
                    continue;
                }

                bool sheetFramesOk = true;
                int midIdx = meta.frames.Length / 2;
                int lastIdx = meta.frames.Length - 1;
                if (CountCellOpaquePixels(sheet, cols, 0) == 0) {
                    audit.Errors.Add(resName + "（" + name + "）首帧完全透明");
                    sheetFramesOk = false;
                }
                if (midIdx > 0 && CountCellOpaquePixels(sheet, cols, midIdx) == 0) {
                    audit.Errors.Add(resName + "（" + name + "）中段帧 #" + midIdx + " 完全透明");
                    sheetFramesOk = false;
                }
                if (lastIdx > 0 && lastIdx != midIdx && CountCellOpaquePixels(sheet, cols, lastIdx) == 0) {
                    audit.Errors.Add(resName + "（" + name + "）末帧 #" + lastIdx + " 完全透明");
                    sheetFramesOk = false;
                }
                if (hasTurns) {
                    // 校验左向转身附带 4 帧非空。
                    for (int t = 0; t < 4; t++) {
                        if (CountCellOpaquePixels(sheet, cols, meta.frames.Length + t) == 0) {
                            audit.Errors.Add(String.Format(CultureInfo.InvariantCulture, "{0} 转身附帧 #{1} 完全透明", resName, t));
                            sheetFramesOk = false;
                        }
                    }
                }
                if (sheetFramesOk && stage6Set.Contains(name)) {
                    audit.Stage6ActionsVerified++;
                }
            }

            // 3. 校验 walk-motion.json 慢走与小跑轨道一致性。
            GestureMeta walkMeta = gestures.ContainsKey("慢走") ? gestures["慢走"] : null;
            GestureMeta runMeta = gestures.ContainsKey("小跑") ? gestures["小跑"] : null;
            WalkTrackMeta walkTrack = tracks.ContainsKey(outfit) ? tracks[outfit] : null;
            WalkTrackMeta runTrack = tracks.ContainsKey(outfit + "-run") ? tracks[outfit + "-run"] : null;

            CheckWalkTrack(outfit, walkTrack, walkMeta, audit.Errors);
            CheckWalkTrack(outfit + "-run", runTrack, runMeta, audit.Errors);

            if (walkTrack != null && walkTrack.lead != null) {
                audit.WalkLeadFrames = Math.Max(0, walkTrack.lead.Length - 1);
            }
            if (runTrack != null && runTrack.lead != null) {
                audit.RunLeadFrames = Math.Max(0, runTrack.lead.Length - 1);
                audit.RunFirstMoveFrame = FindFirstMovingFrame(runTrack.lead);
            }

            audit.Passed = audit.Errors.Count == 0;
            return audit;
        }

        static void CheckWalkTrack(string key, WalkTrackMeta track, GestureMeta gesture, List<string> errors) {
            if (track == null || track.lead == null || track.cycle == null || track.tail == null) {
                errors.Add("walk-motion.json 缺少轨道 " + key);
                return;
            }
            if (track.lead.Length < 2 || track.cycle.Length < 2 || track.tail.Length < 2) {
                errors.Add("轨道分段过短：" + key);
                return;
            }
            if (!IsNonDecreasing(track.lead) || !IsNonDecreasing(track.cycle) || !IsNonDecreasing(track.tail)) {
                errors.Add("轨道位移未单调递增：" + key);
            }
            if (gesture != null && gesture.delays != null) {
                int trackFrames = (track.lead.Length - 1) + (track.cycle.Length - 1) + (track.tail.Length - 1);
                if (trackFrames != gesture.delays.Length) {
                    errors.Add(String.Format(CultureInfo.InvariantCulture, "轨道 {0} 帧数与延迟表不匹配（{1} != {2}）", key, trackFrames, gesture.delays.Length));
                }
            }
        }

        static bool IsNonDecreasing(double[] values) {
            for (int i = 1; i < values.Length; i++) {
                if (values[i] + 1e-6 < values[i - 1]) return false;
            }
            return true;
        }

        static int FindFirstMovingFrame(double[] lead) {
            if (lead == null) return 0;
            for (int i = 0; i < lead.Length - 1; i++) {
                if (lead[i + 1] > 0.001) return i;
            }
            return 0;
        }

        static BitmapImage TryLoadResourceImage(Assembly asm, string name, List<string> errors) {
            try {
                using (Stream stream = asm.GetManifestResourceStream(name)) {
                    if (stream == null) {
                        errors.Add("缺少内嵌资源 " + name);
                        return null;
                    }
                    var image = new BitmapImage();
                    image.BeginInit();
                    image.CacheOption = BitmapCacheOption.OnLoad;
                    image.StreamSource = stream;
                    image.EndInit();
                    image.Freeze();
                    return image;
                }
            } catch (Exception ex) {
                errors.Add("解码失败 " + name + "：" + ex.Message);
                return null;
            }
        }

        static int CountCellOpaquePixels(BitmapSource sheet, int cols, int slot) {
            var crop = new CroppedBitmap(sheet, new Int32Rect((slot % cols) * CellWidth, (slot / cols) * CellHeight, CellWidth, CellHeight));
            var fmt = new FormatConvertedBitmap(crop, PixelFormats.Bgra32, null, 0);
            byte[] pixels = new byte[CellWidth * CellHeight * 4];
            fmt.CopyPixels(pixels, CellWidth * 4, 0);
            int opaque = 0;
            for (int i = 3; i < pixels.Length; i += 4) {
                if (pixels[i] > 8) opaque++;
            }
            return opaque;
        }

        // Exercise actual WPF inbox wiring with isolated fake conversation objects; never open reports or send requests.
        static string VerifyFocusInbox(Window pet, Type petType) {
            const BindingFlags flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
            MethodInfo defer = petType.GetMethod("TryDeferReply", flags);
            if (defer == null) return "not supported by older build";
            object focus = ReadFieldValue(pet, petType, "focus");
            object inbox = ReadFieldValue(pet, petType, "inbox");
            if (focus == null || inbox == null) return "FAIL: Pet.InitInbox was never wired";
            Type ft = focus.GetType(), it = inbox.GetType();
            FieldInfo seconds = ft.GetField("focusSecondsLeft", flags), resting = ft.GetField("resting", flags);
            if (seconds == null || resting == null) return "FAIL: focus phase bindings missing";
            object oldSeconds = seconds.GetValue(focus), oldRest = resting.GetValue(focus);
            object a = null, b = null;
            MethodInfo remove = it.GetMethod("RemoveByTag", flags);
            try {
                var conversation = petType.Assembly.GetType("Xiaosiyou.Conversation", true);
                a = Activator.CreateInstance(conversation, true);
                b = Activator.CreateInstance(conversation, true);
                FieldInfo path = conversation.GetField("FilePath", flags);
                path.SetValue(a, "offline-qa-a.md"); path.SetValue(b, "offline-qa-b.md");
                PropertyInfo count = it.GetProperty("Count", flags);
                Func<int> unread = delegate { return (int)count.GetValue(inbox, null); };
                Func<object, bool> send = delegate(object tag) { return (bool)defer.Invoke(pet, new object[] { tag }); };
                int initial = unread();
                seconds.SetValue(focus, 60); resting.SetValue(focus, false);
                if (!send(a) || !send(a) || unread() != initial + 1 || !send(b) || unread() != initial + 2)
                    throw new InvalidOperationException("reply aggregation failed");
                it.GetMethod("AddTaskReport", flags).Invoke(inbox, new object[] { "offline-qa-1", "QA only", new Action(delegate {}) });
                it.GetMethod("AddTaskReport", flags).Invoke(inbox, new object[] { "offline-qa-2", "QA only", new Action(delegate {}) });
                if (unread() != initial + 4) throw new InvalidOperationException("task reports not independently queued");
                remove.Invoke(inbox, new object[] { a });
                if (unread() != initial + 3) throw new InvalidOperationException("viewed conversation did not clear separately");
                resting.SetValue(focus, true);
                if (send(a)) throw new InvalidOperationException("rest phase deferred normal reply");
                seconds.SetValue(focus, 0); resting.SetValue(focus, false);
                if (send(a)) throw new InvalidOperationException("inactive focus deferred normal reply");
                return "PASS: aggregate same chat, independent reports, clear viewed chat, rest and inactive delivery";
            } catch (Exception ex) { return "FAIL: " + ex.GetBaseException().Message; }
            finally {
                if (remove != null) {
                    if (a != null) remove.Invoke(inbox, new[] { a });
                    if (b != null) remove.Invoke(inbox, new[] { b });
                    remove.Invoke(inbox, new object[] { "job:offline-qa-1" });
                    remove.Invoke(inbox, new object[] { "job:offline-qa-2" });
                }
                seconds.SetValue(focus, oldSeconds); resting.SetValue(focus, oldRest);
            }
        }

        // Exercise a temporary real WPF window: safe top, tracking movement and closed support.
        static string VerifySurfaceTracking(Window pet, Type petType) {
            Type trackerType = petType.Assembly.GetType("Xiaosiyou.WindowSurfaceTracker", false);
            Type kindType = petType.Assembly.GetType("Xiaosiyou.SurfaceKind", false);
            if (trackerType == null || kindType == null) return "not supported by older build";
            Window fixture = null;
            try {
                Rect work = SystemParameters.WorkArea;
                if (work.Width < 540 || work.Height < 450) return "not run: screen too small";
                fixture = new Window { Title = "Xiaosiyou offline QA fixture", Width = 430, Height = 210,
                    Left = work.Left + 50, Top = work.Top + 180, ShowActivated = false, ShowInTaskbar = false, Topmost = true,
                    Content = new System.Windows.Controls.TextBlock { Text = "Temporary offline window tracking fixture" } };
                fixture.Show(); fixture.UpdateLayout();
                IntPtr hwnd = new WindowInteropHelper(fixture).Handle;
                Matrix dip = PresentationSource.FromVisual(fixture).CompositionTarget.TransformFromDevice;
                MethodInfo top = trackerType.GetMethod("TryGetWindowSafeTop"), track = trackerType.GetMethod("TrackAttachedWindow");
                object edge = Enum.Parse(kindType, "WindowTop");
                object tracker = null;
                Type rt = null;
                double x = 0.0;
                Rect after = Rect.Empty;
                // 若默认左上位置恰好被其他置顶窗口遮挡，仅在明确 LostByOcclusion 时换到工作区中心并新建 tracker 重测一次。
                for (int attempt = 0; attempt < 2; attempt++) {
                    if (attempt == 1) {
                        fixture.Left = work.Left + (work.Width - 480.0) * 0.5;
                        fixture.Top = work.Top + (work.Height - 235.0) * 0.5;
                        fixture.UpdateLayout();
                    }
                    tracker = Activator.CreateInstance(trackerType, true);
                    object[] args = { hwnd, dip, work, Rect.Empty, 0.0, 0.0 };
                    if (!(bool)top.Invoke(tracker, args)) throw new InvalidOperationException("fixture has no safe top");
                    Rect before = (Rect)args[3]; x = ((double)args[4] + (double)args[5]) / 2;
                    fixture.Left += 50; fixture.Top += 25; fixture.UpdateLayout();
                    object[] moved = { hwnd, edge, x, before.Top, before, dip, work, Rect.Empty };
                    object result = track.Invoke(tracker, moved); rt = result.GetType();
                    bool supported = (bool)rt.GetField("IsSupported").GetValue(result);
                    bool occluded = (bool)rt.GetField("LostByOcclusion").GetValue(result);
                    if (!supported && occluded && attempt == 0) continue;
                    if (!supported || (double)rt.GetField("DeltaX").GetValue(result) < 20.0 || (double)rt.GetField("DeltaY").GetValue(result) < 10.0)
                        throw new InvalidOperationException("real fixture movement not tracked");
                    after = (Rect)moved[7];
                    break;
                }
                fixture.Close(); fixture = null;
                object[] closed = { hwnd, edge, x+50.0, after.Top, after, dip, work, Rect.Empty };
                object gone = track.Invoke(tracker, closed);
                if ((bool)rt.GetField("IsSupported").GetValue(gone) || !(bool)rt.GetField("LostByMinimizeOrClose").GetValue(gone))
                    throw new InvalidOperationException("closed fixture remains a support");
                return "PASS: safe top, real window movement and close invalidation";
            } catch (Exception ex) { return "FAIL: " + ex.GetBaseException().Message; }
            finally { if (fixture != null) fixture.Close(); }
        }

        static void RequireCharacter(bool condition, string label) {
            if (!condition) throw new InvalidOperationException(label);
        }

        static object RoleProperty(object target, string name) {
            return target.GetType().GetProperty(name).GetValue(target, null);
        }

        static string VerifyCharacterSdk(Window pet, Type petType, string sdk) {
            const BindingFlags inst = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
            const BindingFlags stat = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
            var asm = petType.Assembly;
            var catalog = asm.GetType("Xiaosiyou.CharacterCatalog");
            string originalId = (string)catalog.GetProperty("ActiveId", stat).GetValue(null, null);
            var switchCharacter = petType.GetMethod("SwitchToCharacter", inst);
            try {
                object local = ReadFieldValue(pet, petType, "local");
                string dataDir = (string)RoleProperty(local, "DataDirectory");
                string skins = Path.Combine(dataDir, "Skins");
                var archive = asm.GetType("Xiaosiyou.SkinEditorArchive");
                var manager = asm.GetType("Xiaosiyou.CharacterManager");
                var docType = asm.GetType("Xiaosiyou.SkinEditorDocument");
                var openZip = archive.GetMethod("Open", stat);
                var install = manager.GetMethod("Install", stat);
                object cloud = openZip.Invoke(null, new object[] { Path.Combine(sdk, "cloud-default.zip") });
                object rain = openZip.Invoke(null, new object[] { Path.Combine(sdk, "cloud-rain.zip") });
                object mini = docType.GetMethod("Open", stat).Invoke(null, new object[] { Path.Combine(sdk, "minimal-single-sprite") });
                bool rejected = false;
                try { install.Invoke(null, new object[] { skins, rain, false }); }
                catch (TargetInvocationException) { rejected = true; }
                RequireCharacter(rejected, "扩展缺主包应拒绝安装");
                object mainPack = install.Invoke(null, new object[] { skins, cloud, false });
                object rainPack = install.Invoke(null, new object[] { skins, rain, false });
                install.Invoke(null, new object[] { skins, mini, false });
                var refresh = petType.GetMethod("RefreshCatalog", inst);
                refresh.Invoke(pet, new object[] { false, true, null });
                RequireCharacter((string)catalog.GetProperty("ActiveId", stat).GetValue(null, null) == originalId, "安装不应自动切换");
                // 验证菜单实际生成并调用与菜单点击相同的切换逻辑。
                var menu = (MenuItem)ReadFieldValue(pet, petType, "characterMenu");
                // Theme.MenuEntry 可能使用自定义内容；直接调用其同一处理方法并核验菜单数量。
                RequireCharacter(menu.Items.OfType<MenuItem>().Count(i => i.IsCheckable) >= 3, "角色菜单缺少示例与最小包");
                switchCharacter.Invoke(pet, new object[] { "cloud" });
                RequireCharacter((string)catalog.GetProperty("ActiveId", stat).GetValue(null, null) == "cloud", "主包切换失败");
                RequireCharacter(!((bool)petType.GetMethod("CanPlayAction", inst).Invoke(pet, new object[] { "慢走" })), "缺少走路图集却启用位移");
                var actions = asm.GetType("Xiaosiyou.CharacterActions");
                var match = actions.GetMethod("Match", stat);
                RequireCharacter(match.Invoke(null, new object[] { mainPack, "行礼" }) != null, "自定义别名未识别");
                RequireCharacter(match.Invoke(null, new object[] { mainPack, "小丝侑请敬礼" }) == null, "错误角色被匹配");
                InvokePlay(pet, petType, "custom:salute");
                RequireCharacter(ReadStringField(pet, petType, "action") == "custom:salute", "自定义动作未实际播放");
                var sprite = (Image)ReadFieldValue(pet, petType, "sprite");
                var first = sprite.Source as BitmapSource;
                TrySetField(pet, petType, "frame", 5);
                InvokeDisplay(pet, petType);
                var last = sprite.Source as BitmapSource;
                RequireCharacter(first != null && last != null && first.PixelWidth == 192 && last.PixelWidth == 192 && !Object.ReferenceEquals(first, last), "自定义六帧未切换");
                // 创建真实对话面板，不调用网络；验证两个角色身份与后台表现。
                object desk = ReadFieldValue(pet, petType, "chat");
                object files = ReadFieldValue(desk, desk.GetType(), "files");
                var create = files.GetType().GetMethod("Create", inst);
                object cloudConv = create.Invoke(files, new object[] { "角色 SDK QA", null, null });
                RequireCharacter((string)RoleProperty(cloudConv, "CharacterId") == "cloud", "新对话未绑定当前角色");
                object panel = desk.GetType().GetMethod("Panel", inst).Invoke(desk, new object[] { cloudConv });
                var panelType = panel.GetType();
                object[] tagArgs = { "[动作:敬礼]你好", mainPack, false, null, null, null };
                RequireCharacter((bool)panelType.GetMethod("TryExtractLeadingActionTag", stat).Invoke(null, tagArgs) && (string)tagArgs[3] == "custom:salute" && (string)tagArgs[5] == "你好", "AI 动作标签解析失败");
                string persona = (string)local.GetType().GetMethod("ResolvePersonaFor", inst).Invoke(local, new object[] { "cloud" });
                RequireCharacter(!String.IsNullOrWhiteSpace(persona), "主包默认人设未加载");
                string own = Path.Combine(dataDir, "Characters", "cloud", "Memory.md");
                Directory.CreateDirectory(Path.GetDirectoryName(own));
                File.WriteAllText(own, "QA 本地独立人设", new UTF8Encoding(false));
                docType.GetProperty("Version").SetValue(cloud, "1.1", null);
                install.Invoke(null, new object[] { skins, cloud, true });
                refresh.Invoke(pet, new object[] { false, true, null });
                RequireCharacter((string)local.GetType().GetMethod("ResolvePersonaFor", inst).Invoke(local, new object[] { "cloud" }) == "QA 本地独立人设", "升级覆盖本地独立人设");
                var select = petType.GetMethod("TrySelectByKey", inst);
                RequireCharacter((bool)select.Invoke(pet, new object[] { "role:cloud:rain", true }), "无法应用雨衣");
                RequireCharacter((string)catalog.GetProperty("ActiveId", stat).GetValue(null, null) == "cloud" && (string)RoleProperty(cloudConv, "CharacterId") == "cloud", "换装改变角色或对话");
                InvokePlay(pet, petType, "idle");
                InvokePlay(pet, petType, "custom:salute");
                RequireCharacter(ReadStringField(pet, petType, "action") != "custom:salute", "雨衣缺专属动作却串用旧图");
                switchCharacter.Invoke(pet, new object[] { "cloud-mini" });
                RequireCharacter((string)catalog.GetProperty("ActiveId", stat).GetValue(null, null) == "cloud-mini", "极简立绘无法运行");
                InvokePlay(pet, petType, "慢走");
                RequireCharacter(ReadFieldValue(pet, petType, "walk") == null, "极简立绘滑行");
                var signal = petType.GetMethod("OnChatSignal", inst);
                signal.Invoke(pet, new object[] { cloudConv, "running" });
                signal.Invoke(pet, new object[] { cloudConv, "custom:salute" });
                signal.Invoke(pet, new object[] { cloudConv, "finished" });
                RequireCharacter(ReadStringField(pet, petType, "action") != "custom:salute" && ReadIntField(pet, petType, "waiting") == 0, "后台角色串台");
                switchCharacter.Invoke(pet, new object[] { "cloud" });
                object active = catalog.GetProperty("ActivePack", stat).GetValue(null, null);
                RequireCharacter((string)RoleProperty(active, "OutfitId") == "rain", "未恢复角色上次衣装");
                switchCharacter.Invoke(pet, new object[] { "xiaosiyou" });
                object builtInConv = create.Invoke(files, new object[] { "内置 QA", null, null });
                RequireCharacter((string)RoleProperty(builtInConv, "CharacterId") == "xiaosiyou" && (string)RoleProperty(cloudConv, "CharacterId") == "cloud", "旧对话被重新绑定");
                // 经与管理器相同的备份卸载路径移除主包，确认人设/聊天保留且扩展不可用。
                object latest = catalog.GetMethod("Main", stat).Invoke(null, new object[] { "cloud" });
                manager.GetMethod("MovePackToBackup", stat).Invoke(null, new object[] { skins, latest });
                refresh.Invoke(pet, new object[] { false, true, null });
                RequireCharacter(!(bool)catalog.GetMethod("Available", stat).Invoke(null, new object[] { "cloud" }) && File.Exists(own), "卸载破坏本地人设或孤立服装仍可使用");
                rejected = false;
                try { local.GetType().GetMethod("ResolvePersonaFor", inst).Invoke(local, new object[] { "cloud" }); }
                catch (TargetInvocationException) { rejected = true; }
                RequireCharacter(rejected, "缺主包对话仍可代答");
                install.Invoke(null, new object[] { skins, cloud, false });
                refresh.Invoke(pet, new object[] { false, true, null });
                RequireCharacter((string)local.GetType().GetMethod("ResolvePersonaFor", inst).Invoke(local, new object[] { "cloud" }) == "QA 本地独立人设", "重装未恢复本地人设");
                return "PASS: ZIP install, orphan protection, real WPF switch and custom rendering, AI tag, minimal role, per-role chat/appearance, update and uninstall/reinstall";
            } catch (Exception ex) {
                return "FAIL: " + ex.GetBaseException().Message;
            } finally {
                try { switchCharacter.Invoke(pet, new object[] { originalId }); } catch (Exception) { }
            }
        }

        static void RunAllScenarios(
            Window pet,
            Type petType,
            string[] outfits,
            Dictionary<string, ResourceAudit> auditMap,
            string outDir,
            VerifyReport report,
            Application app) {
            if (!String.IsNullOrEmpty(characterSdkDir)) {
                report.CharacterSdkSmoke = VerifyCharacterSdk(pet, petType, characterSdkDir);
                Console.WriteLine("Character SDK WPF smoke: " + report.CharacterSdkSmoke);
            }
            report.FocusInboxSmoke = VerifyFocusInbox(pet, petType);
            Console.WriteLine("Focus inbox WPF smoke: " + report.FocusInboxSmoke);
            report.SurfaceTrackingSmoke = VerifySurfaceTracking(pet, petType);
            Console.WriteLine("Real window surface smoke: " + report.SurfaceTrackingSmoke);
            int index = 0;
            Action runNext = null;
            runNext = delegate {
                if (index >= outfits.Length) {
                    string firstOutfit = outfits.Length > 0 ? outfits[0] : "original";
                    RunJumpAndClimbChecks(pet, petType, firstOutfit, report, delegate {
                        try { pet.Close(); } catch (Exception) { }
                        app.Shutdown();
                    });
                    return;
                }
                string outfit = outfits[index];
                int seed = 1000 + index;
                index++;
                ResourceAudit audit = auditMap.ContainsKey(outfit) ? auditMap[outfit] : new ResourceAudit { Outfit = outfit };
                RunSingleOutfitScenario(pet, petType, outfit, seed, audit, outDir, delegate(ScenarioResult res) {
                    report.Scenarios.Add(res);
                    pet.Dispatcher.BeginInvoke(DispatcherPriority.Background, runNext);
                });
            };
            runNext();
        }

        // 执行单套服装的实时 WPF 场景：居中慢走 -> 起步 500ms 后发同向跑步口令 -> 自然停稳回正。
        static void RunSingleOutfitScenario(
            Window pet,
            Type petType,
            string outfit,
            int randomSeed,
            ResourceAudit audit,
            string outDir,
            Action<ScenarioResult> onDone) {
            var result = new ScenarioResult {
                Outfit = outfit,
                FirstRunFrame = -1,
                FirstRunStrideFrame = -1,
                SameDirectionMonotonic = true
            };
            var captures = new List<KeyframeCapture>();

            try {
                // 复位待机并清空残留排队动作、切换服装、贴底居中起点（兼容重力开关并保证左右均有足够步态空间）。
                TrySetField(pet, petType, "quietMode", false);
                InvokePlay(pet, petType, "idle");
                TrySetField(pet, petType, "queuedAction", null);
                TrySetField(pet, petType, "releaseOffset", 0);
                InvokeWear(pet, petType, outfit);
                TrySetField(pet, petType, "gaze", 4);
                TrySetField(pet, petType, "random", new Random(randomSeed));

                Rect workDip = GetCurrentWorkAreaDip(pet);
                double centerLeft = workDip.Left + Math.Max(0, (workDip.Width - pet.Width) * 0.5);
                double floorTop = Math.Max(workDip.Top, workDip.Bottom - pet.Height * FootYRatio);
                pet.Left = centerLeft;
                pet.Top = floorTop;
                DetachPhysicsIfPresent(pet, petType);
                InvokeDisplay(pet, petType);
                pet.UpdateLayout();

                result.StartLeftDip = pet.Left;
                captures.Add(CaptureSprite(pet, petType, "1.待机", "idle f=0"));

                // 启动慢走并立即读取真实 walk.Direction，保证后续跑步口令与当前慢走严格同向。
                var sw = Stopwatch.StartNew();
                InvokePlay(pet, petType, "慢走");
                object walkObj = ReadFieldValue(pet, petType, "walk");
                int walkDir = ReadDirection(walkObj);
                if (walkObj == null || walkDir == 0) {
                    result.Errors.Add("启动慢走失败或 walk.Direction 无效（可能屏幕剩余空间不足）。");
                    FinalizeScenario(result, captures, outDir, onDone);
                    return;
                }

                result.WalkDirection = walkDir;
                result.RunCommand = walkDir > 0 ? "running-right" : "running-left";

                double lastTickMs = 0;
                double lastPoseMs = 0;
                double lastSampleMs = -100;
                double prevLeft = pet.Left;
                string prevAction = ReadStringField(pet, petType, "action");
                int prevFrame = ReadIntField(pet, petType, "frame");
                var intervals = new List<double>();

                bool capturedWalkStart = false;
                bool capturedWalkMid = false;
                bool runRequested = false;
                bool seenRun = false;
                bool seenRunStride = false;
                bool seenRunCycle = false;
                bool capturedRunMid = false;
                double runStartLeft = pet.Left;
                double idleSinceMs = -1;

                int runFirstMoveFrame = Math.Max(0, audit.RunFirstMoveFrame);
                int runCycleStart = Math.Max(runFirstMoveFrame, audit.RunLeadFrames);

                EventHandler onRender = null;
                onRender = delegate {
                    double nowMs = sw.Elapsed.TotalMilliseconds;
                    if (result.RenderSamples > 0) {
                        double dt = nowMs - lastTickMs;
                        intervals.Add(dt);
                        if (dt > result.MaxFrameIntervalMs) result.MaxFrameIntervalMs = dt;
                    }
                    lastTickMs = nowMs;
                    result.RenderSamples++;

                    string curAction = ReadStringField(pet, petType, "action");
                    int curFrame = ReadIntField(pet, petType, "frame");
                    object curWalk = ReadFieldValue(pet, petType, "walk");
                    int curDir = ReadDirection(curWalk);
                    double curLeft = pet.Left;
                    bool flipped = IsSpriteFlipped(pet, petType);

                    // 校验全程位移方向与初始 walkDir 一致（允许极小数值抖动）。
                    double signedStep = (curLeft - prevLeft) * walkDir;
                    if (signedStep < -0.5) {
                        result.SameDirectionMonotonic = false;
                        result.Errors.Add(String.Format(CultureInfo.InvariantCulture, "出现反向回退：{0:F2} DIP @ {1:F0}ms", signedStep, nowMs));
                    }
                    prevLeft = curLeft;

                    bool poseChanged = curAction != prevAction || curFrame != prevFrame;
                    if (poseChanged) {
                        double poseDt = nowMs - lastPoseMs;
                        if (poseDt > result.MaxPoseIntervalMs) result.MaxPoseIntervalMs = poseDt;
                        lastPoseMs = nowMs;
                        prevAction = curAction;
                        prevFrame = curFrame;
                    }

                    if (poseChanged || nowMs - lastSampleMs >= 40.0) {
                        lastSampleMs = nowMs;
                        result.Samples.Add(new FrameSample {
                            ElapsedMs = Math.Round(nowMs, 1),
                            Action = curAction,
                            Direction = curDir,
                            Frame = curFrame,
                            Flipped = flipped,
                            LeftDip = Math.Round(curLeft, 2),
                            DeltaDip = Math.Round((curLeft - result.StartLeftDip) * walkDir, 2)
                        });
                    }

                    if (!capturedWalkStart && curAction == "慢走") {
                        capturedWalkStart = true;
                        captures.Add(CaptureSprite(pet, petType, "2.慢走起步",
                            String.Format(CultureInfo.InvariantCulture, "{0:F0}ms f={1} dx={2:F1}", nowMs, curFrame, (curLeft - result.StartLeftDip) * walkDir)));
                    }

                    if (!capturedWalkMid && !runRequested && curAction == "慢走" && nowMs >= 240.0) {
                        capturedWalkMid = true;
                        captures.Add(CaptureSprite(pet, petType, "3.慢走中段",
                            String.Format(CultureInfo.InvariantCulture, "{0:F0}ms f={1} dx={2:F1}", nowMs, curFrame, (curLeft - result.StartLeftDip) * walkDir)));
                    }

                    // 起步 500ms 后发送同向跑步口令，兼容旧版两参数 Play(string, bool)；先截精灵再计时，避免截图耗时混入响应延迟。
                    if (!runRequested && nowMs >= RunRequestAtMs) {
                        runRequested = true;
                        captures.Add(CaptureSprite(pet, petType, "4.发跑步口令",
                            String.Format(CultureInfo.InvariantCulture, "{0:F0}ms {1} f={2}", nowMs, result.RunCommand, curFrame)));
                        result.RunRequestMs = Math.Round(sw.Elapsed.TotalMilliseconds, 1);
                        InvokePlay(pet, petType, result.RunCommand);
                        nowMs = sw.Elapsed.TotalMilliseconds;
                        curAction = ReadStringField(pet, petType, "action");
                        curFrame = ReadIntField(pet, petType, "frame");
                        curWalk = ReadFieldValue(pet, petType, "walk");
                        curDir = ReadDirection(curWalk);
                        curLeft = pet.Left;
                    }

                    if (runRequested && curAction == "小跑") {
                        if (!seenRun) {
                            seenRun = true;
                            result.FirstRunActionMs = Math.Round(nowMs, 1);
                            result.RequestToRunActionMs = Math.Round(nowMs - result.RunRequestMs, 1);
                            result.FirstRunFrame = curFrame;
                            result.RunDirection = curDir;
                            runStartLeft = curLeft;
                            result.WalkDisplacementDip = Math.Round((runStartLeft - result.StartLeftDip) * walkDir, 2);
                            if (curDir != walkDir) {
                                result.Errors.Add(String.Format(CultureInfo.InvariantCulture, "小跑方向与慢走不一致（走={0}，跑={1}）", walkDir, curDir));
                            }
                            captures.Add(CaptureSprite(pet, petType, "5.进入小跑",
                                String.Format(CultureInfo.InvariantCulture, "+{0:F0}ms f={1}", result.RequestToRunActionMs, curFrame)));
                        }

                        if (!seenRunStride && (curFrame >= runFirstMoveFrame || Math.Abs(curLeft - runStartLeft) > 0.05)) {
                            seenRunStride = true;
                            result.FirstRunStrideMs = Math.Round(nowMs, 1);
                            result.RequestToFirstRunStrideMs = Math.Round(nowMs - result.RunRequestMs, 1);
                            result.FirstRunStrideFrame = curFrame;
                            captures.Add(CaptureSprite(pet, petType, "6.首小跑步态",
                                String.Format(CultureInfo.InvariantCulture, "+{0:F0}ms f={1} dx={2:F1}", result.RequestToFirstRunStrideMs, curFrame, (curLeft - result.StartLeftDip) * walkDir)));
                        }

                        if (!seenRunCycle && curFrame >= runCycleStart) {
                            seenRunCycle = true;
                            result.FirstRunCycleMs = Math.Round(nowMs, 1);
                            result.RequestToFirstRunCycleMs = Math.Round(nowMs - result.RunRequestMs, 1);
                        }

                        if (!capturedRunMid && seenRunStride && (nowMs - result.FirstRunActionMs >= 260.0 || curFrame >= runCycleStart + 4)) {
                            capturedRunMid = true;
                            captures.Add(CaptureSprite(pet, petType, "7.小跑中段",
                                String.Format(CultureInfo.InvariantCulture, "{0:F0}ms f={1} dx={2:F1}", nowMs, curFrame, (curLeft - result.StartLeftDip) * walkDir)));
                        }
                    }

                    // 进入小跑后让其自然收步停稳，确认稳定停在 idle 再收尾。
                    if (seenRun && curAction == "idle" && curWalk == null) {
                        if (idleSinceMs < 0) {
                            idleSinceMs = nowMs;
                            result.RunToSettledMs = Math.Round(nowMs - result.FirstRunActionMs, 1);
                        }
                        if (nowMs - idleSinceMs >= SettleHoldMs) {
                            CompositionTarget.Rendering -= onRender;
                            result.SettledNaturally = true;
                            result.TotalScenarioMs = Math.Round(nowMs, 1);
                            result.RunDisplacementDip = Math.Round((curLeft - runStartLeft) * walkDir, 2);
                            result.TotalDisplacementDip = Math.Round((curLeft - result.StartLeftDip) * walkDir, 2);
                            FillIntervalStats(result, intervals);

                            TrySetField(pet, petType, "gaze", 4);
                            InvokeDisplay(pet, petType);
                            captures.Add(CaptureSprite(pet, petType, "8.自然停稳",
                                String.Format(CultureInfo.InvariantCulture, "{0:F0}ms idle dx={1:F1}", nowMs, result.TotalDisplacementDip)));

                            ValidateScenarioAssertions(result, captures);
                            FinalizeScenario(result, captures, outDir, onDone);
                            return;
                        }
                    } else {
                        idleSinceMs = -1;
                    }

                    if (nowMs >= ScenarioTimeoutMs) {
                        CompositionTarget.Rendering -= onRender;
                        result.TotalScenarioMs = Math.Round(nowMs, 1);
                        result.TotalDisplacementDip = Math.Round((curLeft - result.StartLeftDip) * walkDir, 2);
                        FillIntervalStats(result, intervals);
                        result.Errors.Add(String.Format(CultureInfo.InvariantCulture, "场景超时（{0:F0}ms），当前动作={1}，已进入小跑={2}", nowMs, curAction, seenRun));
                        FinalizeScenario(result, captures, outDir, onDone);
                    }
                };

                CompositionTarget.Rendering += onRender;
            } catch (Exception ex) {
                result.Errors.Add("场景异常：" + ex.GetBaseException().Message);
                FinalizeScenario(result, captures, outDir, onDone);
            }
        }

        static void FillIntervalStats(ScenarioResult result, List<double> intervals) {
            if (intervals.Count == 0) return;
            result.AvgFrameIntervalMs = Math.Round(intervals.Average(), 2);
            result.MaxFrameIntervalMs = Math.Round(result.MaxFrameIntervalMs, 2);
            result.MaxPoseIntervalMs = Math.Round(result.MaxPoseIntervalMs, 2);
            intervals.Sort();
            int p95Index = Math.Min(intervals.Count - 1, (int)Math.Floor(intervals.Count * 0.95));
            result.P95FrameIntervalMs = Math.Round(intervals[p95Index], 2);
        }

        static void ValidateScenarioAssertions(ScenarioResult result, List<KeyframeCapture> captures) {
            if (result.FirstRunFrame < 0) result.Errors.Add("未观察到小跑状态");
            if (result.FirstRunStrideFrame < 0) result.Errors.Add("未观察到首个小跑步态帧");
            if (!result.SettledNaturally) result.Errors.Add("小跑未自然停稳回到 idle");
            if (result.TotalDisplacementDip <= 10.0) result.Errors.Add("同向总位移过小：" + result.TotalDisplacementDip);
            if (result.RunDisplacementDip <= 5.0) result.Errors.Add("小跑同向位移过小：" + result.RunDisplacementDip);
            if (captures.Any(c => c.NonTransparentPixels == 0)) result.Errors.Add("存在全透明精灵截图");
        }

        static void FinalizeScenario(ScenarioResult result, List<KeyframeCapture> captures, string outDir, Action<ScenarioResult> onDone) {
            if (captures.Count > 0) {
                string sheetName = result.Outfit + "-sheet.png";
                SaveContactSheet(captures, Path.Combine(outDir, sheetName));
                result.SheetFile = sheetName;
            }
            result.Passed = result.Errors.Count == 0;
            onDone(result);
        }

        // 只用 WPF 离屏绘制当前 sprite.Source 与镜像变换，绝不截取桌面屏幕或其他窗口。
        static KeyframeCapture CaptureSprite(Window pet, Type petType, string label, string detail) {
            var imgControl = ReadFieldValue(pet, petType, "sprite") as Image;
            BitmapSource source = imgControl != null ? imgControl.Source as BitmapSource : null;
            bool flipped = IsSpriteFlipped(pet, petType);

            var rtb = new RenderTargetBitmap(CellWidth, CellHeight, 96, 96, PixelFormats.Pbgra32);
            if (source != null) {
                var visual = new DrawingVisual();
                using (DrawingContext dc = visual.RenderOpen()) {
                    if (flipped) {
                        dc.PushTransform(new ScaleTransform(-1, 1, CellWidth * 0.5, CellHeight * 0.5));
                    }
                    dc.DrawImage(source, new Rect(0, 0, CellWidth, CellHeight));
                    if (flipped) dc.Pop();
                }
                rtb.Render(visual);
            }
            rtb.Freeze();

            byte[] pixels = new byte[CellWidth * CellHeight * 4];
            rtb.CopyPixels(pixels, CellWidth * 4, 0);
            int opaque = 0;
            for (int i = 3; i < pixels.Length; i += 4) {
                if (pixels[i] > 8) opaque++;
            }

            return new KeyframeCapture {
                Label = label,
                Detail = detail,
                Image = rtb,
                NonTransparentPixels = opaque
            };
        }

        static void SaveContactSheet(List<KeyframeCapture> captures, string outputPath) {
            const int pad = 10;
            const int captionH = 38;
            int tileW = CellWidth + pad * 2;
            int tileH = CellHeight + captionH + pad * 2;
            int totalW = Math.Max(1, captures.Count * tileW);
            int totalH = tileH;

            var bgBrush = new SolidColorBrush(Color.FromRgb(251, 248, 243));
            var borderPen = new Pen(new SolidColorBrush(Color.FromRgb(218, 208, 192)), 1);
            var titleBrush = new SolidColorBrush(Color.FromRgb(38, 32, 29));
            var detailBrush = new SolidColorBrush(Color.FromRgb(108, 95, 88));
            var typeface = new Typeface(new FontFamily("Microsoft YaHei UI"), FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);

            var visual = new DrawingVisual();
            using (DrawingContext dc = visual.RenderOpen()) {
                dc.DrawRectangle(bgBrush, null, new Rect(0, 0, totalW, totalH));
                for (int i = 0; i < captures.Count; i++) {
                    KeyframeCapture cap = captures[i];
                    double x = i * tileW;
                    dc.DrawRectangle(null, borderPen, new Rect(x + 0.5, 0.5, tileW - 1, tileH - 1));
                    if (cap.Image != null) {
                        dc.DrawImage(cap.Image, new Rect(x + pad, pad, CellWidth, CellHeight));
                    }
                    var t1 = new FormattedText(cap.Label ?? "", CultureInfo.InvariantCulture, FlowDirection.LeftToRight, typeface, 12, titleBrush, 1.0);
                    var t2 = new FormattedText(cap.Detail ?? "", CultureInfo.InvariantCulture, FlowDirection.LeftToRight, typeface, 11, detailBrush, 1.0);
                    dc.DrawText(t1, new Point(x + pad, pad + CellHeight + 2));
                    dc.DrawText(t2, new Point(x + pad, pad + CellHeight + 19));
                }
            }

            var rtb = new RenderTargetBitmap(totalW, totalH, 96, 96, PixelFormats.Pbgra32);
            rtb.Render(visual);
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(rtb));
            using (var fs = new FileStream(outputPath, FileMode.Create, FileAccess.Write)) {
                encoder.Save(fs);
            }
        }

        static Rect GetCurrentWorkAreaDip(Window pet) {
            try {
                IntPtr hwnd = new WindowInteropHelper(pet).Handle;
                var screenArea = System.Windows.Forms.Screen.FromHandle(hwnd).WorkingArea;
                PresentationSource source = PresentationSource.FromVisual(pet);
                if (source != null && source.CompositionTarget != null) {
                    Matrix toDip = source.CompositionTarget.TransformFromDevice;
                    Point min = toDip.Transform(new Point(screenArea.Left, screenArea.Top));
                    Point max = toDip.Transform(new Point(screenArea.Right, screenArea.Bottom));
                    return new Rect(min, max);
                }
            } catch (Exception) { }
            return SystemParameters.WorkArea;
        }

        static bool IsSpriteFlipped(Window pet, Type petType) {
            var img = ReadFieldValue(pet, petType, "sprite") as Image;
            if (img == null) return false;
            var scale = img.RenderTransform as ScaleTransform;
            return scale != null && scale.ScaleX < 0;
        }

        // 兼容旧版两参数 Play(string, bool) 及可能的新版单参数重载。
        static void InvokePlay(Window pet, Type petType, string name) {
            const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
            MethodInfo twoArg = petType.GetMethod("Play", flags, null, new[] { typeof(string), typeof(bool) }, null);
            if (twoArg != null) {
                twoArg.Invoke(pet, new object[] { name, false });
                return;
            }
            MethodInfo oneArg = petType.GetMethod("Play", flags, null, new[] { typeof(string) }, null);
            if (oneArg != null) {
                oneArg.Invoke(pet, new object[] { name });
                return;
            }
            throw new MissingMethodException("Xiaosiyou.Pet", "Play");
        }

        static void InvokeWear(Window pet, Type petType, string outfit) {
            MethodInfo m = petType.GetMethod("Wear", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
            if (m == null) throw new MissingMethodException("Xiaosiyou.Pet", "Wear");
            m.Invoke(pet, new object[] { outfit });
        }

        // 核对 PetGesture.All 与 BuiltIn 登记完整覆盖 gesture-motion.json，且内部物理/互动动作未泄漏进菜单列表。
        static void AuditPetGestureRegistry(Assembly asm, Dictionary<string, GestureMeta> gestures, List<string> errors) {
            Type gestureType = asm.GetType("Xiaosiyou.PetGesture", false);
            if (gestureType == null) return;
            const BindingFlags flags = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
            FieldInfo allField = gestureType.GetField("All", flags);
            FieldInfo builtInField = gestureType.GetField("BuiltIn", flags);
            if (allField == null || builtInField == null) return;

            Array allArr = allField.GetValue(null) as Array;
            Array builtInArr = builtInField.GetValue(null) as Array;
            if (allArr == null || builtInArr == null) return;

            FieldInfo nameField = gestureType.GetField("Name", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            if (nameField == null) return;

            var allNames = new HashSet<string>();
            var combined = new HashSet<string>();
            for (int i = 0; i < allArr.Length; i++) {
                object item = allArr.GetValue(i);
                string n = item != null ? nameField.GetValue(item) as string : null;
                if (!String.IsNullOrEmpty(n)) {
                    allNames.Add(n);
                    combined.Add(n);
                }
            }
            for (int i = 0; i < builtInArr.Length; i++) {
                object item = builtInArr.GetValue(i);
                string n = item != null ? nameField.GetValue(item) as string : null;
                if (!String.IsNullOrEmpty(n)) {
                    combined.Add(n);
                }
            }

            for (int i = 0; i < Stage6NewActions.Length; i++) {
                if (allNames.Contains(Stage6NewActions[i])) {
                    errors.Add("PetGesture.All 不应包含内部物理/互动动作：" + Stage6NewActions[i]);
                }
            }
            foreach (string key in gestures.Keys) {
                if (!combined.Contains(key)) {
                    errors.Add("PetGesture 未登记 gesture-motion.json 动作：" + key);
                }
            }
        }

        // 首套服装依次执行普通跳跃、左沿翻上站稳、右沿翻上坐下三段短验收，结束或异常时统一清理假窗与物理状态。
        static void RunJumpAndClimbChecks(Window pet, Type petType, string outfit, VerifyReport report, Action onDone) {
            Window fixture = null;
            Action closeFixture = delegate {
                DetachPhysicsIfPresent(pet, petType);
                if (fixture != null) { try { fixture.Close(); } catch (Exception) { } fixture = null; }
            };
            EventHandler onPetClosed = delegate { closeFixture(); };
            pet.Closed += onPetClosed;
            Action finishAll = delegate { closeFixture(); pet.Closed -= onPetClosed; onDone(); };

            Rect work = GetCurrentWorkAreaDip(pet);
            RunMotionCheck(pet, petType, outfit, "jump", work, IntPtr.Zero, Rect.Empty, 0, 0, null, false, delegate(MotionCheckResult jumpRes) {
                report.MotionChecks.Add(jumpRes);
                pet.Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(delegate {
                    IntPtr hwnd; Rect bounds; double safeL, safeR; string err;
                    if (!CreateClimbFixture(pet, petType, work, GetToDip(pet), out fixture, out hwnd, out bounds, out safeL, out safeR, out err)) {
                        var lf = new MotionCheckResult { Name = "climb-left-stand", Outfit = outfit }; lf.Errors.Add(err);
                        var rf = new MotionCheckResult { Name = "climb-right-sit", Outfit = outfit }; rf.Errors.Add(err);
                        report.MotionChecks.Add(lf); report.MotionChecks.Add(rf);
                        finishAll();
                        return;
                    }
                    RunMotionCheck(pet, petType, outfit, "climb-left-stand", work, hwnd, bounds, safeL, safeR, "WindowLeft", false, delegate(MotionCheckResult leftRes) {
                        report.MotionChecks.Add(leftRes);
                        pet.Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(delegate {
                            RunMotionCheck(pet, petType, outfit, "climb-right-sit", work, hwnd, bounds, safeL, safeR, "WindowRight", true, delegate(MotionCheckResult rightRes) {
                                report.MotionChecks.Add(rightRes);
                                pet.Dispatcher.BeginInvoke(DispatcherPriority.Background, finishAll);
                            });
                        }));
                    });
                }));
            });
        }

        // 创建满足 TryGetWindowSafeTop 与攀爬高度要求的临时真实窗口；遇置顶遮挡时换位重试一次。
        static bool CreateClimbFixture(Window pet, Type petType, Rect work, Matrix toDip,
            out Window fixture, out IntPtr hwnd, out Rect bounds, out double safeL, out double safeR, out string err) {
            fixture = null; hwnd = IntPtr.Zero; bounds = Rect.Empty; safeL = 0; safeR = 0; err = "";
            object tracker = ReadFieldValue(pet, petType, "surfaceTracker");
            Type tt = tracker.GetType(), kt = petType.Assembly.GetType("Xiaosiyou.SurfaceKind", true);
            MethodInfo safeTop = tt.GetMethod("TryGetWindowSafeTop"), track = tt.GetMethod("TrackAttachedWindow");
            MethodInfo resetOcc = tt.GetMethod("ResetOcclusionCheck", Type.EmptyTypes);

            double sideMargin = Math.Max(140.0, pet.Width + 40.0), headroom = Math.Max(140.0, pet.Height * 1.15);
            double winW = Math.Min(360.0, Math.Max(260.0, work.Width - sideMargin * 2.0));
            double winH = Math.Min(210.0, Math.Max(150.0, work.Height - headroom - 40.0));
            double minTop = work.Top + headroom, maxTop = work.Bottom - winH - 20.0;
            if (work.Width < winW + pet.Width * 1.4 || maxTop < minTop) { err = "工作区可用空间不足"; return false; }

            double left0 = work.Left + (work.Width - winW) * 0.5;
            double top0 = Math.Min(maxTop, minTop + Math.Min(40.0, (maxTop - minTop) * 0.35));
            double left1 = Math.Max(work.Left + pet.Width * 0.8, work.Left + (work.Width - winW) * 0.25);
            double top1 = Math.Min(maxTop, minTop + (maxTop - minTop) * 0.65);

            try {
                fixture = new Window {
                    Title = "Xiaosiyou climb QA fixture", Width = winW, Height = winH, Left = left0, Top = top0,
                    ShowActivated = false, ShowInTaskbar = false, Topmost = true,
                    Content = new TextBlock { Text = "Temporary offline climb/vault fixture" }
                };
                fixture.Show(); fixture.UpdateLayout();
                hwnd = new WindowInteropHelper(fixture).Handle;
                double baseCycle = Math.Max(1.0, pet.Height * (ClimbCycleSourcePx / 208.0));
                object[] kinds = { Enum.Parse(kt, "WindowTop"), Enum.Parse(kt, "WindowLeft"), Enum.Parse(kt, "WindowRight") };

                for (int attempt = 0; attempt < 2; attempt++) {
                    if (attempt == 1) { fixture.Left = left1; fixture.Top = top1; fixture.UpdateLayout(); }
                    object[] topArgs = { hwnd, toDip, work, Rect.Empty, 0.0, 0.0 };
                    if (!(bool)safeTop.Invoke(tracker, topArgs)) { err = "临时窗口未满足 TryGetWindowSafeTop"; continue; }
                    bounds = (Rect)topArgs[3]; safeL = (double)topArgs[4]; safeR = (double)topArgs[5];
                    double topCornerY = bounds.Top + 6.0 - pet.Height * EdgeContactYRatio;
                    double maxEndY = Math.Min(work.Bottom - pet.Height * FootYRatio - 4.0, bounds.Bottom - 16.0 - pet.Height * EdgeContactYRatio);
                    if (maxEndY - topCornerY < baseCycle * 0.6 || bounds.Top - pet.Height * FootYRatio < work.Top - 8.0) {
                        err = "临时窗口攀爬高度或顶部空间不足"; continue;
                    }
                    double grabY = Math.Min(maxEndY, topCornerY + baseCycle * 1.15) + pet.Height * EdgeContactYRatio;
                    double[] cx = { (safeL + safeR) * 0.5, bounds.Left, bounds.Right }, cy = { bounds.Top, grabY, grabY };
                    bool allOk = true, anyOcc = false;
                    for (int k = 0; k < 3; k++) {
                        resetOcc.Invoke(tracker, null);
                        object tr = track.Invoke(tracker, new object[] { hwnd, kinds[k], cx[k], cy[k], bounds, toDip, work, Rect.Empty });
                        Type rt = tr.GetType();
                        if (!(bool)rt.GetField("IsSupported").GetValue(tr)) {
                            allOk = false;
                            if ((bool)rt.GetField("LostByOcclusion").GetValue(tr)) anyOcc = true;
                            break;
                        }
                    }
                    if (allOk) return true;
                    err = anyOcc ? "临时窗口被置顶窗口遮挡" : "临时窗口边沿不可稳定支撑";
                    if (!anyOcc) break;
                }
            } catch (Exception ex) { err = "创建临时窗异常：" + ex.GetBaseException().Message; }
            if (fixture != null) { try { fixture.Close(); } catch (Exception) { } fixture = null; }
            return false;
        }

        // 统一执行普通跳跃（edgeName 为空）与左右沿攀爬翻窗：共享复位、采样、超时收尾与断言。
        static void RunMotionCheck(Window pet, Type petType, string outfit, string checkName, Rect work,
            IntPtr fixtureHwnd, Rect bounds, double safeL, double safeR, string edgeName, bool sitOnArrive,
            Action<MotionCheckResult> onDone) {
            var result = new MotionCheckResult { Name = checkName, Outfit = outfit };
            bool isClimb = !String.IsNullOrEmpty(edgeName);
            EventHandler onRender = null;
            try {
                double startX, startY, endX = 0.0, endY = 0.0;
                if (!isClimb) {
                    startX = work.Left + Math.Max(0.0, (work.Width - pet.Width) * 0.5);
                    startY = Math.Max(work.Top, work.Bottom - pet.Height * FootYRatio);
                } else {
                    bool isLeft = edgeName == "WindowLeft";
                    endX = (isLeft ? bounds.Left : bounds.Right) - pet.Width * (isLeft ? RightHandXRatio : (1.0 - RightHandXRatio));
                    double baseCycle = Math.Max(1.0, pet.Height * (ClimbCycleSourcePx / 208.0));
                    double topCornerY = bounds.Top + 6.0 - pet.Height * EdgeContactYRatio;
                    double maxEndY = Math.Min(work.Bottom - pet.Height * FootYRatio - 4.0, bounds.Bottom - 16.0 - pet.Height * EdgeContactYRatio);
                    endY = Math.Min(maxEndY, topCornerY + baseCycle * 1.15);
                    startX = isLeft ? Math.Max(work.Left + 4.0, endX - 60.0) : Math.Min(work.Right - pet.Width - 4.0, endX + 60.0);
                    startY = Math.Min(work.Bottom - pet.Height * FootYRatio, endY + 50.0);
                }

                // 统一起点复位，避免残留排队动作或旧物理状态串扰。
                DetachPhysicsIfPresent(pet, petType);
                TrySetField(pet, petType, "quietMode", false); TrySetField(pet, petType, "waiting", 0);
                TrySetField(pet, petType, "afterThinking", null);
                InvokePlay(pet, petType, "idle");
                TrySetField(pet, petType, "queuedAction", null); TrySetField(pet, petType, "releaseOffset", 0);
                InvokeWear(pet, petType, outfit); TrySetField(pet, petType, "gaze", 4);
                pet.Left = startX; pet.Top = startY;
                DetachPhysicsIfPresent(pet, petType);
                InvokeDisplay(pet, petType); pet.UpdateLayout();

                result.StartLeftDip = Math.Round(pet.Left, 2); result.StartTopDip = Math.Round(pet.Top, 2);

                const BindingFlags flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
                object physics = ReadFieldValue(pet, petType, "surfacePhysics");
                var spriteImg = ReadFieldValue(pet, petType, "sprite") as Image;
                var sw = Stopwatch.StartNew();
                if (!isClimb) {
                    InvokePlay(pet, petType, "jumping");
                    TrySetField(pet, petType, "inFollowUp", true);
                } else {
                    Type pt = physics.GetType(), kt = petType.Assembly.GetType("Xiaosiyou.SurfaceKind", true);
                    pt.GetProperty("GravityEnabled", flags).SetValue(physics, true, null);
                    pt.GetProperty("WindowClimbEnabled", flags).SetValue(physics, true, null);
                    pt.GetMethod("StartBallisticJump", flags).Invoke(physics, new object[] {
                        Enum.Parse(kt, edgeName), fixtureHwnd, bounds, endX, endY, true, sitOnArrive
                    });
                    petType.GetMethod("EnterActiveSurfaceAction", flags).Invoke(pet, new object[] { true });
                }

                bool seenJumping = false, seenJumpPose = false, lostSupport = false;
                double minTop = pet.Top, settledSinceMs = -1.0, lastSampleMs = -100.0;
                double timeoutMs = isClimb ? ClimbCheckTimeoutMs : JumpCheckTimeoutMs;
                string prevAction = "", prevState = "", prevVault = "", dispAction = "", physState = "", vaultPhase = "";
                int prevFrame = -999, dispFrame = 0, missingSprite = 0;

                Action<double> sampleNow = delegate(double nowMs) {
                    string curAction = ReadStringField(pet, petType, "action");
                    object clip = ReadFieldValue(pet, petType, "surfacePoseClip");
                    string clipName = clip != null ? ReadStringField(clip, clip.GetType(), "Name") : "";
                    dispAction = (curAction == "surface" && !String.IsNullOrEmpty(clipName)) ? clipName : curAction;
                    dispFrame = curAction == "surface" ? ReadIntField(pet, petType, "surfacePoseFrame") : ReadIntField(pet, petType, "frame");
                    physState = ReadPropStr(physics, "State");
                    vaultPhase = ReadPropStr(physics, "CurrentVaultPhase");

                    if (!String.IsNullOrEmpty(physState) && !result.ObservedStates.Contains(physState)) result.ObservedStates.Add(physState);
                    if (!String.IsNullOrEmpty(vaultPhase) && vaultPhase != "None" && !result.ObservedVaultPhases.Contains(vaultPhase)) result.ObservedVaultPhases.Add(vaultPhase);
                    if (dispAction == "jumping") seenJumping = true;
                    if (physState == "JumpingToSurface") {
                        if (dispAction == "起跳") seenJumpPose = true;
                        if (dispAction == "下落") result.JumpFallCount++;
                    }
                    if (isClimb && physState == "Airborne") lostSupport = true;
                    if (curAction == "落地" || clipName == "落地") result.ExtraLandCount++;
                    if (spriteImg == null || spriteImg.Source == null) missingSprite++;
                    if (pet.Top < minTop) minTop = pet.Top;

                    if (dispAction != prevAction || dispFrame != prevFrame || physState != prevState || vaultPhase != prevVault || nowMs - lastSampleMs >= 40.0) {
                        lastSampleMs = nowMs; prevAction = dispAction; prevFrame = dispFrame; prevState = physState; prevVault = vaultPhase;
                        result.Samples.Add(new MotionSample {
                            ElapsedMs = Math.Round(nowMs, 1), Action = dispAction, PhysicsState = physState, VaultPhase = vaultPhase,
                            Frame = dispFrame, Flipped = IsSpriteFlipped(pet, petType),
                            LeftDip = Math.Round(pet.Left, 2), TopDip = Math.Round(pet.Top, 2)
                        });
                    }
                };

                Action<double, bool> finish = delegate(double nowMs, bool completed) {
                    if (onRender != null) CompositionTarget.Rendering -= onRender;
                    result.TotalMs = Math.Round(nowMs, 1);
                    result.EndLeftDip = Math.Round(pet.Left, 2); result.EndTopDip = Math.Round(pet.Top, 2);
                    result.PeakLiftDip = Math.Round(result.StartTopDip - minTop, 2);
                    result.FinalAction = dispAction; result.FinalPhysicsState = physState;

                    if (!completed) {
                        result.Errors.Add(lostSupport ? "攀爬翻窗中途失去窗口支撑转为下落"
                            : String.Format(CultureInfo.InvariantCulture, "{0} 超时（{1:F0}ms，状态={2}，动作={3}）", checkName, nowMs, physState, dispAction));
                    } else {
                        if (result.ExtraLandCount > 0) result.Errors.Add("出现多余「落地」动作");
                        if (missingSprite > 0) result.Errors.Add("存在空精灵源");
                        if (!isClimb) {
                            if (!seenJumping || result.PeakLiftDip < 15.0) result.Errors.Add("未观察到有效跳跃抬升：" + result.PeakLiftDip);
                            if (Math.Abs(result.EndTopDip - result.StartTopDip) > 2.5 || Math.Abs(result.EndLeftDip - result.StartLeftDip) > 2.5) result.Errors.Add("跳后未回到起跳位");
                            if (result.Samples.Count < 4) result.Errors.Add("采样点数不足");
                        } else {
                            string[] needStates = { "JumpingToSurface", "EdgeHang", "Climbing", "Vaulting" };
                            for (int i = 0; i < needStates.Length; i++)
                                if (!result.ObservedStates.Contains(needStates[i])) result.Errors.Add("缺少状态 " + needStates[i]);
                            if (!result.ObservedVaultPhases.Contains("CornerVault") || !result.ObservedVaultPhases.Contains("TurnToFront")) result.Errors.Add("翻窗缺少 CornerVault/TurnToFront");
                            if (sitOnArrive && !result.ObservedVaultPhases.Contains("SitDown")) result.Errors.Add("坐下翻窗缺少 SitDown");
                            if (!seenJumpPose || result.JumpFallCount > 0) result.Errors.Add("起跳阶段姿态异常（未见起跳或误切下落）");
                            object winObj = ReadProp(physics, "AttachedWindow");
                            if (!(winObj is IntPtr) || (IntPtr)winObj != fixtureHwnd) result.Errors.Add("附着窗口句柄不匹配");
                            double expTop = bounds.Top - pet.Height * (sitOnArrive ? DangleHipYRatio : FootYRatio);
                            if (Math.Abs(result.EndTopDip - expTop) > 4.5) result.Errors.Add(String.Format(CultureInfo.InvariantCulture, "终态高度偏差（{0:F1}!={1:F1}）", result.EndTopDip, expTop));
                            double cx = result.EndLeftDip + pet.Width * 0.5;
                            if (cx < safeL - 6.0 || cx > safeR + 6.0) result.Errors.Add("终态水平超出窗顶安全区");
                            if (result.Samples.Count < 8) result.Errors.Add("采样点数不足");
                        }
                    }

                    result.Passed = result.Errors.Count == 0;
                    // 收尾及超时统一复位物理与动作，避免遗留渲染回调影响后续场景。
                    DetachPhysicsIfPresent(pet, petType);
                    if (!completed) InvokePlay(pet, petType, "idle");
                    onDone(result);
                };

                sampleNow(0.0);
                onRender = delegate {
                    double nowMs = sw.Elapsed.TotalMilliseconds;
                    result.RenderSamples++;
                    sampleNow(nowMs);
                    string surface = isClimb ? ReadPropStr(physics, "AttachedSurface") : "";
                    bool goal = !isClimb ? (seenJumping && dispAction == "idle")
                        : (sitOnArrive ? (physState == "DangleSit" && surface == "WindowTop" && dispAction == "垂腿坐")
                                       : (physState == "Grounded" && surface == "WindowTop" && dispAction == "idle"));
                    if (goal) {
                        if (settledSinceMs < 0.0) settledSinceMs = nowMs;
                        if (nowMs - settledSinceMs >= SettleHoldMs) { finish(nowMs, true); return; }
                    } else settledSinceMs = -1.0;
                    if (lostSupport || nowMs >= timeoutMs) finish(nowMs, false);
                };
                CompositionTarget.Rendering += onRender;
            } catch (Exception ex) {
                if (onRender != null) CompositionTarget.Rendering -= onRender;
                result.Errors.Add(checkName + " 异常：" + ex.GetBaseException().Message);
                DetachPhysicsIfPresent(pet, petType);
                onDone(result);
            }
        }

        static Matrix GetToDip(Window w) {
            PresentationSource src = PresentationSource.FromVisual(w);
            return src != null && src.CompositionTarget != null ? src.CompositionTarget.TransformFromDevice : Matrix.Identity;
        }

        static object ReadProp(object target, string name) {
            PropertyInfo p = target == null ? null : target.GetType().GetProperty(name, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            return p != null ? p.GetValue(target, null) : null;
        }

        static string ReadPropStr(object target, string name) { object v = ReadProp(target, name); return v == null ? "" : v.ToString(); }

        // 切换测试起点或超时收尾时静默中断表面物理并同步几何。
        static void DetachPhysicsIfPresent(Window pet, Type petType) {
            MethodInfo m = petType.GetMethod("InterruptSurface", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            if (m != null) m.Invoke(pet, null);
        }

        static void InvokeDisplay(Window pet, Type petType) {
            MethodInfo m = petType.GetMethod("Display", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
            if (m != null) m.Invoke(pet, null);
        }

        static object ReadFieldValue(object target, Type type, string name) {
            if (target == null || type == null) return null;
            FieldInfo f = type.GetField(name, BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
            return f != null ? f.GetValue(target) : null;
        }

        static void TrySetField(object target, Type type, string name, object value) {
            if (target == null || type == null) return;
            FieldInfo f = type.GetField(name, BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
            if (f != null) f.SetValue(target, value);
        }

        static string ReadStringField(object target, Type type, string name) {
            object v = ReadFieldValue(target, type, name);
            return v == null ? "" : v.ToString();
        }

        static int ReadIntField(object target, Type type, string name) {
            object v = ReadFieldValue(target, type, name);
            return v is int ? (int)v : 0;
        }

        static int ReadDirection(object walkObj) {
            if (walkObj == null) return 0;
            const BindingFlags flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
            Type t = walkObj.GetType();
            FieldInfo f = t.GetField("Direction", flags);
            if (f != null && f.FieldType == typeof(int)) return (int)f.GetValue(walkObj);
            PropertyInfo p = t.GetProperty("Direction", flags);
            if (p != null && p.PropertyType == typeof(int)) return (int)p.GetValue(walkObj, null);
            return 0;
        }

        static void WriteOutputs(string outDir, VerifyReport report) {
            var json = new JavaScriptSerializer { MaxJsonLength = Int32.MaxValue };
            var utf8 = new UTF8Encoding(false);
            File.WriteAllText(Path.Combine(outDir, "report.json"), json.Serialize(report), utf8);
            File.WriteAllText(Path.Combine(outDir, "summary.txt"), BuildSummaryText(report), utf8);
        }

        static string BuildSummaryText(VerifyReport report) {
            var sb = new StringBuilder();
            sb.AppendLine("=== 小丝侑动作实机验收摘要 ===");
            sb.AppendLine("时间：" + report.GeneratedAt);
            sb.AppendLine("程序：" + report.SourceExe + " (" + report.ExeBytes + " 字节)");
            sb.AppendLine("总结果：" + (report.AllPassed ? "通过" : "存在失败"));
            sb.AppendLine("角色 SDK：" + report.CharacterSdkSmoke);
            sb.AppendLine("专注收纳：" + report.FocusInboxSmoke);
            sb.AppendLine("窗口跟踪：" + report.SurfaceTrackingSmoke);
            sb.AppendLine();
            sb.AppendLine("[1] 四套动作资源核验");
            for (int i = 0; i < report.Resources.Count; i++) {
                ResourceAudit r = report.Resources[i];
                sb.AppendLine(String.Format(CultureInfo.InvariantCulture,
                    "  {0,-8} | {1} | 动作图集={2} | 预览格={3} | 六阶段新动作={4}/{5} | 走起转帧={6} | 跑起转帧={7} | 跑首移帧={8}{9}",
                    r.Outfit, r.Passed ? "通过" : "失败", r.CheckedSheets, r.PreviewSlotsVerified,
                    r.Stage6ActionsVerified, Stage6NewActions.Length,
                    r.WalkLeadFrames, r.RunLeadFrames, r.RunFirstMoveFrame,
                    r.Errors.Count > 0 ? " | 错误：" + String.Join("; ", r.Errors.ToArray()) : ""));
            }
            sb.AppendLine();
            sb.AppendLine("[2] WPF 实时同向慢走->小跑->自然停稳");
            for (int i = 0; i < report.Scenarios.Count; i++) {
                ScenarioResult s = report.Scenarios[i];
                sb.AppendLine(String.Format(CultureInfo.InvariantCulture,
                    "  {0,-8} | {1} | 方向={2}({3}) | 请求->小跑={4:F1}ms(首帧f={5}) | 请求->首步态帧={6:F1}ms(f={7}) | 最大帧间隔={8:F1}ms(P95={9:F1}ms) | 小跑->停稳={10:F1}ms | 位移={11:F1}DIP | 拼图={12}{13}",
                    s.Outfit, s.Passed ? "通过" : "失败", s.WalkDirection, s.RunCommand ?? "-",
                    s.RequestToRunActionMs, s.FirstRunFrame,
                    s.RequestToFirstRunStrideMs, s.FirstRunStrideFrame,
                    s.MaxFrameIntervalMs, s.P95FrameIntervalMs,
                    s.RunToSettledMs, s.TotalDisplacementDip, s.SheetFile ?? "-",
                    s.Errors.Count > 0 ? " | 错误：" + String.Join("; ", s.Errors.ToArray()) : ""));
            }
            sb.AppendLine();
            sb.AppendLine("[3] WPF 实时跳跃与左右翻窗验收（首套）");
            for (int i = 0; i < report.MotionChecks.Count; i++) {
                MotionCheckResult m = report.MotionChecks[i];
                sb.AppendLine(String.Format(CultureInfo.InvariantCulture,
                    "  {0,-16} | {1} | 服装={2} | 耗时={3:F1}ms | 终态={4}/{5} | 多余落地={6} | 样本={7}{8}",
                    m.Name, m.Passed ? "通过" : "失败", m.Outfit, m.TotalMs,
                    m.FinalPhysicsState ?? "-", m.FinalAction ?? "-",
                    m.ExtraLandCount, m.Samples.Count,
                    m.Errors.Count > 0 ? " | 错误：" + String.Join("; ", m.Errors.ToArray()) : ""));
            }
            return sb.ToString();
        }

        // 与旧版 report.json 对比关键响应指标并输出 compare.txt。
        static void CompareWithBaseline(string baselinePath, string outDir, VerifyReport current) {
            string oldReportPath = File.Exists(baselinePath) ? baselinePath : Path.Combine(baselinePath, "report.json");
            if (!File.Exists(oldReportPath)) {
                Console.WriteLine("对比跳过：未找到旧版报告 " + oldReportPath);
                return;
            }
            try {
                var json = new JavaScriptSerializer { MaxJsonLength = Int32.MaxValue };
                var oldRep = json.Deserialize<VerifyReport>(File.ReadAllText(oldReportPath, Encoding.UTF8));
                if (oldRep == null || oldRep.Scenarios == null) {
                    Console.WriteLine("对比跳过：旧版报告内容为空 " + oldReportPath);
                    return;
                }

                var oldMap = new Dictionary<string, ScenarioResult>();
                for (int i = 0; i < oldRep.Scenarios.Count; i++) {
                    ScenarioResult item = oldRep.Scenarios[i];
                    if (item != null && !String.IsNullOrEmpty(item.Outfit)) oldMap[item.Outfit] = item;
                }

                var sb = new StringBuilder();
                sb.AppendLine("=== 新旧版本实机动作对比 ===");
                sb.AppendLine("旧版：" + (oldRep.SourceExe ?? "") + " (" + (oldRep.GeneratedAt ?? "") + ")");
                sb.AppendLine("新版：" + (current.SourceExe ?? "") + " (" + (current.GeneratedAt ?? "") + ")");
                sb.AppendLine();
                sb.AppendLine("服装     | 方向 | 请求->小跑(ms)      | 请求->首步态帧(ms)  | 首帧号   | 最大帧间隔(ms)   | 小跑->停稳(ms)    | 总位移(DIP)     | 通过");
                sb.AppendLine("---------+------+---------------------+---------------------+----------+------------------+-------------------+-----------------+-----");

                for (int i = 0; i < current.Scenarios.Count; i++) {
                    ScenarioResult n = current.Scenarios[i];
                    ScenarioResult o;
                    if (!oldMap.TryGetValue(n.Outfit, out o)) continue;
                    double dAct = Math.Round(n.RequestToRunActionMs - o.RequestToRunActionMs, 1);
                    double dStr = Math.Round(n.RequestToFirstRunStrideMs - o.RequestToFirstRunStrideMs, 1);
                    double dMax = Math.Round(n.MaxFrameIntervalMs - o.MaxFrameIntervalMs, 1);
                    double dSet = Math.Round(n.RunToSettledMs - o.RunToSettledMs, 1);
                    sb.AppendLine(String.Format(CultureInfo.InvariantCulture,
                        "{0,-8} | {1,4} | {2,6:F1}->{3,6:F1}({4:+0.0;-0.0;0.0}) | {5,6:F1}->{6,6:F1}({7:+0.0;-0.0;0.0}) | {8,3}->{9,-3} | {10,5:F1}->{11,5:F1}({12:+0.0;-0.0;0.0}) | {13,6:F1}->{14,6:F1}({15:+0.0;-0.0;0.0}) | {16,6:F1}->{17,6:F1} | {18}->{19}",
                        n.Outfit, n.WalkDirection,
                        o.RequestToRunActionMs, n.RequestToRunActionMs, dAct,
                        o.RequestToFirstRunStrideMs, n.RequestToFirstRunStrideMs, dStr,
                        o.FirstRunFrame, n.FirstRunFrame,
                        o.MaxFrameIntervalMs, n.MaxFrameIntervalMs, dMax,
                        o.RunToSettledMs, n.RunToSettledMs, dSet,
                        o.TotalDisplacementDip, n.TotalDisplacementDip,
                        o.Passed ? "是" : "否", n.Passed ? "是" : "否"));
                }

                string text = sb.ToString();
                File.WriteAllText(Path.Combine(outDir, "compare.txt"), text, new UTF8Encoding(false));
                Console.WriteLine(text);
            } catch (Exception ex) {
                Console.WriteLine("对比失败：" + ex.Message);
            }
        }
    }
}
