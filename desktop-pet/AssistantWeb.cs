// 通过 Edge 打开公开资料，下载交给浏览器处理；只在授权目录检查下载结果。
using System;
using System.IO;
using System.Linq;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Automation;

namespace Xiaosiyou {
    partial class DeskJob {
        partial void RegisterWeb() {
            Tool("search","target 为公开检索词，在 Edge 搜索",Browse);
            Tool("browse","target 为 HTTPS 资料链接，用 Edge 打开",Browse);
            Tool("links","查看当前 Edge 页的可见链接",Links);
            if(!String.IsNullOrEmpty(Record.Folder))
                Tool("download","target 为公开资料 HTTPS 直链，value 为工作目录下的新文件名。由用户在浏览器另存后核对",Browse);
        }
        internal static Uri PublicLink(string address) {
            Uri uri;
            Require(Uri.TryCreate(address,UriKind.Absolute,out uri) && uri.Scheme=="https" &&
                !uri.IsLoopback && uri.UserInfo=="" && uri.IsDefaultPort && !address.Contains("\""),"需要公开 HTTPS 资料链接。");
            return uri;
        }
        static bool IsEdge(TargetWindow w) {
            return w!=null && Process.GetProcessById((int)w.ProcessId).ProcessName.Equals("msedge",StringComparison.OrdinalIgnoreCase);
        }
        async Task<string> Browse(DeskStep step,CancellationToken token) {
            var url=PublicLink(step.tool=="search"?"https://www.bing.com/search?q="+Uri.EscapeDataString(step.target):step.target);
            bool download=step.tool=="download";
            string path=download?FileAt(step.value):null;
            if(download) Require(!File.Exists(path) && new[]{".pdf",".txt",".png",".jpg"}.Contains(Path.GetExtension(path).ToLowerInvariant()),
                "请选择新的 PDF、图片或文本文件。");
            Confirm(download?"交给 Edge 下载":"确认在 Edge 打开",url.AbsoluteUri+(download?"\n请另存到 "+path:""),token);
            Check(token);
            Process.Start(new ProcessStartInfo("microsoft-edge:"+url.AbsoluteUri){UseShellExecute=true});
            await Task.Delay(1600,token);
            Check(token);
            var target=WindowReader.List().FirstOrDefault(w=>w.Handle==GetForegroundWindow());
            if(!IsEdge(target)) {AssistantDesk.Help(this,"请核对 Edge 窗口。");Check(token);}
            Target=target; controls=null;
            Record.Steps.Add("请求来源 · "+url.GetLeftPart(UriPartial.Path));
            if(download) {
                Confirm("在 Edge 中保存后核对结果",path+"\n请在浏览器中完成另存，随后允许核对文件。",token);
                if(!File.Exists(path) || new FileInfo(path).Length==0) {
                    AssistantDesk.Help(this,"没有找到已保存文件，请手动核对。");Check(token);
                }
                Record.Steps.Add("下载已核对 · "+step.value);
                return "已找到非空文件 "+step.value;
            }
            CheckSensitive(token);
            var root=AutomationElement.FromHandle(target.Handle);
            bool matches=await Task.Run(delegate {
                foreach(AutomationElement edit in root.FindAll(TreeScope.Descendants,new PropertyCondition(AutomationElement.ControlTypeProperty,ControlType.Edit))) {
                    object obj;
                    if(edit.Current.IsPassword || edit.Current.IsOffscreen || !edit.TryGetCurrentPattern(ValuePattern.Pattern,out obj)) continue;
                    var text=((ValuePattern)obj).Current.Value;
                    if(text==url.AbsoluteUri || "https://"+text==url.AbsoluteUri) return true;
                }
                return false;
            },token);
            CheckSensitive(token);
            if(!matches) {
                Confirm("地址栏无法自动核对，请确认页面后读取",target.Title+"\n预期地址 "+url.AbsoluteUri,token);
                await Bind(target,token);
            }
            return "已打开 "+url.AbsoluteUri+"，使用 read 或 links 读取内容。";
        }
        async Task<string> Links(DeskStep step,CancellationToken token) {
            CheckSensitive(token);
            Require(IsEdge(Target),"请先选择 Edge");
            var target=Target;
            string links=await Task.Run(delegate {
                var root=AutomationElement.FromHandle(target.Handle);
                return String.Join("\n",root.FindAll(TreeScope.Descendants,new PropertyCondition(AutomationElement.ControlTypeProperty,ControlType.Hyperlink))
                    .Cast<AutomationElement>().Where(x=>!x.Current.IsOffscreen).Take(40).Select(x=>{
                        object v;return x.Current.Name+" "+(x.TryGetCurrentPattern(ValuePattern.Pattern,out v)?((ValuePattern)v).Current.Value:"");
                    }));
            },token);
            CheckSensitive(token);
            return links;
        }
    }
}
