// 在用户单独确认后执行工程命令，仅追踪本任务创建的进程。
using System;
using System.IO;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Controls;

namespace Xiaosiyou {
    static partial class AssistantDesk {
        static partial void BackgroundOption(StackPanel panel,CheckBox box) {panel.Children.Add(box);}
    }
    partial class DeskJob {
        partial void RegisterCode() {
            if(String.IsNullOrEmpty(Record.Folder)) return;
            Tool("editor","在 VS Code 中打开工作目录下已有的文本代码文件 target",EditorFile);
            Tool("command","经批准在工作目录运行单次非交互 PowerShell 命令，value 为完整命令。仅限用户明确要求的编译、测试或脚本，不能代替其他工具。",Command);
        }
        Task<string> EditorFile(DeskStep step,CancellationToken token) {
            string path=FileAt(step.target);
            Require(File.Exists(path) && Plain(path),"请选择已有的代码或文本文件。");
            string code=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),@"Programs\Microsoft VS Code\Code.exe");
            if(!File.Exists(code)) code=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),@"Microsoft VS Code\Code.exe");
            Require(File.Exists(code),"未找到 VS Code，请手动选择编辑器窗口。");
            Check(token);
            Process.Start(new ProcessStartInfo(code,"--reuse-window \""+path+"\""){UseShellExecute=false});
            return Task.FromResult("已请求打开 "+step.target+"，请核对编辑器。");
        }
        async Task<string> Command(DeskStep step,CancellationToken token) {
            Require(!String.IsNullOrWhiteSpace(step.value),"命令为空。");
            Confirm("运行 PowerShell · 仅本次",Record.Folder+"\n工作目录不限制命令的访问范围。只批准完全理解的命令。\n\n"+step.value,token);
            Check(token);
            Record.Steps.Add("已确认运行命令，结果待核对");
            AssistantDesk.WriteRecord(Store,Record);
            string output;
            try {
                output=await Task.Run(()=>TaskProcess.Execute(Record.Folder,step.value,token),token);
            } catch(Exception ex) {
                if(!Ended) AssistantDesk.Help(this,"请核对命令执行状态，不会自动重试。"+ex.Message);
                throw;
            }
            Check(token);
            Record.Steps.Add(output.Split('\n')[0]);
            Confirm("允许发送这段输出给文字模型？",Text.Address().Host+"\n"+output,token);
            return output;
        }
    }
    static class TaskProcess {
        [DllImport("kernel32.dll")] static extern IntPtr CreateJobObject(IntPtr attrs,string name);
        [DllImport("kernel32.dll")] static extern bool AssignProcessToJobObject(IntPtr job,IntPtr process);
        [DllImport("kernel32.dll")] static extern bool TerminateJobObject(IntPtr job,uint code);
        [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr handle);
        public static string Execute(string folder,string command,CancellationToken token) {
            var output=new StringBuilder();
            DataReceivedEventHandler collect=delegate(object sender,DataReceivedEventArgs args) {
                if(args.Data!=null) lock(output) {
                    if(output.Length<9000) output.AppendLine(args.Data.Substring(0,Math.Min(9000-output.Length,args.Data.Length)));
                }
            };
            var start=new ProcessStartInfo {
                FileName=Path.Combine(Environment.SystemDirectory,@"WindowsPowerShell\v1.0\powershell.exe"),
                Arguments="-NoLogo -NoProfile -NonInteractive -Command \"[Console]::OutputEncoding=[Text.Encoding]::UTF8; "+
                    "$reader=[IO.StreamReader]::new([Console]::OpenStandardInput(),[Text.Encoding]::UTF8); "+
                    "& ([ScriptBlock]::Create($reader.ReadToEnd())); if (!$?) { exit 1 }\"",
                WorkingDirectory=folder,
                UseShellExecute=false,CreateNoWindow=true,RedirectStandardInput=true,
                RedirectStandardOutput=true,RedirectStandardError=true,
                StandardOutputEncoding=Encoding.UTF8,StandardErrorEncoding=Encoding.UTF8
            };
            IntPtr group=CreateJobObject(IntPtr.Zero,null);
            if(group==IntPtr.Zero) throw new InvalidOperationException("无法建立任务进程组。");
            try {
                using(var process=new Process{StartInfo=start}) {
                    process.OutputDataReceived+=collect;
                    process.ErrorDataReceived+=collect;
                    token.ThrowIfCancellationRequested();
                    process.Start();
                    if(!AssignProcessToJobObject(group,process.Handle)) {
                        process.StandardInput.Close();
                        throw new InvalidOperationException("未能跟踪进程，未发送命令。");
                    }
                    using(token.Register(delegate {TerminateJobObject(group,1);})) {
                        process.BeginOutputReadLine();process.BeginErrorReadLine();
                        token.ThrowIfCancellationRequested();
                        // 用显式 UTF-8 读取整段脚本，避免系统控制台代码页改变中文路径。
                        byte[] bytes=new UTF8Encoding(false).GetBytes(command);
                        process.StandardInput.BaseStream.Write(bytes,0,bytes.Length);
                        process.StandardInput.Close();
                        if(!process.WaitForExit(180000)) throw new TimeoutException("命令超过 3 分钟。");
                        token.ThrowIfCancellationRequested();
                        TerminateJobObject(group,1);
                        process.WaitForExit();
                        return "命令退出码 "+process.ExitCode+"\n"+output;
                    }
                }
            } finally {TerminateJobObject(group,1);CloseHandle(group);}
        }
    }
}
