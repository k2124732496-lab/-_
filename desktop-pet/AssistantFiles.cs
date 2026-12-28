// 文件工具在普通模式下只接受工作目录内相对路径，在 ADMIN 模式下支持任务明确指定的跨目录用户文件；
// 移动前后记录可恢复信息，永久删除在任何模式下均须单独确认，并阻断敏感凭据路径读写。
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using Forms = System.Windows.Forms;

namespace Xiaosiyou {
    partial class DeskJob {
        partial void RegisterFiles() {
            if (!IsAdminEffective && String.IsNullOrEmpty(Record.Folder)) return;
            Tool("list", "列出目录内容，target 相对目录（空表示工作目录根），ADMIN 下可为任务明确指定的绝对目录", Files);
            Tool("mkdir", "创建目录 target", Files);
            Tool("batch", "多个文件移动必须用此工具，value 每行一个原路径和新路径，用制表符分开。先整体确认", Batch);
            Tool("move", "移动或重命名一个文件，target 原路径，value 新路径", Files);
            Tool("write", "写入纯文本或代码文件，target 路径，value 全文", Files);
            Tool("readfile", "读取小型源码或文本，target 路径", Files);
            Tool("delete", "永久删除单个文件或目录，target 路径。无论普通还是 ADMIN 模式都必须单独确认", Files);
        }

        internal static string Inside(string root, string name) {
            Require(!String.IsNullOrWhiteSpace(root) && !Path.IsPathRooted(name) && name.IndexOf(':') < 0, "只能使用授权目录中的相对路径。");
            string basePath = Path.GetFullPath(root).TrimEnd('\\') + "\\";
            string path = Path.GetFullPath(Path.Combine(basePath, name));
            Require(path.StartsWith(basePath, StringComparison.OrdinalIgnoreCase), "路径超出授权目录。");
            string current = basePath;
            foreach (string part in path.Substring(basePath.Length).Split('\\')) {
                current = Path.Combine(current, part);
                if (File.Exists(current) || Directory.Exists(current))
                    Require((File.GetAttributes(current) & FileAttributes.ReparsePoint) == 0, "请直接选择实际目录。");
            }
            return path;
        }

        // 逐段校验绝对路径中已存在的目录/文件不含重解析点，防止通过符号链接越界。
        internal static void EnsureNoReparsePoint(string fullPath) {
            string root = Path.GetPathRoot(fullPath);
            if (String.IsNullOrEmpty(root)) return;
            string rest = fullPath.Substring(root.Length).Trim('\\');
            if (rest.Length == 0) return;
            string current = root;
            string[] parts = rest.Split('\\');
            for (int i = 0; i < parts.Length; i++) {
                if (parts[i].Length == 0) continue;
                current = Path.Combine(current, parts[i]);
                if (File.Exists(current) || Directory.Exists(current)) {
                    Require((File.GetAttributes(current) & FileAttributes.ReparsePoint) == 0, "请直接指定实际路径，不支持符号链接或联接点。");
                }
            }
        }

