// 离线回归：仅操作独立样例，不读取实际配置或调用 API。
using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;

namespace Xiaosiyou {
    static class Regression {
        static void Check(bool ok, string name) {
            if (!ok) throw new Exception(name);
        }

        static void CheckHistory() {
            var history = Enumerable.Range(0,24).Select(n=>new Line { role="user",content="测试内容"+n }).ToList();
            Check(HistorySummary.Extract(history)=="","24 条原文边界");
            history.Insert(0,new Line {role="user",content="决定采用方案甲。"});
            Check(HistorySummary.Extract(history)=="你：决定采用方案甲。","摘要隔离近期正文");
        }

        static void CheckStorage(string path) {
            var store = new LocalChat(path);
            var files = new Conversations(store);
            var first = files.Create("测试");
            files.Append(first,"user","首问\n## 小丝侑\n正文");
            Check(first.Lines.Single().content.Contains("## 小丝侑"),"消息标题转义");
            var second = files.Create("首问");
            Check(second.ToString()=="首问（2）","同名处理");
            files.TogglePin(first);
            files.Append(second,"user","其他");
            Check(files.Items.First()==first,"置顶顺序");
            File.Move(first.FilePath, Path.Combine(files.Folder,"改名.md"));
            files.Refresh();
            Check(first.Pinned && first.ToString()=="改名","外部改名");
            File.Delete(first.FilePath);
            files.Refresh();
            Check(!files.Items.Contains(first),"外部删除");
            Check(store.Remember("偏好") && !store.Remember("偏好"),"记忆去重");
            FocusLog.Record(store,"练习",25,4,3);
            FocusLog.Record(store,"阅读",15,0,0);
            var entries=store.Json.Deserialize<FocusEntry[]>(File.ReadAllText(Path.Combine(path,"focus-log.json")));
            Check(entries[0].Rate==75 && entries[1].Rate==null,"未巡检不虚报专注率");
            DateTime today=DateTime.Today;
            Check(FocusLog.Streak(new[]{today,today.AddDays(-1),today.AddDays(-3)},today)==2,"连续打卡");
        }

        static void CheckFocus() {
            var plan = new FocusConfig { ShortBreak = 3, LongBreak = 12, Goal = "阅读" };
            for (int i = 1; i <= 9; i++) {
                var rest = plan.BreakAfter(i);
                Check(rest.Minutes == (i == 4 || i == 8 ? 12 : 3) && rest.MaxIntervalSec == 0, "休息时长和巡检");
            }
            Check(plan.Goal == "阅读" && plan.MaxIntervalSec == 600, "保留循环配置");
            int remaining;
            Check(Pet.PoseAt(new[] {30, 30, 120}, 77, out remaining) == 2 && remaining == 103, "跳帧后按时间定位");
            Func<string,FocusVerdict> parse = text=>FocusGuard.BuildVerdict(IntPtr.Zero,"","","",text);
            Check(parse("STATUS: FOCUS").Checked && !parse("STATUS: FOCUS").IsSlacking,"专注");
            Check(parse("STATUS：SLACK\nCOMMENT: 提醒").IsSlacking,"分心");
            foreach(var value in new[]{"","STATUS: FOCUS or SLACK","STATUS: SLACK\nSTATUS: FOCUS"})
                Check(!parse(value).Checked,"无效判断");
        }

        static void CheckStride() {
            foreach (string outfit in new[] {"original","white","navy","star"}) {
                foreach (var motion in new[] { PetGesture.Walk, PetGesture.Run }) {
                    string track = outfit + (motion == PetGesture.Run ? "-run" : "");
                    var path = PetWalk.Create(track, 500, 500, 1, motion.Delays, new Random(1), -1);
                    int frame;
                    double before = path.Sample(280, out frame);
                    int full = path.Duration;
                    path.StopAfterStride(280);
                    Check(path.Duration < full && path.Sample(280, out frame) == before, "切换动作不跳位");
                    double last = 0;
                    for (int ms = 0; ms <= path.Duration; ms += 10) {
                        double x = path.Sample(ms, out frame);
                        Check(x <= last && x >= -500 && frame < motion.Frames.Length, "左向位移和帧序");
                        last = x;
                    }
                    Check(frame == motion.Frames.Length - 1, "收步回正");
                }
            }
        }

