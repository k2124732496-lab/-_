// 绑定目标窗口，输入前复核焦点。每个 Unicode 字符成对发送按下与释放。
using System;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Automation;
namespace Xiaosiyou {
    sealed partial class DeskJob {
        [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr hwnd);
        [DllImport("user32.dll")] static extern uint SendInput(uint count,NativeInput[] inputs,int size);
        [StructLayout(LayoutKind.Explicit,Size=40)]
        struct NativeInput {
            [FieldOffset(0)] public uint kind;
            [FieldOffset(8)] public ushort key;
            [FieldOffset(10)] public ushort unicode;
            [FieldOffset(12)] public uint flags;
            [FieldOffset(8)] public int x;
            [FieldOffset(12)] public int y;
            [FieldOffset(16)] public int wheel;
            [FieldOffset(20)] public uint mouse;
        }
        void CheckWindow(CancellationToken token) {
            Check(token);
            Require(Target!=null && Target.Handle==GetForegroundWindow(),"目标不在前台，请重新选择。");
            WindowReader.CurrentTitle(Target);
        }
        static AutomationElement Editor(TargetWindow target) {
            var field=AutomationElement.FocusedElement;
            Require(field!=null && field.Current.ProcessId==target.ProcessId && !field.Current.IsPassword &&
                (field.Current.ControlType==ControlType.Edit || field.Current.ControlType==ControlType.Document),"请先定位非密码编辑区。");
            return field;
        }
        async Task<string> OpenNote(DeskStep step,CancellationToken token) {
            Check(token);
            Process.Start(new ProcessStartInfo(System.IO.Path.Combine(Environment.SystemDirectory,"notepad.exe")){UseShellExecute=false});
            for(int i=0;i<25;i++) {
                await Task.Delay(120,token);
                var target=WindowReader.List().FirstOrDefault(w=>w.Handle==GetForegroundWindow());
                if(target!=null && Process.GetProcessById((int)target.ProcessId).ProcessName.Equals("notepad",StringComparison.OrdinalIgnoreCase)) {
                    Target=target;
                    return "记事本已打开";
                }
            }
            AssistantDesk.Help(this,"请检查已打开的记事本并手动继续。");
            Check(token);return "";
        }
        static void Send(params NativeInput[] inputs) {
            Require(SendInput((uint)inputs.Length,inputs,40)==inputs.Length,"系统拒绝了输入。");
        }
        async Task<string> TypeText(DeskStep step,CancellationToken token) {
            CheckSensitive(token);
            Require(step.value.Length>0 && step.value.Length<=12000,"请输入有效文本。");
            var target=Target;
            var field=await Task.Run(()=>Editor(target),token);
            CheckWindow(token);
            bool note=Process.GetProcessById((int)Target.ProcessId).ProcessName.Equals("notepad",StringComparison.OrdinalIgnoreCase);
            string title=WindowReader.CurrentTitle(target);
            object pattern;
            bool empty=note && field.TryGetCurrentPattern(TextPattern.Pattern,out pattern) &&
                String.IsNullOrEmpty(((TextPattern)pattern).DocumentRange.GetText(2).TrimEnd('\r','\n'));
            if(!empty) {
                Confirm("确认输入位置与内容",title+"\n"+field.Current.Name+"\n"+step.value,token);
                SetForegroundWindow(target.Handle);
                await Task.Delay(180,token);
            }
            Require(WindowReader.CurrentTitle(target)==title,"目标窗口已变化。");
            string value=step.value.Replace("\r\n","\n").Replace('\n','\r');
            Require(!value.Any(c=>Char.IsControl(c) && c!='\r' && c!='\t'),"不支持控制字符。");
            int sent=0;
            try {
                while(sent<value.Length) {
                    CheckWindow(token);
                    Require(Automation.Compare(field,Editor(target)),"输入位置已经改变。");
                    int end=Math.Min(value.Length,sent+8);
                    while(sent<end) {
                        Check(token);
                        char c=value[sent];
                        Send(new NativeInput{kind=1,unicode=c,flags=4},new NativeInput{kind=1,unicode=c,flags=6});
                        sent++;
                    }
                    await Task.Delay(24,token);
                }
                CheckWindow(token);
                if(note && field.TryGetCurrentPattern(TextPattern.Pattern,out pattern)) {
                    string actual=((TextPattern)pattern).DocumentRange.GetText(60000);
                    Require(actual.Replace("\r\n","\r").Replace('\n','\r').Contains(value),"文字需要人工核对。");
                    return "已回读并核对 "+sent+" 个字符";
                }
                return "已发送 "+sent+" 个字符，需重新读取确认";
            } catch {
                if(sent>0) {
                    Record.Steps.Add("已发出 "+sent+" 个字符，需核对后继续");
                    if(!Ended) AssistantDesk.Help(this,"部分文字可能已输入，请接管核对。");
                }
                throw;
            }
        }
    }
}
