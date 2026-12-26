// 固定读取用户选择的窗口，优先取可见正文，必要时对窗口画面做本地 OCR。
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Automation;
using Windows.Globalization;
using Windows.Graphics.Imaging;
using Windows.Media.Ocr;
using Windows.Storage.Streams;

namespace Xiaosiyou {
    class TargetWindow {
        public IntPtr Handle;
        public uint ProcessId;
        public string Title;
        public override string ToString() { return Title; }
    }
    class WindowReadResult {
        public string Text;
        public bool UsedOcr;
        public int LineCount;
    }
    static class WindowReader {
        delegate bool VisitWindow(IntPtr handle, IntPtr state);
        [DllImport("user32.dll")] static extern bool EnumWindows(VisitWindow visit, IntPtr state);
        [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr handle);
        [DllImport("user32.dll")] static extern bool IsIconic(IntPtr handle);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetWindowText(IntPtr handle, StringBuilder text, int size);
        [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr handle, out uint id);
        const int TextLimit = 12000;

        public static List<TargetWindow> List() {
            var result = new List<TargetWindow>();
            int self = Process.GetCurrentProcess().Id;
            EnumWindows(delegate(IntPtr handle, IntPtr state) {
                uint process; GetWindowThreadProcessId(handle, out process);
                if (process == self || !IsWindowVisible(handle)) return true;
                var title = new StringBuilder(512);
                if (GetWindowText(handle, title, title.Capacity) > 0)
                    result.Add(new TargetWindow { Handle = handle, ProcessId = process, Title = title.ToString() });
                return true;
            }, IntPtr.Zero);
            return result;
        }
        static void Check(TargetWindow target) {
            uint process;
            if (GetWindowThreadProcessId(target.Handle, out process) == 0 || process != target.ProcessId || !IsWindowVisible(target.Handle))
                throw new InvalidOperationException("所选窗口已关闭，请重新选择窗口。");
            if (IsIconic(target.Handle)) throw new InvalidOperationException("请先还原所选窗口，再提问。");
        }
        public static string CurrentTitle(TargetWindow target) {
            Check(target);
            var title = new StringBuilder(512);
            return GetWindowText(target.Handle, title, title.Capacity) > 0 ? title.ToString() : target.Title;
        }
        internal static string NormalizeLineBreaks(string text) {
            if (String.IsNullOrEmpty(text)) return "";
            return text.Replace("\uFFFC", "").Replace("\r\n", "\n").Replace('\r', '\n').Trim('\n', ' ', '\t');
        }
        static string VisibleText(TargetWindow target) {
            var root = AutomationElement.FromHandle(target.Handle);
            var fields = root.FindAll(TreeScope.Subtree, new OrCondition(
                new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Document),
                new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Edit)));
            string best = "";
            foreach (AutomationElement field in fields) {
                object provider;
                var bounds = field.Current.BoundingRectangle;
                // 排除地址栏、搜索框和不可见标签页，只读取多行正文区域。
                if (field.Current.IsOffscreen || field.Current.IsPassword || bounds.Height < 64 || bounds.Width < 100) continue;
                string value = "";
                if (field.TryGetCurrentPattern(TextPattern.Pattern, out provider)) {
                    var body = new StringBuilder();
                    foreach (var range in ((TextPattern)provider).GetVisibleRanges()) {
                        if (body.Length >= TextLimit) break;
                        string chunk = range.GetText(TextLimit - body.Length);
                        if (body.Length > 0 && chunk.Length > 0 && body[body.Length - 1] != '\n' && body[body.Length - 1] != '\r')
                            body.Append('\n');
                        body.Append(chunk);
                    }
                    value = NormalizeLineBreaks(body.ToString());
                }
                if (value.Length == 0 && field.TryGetCurrentPattern(ValuePattern.Pattern, out provider)) {
                    value = NormalizeLineBreaks(((ValuePattern)provider).Current.Value);
                }
                if (value.Length > best.Length) best = value;
            }
            return best;
        }
        public static Task<byte[]> Capture(TargetWindow target) {
            Check(target);
            return WindowCapture.OneFrame(target.Handle);
        }
        internal static async Task<string> Recognize(byte[] png, bool positions=false) {
            var engine = OcrEngine.TryCreateFromLanguage(new Language("zh-Hans")) ?? OcrEngine.TryCreateFromUserProfileLanguages();
            if (engine == null) throw new InvalidOperationException("请在 Windows 语言设置中安装中文或英文的文字识别组件。");
            using (var stream = new InMemoryRandomAccessStream()) {
                using (var writer = new DataWriter(stream)) {
                    writer.WriteBytes(png);
                    await writer.StoreAsync();
                    writer.DetachStream();
                }
                stream.Seek(0);
                var decoder = await BitmapDecoder.CreateAsync(stream);
                double scale = Math.Min(1, (double)OcrEngine.MaxImageDimension / Math.Max(decoder.PixelWidth, decoder.PixelHeight));
                var transform = new BitmapTransform { ScaledWidth = (uint)Math.Max(1, decoder.PixelWidth * scale),
                    ScaledHeight = (uint)Math.Max(1, decoder.PixelHeight * scale) };
                using (var bitmap = await decoder.GetSoftwareBitmapAsync(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Ignore,
                    transform, ExifOrientationMode.IgnoreExifOrientation, ColorManagementMode.DoNotColorManage)) {
                    var result = await engine.RecognizeAsync(bitmap);
                    if (positions) {
                        return String.Join("\n", result.Lines.SelectMany(line=>line.Words).Take(250).Select(word=>{
                            var box=word.BoundingRect;
                            return Math.Round((box.X+box.Width/2)/scale)+","+Math.Round((box.Y+box.Height/2)/scale)+" "+word.Text;
                        }));
                    }
                    return String.Join("\n", result.Lines.Select(line => line.Text)).Trim();
                }
            }
        }
        public static async Task<WindowReadResult> ReadDetailed(TargetWindow target, bool forceOcr) {
            Check(target);
            string text = "";
            bool usedOcr = false;
            if (!forceOcr) {
                try { text = VisibleText(target); }
                catch (ElementNotAvailableException) { }
                catch (InvalidOperationException) { }
                catch (COMException) { }
            }
            if (text.Length == 0) {
                text = NormalizeLineBreaks(await Recognize(await Capture(target)));
                usedOcr = true;
            }
            if (text.Length == 0) throw new InvalidOperationException("没有读到窗口文字。请显示需要阅读的段落，或使用「看图提问」。");
            if (text.Length > TextLimit) text = text.Substring(0, TextLimit);
            return new WindowReadResult {
                Text = text,
                UsedOcr = usedOcr,
                LineCount = text.Split('\n').Length
            };
        }
        public static async Task<string> Read(TargetWindow target, bool forceOcr) {
            return (await ReadDetailed(target, forceOcr)).Text;
        }
    }
}
