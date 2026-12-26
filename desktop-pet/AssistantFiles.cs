// 文件工具只接受用户指定目录内的相对路径，移动前后记录可恢复信息。
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using Forms=System.Windows.Forms;

namespace Xiaosiyou {
    partial class DeskJob {
        partial void RegisterFiles() {
            if(String.IsNullOrEmpty(Record.Folder)) return;
            Tool("list","列出授权文件夹，target 相对目录，空表示根",Files);
            Tool("mkdir","创建相对目录 target",Files);
            Tool("batch","多个文件必须用此工具，value 每行一个原相对路径和新相对路径，用制表符分开。先整体确认",Batch);
            Tool("move","移动或重命名一个文件，target 原相对路径，value 新相对路径",Files);
            Tool("write","写入纯文本或代码文件，target 相对路径，value 全文",Files);
            Tool("readfile","经用户许可读取小型源码或文本，target 相对路径",Files);
        }
        internal static string Inside(string root,string name) {
            Require(!String.IsNullOrWhiteSpace(root) && !Path.IsPathRooted(name) && name.IndexOf(':')<0,"只能使用授权目录中的相对路径。");
            string basePath=Path.GetFullPath(root).TrimEnd('\\')+"\\";
            string path=Path.GetFullPath(Path.Combine(basePath,name));
            Require(path.StartsWith(basePath,StringComparison.OrdinalIgnoreCase),"路径超出授权目录。");
            string current=basePath;
            foreach(string part in path.Substring(basePath.Length).Split('\\')) {
                current=Path.Combine(current,part);
                if(File.Exists(current) || Directory.Exists(current))
                    Require((File.GetAttributes(current)&FileAttributes.ReparsePoint)==0,"请直接选择实际目录。");
            }
            return path;
        }
        string FileAt(string name) { return Inside(Record.Folder,name); }
        static bool Plain(string path) {
            return "|.md|.txt|.csv|.json|.cs|.c|.h|.py|.java|.js|.ts|.cpp|.hpp|.css|.html|.xml|.log|.yaml|.rs|.go|".Contains("|"+Path.GetExtension(path).ToLowerInvariant()+"|");
        }
        internal static DeskChange Mark(string from,string to) {
            FileInfo info=new FileInfo(from);
            return new DeskChange {From=from,To=to,Size=info.Length,Modified=info.LastWriteTimeUtc.Ticks,Status="待核对"};
        }
        internal static void Undo(DeskChange item) {
            var info=new FileInfo(item.To);
            Require(item.Status=="已移动" && info.Exists && info.Length==item.Size && info.LastWriteTimeUtc.Ticks==item.Modified,
                "目标已修改或不再存在，请手动核对。");
            Require(!File.Exists(item.From) && !Directory.Exists(item.From),"原路径已被占用，保留两份文件。");
            File.Move(item.To,item.From);
            item.Status="已撤销";
        }
        async Task<string> Batch(DeskStep step,CancellationToken token) {
            var moves=new List<DeskStep>();
            var preview=new StringBuilder();
            foreach(string line in step.value.Split(new[]{'\n'},StringSplitOptions.RemoveEmptyEntries)) {
                string[] parts=line.TrimEnd('\r').Split('\t');
                Require(parts.Length==2,"每行需给出原路径与新路径。");
                string from=FileAt(parts[0]),to=FileAt(parts[1]);
                Require(File.Exists(from) && !File.Exists(to) && !Directory.Exists(to),"请核对源文件与目标："+line);
                moves.Add(new DeskStep{tool="move",target=parts[0],value=parts[1]});
                preview.AppendLine(from+" → "+to);
            }
            Require(moves.Count>0,"没有需要移动的文件。");
            Confirm("确认移动 "+moves.Count+" 个文件",preview.ToString(),token);
            foreach(var move in moves) {
                await Files(move,token);
                AssistantDesk.Save(this);
                await Task.Delay(40,token);
            }
            return "已移动并核对 "+moves.Count+" 个文件";
        }
        internal async Task<string> Files(DeskStep step,CancellationToken token) {
            string path=step.tool=="list" && (step.target=="" || step.target==".") ? Record.Folder : FileAt(step.target);
            Check(token);
            switch(step.tool) {
                case "list":
                    return await Task.Run(()=>String.Join("\n",Directory.EnumerateFileSystemEntries(path).Take(180)
                        .Select(x=>(Directory.Exists(x)?"目录 ":"文件 ")+Path.GetFileName(x))),token);
                case "mkdir":
                    Directory.CreateDirectory(path);
                    break;
                case "move":
                    string to=FileAt(step.value);
                    if(File.Exists(to) || Directory.Exists(to)) {
                        AssistantDesk.Help(this,"目标已存在，请另选名称或手动处理："+to);
                        Check(token);
                    }
                    var change=Mark(path,to);
                    Record.Changes.Add(change);
                    AssistantDesk.WriteRecord(Store,Record);
                    Check(token);
                    File.Move(path,to);
                    Require(File.Exists(to) && !File.Exists(path),"移动结果需要核对。");
                    change.Status="已移动";
                    break;
                case "readfile":
                    Require(Plain(path) && new FileInfo(path).Length<=250000,"仅支持 250 KB 内文本或代码。");
                    Confirm("允许发送文件内容到文字模型？",path+"\n"+Text.Address().Host,token);
                    return await Task.Run(()=>File.ReadAllText(path),token);
                case "write":
                    Require(Plain(path),"仅允许普通文本或代码扩展名。");
                    bool exists=File.Exists(path);
                    if(exists || !new[]{".md",".txt"}.Contains(Path.GetExtension(path).ToLowerInvariant()))
                        Confirm(exists?"确认覆盖文件":"确认创建文件",path+"\n"+step.value,token);
                    Check(token);
                    using(var file=new FileStream(path,exists?FileMode.Truncate:FileMode.CreateNew,FileAccess.Write))
                    using(var writer=new StreamWriter(file,new UTF8Encoding(false))) writer.Write(step.value);
                    Require(File.ReadAllText(path)==step.value,"写入结果需要人工检查。");
                    break;
            }
            Record.Steps.Add(step.tool+" · "+step.target+(step.tool=="move"?" → "+step.value:""));
            return "已完成 "+step.tool+" "+step.target;
        }
    }