        static void CheckMarkdown() {
            Theme.Initialize(new Application());
            Check(MathText.Symbol("alpha")=="α","希腊字母");
            var para = (StackPanel)MarkdownView.Render("推导 $x_i^2$ 与 `$x$`",false);
            var inlines = ((TextBlock)para.Children[0]).Inlines;
            Check(inlines.OfType<InlineUIContainer>().Count()==1 && inlines.OfType<Span>().Any(),"行内公式与代码");
            var display = (StackPanel)MarkdownView.Render("$$\n"+@"\frac{a}{b}+\begin{bmatrix}1&2\\3&4\end{bmatrix}"+"\n$$",false);
            var formula = (TextBlock)((ScrollViewer)display.Children[0]).Content;
            Check(formula.Inlines.OfType<InlineUIContainer>().Count()==2,"分式和矩阵");
            display.Measure(new Size(480,Double.PositiveInfinity));
            Check(display.DesiredSize.Height>0,"公式布局");
            var price = (TextBox)MarkdownView.Render("单价 $5 和 $8",false);
            Check(price.Text == "单价 $5 和 $8","金额");
            Check(WindowReader.NormalizeLineBreaks("编号314\r梨") == "编号314\n梨","换行标准化");
            Check(WindowReader.NormalizeLineBreaks("编号314\r\n梨\r\n").Split('\n').Length == 2,"两行保留");
            string streamNorm = MarkdownView.NormalizeStreamingMarkdown("正在生成 **步骤一");
            Check(!streamNorm.Contains("**"),"流式未闭合粗体去星号");
            string fenceNorm = MarkdownView.NormalizeStreamingMarkdown("```python\nprint(1)");
            Check(fenceNorm.EndsWith("\n```"),"流式未闭合代码块自动封口");
            var hl = (StackPanel)MarkdownView.Render("测试 314 命中", false, "314", null);
            var hlTb = (TextBlock)hl.Children[0];
            Check(hlTb.Inlines.OfType<Run>().Any(r => r.Text == "314" && r.FontWeight == FontWeights.Bold),"搜索高亮");
            string expanded, err;
            Check(ChatWindow.ExpandShortcut("/润色：今天去了超市买东西感觉还行", false, false, false, false, out expanded, out err) && err == null && expanded.Contains("实质性改写润色"),"润色全角冒号展开");
            Check(ChatWindow.ExpandShortcut("/润色 正式 测试文本", false, false, false, false, out expanded, out err) && err == null && expanded.Contains("专业正式") && expanded.Contains("测试文本"),"润色风格展开");
            Check(ChatWindow.ExpandShortcut("/润色", false, false, false, false, out expanded, out err) && err != null,"空润色提示");
            var badImg = (StackPanel)MarkdownView.Render("![越界](附件/../secret.png)", true, null, Path.GetTempPath());
            Check(((Border)badImg.Children[0]).Child is StackPanel,"阻止附件目录越界");
        }

        static void CheckAssistant(string root) {
            var store=new LocalChat(root);
            string first=DeskJob.Inside(root,"draft.txt"), second=DeskJob.Inside(root,"moved.txt");
            bool denied=false;
            try { DeskJob.Inside(root,@"..\external.txt"); } catch(InvalidOperationException) {denied=true;}
            Check(denied,"目录越界");
            File.WriteAllText(first,"sample");
            var record=new DeskRecord{Goal="样例",Folder=root};
            var job=new DeskJob(store,record,false,false);
            AssistantDesk.Current=job;
            var token=System.Threading.CancellationToken.None;
            Check(job.Files(new DeskStep{tool="list",target=""},token).GetAwaiter().GetResult().Contains("draft.txt"),"列出工作目录");
            job.Files(new DeskStep{tool="move",target="draft.txt",value="moved.txt"},token).GetAwaiter().GetResult();
            var item=record.Changes[0];
            File.WriteAllText(first,"new");
            try { DeskJob.Undo(item); } catch(InvalidOperationException) {}
            Check(File.ReadAllText(first)=="new" && File.Exists(second),"撤销冲突");
            File.Delete(first);
            DeskJob.Undo(item);
            Check(File.ReadAllText(first)=="sample" && !File.Exists(second),"撤销原路径");
            Check(DeskJob.PublicLink("https://example.org/").Host=="example.org","公开链接");
            denied=false;
            try {DeskJob.PublicLink("file:///example");} catch(InvalidOperationException){denied=true;}
            Check(denied,"拒绝非网页协议");
            foreach(var ext in new[]{"docx","xlsx","pptx"}) {
                string output=Path.Combine(root,"sample."+ext);
                OfficeFile.Create(output,"标题\n第一行\t20\n---\n第二页\n---\n第三页",System.Threading.CancellationToken.None);
                Check(new FileInfo(output).Length>0,"生成 "+ext);
            }
            AssistantDesk.WriteRecord(store,record);
            string commandOutput=TaskProcess.Execute(root,"Write-Output '中文测试'",System.Threading.CancellationToken.None);
            Check(commandOutput.Contains("中文测试"),"命令中文输出 "+commandOutput);
            AssistantDesk.UserInput();
            bool cancelled=false;
            try { job.Check(System.Threading.CancellationToken.None); } catch(OperationCanceledException) {cancelled=true;}
            Check(cancelled && job.Paused,"用户接管");
            job.Paused=false;AssistantDesk.Emergency();
            Check(job.Ended && AssistantDesk.Stopped,"急停");
            AssistantDesk.Current=null;
        }

        [STAThread]
        public static int Main() {
            string root=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"test-"+Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root);
            try {
                CheckHistory(); CheckStorage(root); CheckFocus(); CheckStride(); CheckAssistant(root); CheckMarkdown();
                Console.WriteLine("History, conversations, focus, stride, assistant, Markdown OK");
                return 0;
            } catch(Exception error) { Console.Error.WriteLine(error); return 1; }
            finally { Directory.Delete(root,true); }
        }
    }
}
