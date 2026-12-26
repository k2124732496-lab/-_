// 所有对话共用的任务队列、独立悬浮条、授权与停止逻辑。
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using System.Diagnostics;
using System.IO;

namespace Xiaosiyou {
    static partial class AssistantDesk {
        public static volatile DeskJob Current;
        static readonly Queue<DeskJob> queue=new Queue<DeskJob>();
        static readonly List<DeskJob> parallel=new List<DeskJob>();
        static volatile bool hold, emergency;
        static AssistantInput input;
        static Window bar, question;
        static TextBlock status;
        static Button resume;
        static string last="";
        static bool running;
        public static bool Stopped { get { return emergency; } }
        public static bool Busy { get { return Current!=null; } }
        static void Dispatch(Action action) {
            var app=Application.Current;
            if(app!=null && !app.Dispatcher.HasShutdownStarted)
                app.Dispatcher.BeginInvoke(DispatcherPriority.Send,action);
        }
        public static void UserInput() {
            var job=Current;
            if(job==null || job.Paused || job.Asking || job.Ended) return;
            job.Paused=true;
            hold=true;
            Dispatch(delegate {
                if(Current==job && job.Paused) Help(job,"已手动接管，检查当前窗口后点继续。");
            });
        }
        public static void Emergency() {
            emergency=true;
            var job=Current;
            if(job!=null) job.Ended=true;
            Dispatch(CancelAll);
        }
        static void CancelAll() {
            hold=true;
            while(queue.Count>0) Stop(queue.Dequeue());
            foreach(var job in parallel.ToArray()) Stop(job);
            if(Current!=null) Stop(Current);
            if(question!=null) question.Close();
            last="已急停 · 所有授权已撤销";
            Refresh();
        }
        public static void Reject(DeskJob job) {
            hold=true;
            last="已拒绝并终止当前任务，队列已暂停";
            Stop(job);
        }
        static void Stop(DeskJob job) {
            job.Ended=true;
            if(job.Request!=null) job.Request.Cancel();
            job.Forget();
            job.Record.State="已终止";
            Save(job);
            if(job==Current && !running) Current=null;
        }
        public static void Shutdown() {
            emergency=true; CancelAll();
            if(bar!=null) bar.Close();
            else if(input!=null) input.Close();
        }
        public static void Help(DeskJob job,string why) {
            if(job.Ended) return;
            job.Paused=true; hold=true;
            if(job.Request!=null) job.Request.Cancel();
            job.Status=why??"请接管";
            job.Record.State="已暂停"; Save(job); Refresh();
        }
        public static bool Confirm(DeskJob job,string label,string detail) {
            var panel=new StackPanel();
            var win=Ui.Dialog(null,label,530,panel);
            question=win;
            win.Topmost=true;
            panel.Children.Add(Ui.MutedLabel("当前任务 · "+job.Record.Goal));
            panel.Children.Add(new TextBox{Text=detail,IsReadOnly=true,TextWrapping=TextWrapping.Wrap,
                MaxHeight=360,VerticalScrollBarVisibility=ScrollBarVisibility.Auto});
            panel.Children.Add(Ui.Button("拒绝并终止本任务",delegate {win.DialogResult=false;}));
            panel.Children.Add(Ui.Button("仅允许这一次",delegate {win.DialogResult=true;},true));
            try { return win.ShowDialog()==true; } finally {question=null;}
        }
        public static void Refresh() {
            if(bar==null) return;
            var job=Current;
            status.Text=(job==null?last:job.Record.Goal+"\n"+(job.Paused?"暂停 · ":"")+job.Status)+
                "\n等待 "+queue.Count+"  ·  后台 "+parallel.Count+"  ·  急停 "+input.Shortcut;
            resume.IsEnabled=hold && !running && (Current!=null || queue.Count>0);
        }
        static void ShowBar() {
            if(bar==null) {
                var work=SystemParameters.WorkArea;
                var panel=new StackPanel{Margin=new Thickness(12)};
                bar=new Window{Title="小丝侑 · 电脑助手",Width=396,SizeToContent=SizeToContent.Height,
                    Left=Math.Max(work.Left,work.Right-410),Top=work.Top+12,Topmost=true,
                    ShowActivated=false,ResizeMode=ResizeMode.NoResize,Background=Theme.Paper,Content=panel};
                status=Ui.Label(""); status.MaxHeight=104;
                panel.Children.Add(status);
                var row=new WrapPanel();
                row.Children.Add(Ui.Button("暂停",delegate {if(Current!=null) Help(Current,"等待手动继续");}));
                resume=Ui.Button("继续",delegate {
                    if(running || emergency) return;
                    hold=false;
                    if(Current!=null) { Current.Paused=false; Current.Forget(); Current.Target=null; Current.Status="重新核对目标窗口"; }
                    Pump();
                },true);
                row.Children.Add(resume);
                row.Children.Add(Ui.Button("终止当前",delegate {
                    hold=true;
                    if(Current!=null) Stop(Current);
                    if(question!=null) question.Close();
                    last="当前已终止"; Refresh();
                }));
                var stop=Ui.Button("全部急停",delegate { Emergency(); });
                stop.Foreground=Theme.Danger;
                row.Children.Add(stop);
                panel.Children.Add(row);
                bar.Closing+=delegate(object sender,System.ComponentModel.CancelEventArgs e) {
                    if(Current!=null || queue.Count>0 || parallel.Count>0) {e.Cancel=true; Emergency();}
                };
                bar.Closed+=delegate { bar=null; if(input!=null) { input.Close(); input=null; } };
                bar.Show();
            }
            Refresh();
        }
        static void Pump() {
            if(hold || running || emergency) {Refresh();return;}
            if(Current==null && queue.Count>0) Current=queue.Dequeue();
            if(Current!=null) Execute(Current);
            else Refresh();
        }
        static async void Execute(DeskJob job) {
            if(!job.Background) running=true;
            job.Request=new CancellationTokenSource();
            var token=job.Request.Token;
            var clock=Stopwatch.StartNew();
            job.Record.State="执行中";
            try {
                job.Report("准备执行");
                await Task.Delay(350,token);
                await job.Run(token);
                job.Check(token);
                job.Record.State="已结束";
                last=job.Output;
            } catch(OperationCanceledException) {
                if(!job.Ended && !job.Paused) job.Record.State="已取消";
            } catch(Exception ex) {
                job.Record.State="失败"; last=ex.GetBaseException().Message;
            } finally {
                job.Record.Seconds+=(int)clock.Elapsed.TotalSeconds;
                job.Request.Dispose(); job.Request=null;
                if(job.Ended) job.Record.State="已终止";
                Save(job);
                if(job.Background) parallel.Remove(job);
                else {
                    running=false;
                    if(!job.Paused || job.Ended) Current=null;
                }
                if(job.Ended || !job.Paused) job.Forget();
                if(!job.Ended && !job.Paused) ShowResult(job);
                Pump();
            }
        }
        static void ShowResult(DeskJob job) {
            var win = new Window {
                Title = "任务报告 · " + job.Record.State,
                Width = 540,
                Height = 460,
                MinWidth = 380,
                MinHeight = 300,
                WindowStartupLocation = WindowStartupLocation.CenterScreen,
                ShowActivated = true
            };
            var shell = Theme.AttachChrome(win, 40, true);
            win.Content = shell;

            var dock = new DockPanel();
            shell.Child = dock;

            var topBar = new Border {
                Height = 40,
                Background = Theme.Paper,
                BorderBrush = Theme.Border,
                BorderThickness = new Thickness(0, 0, 0, 1),
                Padding = new Thickness(16, 0, 8, 0)
            };
            DockPanel.SetDock(topBar, Dock.Top);
            dock.Children.Add(topBar);

            var topRow = new DockPanel { VerticalAlignment = VerticalAlignment.Center };
            topBar.Child = topRow;

            bool userPinned = false;
            var rightBtns = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            DockPanel.SetDock(rightBtns, Dock.Right);
            topRow.Children.Add(rightBtns);

            var pinBtn = Theme.IconBtn("pin", "置顶任务报告", null, false, 28, 12);
            pinBtn.Click += delegate {
                userPinned = !userPinned;
                win.Topmost = userPinned;
                pinBtn.Background = userPinned ? Theme.AccentSoft : Brushes.Transparent;
                pinBtn.Content = Theme.Icon("pin", 12, userPinned ? Theme.AccentInk : Theme.Muted);
            };
            Theme.ChromeInteractive(pinBtn);
            rightBtns.Children.Add(pinBtn);

            var closeBtn = Theme.IconBtn("close", "关闭", delegate { win.Close(); }, true, 28, 12);
            Theme.ChromeInteractive(closeBtn);
            rightBtns.Children.Add(closeBtn);

            topRow.Children.Add(new TextBlock {
                Text = "任务报告 · " + job.Record.State,
                FontFamily = Theme.SerifFont,
                FontSize = 15,
                FontWeight = FontWeights.SemiBold,
                Foreground = Theme.Ink,
                VerticalAlignment = VerticalAlignment.Center
            });

            var footer = new StackPanel {
                Orientation = Orientation.Horizontal,
                HorizontalAlignment = HorizontalAlignment.Right,
                Margin = new Thickness(16, 8, 16, 14)
            };
            DockPanel.SetDock(footer, Dock.Bottom);
            if (!String.IsNullOrEmpty(job.Record.Folder) && Directory.Exists(job.Record.Folder)) {
                footer.Children.Add(Ui.Button("打开工作目录", delegate {
                    try { Process.Start("explorer.exe", "\"" + job.Record.Folder + "\""); } catch (Exception) { }
                }));
            }
            var okBtn = Ui.Button("关闭", delegate { win.Close(); }, true);
            okBtn.Margin = new Thickness(6, 2, 0, 2);
            footer.Children.Add(okBtn);
            dock.Children.Add(footer);

            var panel = new StackPanel { Margin = new Thickness(18, 14, 18, 6) };
            panel.Children.Add(new TextBlock {
                Text = job.Record.Goal,
                FontSize = 14,
                FontWeight = FontWeights.SemiBold,
                Foreground = Theme.Ink,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 0, 0, 4)
            });
            panel.Children.Add(Ui.MutedLabel(job.Record.Seconds + " 秒 · " + job.Record.Steps.Count + " 步"));