    static partial class AssistantDesk {
        static string HistoryFolder(LocalChat store) {
            return Directory.CreateDirectory(Path.Combine(store.DataDirectory,"助手任务")).FullName;
        }
        internal static void WriteRecord(LocalChat store,DeskRecord record) {
            Guid id=Guid.ParseExact(record.Id,"N");
            string dest=Path.Combine(HistoryFolder(store),id.ToString("N")+".json");
            File.WriteAllText(dest+".tmp",store.Json.Serialize(record),new UTF8Encoding(false));
            if(File.Exists(dest)) File.Replace(dest+".tmp",dest,null);
            else File.Move(dest+".tmp",dest);
        }
        static partial void Persist(DeskJob job) {
            try {WriteRecord(job.Store,job.Record);}
            catch(Exception ex) {last="记录未保存："+ex.Message; if(!job.Ended && running && Current==job) {
                hold=true;job.Status=last;job.Paused=true;
            }}
        }
        static partial void Options(StackPanel panel,DeskRecord record) {
            var folder=Ui.MutedLabel("未授权目录 · 文件工具关闭");
            panel.Children.Add(Ui.Button("选择本次工作目录…",delegate {
                using(var pick=new Forms.FolderBrowserDialog{Description="允许列举此目录和整理其中文件。建议只选择工作子目录。"}) {
                    if(pick.ShowDialog()!=Forms.DialogResult.OK) return;
                    record.Folder=pick.SelectedPath;
                    folder.Text="工作目录 · "+record.Folder;
                }
            }));
            panel.Children.Add(folder);
        }
        static partial void History(StackPanel panel,Window win,LocalChat store,Conversation conversation) {
            panel.Children.Add(Ui.Button("任务记录 · 恢复与撤销",delegate {
                try {
                    var body=new StackPanel();
                    var view=Ui.Dialog(win,"任务记录",570,body);
                    var list=new ComboBox();
                    var records=Directory.GetFiles(HistoryFolder(store),"*.json").OrderByDescending(File.GetLastWriteTimeUtc)
                        .Select(path=>store.Json.Deserialize<DeskRecord>(File.ReadAllText(path))).Where(x=>x.Conversation==conversation.Id).ToList();
                    foreach(var item in records) list.Items.Add(item.Started.ToString("MM/dd HH:mm")+"  "+item.State+" · "+item.Goal);
                    body.Children.Add(list);
                    var details=Ui.Label("本对话暂无任务");
                    body.Children.Add(details);
                    Action render=delegate {
                        if(list.SelectedIndex<0) return;
                        var item=records[list.SelectedIndex];
                        details.Text=item.Goal+"\n"+item.Folder+"\n"+item.Seconds+" 秒\n"+String.Join("\n",item.Steps)+"\n"+
                            String.Join("\n",item.Changes.Select(c=>c.Status+" · "+c.From+" → "+c.To));
                    };
                    list.SelectionChanged+=delegate {render();};
                    if(records.Count>0) list.SelectedIndex=0;
                    body.Children.Add(Ui.Button("打开结果目录",delegate {
                        if(list.SelectedIndex<0) return;
                        string folder=records[list.SelectedIndex].Folder;
                        if(Directory.Exists(folder)) System.Diagnostics.Process.Start("explorer.exe","\""+folder+"\"");
                        else Ui.Alert(view,"目录不可用","请检查本次任务的工作目录。");
                    }));
                    body.Children.Add(Ui.Button("撤销最近一次移动",delegate {
                        if(list.SelectedIndex<0 || Busy) return;
                        var item=records[list.SelectedIndex];
                        var change=item.Changes.LastOrDefault(c=>c.Status=="已移动");
                        if(change==null) {Ui.Alert(view,"不可撤销","没有可恢复的移动或重命名。");return;}
                        try {
                            if(!Ui.Confirm(view,"恢复文件位置",change.To+"\n→ "+change.From)) return;
                            DeskJob.Undo(change);
                            WriteRecord(store,item);render();
                        } catch(Exception ex) {Ui.Alert(view,"保留现有文件",ex.Message);}
                    }));
                    body.Children.Add(Ui.Button("重新授权继续…",delegate {
                        if(list.SelectedIndex<0 || Busy) return;
                        var item=records[list.SelectedIndex];
                        string text=item.Goal+"\n已执行记录，仅供核对，先验证实际状态，禁止重复提交：\n"+
                            String.Join("\n",item.Steps.Concat(item.Changes.Select(c=>c.Status+" "+c.From+" → "+c.To)));
                        view.Close();
                        Open(win,store,conversation,text);
                    }));
                    view.ShowDialog();
                } catch(Exception ex) {Ui.Alert(win,"读取任务失败",ex.Message);}
            }));
        }
    }
}
