// ADMIN 模式下的本机应用只读发现（现有窗口、开始菜单、系统登记）与跨窗口定位工具。
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;

namespace Xiaosiyou {
    sealed class DiscoveredApp {
        public string Name;
        public string Source;
        public string ExecutablePath;
        public string Arguments;
        public TargetWindow OpenWindow;
        public int Score;

        public override string ToString() {
            return (Name ?? "") + " [" + (Source ?? "") + "]";
        }
    }

    sealed class AppSearchResult {
        public List<DiscoveredApp> Matches;
        public bool IsAmbiguous {
            get { return Matches != null && Matches.Count > 1; }
        }
    }

    static class AppDiscovery {
        const string SourceWindow = "已打开窗口";
        const string SourceStartMenu = "开始菜单";
        const string SourceRegistry = "系统登记";
        const int StartMenuScanLimit = 600;
        const int MaxAmbiguousCandidates = 6;

        [ComImport]
        [Guid("00021401-0000-0000-C000-000000000046")]
        class ShellLinkCoClass { }

        [ComImport]
        [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        [Guid("000214F9-0000-0000-C000-000000000046")]
        interface IShellLinkW {
            void GetPath([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszFile, int cchMaxPath, IntPtr pfd, uint fFlags);
        }

        [ComImport]
        [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        [Guid("0000010b-0000-0000-C000-000000000046")]
        interface IPersistFile {
            void GetClassID(out Guid pClassID);
            [PreserveSig]
            int IsDirty();
            void Load([MarshalAs(UnmanagedType.LPWStr)] string pszFileName, uint dwMode);
        }

        // 常见中英文应用别名组，便于按中文习惯名或进程名双向定位。
        static readonly string[][] AliasGroups = new string[][] {
            new[] { "记事本", "notepad" },
            new[] { "计算器", "calc", "calculator", "calculatorapp" },
            new[] { "画图", "mspaint", "paint" },
            new[] { "资源管理器", "文件资源管理器", "explorer", "file explorer" },
            new[] { "浏览器", "edge", "msedge", "microsoft edge" },
            new[] { "谷歌浏览器", "chrome", "google chrome" },
            new[] { "火狐", "火狐浏览器", "firefox", "mozilla firefox" },
            new[] { "代码编辑器", "vscode", "vs code", "visual studio code", "code" },
            new[] { "终端", "windows terminal", "terminal", "wt", "powershell", "pwsh", "cmd", "命令提示符" },
            new[] { "word", "winword", "microsoft word" },
            new[] { "excel", "microsoft excel" },
            new[] { "powerpoint", "powerpnt", "ppt", "microsoft powerpoint" },
            new[] { "outlook", "microsoft outlook" },
            new[] { "微信", "wechat", "weixin" },
            new[] { "qq", "腾讯qq" },
            new[] { "钉钉", "dingtalk" },
            new[] { "飞书", "feishu", "lark" },
            new[] { "写字板", "wordpad" },
            new[] { "截图工具", "snippingtool", "snipping tool" }
        };

        // 禁止自动发现并直接打开的敏感系统管理、安全工具、提权命令与卸载程序关键词。
        static readonly string[] RestrictedExactOrToken = new[] {
            "regedit", "regedt32", "taskmgr", "cmd", "powershell", "pwsh", "mmc",
            "gpedit", "secpol", "lusrmgr", "compmgmt", "diskmgmt", "devmgmt",
            "services", "eventvwr", "msconfig", "netplwiz", "certmgr", "runas",
            "msiexec", "wscript", "cscript", "mshta", "bcdedit", "diskpart",
            "shutdown", "powershell_ise", "control", "rstrui", "sysdm",
            "注册表", "注册表编辑器", "任务管理器", "组策略", "本地安全策略",
            "命令提示符", "管理员终端", "提权", "卸载"
        };

        static readonly string[] UninstallKeywords = new[] {
            "uninstall", "uninst", "unins000", "unins001", "卸载"
        };

        // 通过只读 COM 接口解析 .lnk 目标路径，绝不执行快捷方式。
        public static string ResolveLnkTarget(string lnkPath) {
            if (String.IsNullOrWhiteSpace(lnkPath) || !File.Exists(lnkPath)) return null;
            object shellLink = null;
            try {
                shellLink = new ShellLinkCoClass();
                var persist = (IPersistFile)shellLink;
                persist.Load(lnkPath, 0u);
                var link = (IShellLinkW)shellLink;
                var buffer = new StringBuilder(1024);
                link.GetPath(buffer, buffer.Capacity, IntPtr.Zero, 0u);
                string raw = buffer.ToString().Trim();
                if (raw.Length == 0) {
                    buffer.Length = 0;
                    link.GetPath(buffer, buffer.Capacity, IntPtr.Zero, 4u);
                    raw = buffer.ToString().Trim();
                }
                string cleaned = CleanExecutablePath(raw);
                return String.IsNullOrEmpty(cleaned) ? null : cleaned;
            } catch (Exception) {
                return null;
            } finally {
                if (shellLink != null && Marshal.IsComObject(shellLink)) {
                    try { Marshal.FinalReleaseComObject(shellLink); } catch (Exception) { }
                }
            }
        }

        public static List<DiscoveredApp> DiscoverAll(string query) {
            var candidates = CollectAllCandidates();
            if (String.IsNullOrWhiteSpace(query)) {
                return DeduplicateAndSort(candidates, false);
            }
            return ScoreAndDeduplicate(query, candidates);
        }

        public static AppSearchResult FindMatches(string query) {
            var candidates = CollectAllCandidates();
            return FindMatchesFromCandidates(query, candidates);
        }

        // 纯内存筛选与歧义判定，便于离线单元测试而不依赖本机注册表或窗口状态。
        public static AppSearchResult FindMatchesFromCandidates(string query, IEnumerable<DiscoveredApp> candidates) {
            var result = new AppSearchResult { Matches = new List<DiscoveredApp>() };
            if (String.IsNullOrWhiteSpace(query) || candidates == null) return result;

            var scored = ScoreAndDeduplicate(query, candidates);
            if (scored.Count == 0) return result;
            if (scored.Count == 1) {
                result.Matches.Add(scored[0]);
                return result;
            }

            DiscoveredApp first = scored[0];
            DiscoveredApp second = scored[1];
            // 仅当首位达到完全匹配档位且明显领先次佳项时判定为唯一匹配，否则交由上层向用户求助。
            if (first.Score >= 900 && (first.Score - second.Score) >= 100) {
                result.Matches.Add(first);
                return result;
            }

            int take = Math.Min(MaxAmbiguousCandidates, scored.Count);
            for (int i = 0; i < take; i++) result.Matches.Add(scored[i]);
            return result;
        }

        static List<DiscoveredApp> CollectAllCandidates() {
            var all = new List<DiscoveredApp>();
            CollectOpenWindows(all);
            CollectStartMenu(all);
            CollectRegistryApps(all);
            return all;
        }

        static void CollectOpenWindows(List<DiscoveredApp> output) {
            List<TargetWindow> windows;
            try { windows = WindowReader.List(); } catch (Exception) { return; }
            foreach (var win in windows) {
                if (win == null || String.IsNullOrWhiteSpace(win.Title)) continue;
                string procName = SafeProcessName(win.ProcessId);
                if (AssistantPrivacy.IsSensitiveWindowTitleOrProcess(procName, win.Title)) continue;
                string exePath = SafeProcessPath(win.ProcessId);
                output.Add(new DiscoveredApp {
                    Name = win.Title,
                    Source = SourceWindow,
                    ExecutablePath = exePath ?? "",
                    Arguments = procName ?? "",
                    OpenWindow = win,
                    Score = 0
                });
            }
        }

        static void CollectStartMenu(List<DiscoveredApp> output) {
            var roots = new List<string>();
            TryAddProgramsRoot(roots, Environment.SpecialFolder.CommonStartMenu);
            TryAddProgramsRoot(roots, Environment.SpecialFolder.StartMenu);
            int scanned = 0;
            foreach (string root in roots) {
                if (scanned >= StartMenuScanLimit) break;
                var dirs = new Stack<string>();
                dirs.Push(root);
                while (dirs.Count > 0 && scanned < StartMenuScanLimit) {
                    string current = dirs.Pop();
                    string[] files;
                    try { files = Directory.GetFiles(current); } catch (Exception) { continue; }
                    for (int i = 0; i < files.Length && scanned < StartMenuScanLimit; i++) {
                        string file = files[i];
                        string ext = Path.GetExtension(file);
                        if (String.Equals(ext, ".lnk", StringComparison.OrdinalIgnoreCase)) {
                            scanned++;
                            string name = Path.GetFileNameWithoutExtension(file);
                            if (IsUninstallName(name)) continue;
                            string target = ResolveLnkTarget(file);
                            if (String.IsNullOrEmpty(target) || !IsExistingExe(target) || IsUninstallPath(target)) continue;
                            output.Add(new DiscoveredApp {
                                Name = name,
                                Source = SourceStartMenu,
                                ExecutablePath = target,
                                Arguments = "",
                                OpenWindow = null,
                                Score = 0
                            });
                        } else if (String.Equals(ext, ".exe", StringComparison.OrdinalIgnoreCase)) {
                            scanned++;
                            string name = Path.GetFileNameWithoutExtension(file);
                            if (IsUninstallName(name) || IsUninstallPath(file)) continue;
                            output.Add(new DiscoveredApp {
                                Name = name,
                                Source = SourceStartMenu,
                                ExecutablePath = file,
                                Arguments = "",
                                OpenWindow = null,
                                Score = 0
                            });
                        }
                    }
                    string[] subDirs;
                    try { subDirs = Directory.GetDirectories(current); } catch (Exception) { continue; }
                    for (int i = 0; i < subDirs.Length; i++) dirs.Push(subDirs[i]);
                }
            }
        }

        static void TryAddProgramsRoot(List<string> roots, Environment.SpecialFolder folder) {
            try {
                string baseDir = Environment.GetFolderPath(folder);
                if (String.IsNullOrWhiteSpace(baseDir)) return;
                string programs = Path.Combine(baseDir, "Programs");
                if (Directory.Exists(programs)) roots.Add(programs);
            } catch (Exception) { }
        }

        static void CollectRegistryApps(List<DiscoveredApp> output) {
            ReadAppPathsKey(Registry.LocalMachine, @"SOFTWARE\Microsoft\Windows\CurrentVersion\App Paths", output);
            ReadAppPathsKey(Registry.CurrentUser, @"SOFTWARE\Microsoft\Windows\CurrentVersion\App Paths", output);
            ReadUninstallKey(Registry.LocalMachine, @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall", output);
            ReadUninstallKey(Registry.LocalMachine, @"SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall", output);
            ReadUninstallKey(Registry.CurrentUser, @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall", output);
        }

        static void ReadAppPathsKey(RegistryKey root, string subPath, List<DiscoveredApp> output) {
            try {
                using (RegistryKey key = root.OpenSubKey(subPath, false)) {
                    if (key == null) return;
                    string[] names = key.GetSubKeyNames();
                    for (int i = 0; i < names.Length; i++) {
                        try {
                            using (RegistryKey sub = key.OpenSubKey(names[i], false)) {
                                if (sub == null) continue;
                                string raw = sub.GetValue(null) as string;
                                string exe = CleanExecutablePath(raw);
                                if (!IsExistingExe(exe) || IsUninstallPath(exe)) continue;
                                string appName = names[i];
                                if (appName.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
                                    appName = appName.Substring(0, appName.Length - 4);
                                if (String.IsNullOrWhiteSpace(appName) || IsUninstallName(appName)) continue;
                                output.Add(new DiscoveredApp {
                                    Name = appName,
                                    Source = SourceRegistry,
                                    ExecutablePath = exe,
                                    Arguments = "",
                                    OpenWindow = null,
                                    Score = 0
                                });
                            }
                        } catch (Exception) { }
                    }
                }
            } catch (Exception) { }
        }

        static void ReadUninstallKey(RegistryKey root, string subPath, List<DiscoveredApp> output) {
            try {
                using (RegistryKey key = root.OpenSubKey(subPath, false)) {
                    if (key == null) return;
                    string[] names = key.GetSubKeyNames();
                    for (int i = 0; i < names.Length; i++) {
                        try {
                            using (RegistryKey sub = key.OpenSubKey(names[i], false)) {
                                if (sub == null) continue;
                                string displayName = (sub.GetValue("DisplayName") as string ?? "").Trim();
                                if (displayName.Length == 0 || IsUninstallName(displayName)) continue;
                                string displayIcon = sub.GetValue("DisplayIcon") as string;
                                string exe = CleanExecutablePath(displayIcon);
                                if (!IsExistingExe(exe) || IsUninstallPath(exe)) continue;
                                output.Add(new DiscoveredApp {
                                    Name = displayName,
                                    Source = SourceRegistry,
                                    ExecutablePath = exe,
                                    Arguments = "",
                                    OpenWindow = null,
                                    Score = 0
                                });
                            }
                        } catch (Exception) { }
                    }
                }
            } catch (Exception) { }
        }

        static List<DiscoveredApp> ScoreAndDeduplicate(string query, IEnumerable<DiscoveredApp> candidates) {
            string normQuery = NormalizeTerm(query);
            if (normQuery.Length == 0) return new List<DiscoveredApp>();
            var aliases = ExpandAliases(normQuery);

            var scored = new List<DiscoveredApp>();
            foreach (var item in candidates) {
                if (item == null) continue;
                int matchScore = ComputeMatchScore(normQuery, aliases, item);
                if (matchScore <= 0) continue;
                scored.Add(new DiscoveredApp {
                    Name = item.Name ?? "",
                    Source = item.Source ?? "",
                    ExecutablePath = item.ExecutablePath ?? "",
                    Arguments = item.Arguments ?? "",
                    OpenWindow = item.OpenWindow,
                    Score = matchScore + SourceBonus(item.Source)
                });
            }
            return DeduplicateAndSort(scored, true);
        }

        static List<DiscoveredApp> DeduplicateAndSort(List<DiscoveredApp> items, bool hasScores) {
            // 先保证同类路径去重时已打开窗口优先，其次按匹配分降序。
            var ordered = items.OrderByDescending(x => x.OpenWindow != null ? 1 : 0)
                .ThenByDescending(x => hasScores ? x.Score : 0)
                .ThenByDescending(x => SourceBonus(x.Source))
                .ThenBy(x => x.Name ?? "", StringComparer.OrdinalIgnoreCase)
                .ToList();

            var seenHandles = new HashSet<long>();
            var byPath = new Dictionary<string, DiscoveredApp>(StringComparer.OrdinalIgnoreCase);
            var seenFallback = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var unique = new List<DiscoveredApp>();

            foreach (var item in ordered) {
                if (item.OpenWindow != null && item.OpenWindow.Handle != IntPtr.Zero) {
                    long handleKey = item.OpenWindow.Handle.ToInt64();
                    if (!seenHandles.Add(handleKey)) continue;
                    string normPath = NormalizePathKey(item.ExecutablePath);
                    if (normPath.Length > 0 && !byPath.ContainsKey(normPath)) byPath[normPath] = item;
                    unique.Add(item);
                    continue;
                }

                string pathKey = NormalizePathKey(item.ExecutablePath);
                if (pathKey.Length > 0) {
                    DiscoveredApp existing;
                    if (byPath.TryGetValue(pathKey, out existing)) {
                        // 同一可执行文件若已有已打开窗口，保留已打开窗口并吸收快捷方式/注册表的更高匹配分。
                        if (hasScores && existing.OpenWindow != null) {
                            int boosted = item.Score - SourceBonus(item.Source) + SourceBonus(existing.Source);
                            if (boosted > existing.Score) existing.Score = boosted;
                        }
                        continue;
                    }
                    byPath[pathKey] = item;
                    unique.Add(item);
                    continue;
                }

                string fallbackKey = (item.Source ?? "") + "|" + (item.Name ?? "");
                if (!seenFallback.Add(fallbackKey)) continue;
                unique.Add(item);
            }

            return unique.OrderByDescending(x => hasScores ? x.Score : 0)
                .ThenByDescending(x => SourceBonus(x.Source))
                .ThenBy(x => x.Name ?? "", StringComparer.OrdinalIgnoreCase)
                .ToList();
        }

        static int ComputeMatchScore(string normQuery, List<string> aliases, DiscoveredApp item) {
            var terms = ExtractCandidateTerms(item);
            int best = 0;
            for (int i = 0; i < terms.Count; i++) {
                string term = terms[i];
                if (term.Length == 0) continue;

                int direct = MatchTier(term, normQuery, true);
                if (direct > best) best = direct;

                for (int j = 0; j < aliases.Count; j++) {
                    string alias = aliases[j];
                    if (alias == normQuery) continue;
                    int viaAlias = MatchTier(term, alias, false);
                    if (viaAlias > best) best = viaAlias;
                }
            }
            return best;
        }

        static int MatchTier(string candidateTerm, string targetTerm, bool isDirectQuery) {
            if (candidateTerm.Equals(targetTerm, StringComparison.OrdinalIgnoreCase))
                return isDirectQuery ? 1000 : 900;
            if (candidateTerm.StartsWith(targetTerm, StringComparison.OrdinalIgnoreCase))
                return isDirectQuery ? 700 : 600;
            if (candidateTerm.IndexOf(targetTerm, StringComparison.OrdinalIgnoreCase) >= 0)
                return isDirectQuery ? 400 : 300;
            return 0;
        }

        static List<string> ExtractCandidateTerms(DiscoveredApp item) {
            var terms = new List<string>();
            AddTerm(terms, item.Name);
            if (!String.IsNullOrWhiteSpace(item.Name)) {
                // 窗口标题常见形如 "文档.txt - 记事本"，拆分末段应用名提升匹配准确度。
                string[] segments = item.Name.Split(new[] { " - ", " — ", " | " }, StringSplitOptions.RemoveEmptyEntries);
                for (int i = 0; i < segments.Length; i++) AddTerm(terms, segments[i]);
            }
            if (!String.IsNullOrWhiteSpace(item.ExecutablePath)) {
                try {
                    string file = Path.GetFileNameWithoutExtension(item.ExecutablePath);
                    AddTerm(terms, file);
                } catch (Exception) { }
            }
            if (item.OpenWindow != null && !String.IsNullOrWhiteSpace(item.Arguments)) {
                AddTerm(terms, item.Arguments);
            }
            return terms;
        }

        static void AddTerm(List<string> terms, string raw) {
            string norm = NormalizeTerm(raw);
            if (norm.Length > 0 && !terms.Contains(norm)) terms.Add(norm);
        }

        static List<string> ExpandAliases(string normQuery) {
            var expanded = new List<string> { normQuery };
            for (int i = 0; i < AliasGroups.Length; i++) {
                string[] group = AliasGroups[i];
                bool matched = false;
                for (int j = 0; j < group.Length; j++) {
                    if (NormalizeTerm(group[j]) == normQuery) {
                        matched = true;
                        break;
                    }
                }
                if (!matched) continue;
                for (int j = 0; j < group.Length; j++) {
                    string term = NormalizeTerm(group[j]);
                    if (term.Length > 0 && !expanded.Contains(term)) expanded.Add(term);
                }
            }
            return expanded;
        }

        static int SourceBonus(string source) {
            if (source == SourceWindow) return 80;
            if (source == SourceStartMenu) return 20;
            if (source == SourceRegistry) return 10;
            return 0;
        }

        static string NormalizeTerm(string raw) {
            if (String.IsNullOrWhiteSpace(raw)) return "";
            string s = raw.Trim().ToLowerInvariant();
            if (s.EndsWith(".exe")) s = s.Substring(0, s.Length - 4);
            return s.Trim();
        }

        static string NormalizePathKey(string path) {
            if (String.IsNullOrWhiteSpace(path)) return "";
            try { return Path.GetFullPath(path.Trim()).ToLowerInvariant(); }
            catch (Exception) { return path.Trim().ToLowerInvariant(); }
        }

        internal static string CleanExecutablePath(string raw) {
            if (String.IsNullOrWhiteSpace(raw)) return null;
            string text = Environment.ExpandEnvironmentVariables(raw.Trim());
            if (text.StartsWith("\"")) {
                int endQuote = text.IndexOf('"', 1);
                if (endQuote > 1) text = text.Substring(1, endQuote - 1);
                else text = text.Trim('"');
            } else {
                int comma = text.LastIndexOf(',');
                if (comma > 0) {
                    int idx;
                    if (Int32.TryParse(text.Substring(comma + 1).Trim(), out idx))
                        text = text.Substring(0, comma).Trim();
                }
                int exePos = text.IndexOf(".exe", StringComparison.OrdinalIgnoreCase);
                if (exePos > 0) text = text.Substring(0, exePos + 4);
            }
            text = text.Trim().Trim('"');
            return text.Length > 0 ? text : null;
        }

        static bool IsExistingExe(string path) {
            if (String.IsNullOrWhiteSpace(path)) return false;
            if (!path.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) return false;
            try { return File.Exists(path); } catch (Exception) { return false; }
        }

        internal static bool IsUninstallName(string name) {
            if (String.IsNullOrWhiteSpace(name)) return false;
            string low = name.ToLowerInvariant();
            for (int i = 0; i < UninstallKeywords.Length; i++) {
                if (low.IndexOf(UninstallKeywords[i], StringComparison.OrdinalIgnoreCase) >= 0) return true;
            }
            return false;
        }

        internal static bool IsUninstallPath(string path) {
            if (String.IsNullOrWhiteSpace(path)) return false;
            try {
                string file = Path.GetFileNameWithoutExtension(path);
                return IsUninstallName(file);
            } catch (Exception) {
                return IsUninstallName(path);
            }
        }

        internal static bool IsRestrictedQuery(string query) {
            string norm = NormalizeTerm(query);
            if (norm.Length == 0) return false;
            if (IsUninstallName(norm)) return true;
            for (int i = 0; i < RestrictedExactOrToken.Length; i++) {
                string word = RestrictedExactOrToken[i];
                if (norm == word || norm.IndexOf(word, StringComparison.OrdinalIgnoreCase) >= 0) return true;
            }
            return false;
        }

        internal static bool IsRestrictedApp(string query, DiscoveredApp app) {
            if (IsRestrictedQuery(query)) return true;
            if (app == null) return false;
            if (IsUninstallName(app.Name) || IsUninstallPath(app.ExecutablePath)) return true;
            string exeName = "";
            if (!String.IsNullOrWhiteSpace(app.ExecutablePath)) {
                string ext = Path.GetExtension(app.ExecutablePath);
                if (!String.Equals(ext, ".exe", StringComparison.OrdinalIgnoreCase) && app.OpenWindow == null)
                    return true;
                try { exeName = Path.GetFileNameWithoutExtension(app.ExecutablePath).ToLowerInvariant(); } catch (Exception) { }
            }
            string appLow = NormalizeTerm(app.Name);
            string procLow = NormalizeTerm(app.Arguments);
            for (int i = 0; i < RestrictedExactOrToken.Length; i++) {
                string word = RestrictedExactOrToken[i];
                if (exeName == word || procLow == word || appLow == word) return true;
                if (appLow.IndexOf(word, StringComparison.OrdinalIgnoreCase) >= 0) return true;
            }
            if (AssistantPrivacy.IsSensitiveWindowTitleOrProcess(exeName.Length > 0 ? exeName : procLow, app.Name ?? ""))
                return true;
            return false;
        }

        internal static string SafeProcessName(uint pid) {
            try {
                using (var proc = Process.GetProcessById((int)pid)) {
                    return proc.ProcessName ?? "";
                }
            } catch (Exception) {
                return "";
            }
        }

        static string SafeProcessPath(uint pid) {
            try {
                using (var proc = Process.GetProcessById((int)pid)) {
                    return proc.MainModule != null ? (proc.MainModule.FileName ?? "") : "";
                }
            } catch (Exception) {
                return "";
            }
        }
    }

    partial class DeskJob {
        List<TargetWindow> listedWindows;

        partial void RegisterApps() {
            if (!IsAdminEffective) return;
            Tool("windows", "列出当前可见非敏感窗口的序号、进程名与标题，用于跨窗口定位", ListWindows);
            Tool("switchwin", "按 target（windows 序号、进程名或窗口标题关键词）切换到已打开窗口；有歧义时向用户求助", SwitchWindow);
            Tool("apps", "按 target 只读检索现有窗口、开始菜单与系统登记中的本机应用", SearchApps);
            Tool("openapp", "按 target 自主发现并激活或打开本机应用；多个候选时求助，禁止猜测", OpenApp);
        }

        void RequireAdminMode() {
            Require(IsAdminEffective, "当前对话已关闭 ADMIN 模式并降级为普通模式，已禁止自动应用发现与跨窗口切换；请使用 choose 手动选择窗口或重新确认。");
        }

        Task<string> ListWindows(DeskStep step, CancellationToken token) {
            RequireAdminMode();
            Check(token);
            var safe = new List<TargetWindow>();
            var lines = new List<string>();
            foreach (var win in WindowReader.List()) {
                if (win == null || String.IsNullOrWhiteSpace(win.Title)) continue;
                string proc = AppDiscovery.SafeProcessName(win.ProcessId);
                if (AssistantPrivacy.IsSensitiveWindowTitleOrProcess(proc, win.Title)) continue;
                int index = safe.Count;
                safe.Add(win);
                lines.Add(index + " [" + (proc.Length > 0 ? proc : "未知进程") + "] " + win.Title);
                if (safe.Count >= 60) break;
            }
            listedWindows = safe;
            if (lines.Count == 0) return Task.FromResult("当前没有可切换的可见非敏感窗口。");
            return Task.FromResult(PrepareDataForModel(String.Join("\n", lines), "可见窗口列表", false, null, null, token));
        }

        async Task<string> SwitchWindow(DeskStep step, CancellationToken token) {
            RequireAdminMode();
            Check(token);
            string query = (step.target ?? "").Trim();
            Require(query.Length > 0, "请提供目标窗口序号、进程名或标题关键词。");

            TargetWindow chosen = null;
            int idx;
            if (Int32.TryParse(query, out idx)) {
                Require(listedWindows != null && idx >= 0 && idx < listedWindows.Count, "窗口序号无效，请先调用 windows 获取最新列表。");
                TargetWindow expected = listedWindows[idx];
                chosen = WindowReader.List().FirstOrDefault(w => w.Handle == expected.Handle && w.ProcessId == expected.ProcessId);
                Require(chosen != null, "目标窗口已关闭，请重新调用 windows 刷新。");
                string proc = AppDiscovery.SafeProcessName(chosen.ProcessId);
                Require(!AssistantPrivacy.IsSensitiveWindowTitleOrProcess(proc, chosen.Title), "目标窗口属于受保护或敏感窗口，已拒绝自动切换。");
            } else {
                var windowCandidates = new List<DiscoveredApp>();
                foreach (var win in WindowReader.List()) {
                    if (win == null || String.IsNullOrWhiteSpace(win.Title)) continue;
                    string proc = AppDiscovery.SafeProcessName(win.ProcessId);
                    if (AssistantPrivacy.IsSensitiveWindowTitleOrProcess(proc, win.Title)) continue;
                    windowCandidates.Add(new DiscoveredApp {
                        Name = win.Title,
                        Source = "已打开窗口",
                        ExecutablePath = "",
                        Arguments = proc,
                        OpenWindow = win
                    });
                }
                var search = AppDiscovery.FindMatchesFromCandidates(query, windowCandidates);
                Require(search.Matches.Count > 0, "未找到匹配的已打开窗口：" + query);
                if (search.IsAmbiguous) {
                    AssistantDesk.Help(this, "找到多个匹配窗口，请明确指定序号或手动切换：\n" + FormatCandidates(search.Matches));
                    Check(token);
                    return "";
                }
                chosen = search.Matches[0].OpenWindow;
            }

            RequireAdminMode();
            string title = await Bind(chosen, token);
            Require(Target != null && Target.Handle == GetForegroundWindow(), "窗口切换后未能保持在前台，请手动核对。");
            string boundProc = AppDiscovery.SafeProcessName(Target.ProcessId);
            Require(!AssistantPrivacy.IsSensitiveWindowTitleOrProcess(boundProc, title), "切换后的窗口属于敏感窗口，已中止操作。");
            AddSafeStep("切换窗口 · " + title);
            return "已切换并绑定窗口：" + title;
        }

        Task<string> SearchApps(DeskStep step, CancellationToken token) {
            RequireAdminMode();
            Check(token);
            string query = (step.target ?? "").Trim();
            var list = AppDiscovery.DiscoverAll(query);
            var lines = new List<string>();
            for (int i = 0; i < list.Count && lines.Count < 20; i++) {
                var item = list[i];
                string proc = item.OpenWindow != null ? AppDiscovery.SafeProcessName(item.OpenWindow.ProcessId) : (item.Arguments ?? "");
                if (AssistantPrivacy.IsSensitiveWindowTitleOrProcess(proc, item.Name ?? "")) continue;
                string detail = !String.IsNullOrEmpty(item.ExecutablePath) ? item.ExecutablePath : proc;
                lines.Add(lines.Count + " " + item.ToString() + (String.IsNullOrEmpty(detail) ? "" : " - " + detail));
            }
            if (lines.Count == 0) return Task.FromResult("未在本机找到匹配的应用。");
            return Task.FromResult(PrepareDataForModel(String.Join("\n", lines), "本机应用列表", false, null, null, token));
        }

        async Task<string> OpenApp(DeskStep step, CancellationToken token) {
            RequireAdminMode();
            Check(token);
            string query = (step.target ?? "").Trim();
            Require(query.Length > 0, "请提供要打开的应用名称。");
            Require(!AppDiscovery.IsRestrictedQuery(query), "为保障安全，禁止自动打开系统管理、安全工具、提权命令或卸载程序：" + query);

            var search = AppDiscovery.FindMatches(query);
            Require(search.Matches.Count > 0, "未在本机找到匹配的应用：" + query);
            if (search.IsAmbiguous) {
                AssistantDesk.Help(this, "找到多个匹配应用，请明确指定或手动打开：\n" + FormatCandidates(search.Matches));
                Check(token);
                return "";
            }

            DiscoveredApp match = search.Matches[0];
            Require(!AppDiscovery.IsRestrictedApp(query, match), "命中受限的系统工具、敏感窗口或卸载程序，已拒绝自动打开：" + match.Name);
            RequireAdminMode();

            if (match.OpenWindow != null) {
                string activeTitle = await Bind(match.OpenWindow, token);
                Require(Target != null && Target.Handle == GetForegroundWindow(), "应用窗口未能激活到前台，请手动核对。");
                AddSafeStep("激活应用 · " + activeTitle);
                return "已激活并绑定窗口：" + activeTitle;
            }

            Require(!String.IsNullOrWhiteSpace(match.ExecutablePath) && File.Exists(match.ExecutablePath), "目标可执行文件不存在：" + (match.ExecutablePath ?? ""));
            Require(match.ExecutablePath.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) && !AppDiscovery.IsUninstallPath(match.ExecutablePath),
                "仅允许启动常规本机可执行程序，禁止执行脚本或卸载器。");

            var beforeHandles = new HashSet<long>();
            foreach (var w in WindowReader.List()) beforeHandles.Add(w.Handle.ToInt64());

            string expectedExeName = Path.GetFileNameWithoutExtension(match.ExecutablePath);
            Check(token);
            RequireAdminMode();
            int startedPid = -1;
            using (Process started = Process.Start(new ProcessStartInfo(match.ExecutablePath) { UseShellExecute = false })) {
                if (started != null) startedPid = started.Id;
            }

            TargetWindow found = null;
            for (int i = 0; i < 20; i++) {
                await Task.Delay(200, token);
                Check(token);
                RequireAdminMode();
                IntPtr fg = GetForegroundWindow();
                var currentWindows = WindowReader.List();
                // 优先捕获新出现的目标进程或同名进程窗口，其次检查已激活到前台的同名应用窗口。
                for (int j = 0; j < currentWindows.Count; j++) {
                    var w = currentWindows[j];
                    if (w == null || String.IsNullOrWhiteSpace(w.Title)) continue;
                    string proc = AppDiscovery.SafeProcessName(w.ProcessId);
                    if (AssistantPrivacy.IsSensitiveWindowTitleOrProcess(proc, w.Title)) continue;
                    bool isNew = !beforeHandles.Contains(w.Handle.ToInt64());
                    bool samePid = startedPid > 0 && w.ProcessId == (uint)startedPid;
                    bool sameExe = !String.IsNullOrEmpty(expectedExeName) && proc.Equals(expectedExeName, StringComparison.OrdinalIgnoreCase);
                    if (isNew && (samePid || sameExe)) {
                        found = w;
                        break;
                    }
                    if (w.Handle == fg && (samePid || sameExe)) {
                        found = w;
                        break;
                    }
                }
                if (found != null) break;
            }

            if (found == null) {
                AssistantDesk.Help(this, "已启动 " + match.Name + "，但等待 4 秒仍未定位到应用窗口，请核对并手动选择后继续。");
                Check(token);
                return "";
            }

            string boundTitle = await Bind(found, token);
            Require(Target != null && Target.Handle == GetForegroundWindow(), "应用窗口未位于前台，请核对。");
            string finalProc = AppDiscovery.SafeProcessName(Target.ProcessId);
            Require(!AssistantPrivacy.IsSensitiveWindowTitleOrProcess(finalProc, boundTitle), "打开后的窗口属于敏感窗口，已中止操作。");
            AddSafeStep("打开应用 · " + match.Name + " -> " + boundTitle);
            return "已打开并绑定应用窗口：" + boundTitle;
        }

        static string FormatCandidates(List<DiscoveredApp> matches) {
            var lines = new List<string>();
            for (int i = 0; i < matches.Count; i++) {
                var item = matches[i];
                string extra = !String.IsNullOrEmpty(item.ExecutablePath) ? " (" + item.ExecutablePath + ")"
                    : (!String.IsNullOrEmpty(item.Arguments) ? " (" + item.Arguments + ")" : "");
                lines.Add((i + 1) + ". " + item.ToString() + extra);
            }
            return String.Join("\n", lines);
        }
    }
}