        // 判断路径是否指向系统关键目录或敏感凭据目录，防止误删或作为命令工作目录。
        internal static bool IsSensitiveSystemDirectory(string path) {
            if (String.IsNullOrWhiteSpace(path)) return true;
            string full;
            try {
                full = Path.GetFullPath(path).TrimEnd('\\');
            } catch (Exception) {
                return true;
            }
            if (AssistantPrivacy.IsSensitiveFilePath(full)) return true;

            string winDir = Environment.GetFolderPath(Environment.SpecialFolder.Windows).TrimEnd('\\');
            string sysRoot = Path.GetPathRoot(winDir);
            if (!String.IsNullOrEmpty(sysRoot) && full.Equals(sysRoot.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase)) {
                return true;
            }

            string[] blockedRoots = new string[] {
                winDir,
                Environment.GetFolderPath(Environment.SpecialFolder.System).TrimEnd('\\'),
                Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles).TrimEnd('\\'),
                Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86).TrimEnd('\\'),
                Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData).TrimEnd('\\')
            };
            for (int i = 0; i < blockedRoots.Length; i++) {
                string blocked = blockedRoots[i];
                if (String.IsNullOrWhiteSpace(blocked)) continue;
                if (full.Equals(blocked, StringComparison.OrdinalIgnoreCase) ||
                    full.StartsWith(blocked + "\\", StringComparison.OrdinalIgnoreCase)) {
                    return true;
                }
            }

            string lower = full.ToLowerInvariant();
            if (lower.Contains("\\system volume information") || lower.Contains("\\$recycle.bin")) {
                return true;
            }
            return false;
        }

        internal string ResolvePath(string name, bool allowCrossDirInAdmin) {
            return ResolvePath(name, allowCrossDirInAdmin, CancellationToken.None);
        }

        internal string ResolvePath(string name, bool allowCrossDirInAdmin, CancellationToken token) {
            Require(!String.IsNullOrWhiteSpace(name), "路径不能为空。");

            // 普通模式或已从 ADMIN 降级：严格限定在工作目录内，缺目录时暂停要求补选。
            if (!IsAdminEffective) {
                if (String.IsNullOrEmpty(Record.Folder)) {
                    EnsureFolderScope("需要工作目录才能操作文件", token);
                    Require(!String.IsNullOrEmpty(Record.Folder), "未选择工作目录，无法操作文件。");
                }
                return Inside(Record.Folder, name);
            }

            // ADMIN 模式下允许访问任务目标中明确指定的跨目录用户路径，禁止重解析点与敏感凭据路径。
            if (allowCrossDirInAdmin && Path.IsPathRooted(name)) {
                string fullPath = Path.GetFullPath(name);
                EnsureNoReparsePoint(fullPath);
                Require(!AssistantPrivacy.IsSensitiveFilePath(fullPath), "禁止访问敏感凭据、密钥或系统隐私路径：" + fullPath);
                Require(IsExplicitlySpecifiedPath(fullPath), "跨目录操作仅限任务目标中明确指定的路径：" + fullPath);
                return fullPath;
            }

            if (!String.IsNullOrEmpty(Record.Folder)) {
                return Inside(Record.Folder, name);
            }

            Require(false, "未设置工作目录，请提供任务中明确指定的完整路径或先选择工作目录。");
            return null;
        }

        string FileAt(string name) {
            return ResolvePath(name, true, CancellationToken.None);
        }

        static bool Plain(string path) {
            return "|.md|.txt|.csv|.json|.cs|.c|.h|.py|.java|.js|.ts|.jsx|.tsx|.cpp|.hpp|.css|.html|.xml|.log|.yaml|.yml|.toml|.ini|.sql|.rs|.go|.ps1|.sh|.bat|.cmd|"
                .Contains("|" + Path.GetExtension(path).ToLowerInvariant() + "|");
        }

        static bool IsExecutableScript(string path) {
            return "|.ps1|.sh|.bat|.cmd|.vbs|.js|.py|.ts|"
                .Contains("|" + Path.GetExtension(path).ToLowerInvariant() + "|");
        }

        static bool PathsEqual(string a, string b) {
            if (String.IsNullOrWhiteSpace(a) || String.IsNullOrWhiteSpace(b)) return false;
            try {
                return Path.GetFullPath(a).TrimEnd('\\').Equals(Path.GetFullPath(b).TrimEnd('\\'), StringComparison.OrdinalIgnoreCase);
            } catch (Exception) {
                return false;
            }
        }

        static string BuildDeleteDetail(string path, bool isFile) {
            if (isFile) {
                var fi = new FileInfo(path);
                return "类型：文件\n完整路径：" + path + "\n文件大小：" + fi.Length + " 字节";
            }
            int count = 0;
            bool more = false;
            try {
                foreach (string entry in Directory.EnumerateFileSystemEntries(path, "*", SearchOption.AllDirectories)) {
                    count++;
                    if (count > 200) { more = true; break; }
                }
            } catch (Exception) { }
            string countDesc = more ? "超过 200 项" : (count + " 项");
            return "类型：目录（将永久递归删除）\n完整路径：" + path + "\n包含条目：" + countDesc;
        }

        internal static DeskChange Mark(string from, string to) {
            FileInfo info = new FileInfo(from);
            return new DeskChange { From = from, To = to, Size = info.Length, Modified = info.LastWriteTimeUtc.Ticks, Status = "待核对" };
        }

        internal static void Undo(DeskChange item) {
            var info = new FileInfo(item.To);
            Require(item.Status == "已移动" && info.Exists && info.Length == item.Size && info.LastWriteTimeUtc.Ticks == item.Modified,
                "目标已修改或不再存在，请手动核对。");
            Require(!File.Exists(item.From) && !Directory.Exists(item.From), "原路径已被占用，保留两份文件。");
            File.Move(item.To, item.From);
            item.Status = "已撤销";
        }

        async Task<string> Batch(DeskStep step, CancellationToken token) {
            var moves = new List<DeskStep>();
            var preview = new StringBuilder();
            foreach (string line in step.value.Split(new[] { '\n' }, StringSplitOptions.RemoveEmptyEntries)) {
                string[] parts = line.TrimEnd('\r').Split('\t');
                Require(parts.Length == 2, "每行需给出原路径与新路径。");
                string from = ResolvePath(parts[0], true, token);
                string to = ResolvePath(parts[1], true, token);
                Require(!AssistantPrivacy.IsSensitiveFilePath(from) && !AssistantPrivacy.IsSensitiveFilePath(to), "禁止移动敏感凭据或隐私文件。");
                Require(File.Exists(from) && !File.Exists(to) && !Directory.Exists(to), "请核对源文件与目标：" + line);
                moves.Add(new DeskStep { tool = "move", target = parts[0], value = parts[1] });
                preview.AppendLine(from + " → " + to);
            }
            Require(moves.Count > 0, "没有需要移动的文件。");
            Confirm("确认移动 " + moves.Count + " 个文件", preview.ToString(), token);
            foreach (var move in moves) {
                await Files(move, token);
                AssistantDesk.Save(this);
                await Task.Delay(40, token);
            }
            return "已移动并核对 " + moves.Count + " 个文件";
        }

        internal async Task<string> Files(DeskStep step, CancellationToken token) {
            string path;
            if (step.tool == "list" && (String.IsNullOrEmpty(step.target) || step.target == ".")) {
                if (!IsAdminEffective && String.IsNullOrEmpty(Record.Folder)) {
                    EnsureFolderScope("需要工作目录才能列出文件", token);
                }
                Require(!String.IsNullOrEmpty(Record.Folder), "未设置工作目录，请提供明确的目录路径或先选择工作目录。");
                path = Record.Folder;
            } else {
                path = ResolvePath(step.target, true, token);
            }
            Check(token);

            switch (step.tool) {
                case "list":
                    Require(!AssistantPrivacy.IsSensitiveFilePath(path), "禁止列出敏感凭据或隐私目录。");
                    Require(Directory.Exists(path), "目录不存在：" + path);
                    return await Task.Run(() => String.Join("\n", Directory.EnumerateFileSystemEntries(path).Take(180)
                        .Select(x => (Directory.Exists(x) ? "目录 " : "文件 ") + Path.GetFileName(x))), token);

                case "mkdir":
                    Require(!AssistantPrivacy.IsSensitiveFilePath(path), "禁止在敏感路径下创建目录。");
                    Directory.CreateDirectory(path);
                    break;

                case "move":
                    string to = ResolvePath(step.value, true, token);
                    Require(!AssistantPrivacy.IsSensitiveFilePath(path) && !AssistantPrivacy.IsSensitiveFilePath(to), "禁止移动敏感凭据或隐私文件。");
                    if (File.Exists(to) || Directory.Exists(to)) {
                        AssistantDesk.Help(this, "目标已存在，请另选名称或手动处理：" + to);
                        Check(token);
                    }
                    var change = Mark(path, to);
                    Record.Changes.Add(change);
                    AssistantDesk.WriteRecord(Store, Record);
                    Check(token);
                    File.Move(path, to);
                    Require(File.Exists(to) && !File.Exists(path), "移动结果需要核对。");
                    change.Status = "已移动";
                    break;

                case "readfile":
                    Require(!AssistantPrivacy.IsSensitiveFilePath(path), "禁止读取敏感凭据、密钥或系统配置文件。");
                    Require(File.Exists(path) && Plain(path) && new FileInfo(path).Length <= 250000, "仅支持 250 KB 内已存在的文本或代码。");
                    string content = await Task.Run(() => File.ReadAllText(path), token);
                    // 普通模式保留发送前确认；ADMIN 模式经敏感信息检查无风险后自动发送，检出密钥/密码则暂停。
                    return PrepareDataForModel(
                        content,
                        "文件 " + Path.GetFileName(path),
                        true,
                        "允许发送文件内容到文字模型？",
                        path + "\n" + Text.Address().Host,
                        token);

                case "write":
                    Require(!AssistantPrivacy.IsSensitiveFilePath(path), "禁止写入敏感凭据或系统配置路径。");
                    Require(Plain(path), "仅允许普通文本或代码扩展名。");
                    bool exists = File.Exists(path);
                    string ext = Path.GetExtension(path).ToLowerInvariant();
                    bool isPlainDoc = (ext == ".md" || ext == ".txt");
                    if (!IsAdminEffective) {
                        if (exists || !isPlainDoc) {
                            Confirm(exists ? "确认覆盖文件" : "确认创建文件", path + "\n" + step.value, token);
                        }
                    } else {
                        // ADMIN 模式下覆盖已有文件或写入可执行脚本仍须人工确认。
                        if (exists || IsExecutableScript(path)) {
                            Confirm(exists ? "确认覆盖已有文件" : "确认写入可执行脚本", path + "\n" + step.value, token);
                        }
                    }
                    Check(token);
                    using (var file = new FileStream(path, exists ? FileMode.Truncate : FileMode.CreateNew, FileAccess.Write))
                    using (var writer = new StreamWriter(file, new UTF8Encoding(false))) writer.Write(step.value);
                    Require(File.ReadAllText(path) == step.value, "写入结果需要人工检查。");
                    break;

                case "delete":
                    Require(!AssistantPrivacy.IsSensitiveFilePath(path) && !IsSensitiveSystemDirectory(path), "禁止删除敏感凭据路径或系统关键目录。");
                    Require(!PathsEqual(path, Record.Folder), "禁止直接删除整个工作根目录。");
                    bool isFile = File.Exists(path);
                    bool isDir = Directory.Exists(path);
                    Require(isFile || isDir, "要删除的目标不存在：" + path);
                    string deleteDetail = BuildDeleteDetail(path, isFile);
                    var deleteAction = new ImpactAction {
                        Kind = ImpactKind.PermanentDelete,
                        Tool = "delete",
                        Target = path,
                        Content = deleteDetail,
                        IntentKey = AssistantPolicy.NormalizeIntentKey(ImpactKind.PermanentDelete, path, deleteDetail)
                    };
                    // 无论普通还是 ADMIN 模式，永久删除均必经 ConfirmImpact 单次确认。
                    ConfirmImpact(deleteAction, token);
                    Check(token);
                    if (isFile) {
                        File.Delete(path);
                        Require(!File.Exists(path), "文件删除结果需要核对。");
                    } else {
                        Directory.Delete(path, true);
                        Require(!Directory.Exists(path), "目录删除结果需要核对。");
                    }
                    AddSafeStep("delete · " + step.target);
                    return "已永久删除 " + step.target;

                default:
                    throw new InvalidOperationException("未知的文件工具：" + step.tool);
            }
            AddSafeStep(step.tool + " · " + step.target + (step.tool == "move" ? " → " + step.value : ""));
            return "已完成 " + step.tool + " " + step.target;
        }
    }

    static partial class AssistantDesk {
        static string HistoryFolder(LocalChat store) {
            return Directory.CreateDirectory(Path.Combine(store.DataDirectory, "助手任务")).FullName;
        }

        internal static DeskRecord SanitizeRecordForStorage(DeskRecord record) {
            if (record == null) return null;
            bool goalSensitive = AssistantPrivacy.InspectTextForModel(record.Goal, "任务目标").HasSensitive;
            bool anyStepSensitive = record.Steps != null && record.Steps.Any(s => AssistantPrivacy.InspectTextForModel(s, "步骤").HasSensitive);
            if (!goalSensitive && !anyStepSensitive) return record;
            return new DeskRecord {
                Id = record.Id,
                Goal = goalSensitive ? AssistantPrivacy.SanitizeForLog(record.Goal) : record.Goal,
                Conversation = record.Conversation,
                State = record.State,
                Folder = record.Folder,
                Started = record.Started,
                Seconds = record.Seconds,
                Steps = record.Steps == null
                    ? new List<string>()
                    : record.Steps.Select(s => AssistantPrivacy.SanitizeForLog(s)).ToList(),
                Changes = record.Changes == null
                    ? new List<DeskChange>()
                    : new List<DeskChange>(record.Changes)
            };
        }

        internal static void WriteRecord(LocalChat store, DeskRecord record) {
            Guid id = Guid.ParseExact(record.Id, "N");
            string dest = Path.Combine(HistoryFolder(store), id.ToString("N") + ".json");
            var safeRecord = SanitizeRecordForStorage(record);
            File.WriteAllText(dest + ".tmp", store.Json.Serialize(safeRecord), new UTF8Encoding(false));
            if (File.Exists(dest)) File.Replace(dest + ".tmp", dest, null);
            else File.Move(dest + ".tmp", dest);
        }

        static partial void Persist(DeskJob job) {
            try { WriteRecord(job.Store, job.Record); }
            catch (Exception ex) {
                last = "记录未保存：" + ex.Message;
                if (!job.Ended && running && Current == job) {
                    hold = true; job.Status = last; job.Paused = true;
                }
            }
        }

        static partial void Options(StackPanel panel, DeskRecord record) {
            var folder = Ui.MutedLabel("未授权目录 · 文件工具关闭");
            panel.Children.Add(Ui.Button("选择本次工作目录…", delegate {
                using (var pick = new Forms.FolderBrowserDialog { Description = "允许列举此目录和整理其中文件。建议只选择工作子目录。" }) {
                    if (pick.ShowDialog() != Forms.DialogResult.OK) return;
                    record.Folder = pick.SelectedPath;
                    folder.Text = "工作目录 · " + record.Folder;
                }
            }));
            panel.Children.Add(folder);
        }

        static partial void History(StackPanel panel, Window win, LocalChat store, Conversation conversation) {
            panel.Children.Add(Ui.Button("任务记录 · 恢复与撤销", delegate {
                try {
                    var body = new StackPanel();
                    var view = Ui.Dialog(win, "任务记录", 570, body);
                    var list = new ComboBox();
                    var records = Directory.GetFiles(HistoryFolder(store), "*.json").OrderByDescending(File.GetLastWriteTimeUtc)
                        .Select(path => store.Json.Deserialize<DeskRecord>(File.ReadAllText(path))).Where(x => x.Conversation == conversation.Id).ToList();
                    foreach (var item in records) list.Items.Add(item.Started.ToString("MM/dd HH:mm") + "  " + item.State + " · " + item.Goal);
                    body.Children.Add(list);
                    var details = Ui.Label("本对话暂无任务");
                    body.Children.Add(details);
                    Action render = delegate {
                        if (list.SelectedIndex < 0) return;
                        var item = records[list.SelectedIndex];
                        details.Text = item.Goal + "\n" + item.Folder + "\n" + item.Seconds + " 秒\n" + String.Join("\n", item.Steps) + "\n" +
                            String.Join("\n", item.Changes.Select(c => c.Status + " · " + c.From + " → " + c.To));
                    };
                    list.SelectionChanged += delegate { render(); };
                    if (records.Count > 0) list.SelectedIndex = 0;
                    body.Children.Add(Ui.Button("打开结果目录", delegate {
                        if (list.SelectedIndex < 0) return;
                        string folder = records[list.SelectedIndex].Folder;
                        if (Directory.Exists(folder)) System.Diagnostics.Process.Start("explorer.exe", "\"" + folder + "\"");
                        else Ui.Alert(view, "目录不可用", "请检查本次任务的工作目录。");
                    }));
                    body.Children.Add(Ui.Button("撤销最近一次移动", delegate {
                        if (list.SelectedIndex < 0 || Busy) return;
                        var item = records[list.SelectedIndex];
                        var change = item.Changes.LastOrDefault(c => c.Status == "已移动");
                        if (change == null) { Ui.Alert(view, "不可撤销", "没有可恢复的移动或重命名。"); return; }
                        try {
                            if (!Ui.Confirm(view, "恢复文件位置", change.To + "\n→ " + change.From)) return;
                            DeskJob.Undo(change);
                            WriteRecord(store, item); render();
                        } catch (Exception ex) { Ui.Alert(view, "保留现有文件", ex.Message); }
                    }));
                    body.Children.Add(Ui.Button("重新授权继续…", delegate {
                        if (list.SelectedIndex < 0 || Busy) return;
                        var item = records[list.SelectedIndex];
                        string text = item.Goal + "\n已执行记录，仅供核对，先验证实际状态，禁止重复提交：\n" +
                            String.Join("\n", item.Steps.Concat(item.Changes.Select(c => c.Status + " " + c.From + " → " + c.To)));
                        view.Close();
                        // 历史恢复始终传入 fromHistory=true，绝不恢复 ADMIN 授权。
                        Open(win, store, conversation, text, true);
                    }));
                    view.ShowDialog();
                } catch (Exception ex) { Ui.Alert(win, "读取任务失败", ex.Message); }
            }));
        }
    }
}
