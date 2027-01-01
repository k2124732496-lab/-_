// 管理可直接编辑的 Markdown 对话、角色绑定、文件名与每段对话的阅读设置。
using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows.Threading;
using Microsoft.VisualBasic.FileIO;

namespace Xiaosiyou {
    class Conversation {
        internal const string DefaultCharacterId = "xiaosiyou";
        string characterId = DefaultCharacterId;
        public string Id {get;set;}
        public string CharacterId {
            get { return characterId; }
            set { characterId = NormalizeCharacterId(value); }
        }
        public bool Pinned {get;set;}
        public bool Deep {get;set;}
        public bool Ocr {get;set;}
        public string WindowTitle {get;set;}
        public long Handle {get;set;}
        public uint ProcessId {get;set;}
        public long ProcessStart {get;set;}
        internal string FilePath, Body = "", Raw;
        internal int Revision;
        internal bool AutoTitle;
        internal DateTime UpdatedUtc;
        internal TargetWindow Live;
        internal List<Line> Lines = new List<Line>();
        internal Dictionary<int, string> ReasoningByIndex = new Dictionary<int, string>();
        internal Dictionary<int, double> ThinkSecondsByIndex = new Dictionary<int, double>();
        internal Dictionary<int, WindowReadResult> ExcerptByIndex = new Dictionary<int, WindowReadResult>();
        internal static string NormalizeCharacterId(string id) {
            if (String.IsNullOrWhiteSpace(id)) return DefaultCharacterId;
            return id.Trim();
        }
        public override string ToString() { return Path.GetFileNameWithoutExtension(FilePath); }
    }
    class Conversations {
        public readonly List<Conversation> Items = new List<Conversation>();
        public readonly string Folder;
        public string AttachmentFolder { get { return Path.Combine(Folder, "附件"); } }
        public event Action Changed;
        readonly LocalChat store;
        readonly FileSystemWatcher watcher;
        readonly DispatcherTimer debounce = new DispatcherTimer();
        const string Prefix = "<!-- xiaosiyou ";
        public Conversations(LocalChat local) {
            string root = local.DataDirectory;
            store = local; Folder = Path.Combine(root,"对话"); Directory.CreateDirectory(Folder);
            Refresh();
            string legacy = Path.Combine(root,"history.json");
            if(File.Exists(legacy)) {
                var lines=local.Json.Deserialize<List<Line>>(File.ReadAllText(legacy));
                if(lines.Count>0 && !Items.Any(c=>c.Id=="original-history")) {
                    // 迁移旧版 history.json 始终归属原小丝侑，不随当前手动角色偏移。
                    var c=new Conversation{Id="original-history",CharacterId=Conversation.DefaultCharacterId,FilePath=Available(lines[0].content,null),Body=String.Concat(lines.Select(Section))};
                    Write(c);Items.Add(c);
                }
                File.Move(legacy,legacy+"."+DateTime.UtcNow.Ticks+".bak");
            }
            watcher=new FileSystemWatcher(Folder,"*.md"); watcher.SynchronizingObject=null;
            var dispatcher=Dispatcher.CurrentDispatcher;
            Action schedule=()=>dispatcher.BeginInvoke(new Action(()=>{debounce.Stop();debounce.Start();}));
            watcher.Changed+=(s,e)=>schedule(); watcher.Created+=(s,e)=>schedule(); watcher.Deleted+=(s,e)=>schedule();
            watcher.Renamed+=(s,e)=>schedule(); watcher.Error+=(s,e)=>schedule();
            debounce.Interval=TimeSpan.FromMilliseconds(200);
            debounce.Tick+=delegate {debounce.Stop();try {Refresh();} catch(IOException){debounce.Start();}};
            watcher.EnableRaisingEvents=true;
        }
        string Available(string title,string current) {
            title=Regex.Replace(title.Split('\n')[0],@"[<>:""/\\|?*\x00-\x1f]"," ").Trim().TrimEnd('.');
            if(title.Length>60)title=title.Substring(0,60).TrimEnd(' ','.');
            if(title.Length==0)title="新对话";
            if(Regex.IsMatch(title,@"^(CON|PRN|AUX|NUL|COM\d|LPT\d)(\.|$)",RegexOptions.IgnoreCase))title="_"+title;
            for(int i=1;;i++){string path=Path.Combine(Folder,title+(i==1?"":"（"+i+"）")+".md");
                if(String.Equals(path,current,StringComparison.OrdinalIgnoreCase)||!File.Exists(path))return path;}
        }
        public Conversation Create(string title,string id=null,string characterId=null) {
            string boundId=Conversation.NormalizeCharacterId(String.IsNullOrWhiteSpace(characterId)?CharacterCatalog.ActiveId:characterId);
            var c=new Conversation{Id=id??Guid.NewGuid().ToString("N"),CharacterId=boundId,FilePath=Available(title,null),AutoTitle=id==null,UpdatedUtc=DateTime.UtcNow};
            Write(c);Items.Add(c);SortItems();Notify();return c;
        }
        public void Rename(Conversation c,string title) {
            Refresh();if(!Items.Contains(c))throw new IOException("这段对话已删除。");
            string path=Available(title,c.FilePath);
            if(path!=c.FilePath){File.Move(c.FilePath,path);c.FilePath=path;} c.AutoTitle=false;c.UpdatedUtc=DateTime.UtcNow;SortItems();Notify();
        }
        public void Delete(Conversation c) {
            Refresh();if(!Items.Contains(c))return;
            FileSystem.DeleteFile(c.FilePath,UIOption.OnlyErrorDialogs,RecycleOption.SendToRecycleBin);
            Refresh();
        }
        static string Section(Line line) {
            string content=Regex.Replace(line.content??"",@"(?m)^(\\*)(## (你|小丝侑))\r?$",@"\$1$2");
            return "## "+(line.role=="user"?"你":"小丝侑")+"\n\n"+content+"\n\n";
        }
        static List<Line> Parse(string body) {
            var matches=Regex.Matches(body,@"(?m)^## (你|小丝侑)\r?$");var lines=new List<Line>();
            for(int i=0;i<matches.Count;i++){var m=matches[i];int from=m.Index+m.Length;
                string content=body.Substring(from,(i+1<matches.Count?matches[i+1].Index:body.Length)-from).Trim('\r','\n');
                lines.Add(new Line{role=m.Groups[1].Value=="你"?"user":"assistant",content=Regex.Replace(content,@"(?m)^\\(\\*## (你|小丝侑))\r?$","$1")});}
            if(matches.Count==0 && !String.IsNullOrWhiteSpace(body))lines.Add(new Line{role="user",content=body.Trim()});
            return lines;
        }
        public string SaveAttachmentThumbnail(byte[] pngBytes) {
            if (pngBytes == null || pngBytes.Length == 0) return null;
            Directory.CreateDirectory(AttachmentFolder);
            string fileName = "img-" + DateTime.Now.ToString("yyyyMMdd-HHmmss") + "-" + Guid.NewGuid().ToString("N").Substring(0, 4) + ".png";
            string dest = Path.Combine(AttachmentFolder, fileName);
            try {
                using (var srcMs = new MemoryStream(pngBytes))
                using (var img = System.Drawing.Image.FromStream(srcMs)) {
                    int maxSide = Math.Max(img.Width, img.Height);
                    double scale = maxSide > 720 ? 720.0 / maxSide : 1.0;
                    int dstW = Math.Max(1, (int)Math.Round(img.Width * scale));
                    int dstH = Math.Max(1, (int)Math.Round(img.Height * scale));
                    using (var bmp = new System.Drawing.Bitmap(dstW, dstH, System.Drawing.Imaging.PixelFormat.Format32bppArgb)) {
                        using (var g = System.Drawing.Graphics.FromImage(bmp)) {
                            g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
                            g.PixelOffsetMode = System.Drawing.Drawing2D.PixelOffsetMode.HighQuality;
                            g.DrawImage(img, 0, 0, dstW, dstH);
                        }
                        bmp.Save(dest, System.Drawing.Imaging.ImageFormat.Png);
                    }
                }
            } catch (Exception) {
                File.WriteAllBytes(dest, pngBytes);
            }
            return "附件/" + fileName;
        }
        public void Append(Conversation c,string role,string text, string reasoning=null, double seconds=0, WindowReadResult excerpt=null) {
            if(c.AutoTitle && role=="user")Rename(c,text);
            int idx = c.Lines.Count;
            if (!String.IsNullOrWhiteSpace(reasoning)) {
                c.ReasoningByIndex[idx] = reasoning;
                c.ThinkSecondsByIndex[idx] = seconds;
            }
            if (excerpt != null && !String.IsNullOrWhiteSpace(excerpt.Text)) {
                c.ExcerptByIndex[idx] = excerpt;
            }
            c.Body=c.Body.TrimEnd('\r','\n')+"\n\n"+Section(new Line{role=role,content=text});Write(c);SortItems();Notify();
        }
        public void ReplaceLines(Conversation c, IList<Line> nextLines) {
            c.Body = nextLines == null ? "" : String.Concat(nextLines.Select(Section));
            Write(c);
            SortItems();
            Notify();
        }
        public void Write(Conversation c) {
            if(c.Raw!=null && !File.Exists(c.FilePath))throw new IOException("对话文件已移动或删除。");
            string raw=Prefix+store.Json.Serialize(c)+" -->\n"+c.Body;
            var tmp=c.FilePath+".tmp"; File.WriteAllText(tmp,raw,new UTF8Encoding(false));
            if(File.Exists(c.FilePath))File.Replace(tmp,c.FilePath,null);else File.Move(tmp,c.FilePath);
            c.Raw=raw;c.Lines=Parse(c.Body);c.UpdatedUtc=DateTime.UtcNow;
        }
        public void TogglePin(Conversation c) {
            Refresh();
            if (!Items.Contains(c)) return;
            c.Pinned = !c.Pinned;
            try { Write(c); }
            catch { c.Pinned = !c.Pinned; throw; }
            SortItems();
            Notify();
        }
        void SortItems() {
            Items.Sort((a, b) => a.Pinned == b.Pinned ? b.UpdatedUtc.CompareTo(a.UpdatedUtc) : b.Pinned.CompareTo(a.Pinned));
        }
        void Notify(){if(Changed!=null)Changed();}
        public void Refresh() {
            var seen=new HashSet<Conversation>();bool changed=false;
            foreach(string path in Directory.GetFiles(Folder,"*.md")){
                string raw=File.ReadAllText(path);int end=raw.IndexOf(" -->\n",StringComparison.Ordinal);
                if(end<0){raw=raw.Replace("\r\n","\n");end=raw.IndexOf(" -->\n",StringComparison.Ordinal);}
                Conversation meta=null;
                if(raw.StartsWith(Prefix,StringComparison.Ordinal)&&end>=Prefix.Length)try{meta=store.Json.Deserialize<Conversation>(raw.Substring(Prefix.Length,end-Prefix.Length));}catch(ArgumentException){}
                // 外部替换文件或更改头内会话/角色绑定时，不复用原实例，避免串绑定与旧面板串身份。
                var byPath=Items.FirstOrDefault(x=>!seen.Contains(x)&&String.Equals(x.FilePath,path,StringComparison.OrdinalIgnoreCase));
                if(byPath!=null && meta!=null){
                    bool idChanged=!String.IsNullOrEmpty(meta.Id)&&!String.Equals(byPath.Id,meta.Id,StringComparison.Ordinal);
                    bool roleChanged=!String.Equals(byPath.CharacterId,meta.CharacterId,StringComparison.Ordinal);
                    if(idChanged||roleChanged)byPath=null;
                }
                var c=byPath??Items.FirstOrDefault(x=>!seen.Contains(x)&&meta!=null&&!String.IsNullOrEmpty(meta.Id)&&String.Equals(x.Id,meta.Id,StringComparison.Ordinal)&&String.Equals(x.CharacterId,meta.CharacterId,StringComparison.Ordinal)&&!File.Exists(x.FilePath));
                if(c==null){
                    // 旧档缺 CharacterId 或无头注释时默认归属原小丝侑，不主动批量回写文件。
                    c=meta??new Conversation();
                    if(String.IsNullOrEmpty(c.Id)||seen.Any(x=>String.Equals(x.Id,c.Id,StringComparison.Ordinal))||Items.Any(x=>!String.Equals(x.FilePath,path,StringComparison.OrdinalIgnoreCase)&&String.Equals(x.Id,c.Id,StringComparison.Ordinal)))c.Id=Guid.NewGuid().ToString("N");
                    Items.Add(c);changed=true;
                }
                if(!String.Equals(c.FilePath,path,StringComparison.OrdinalIgnoreCase)){c.FilePath=path;c.AutoTitle=false;changed=true;}
                DateTime mtime = File.GetLastWriteTimeUtc(path);
                if(c.UpdatedUtc!=mtime){c.UpdatedUtc=mtime;changed=true;}
                if(c.Raw!=raw){
                    if(meta!=null)c.Pinned=meta.Pinned;
                    string body=meta==null?raw:raw.Substring(end+5);
                    if(c.Body!=body){c.Body=body;c.Revision++;c.ReasoningByIndex.Clear();c.ThinkSecondsByIndex.Clear();c.ExcerptByIndex.Clear();}c.Raw=raw;c.Lines=Parse(body);changed=true;
                    if(c.Lines.Count==0 && c.ToString().StartsWith("新对话"))c.AutoTitle=true;
                }
                seen.Add(c);
            }
            if(Items.RemoveAll(c=>!seen.Contains(c))>0)changed=true;
            SortItems();
            if(changed)Notify();
        }
    }
}