            var bodyCard = new Border {
                Background = Theme.Surface,
                BorderBrush = Theme.Border,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(10),
                Padding = new Thickness(12, 10, 12, 10),
                Margin = new Thickness(0, 4, 0, 10),
                Child = MarkdownView.Render(last, false)
            };
            panel.Children.Add(bodyCard);

            if (job.Record.Steps.Count > 0) {
                panel.Children.Add(Ui.MutedLabel("执行记录"));
                panel.Children.Add(new TextBox {
                    Text = String.Join("\n", job.Record.Steps),
                    IsReadOnly = true,
                    TextWrapping = TextWrapping.Wrap,
                    FontFamily = Theme.MonoFont,
                    FontSize = 12,
                    MaxHeight = 160,
                    VerticalScrollBarVisibility = ScrollBarVisibility.Auto
                });
            }

            dock.Children.Add(new ScrollViewer {
                Content = panel,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled
            });

            // 启动时强制浮到聊天窗与目标应用之前，待空闲后再解除临时置顶以免一直遮挡其他窗口。
            win.Topmost = true;
            win.Show();
            win.Activate();
            win.Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, new Action(delegate {
                if (win.IsVisible && !userPinned) win.Topmost = false;
            }));
        }
        public static void Save(DeskJob job) { Persist(job); }
        static partial void Persist(DeskJob job);
        static partial void Options(StackPanel panel,DeskRecord record);
        static partial void History(StackPanel panel,Window win,LocalChat store,Conversation conversation);
        static partial void BackgroundOption(StackPanel panel,CheckBox box);
        public static void Open(Window owner,LocalChat store,Conversation conversation,string goal) {
            var record=new DeskRecord{Conversation=conversation.Id};
            var panel=new StackPanel();
            var win=Ui.Dialog(owner,"电脑助手 · 单次任务",520,panel);
            panel.Children.Add(Ui.Label("希望小丝侑完成什么？"));
            var task=new TextBox{Text=goal,AcceptsReturn=true,TextWrapping=TextWrapping.Wrap,Height=88,
                VerticalScrollBarVisibility=ScrollBarVisibility.Auto};
            panel.Children.Add(task);
            var background=new CheckBox{Content="仅后台文字分析，不操作电脑"};
            BackgroundOption(panel,background);
            Options(panel,record);
            var vision=new CheckBox{Content="允许本次多次发送目标窗口截图",IsEnabled=FocusGuard.HasEndpoint(store.Settings.Vision)};
            panel.Children.Add(vision);
            panel.Children.Add(Ui.MutedLabel("生成计划时向文字模型发送任务。授权后会发送目录路径、相关文件名与窗口文字，必要时在本地截图识字。请勿输入密码或验证码。"));
            var planHost = new ContentControl();
            var planMeta = Ui.MutedLabel("");
            planMeta.Visibility = Visibility.Collapsed;
            var planCard = new Border {
                Background = Theme.Surface,
                BorderBrush = Theme.Border,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(10),
                Padding = new Thickness(12, 9, 12, 9),
                Margin = new Thickness(0, 6, 0, 8),
                Visibility = Visibility.Collapsed,
                Child = new StackPanel {
                    Children = {
                        new ScrollViewer { Content = planHost, MaxHeight = 220, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled },
                        planMeta
                    }
                }
            };
            panel.Children.Add(planCard);
            DeskJob approved=null;
            string approvedFolder=null;
            var start=Ui.Button("授权并加入队列",delegate {
                if(approved==null || task.Text.Trim()!=record.Goal || approvedFolder!=record.Folder) {Ui.Alert(win,"请重新预览","任务内容已变更。");return;}
                if(input==null) input=new AssistantInput();
                if(!input.Available || input.Shortcut==null) {
                    Ui.Alert(win,"未能启用接管或急停键","请释放 Ctrl+Alt+Esc 或 Ctrl+Alt+F11 后重启桌宠。");return;
                }
                var job=approved;
                if(emergency && (Current!=null || parallel.Count>0)) return;
                if(emergency || (Current==null && queue.Count==0)) {emergency=false;hold=false;}
                win.DialogResult=true;
                ShowBar();
                if(job.Background) {parallel.Add(job);Execute(job);}
                else {queue.Enqueue(job);Pump();}
            },true);
            start.IsEnabled=false;
            RoutedEventHandler invalidate=delegate { start.IsEnabled=false; approved=null; };
            task.TextChanged+=delegate {start.IsEnabled=false;};
            vision.Click+=invalidate; background.Click+=invalidate;
            var preview=Ui.Button("生成计划",delegate {});
            preview.Click+=async delegate {
                string text=task.Text.Trim();
                if(text=="") return;
                preview.IsEnabled=false; start.IsEnabled=false;
                try {
                    var job=new DeskJob(store,record,vision.IsChecked==true,background.IsChecked==true);
                    var model=job.Text;
                    string folder=record.Folder;
                    planCard.Visibility = Visibility.Visible;
                    planHost.Content = Ui.MutedLabel("生成中…");
                    planMeta.Visibility = Visibility.Collapsed;
                    var result=await store.AskRaw(model,"只用中文简述预计步骤、影响范围和验收方式。不要执行。可用能力："+job.Capabilities,text,null,CancellationToken.None,480);
                    if(!win.IsVisible || text!=task.Text.Trim() || folder!=record.Folder ||
                        job.Background!=(background.IsChecked==true) || (job.Vision!=null)!=(vision.IsChecked==true)) {
                        planHost.Content = Ui.MutedLabel("设置已变化，请重新生成计划。"); return;
                    }
                    planHost.Content = MarkdownView.Render(result, false);
                    planMeta.Text = "文字 · " + model.Address().Host + " / " + model.Model +
                        (vision.IsChecked == true ? "\n视觉 · " + job.Vision.Address().Host + " / " + job.Vision.Model : "");
                    planMeta.Visibility = Visibility.Visible;
                    record.Goal=text; job.Plan=result; approvedFolder=folder;
                    approved=job; start.IsEnabled=!String.IsNullOrWhiteSpace(result);
                } catch(Exception ex) { planCard.Visibility = Visibility.Visible; planHost.Content = Ui.MutedLabel(ex.GetBaseException().Message); }
                finally {preview.IsEnabled=true;}
            };
            var actionRow = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 6, 0, 4) };
            actionRow.Children.Add(preview);
            start.Margin = new Thickness(6, 2, 0, 2);
            actionRow.Children.Add(start);
            panel.Children.Add(actionRow);
            History(panel,win,store,conversation);
            win.ShowDialog();
        }
    }
}
