// 第三方角色与服装扩展包的安装、更新、备份卸载、本地人设编辑及可视化管理窗口。
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Microsoft.Win32;

namespace Xiaosiyou {
    internal static class CharacterManager {
        const string BuiltInId = "xiaosiyou";
        const string DefaultOutfitId = "default";
        const string BackupDirName = "CharacterBackups";
        const string StagingDirName = ".character-staging";

        static readonly UTF8Encoding Utf8NoBom = new UTF8Encoding(false);
        static readonly Regex IdPattern = new Regex("^[a-z][a-z0-9_-]{0,47}$", RegexOptions.Compiled);
        static readonly HashSet<string> ReservedDeviceNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase) {
            "CON", "PRN", "AUX", "NUL",
            "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9",
            "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9"
        };

        static CharacterManagerWindow activeWindow;

        // 单实例打开角色与服装管理窗口；变更后回调传入建议应用的 SkinPack.Key 或 null（仅刷新）。
        public static void Show(Window owner, string skinRoot, Action<string> changed) {
            if (String.IsNullOrWhiteSpace(skinRoot))
                throw new ArgumentException("皮肤根目录不能为空。", "skinRoot");

            if (activeWindow != null) {
                activeWindow.Bind(NormalizePath(skinRoot), changed);
                if (activeWindow.WindowState == WindowState.Minimized)
                    activeWindow.WindowState = WindowState.Normal;
                activeWindow.Show();
                activeWindow.Activate();
                activeWindow.Reload();
                return;
            }

            var win = new CharacterManagerWindow(owner, NormalizePath(skinRoot), changed);
            activeWindow = win;
            win.Closed += delegate {
                if (ReferenceEquals(activeWindow, win)) activeWindow = null;
            };
            win.Show();
        }

        // 仅安装或更新新格式角色包/服装扩展包：先写入同盘临时空目录校验，更新时旧目录备份至 CharacterBackups，失败恢复原包，不触碰本地人设。
        public static SkinPack Install(string root, SkinEditorDocument doc, bool replace) {
            if (String.IsNullOrWhiteSpace(root))
                throw new ArgumentException("皮肤根目录不能为空。", "root");
            if (doc == null)
                throw new ArgumentNullException("doc");

            ValidateRoleDocument(doc);

            string rootFull = NormalizePath(root);
            if (File.Exists(rootFull))
                throw new IOException("皮肤根目录路径已被文件占用：" + rootFull);
            Directory.CreateDirectory(rootFull);

            string cid = doc.CharacterId;
            string oid = doc.OutfitId;
            string expectedKey = "role:" + cid + ":" + oid;

            bool hasMain;
            List<SkinPack> sameIdPacks = ScanRoleInstallTargets(rootFull, expectedKey, cid, out hasMain);
            if (doc.IsExtension && !IsBuiltInId(cid) && !hasMain) {
                throw new InvalidOperationException("无法安装服装扩展：尚未安装对应的角色主包（" + cid + "），请先安装主包。");
            }

            if (sameIdPacks.Count > 1)
                throw new IOException(BuildDuplicateConflictMessage(expectedKey, sameIdPacks));

            SkinPack existingPack = null;
            string existingDir = null;
            if (sameIdPacks.Count == 1) {
                if (!replace)
                    throw new IOException("已安装同标识角色包：" + expectedKey + "。");
                existingPack = sameIdPacks[0];
                existingDir = NormalizePath(existingPack.Folder);
                EnsureDirectChild(rootFull, existingDir);
            }

            string dataDir = ResolveDataDirectory(rootFull);
            string stagingRoot = Path.Combine(dataDir, StagingDirName);
            Directory.CreateDirectory(stagingRoot);

            string token = Guid.NewGuid().ToString("N");
            string stageDir = Path.Combine(stagingRoot, "stage-" + token);
            string backupDir = null;
            string targetDir = existingDir ?? AllocateTargetDirectory(rootFull, doc.IsCharacter ? cid : (cid + "-" + oid));

            Directory.CreateDirectory(stageDir);
            bool movedOld = false;
            bool movedNew = false;
            try {
                doc.WriteFiles(stageDir);
                SkinPack staged = SkinPack.Load(stageDir);
                if (!staged.IsRole || !String.Equals(staged.Key, expectedKey, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException("校验失败：写入后的包标识与声明不一致（" + expectedKey + "）。");

                if (existingPack != null) {
                    backupDir = MovePackToBackup(rootFull, existingPack);
                    movedOld = true;
                }

                Directory.Move(stageDir, targetDir);
                movedNew = true;

                SkinPack installed = SkinPack.Load(targetDir);
                if (!installed.IsRole || !String.Equals(installed.Key, expectedKey, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException("替换后重载角色包失败：" + expectedKey);

                return installed;
            } catch {
                if (movedNew) TryDeleteDirectory(targetDir);
                if (movedOld && !String.IsNullOrEmpty(backupDir) && Directory.Exists(backupDir) && !Directory.Exists(existingDir)) {
                    try { Directory.Move(backupDir, existingDir); } catch (Exception) { }
                }
                throw;
            } finally {
                if (!movedNew) TryDeleteDirectory(stageDir);
                TryDeleteIfEmpty(stagingRoot);
            }
        }

        static void ValidateRoleDocument(SkinEditorDocument doc) {
            if (!doc.IsRole)
                throw new InvalidDataException("仅支持安装新格式角色主包或服装扩展包。");
            if (doc.IsCharacter == doc.IsExtension)
                throw new InvalidDataException("角色包类型无效：" + (doc.Kind ?? ""));

            string cid = doc.CharacterId;
            string oid = doc.OutfitId;
            if (String.IsNullOrEmpty(cid) || !IdPattern.IsMatch(cid))
                throw new InvalidDataException("无效的角色标识 characterId：" + (cid ?? ""));
            if (String.IsNullOrEmpty(oid) || !IdPattern.IsMatch(oid))
                throw new InvalidDataException("无效的服装标识 outfitId：" + (oid ?? ""));

            if (doc.IsCharacter) {
                if (IsBuiltInId(cid))
                    throw new InvalidDataException("角色主包不能占用内置角色标识 xiaosiyou。");
                if (IsReservedDeviceName(cid))
                    throw new InvalidDataException("角色标识不能使用系统保留名称：" + cid);
                if (!String.Equals(oid, DefaultOutfitId, StringComparison.Ordinal))
                    throw new InvalidDataException("角色主包的 outfitId 必须为 default。");
            } else {
                if (String.Equals(oid, DefaultOutfitId, StringComparison.Ordinal))
                    throw new InvalidDataException("服装扩展的 outfitId 不能为 default。");
            }
        }

        // 卸载或更新替换时将包目录移出 Skins 至 DataDirectory\CharacterBackups，保留包内原有附带文件与个人数据。
        static string MovePackToBackup(string skinRootFull, SkinPack pack) {
            if (pack == null || String.IsNullOrEmpty(pack.Folder))
                throw new ArgumentException("无效的角色包。", "pack");

            string srcDir = NormalizePath(pack.Folder);
            EnsureDirectChild(skinRootFull, srcDir);
            if (!Directory.Exists(srcDir))
                throw new DirectoryNotFoundException("找不到角色包目录：" + srcDir);

            string dataDir = ResolveDataDirectory(skinRootFull);
            string backupRoot = Path.Combine(dataDir, BackupDirName);
            Directory.CreateDirectory(backupRoot);

            string baseName = Path.GetFileName(srcDir) + "-" + DateTime.Now.ToString("yyyyMMdd-HHmmss");
            string destDir = Path.Combine(backupRoot, baseName);
            int seq = 2;
            while (Directory.Exists(destDir) || File.Exists(destDir)) {
                destDir = Path.Combine(backupRoot, baseName + "-" + seq);
                seq++;
            }

            Directory.Move(srcDir, destDir);
            return destDir;
        }

        static string GetLocalPersonaPath(string dataDir, string characterId) {
            if (IsBuiltInId(characterId))
                return Path.Combine(dataDir, "Memory.md");
            if (String.IsNullOrEmpty(characterId) || !IdPattern.IsMatch(characterId) || IsReservedDeviceName(characterId))
                throw new InvalidDataException("无效的角色标识：" + (characterId ?? ""));
            return Path.Combine(Path.Combine(Path.Combine(dataDir, "Characters"), characterId), "Memory.md");
        }

        static bool HasLocalPersona(string dataDir, string characterId) {
            if (!IsBuiltInId(characterId) && (String.IsNullOrEmpty(characterId) || !IdPattern.IsMatch(characterId) || IsReservedDeviceName(characterId)))
                return false;
            return File.Exists(GetLocalPersonaPath(dataDir, characterId));
        }

        // 仅在用户主动编辑且本地文件尚不存在时复制默认人设，已有本地文件永不覆盖。
        static string EnsureAndOpenLocalPersona(string dataDir, SkinPack mainPack) {
            string cid = mainPack == null ? BuiltInId : mainPack.CharacterId;
            string path = GetLocalPersonaPath(dataDir, cid);
            if (!File.Exists(path)) {
                string parent = Path.GetDirectoryName(path);
                if (!String.IsNullOrEmpty(parent)) Directory.CreateDirectory(parent);
                string defaultText = mainPack == null
                    ? ReadBuiltInDefaultPersona()
                    : ReadPackDefaultPersona(mainPack);
                WriteFileIfMissing(path, defaultText);
            }
            OpenTextFile(path);
            return path;
        }

        static string ReadBuiltInDefaultPersona() {
            try {
                using (Stream stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("persona.md")) {
                    if (stream != null) {
                        using (var reader = new StreamReader(stream, Encoding.UTF8))
                            return reader.ReadToEnd();
                    }
                }
            } catch (Exception) { }
            return "# 小丝侑\r\n\r\n";
        }

        static string ReadPackDefaultPersona(SkinPack pack) {
            if (pack != null && !String.IsNullOrEmpty(pack.Persona))
                return pack.Persona;
            if (pack != null && !String.IsNullOrEmpty(pack.Folder)) {
                string p = Path.Combine(pack.Folder, "persona.md");
                if (File.Exists(p)) {
                    try { return File.ReadAllText(p, Encoding.UTF8); } catch (Exception) { }
                }
            }
            string title = pack != null && !String.IsNullOrWhiteSpace(pack.Name) ? pack.Name.Trim() : "自定义角色";
            return "# " + title + "\r\n\r\n";
        }

        static void WriteFileIfMissing(string path, string content) {
            try {
                using (var fs = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.Read))
                using (var writer = new StreamWriter(fs, Utf8NoBom)) {
                    writer.Write(content ?? "");
                }
            } catch (IOException) {
                if (!File.Exists(path)) throw;
            }
        }

        static void OpenTextFile(string path) {
            try {
                Process.Start("notepad.exe", "\"" + path + "\"");
            } catch (Exception) {
                Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
            }
        }

        // 与 SkinPack.Discover 同序扫描一级子目录，保留全部同 Key 命中以检测重复标识冲突，同时判定目标主包是否已安装。
        static List<SkinPack> ScanRoleInstallTargets(string rootFull, string expectedKey, string characterId, out bool hasMain) {
            hasMain = false;
            var matched = new List<SkinPack>();
            if (String.IsNullOrWhiteSpace(rootFull) || !Directory.Exists(rootFull)) return matched;
            string[] dirs = Directory.GetDirectories(rootFull);
            Array.Sort(dirs, StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < dirs.Length; i++) {
                SkinPack p;
                try { p = SkinPack.Load(dirs[i]); } catch (Exception) { continue; }
                if (!p.IsRole) continue;
                if (p.IsCharacter && String.Equals(p.CharacterId, characterId, StringComparison.OrdinalIgnoreCase))
                    hasMain = true;
                if (String.Equals(p.Key, expectedKey, StringComparison.OrdinalIgnoreCase))
                    matched.Add(p);
            }
            return matched;
        }

        static string BuildDuplicateConflictMessage(string expectedKey, List<SkinPack> duplicates) {
            string[] folders = duplicates
                .Select(p => Path.GetFileName(NormalizePath(p.Folder)))
                .ToArray();
            return "Skins 目录中存在多个同标识角色包（" + expectedKey + "：" + String.Join("、", folders) + "），为避免误覆盖已停止操作，请先清理重复目录后再重试。";
        }

        static SkinPack FindMainCharacter(List<SkinPack> packs, string characterId) {
            for (int i = 0; i < packs.Count; i++) {
                SkinPack p = packs[i];
                if (p.IsCharacter && String.Equals(p.CharacterId, characterId, StringComparison.OrdinalIgnoreCase))
                    return p;
            }
            return null;
        }

        static string AllocateTargetDirectory(string rootFull, string baseSlug) {
            string slug = IsReservedDeviceName(baseSlug) ? ("role-" + baseSlug) : baseSlug;
            for (int i = 1; i <= 9999; i++) {
                string name = i == 1 ? slug : (slug + "-" + i);
                string candidate = NormalizePath(Path.Combine(rootFull, name));
                EnsureDirectChild(rootFull, candidate);
                if (!Directory.Exists(candidate) && !File.Exists(candidate))
                    return candidate;
            }
            throw new IOException("无法在 Skins 目录下分配不重名的安装目录。");
        }

        static string ResolveDataDirectory(string skinRootFull) {
            string parent = Path.GetDirectoryName(skinRootFull);
            return String.IsNullOrEmpty(parent) ? skinRootFull : NormalizePath(parent);
        }

        static void EnsureDirectChild(string rootFull, string childFull) {
            string parent = Path.GetDirectoryName(childFull);
            if (String.IsNullOrEmpty(parent) || !String.Equals(NormalizePath(parent), rootFull, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("目录路径越界：" + childFull);
        }

        static bool IsBuiltInId(string id) {
            return String.Equals(id, BuiltInId, StringComparison.OrdinalIgnoreCase);
        }

        static bool IsReservedDeviceName(string name) {
            if (String.IsNullOrEmpty(name)) return false;
            int dot = name.IndexOf('.');
            string stem = dot >= 0 ? name.Substring(0, dot) : name;
            return ReservedDeviceNames.Contains(stem.Trim());
        }

        static string NormalizePath(string path) {
            string full = Path.GetFullPath(path);
            if (full.Length > 3)
                full = full.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            return full;
        }

        static void TryDeleteDirectory(string path) {
            if (String.IsNullOrEmpty(path)) return;
            try { if (Directory.Exists(path)) Directory.Delete(path, true); } catch (Exception) { }
        }

        static void TryDeleteIfEmpty(string path) {
            if (String.IsNullOrEmpty(path) || !Directory.Exists(path)) return;
            try {
                using (IEnumerator<string> e = Directory.EnumerateFileSystemEntries(path).GetEnumerator()) {
                    if (!e.MoveNext()) Directory.Delete(path, false);
                }
            } catch (Exception) { }
        }

        static string FormatError(Exception ex) {
            if (ex == null) return "未知错误。";
            var agg = ex as AggregateException;
            if (agg != null && agg.InnerExceptions != null && agg.InnerExceptions.Count > 0)
                ex = agg.InnerExceptions[0];
            return String.IsNullOrWhiteSpace(ex.Message) ? ex.GetType().Name : ex.Message;
        }

        sealed class ListEntry {
            public readonly bool IsBuiltIn;
            public readonly SkinPack Pack;
            public readonly bool MissingMain;
            public readonly int ExtensionCount;

            public ListEntry(bool isBuiltIn, SkinPack pack, bool missingMain, int extensionCount) {
                IsBuiltIn = isBuiltIn;
                Pack = pack;
                MissingMain = missingMain;
                ExtensionCount = extensionCount;
            }

            public string SelectionId {
                get { return IsBuiltIn ? ("builtin:" + BuiltInId) : Pack.Key; }
            }

            public bool CanApply {
                get { return !IsBuiltIn && Pack != null && !MissingMain; }
            }

            public bool CanEditPersona {
                get { return IsBuiltIn || (Pack != null && Pack.IsCharacter); }
            }

            public bool CanUninstall {
                get { return !IsBuiltIn && Pack != null; }
            }
        }

        sealed class CharacterManagerWindow : Window {
            string skinRoot;
            string dataDir;
            Action<string> onChanged;

            List<SkinPack> rolePacks = new List<SkinPack>();
            List<string> scanErrors = new List<string>();
            bool busy;
            bool suppressingNotify;

            TextBlock summaryText;
            Border warningBanner;
            TextBlock warningText;
            ListBox packList;
            TextBlock emptyHint;
            TextBlock statusText;
            Button installBtn;
            Button refreshBtn;
            Button folderBtn;
            Button closeBtn;
            Button personaBtn;
            Button uninstallBtn;
            Button applyBtn;

            public CharacterManagerWindow(Window owner, string skinRootFull, Action<string> changed) {
                skinRoot = skinRootFull;
                dataDir = ResolveDataDirectory(skinRootFull);
                onChanged = changed;

                Title = "角色与服装管理";
                Width = 680;
                Height = 520;
                MinWidth = 560;
                MinHeight = 400;
                if (owner != null && owner.IsVisible && !owner.Topmost) {
                    Owner = owner;
                    WindowStartupLocation = WindowStartupLocation.CenterOwner;
                } else {
                    WindowStartupLocation = WindowStartupLocation.CenterScreen;
                }

                BuildLayout();
                PreviewKeyDown += OnPreviewKeyDown;
                Closing += OnClosing;
                Closed += OnClosed;
                Theme.ThemeChanged += OnThemeOrOutfitChanged;
                Theme.OutfitChanged += OnThemeOrOutfitChanged;
                Loaded += delegate { Reload(); };
            }

            public void Bind(string skinRootFull, Action<string> changed) {
                skinRoot = skinRootFull;
                dataDir = ResolveDataDirectory(skinRootFull);
                onChanged = changed;
            }

            void BuildLayout() {
                var shell = Theme.AttachChrome(this, 44, true);
                Content = shell;

                var root = new DockPanel();
                shell.Child = root;

                var topBar = BuildTopBar();
                DockPanel.SetDock(topBar, Dock.Top);
                root.Children.Add(topBar);

                var bottomBar = BuildBottomBar();
                DockPanel.SetDock(bottomBar, Dock.Bottom);
                root.Children.Add(bottomBar);

                var body = new DockPanel { Margin = new Thickness(16, 12, 16, 10) };
                root.Children.Add(body);

                warningBanner = new Border {
                    Background = Theme.DangerSoft,
                    BorderBrush = Theme.Danger,
                    BorderThickness = new Thickness(1),
                    CornerRadius = new CornerRadius(8),
                    Padding = new Thickness(10, 7, 10, 7),
                    Margin = new Thickness(0, 0, 0, 10),
                    Visibility = Visibility.Collapsed
                };
                var warnRow = new DockPanel();
                var warnIc = Theme.Icon("alert", 14, Theme.Danger);
                warnIc.Margin = new Thickness(0, 1, 8, 0);
                DockPanel.SetDock(warnIc, Dock.Left);
                warnRow.Children.Add(warnIc);
                warningText = new TextBlock {
                    Foreground = Theme.Danger,
                    FontSize = 12,
                    TextWrapping = TextWrapping.Wrap,
                    VerticalAlignment = VerticalAlignment.Center
                };
                warnRow.Children.Add(warningText);
                warningBanner.Child = warnRow;
                DockPanel.SetDock(warningBanner, Dock.Top);
                body.Children.Add(warningBanner);

                var listHost = new Grid();
                packList = new ListBox {
                    Style = Theme.StyleOf("CleanListBoxStyle"),
                    HorizontalContentAlignment = HorizontalAlignment.Stretch
                };
                packList.SelectionChanged += delegate { UpdateActionButtons(); };
                listHost.Children.Add(packList);

                emptyHint = new TextBlock {
                    Text = "尚未安装第三方角色包，点击右上角「安装 ZIP」即可导入角色主包或服装扩展。",
                    Foreground = Theme.Muted,
                    FontSize = 12.5,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Bottom,
                    Margin = new Thickness(12, 0, 12, 10),
                    TextWrapping = TextWrapping.Wrap,
                    Visibility = Visibility.Collapsed,
                    IsHitTestVisible = false
                };
                listHost.Children.Add(emptyHint);
                body.Children.Add(listHost);
            }

            Border BuildTopBar() {
                var bar = new Border {
                    Height = 44,
                    Background = Theme.Paper,
                    BorderBrush = Theme.Border,
                    BorderThickness = new Thickness(0, 0, 0, 1),
                    Padding = new Thickness(16, 0, 8, 0)
                };
                var row = new DockPanel { VerticalAlignment = VerticalAlignment.Center };
                bar.Child = row;

                var right = new StackPanel {
                    Orientation = Orientation.Horizontal,
                    VerticalAlignment = VerticalAlignment.Center
                };
                DockPanel.SetDock(right, Dock.Right);

                installBtn = Theme.ActionBtn("安装 ZIP", "plus", delegate { InstallFromZipAsync(); }, true);
                installBtn.Padding = new Thickness(10, 4, 11, 4);
                installBtn.Margin = new Thickness(0, 0, 6, 0);
                Theme.ChromeInteractive(installBtn);
                right.Children.Add(installBtn);

                refreshBtn = Theme.IconBtn("refresh", "重新扫描 Skins 目录", delegate { Reload(); }, false, 30, 13);
                folderBtn = Theme.IconBtn("folder", "打开 Skins 目录", delegate { OpenSkinsFolder(); }, false, 30, 13);
                var minBtn = Theme.IconBtn("minimize", "最小化", delegate { WindowState = WindowState.Minimized; }, false, 30, 12);
                closeBtn = Theme.IconBtn("close", "关闭", delegate { Close(); }, true, 30, 12);
                Theme.ChromeInteractive(refreshBtn);
                Theme.ChromeInteractive(folderBtn);
                Theme.ChromeInteractive(minBtn);
                Theme.ChromeInteractive(closeBtn);
                right.Children.Add(refreshBtn);
                right.Children.Add(folderBtn);
                right.Children.Add(minBtn);
                right.Children.Add(closeBtn);
                row.Children.Add(right);

                var left = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
                left.Children.Add(new TextBlock {
                    Text = "角色与服装管理",
                    FontFamily = Theme.SerifFont,
                    FontSize = 15.5,
                    FontWeight = FontWeights.SemiBold,
                    Foreground = Theme.Ink,
                    VerticalAlignment = VerticalAlignment.Center
                });
                summaryText = new TextBlock {
                    Foreground = Theme.Muted,
                    FontSize = 12,
                    Margin = new Thickness(10, 2, 0, 0),
                    VerticalAlignment = VerticalAlignment.Center
                };
                left.Children.Add(summaryText);
                row.Children.Add(left);

                return bar;
            }

            Border BuildBottomBar() {
                var bar = new Border {
                    Background = Theme.Sidebar,
                    BorderBrush = Theme.Border,
                    BorderThickness = new Thickness(0, 1, 0, 0),
                    Padding = new Thickness(16, 10, 16, 10)
                };
                var row = new DockPanel { VerticalAlignment = VerticalAlignment.Center };
                bar.Child = row;

                var actions = new StackPanel {
                    Orientation = Orientation.Horizontal,
                    VerticalAlignment = VerticalAlignment.Center
                };
                DockPanel.SetDock(actions, Dock.Right);

                personaBtn = Theme.ActionBtn("编辑人设", "edit", delegate { EditSelectedPersona(); }, false);
                personaBtn.Margin = new Thickness(0, 0, 8, 0);
                uninstallBtn = Theme.ActionBtn("卸载", "trash", delegate { UninstallSelectedAsync(); }, false);
                uninstallBtn.Margin = new Thickness(0, 0, 8, 0);
                applyBtn = Theme.ActionBtn("应用", "check", delegate { ApplySelected(); }, true);

                actions.Children.Add(personaBtn);
                actions.Children.Add(uninstallBtn);
                actions.Children.Add(applyBtn);
                row.Children.Add(actions);

                statusText = new TextBlock {
                    Text = "就绪",
                    Foreground = Theme.Muted,
                    FontSize = 12,
                    TextTrimming = TextTrimming.CharacterEllipsis,
                    VerticalAlignment = VerticalAlignment.Center,
                    Margin = new Thickness(0, 0, 12, 0)
                };
                row.Children.Add(statusText);

                return bar;
            }

            public void Reload() {
                Reload(null);
            }

            void Reload(string selectId) {
                if (Dispatcher.HasShutdownStarted || Dispatcher.HasShutdownFinished) return;
                ListEntry prev = SelectedEntry();
                string keepId = selectId ?? (prev != null ? prev.SelectionId : null);

                scanErrors = new List<string>();
                List<SkinPack> discovered = SkinPack.Discover(skinRoot, scanErrors);
                rolePacks = discovered.Where(p => p.IsRole).ToList();

                RebuildList(keepId);
                UpdateWarningBanner();
                UpdateActionButtons();
            }

            void RebuildList(string selectId) {
                packList.Items.Clear();

                List<SkinPack> mains = rolePacks
                    .Where(p => p.IsCharacter)
                    .OrderBy(p => p.Name, StringComparer.CurrentCultureIgnoreCase)
                    .ThenBy(p => p.CharacterId, StringComparer.OrdinalIgnoreCase)
                    .ToList();
                var mainIdSet = new HashSet<string>(mains.Select(p => p.CharacterId), StringComparer.OrdinalIgnoreCase);

                List<SkinPack> exts = rolePacks
                    .Where(p => p.IsExtension)
                    .OrderBy(p => p.Name, StringComparer.CurrentCultureIgnoreCase)
                    .ThenBy(p => p.OutfitId, StringComparer.OrdinalIgnoreCase)
                    .ToList();

                List<SkinPack> builtInExts = exts.Where(p => IsBuiltInId(p.CharacterId)).ToList();
                var entries = new List<ListEntry>();
                entries.Add(new ListEntry(true, null, false, builtInExts.Count));
                for (int i = 0; i < builtInExts.Count; i++)
                    entries.Add(new ListEntry(false, builtInExts[i], false, 0));

                for (int i = 0; i < mains.Count; i++) {
                    SkinPack main = mains[i];
                    List<SkinPack> children = exts
                        .Where(p => String.Equals(p.CharacterId, main.CharacterId, StringComparison.OrdinalIgnoreCase))
                        .ToList();
                    entries.Add(new ListEntry(false, main, false, children.Count));
                    for (int j = 0; j < children.Count; j++)
                        entries.Add(new ListEntry(false, children[j], false, 0));
                }

                List<SkinPack> orphans = exts
                    .Where(p => !IsBuiltInId(p.CharacterId) && !mainIdSet.Contains(p.CharacterId))
                    .ToList();
                for (int i = 0; i < orphans.Count; i++)
                    entries.Add(new ListEntry(false, orphans[i], true, 0));

                summaryText.Text = (mains.Count + 1) + " 个角色 · " + exts.Count + " 套扩展";
                emptyHint.Visibility = rolePacks.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

                ListBoxItem toSelect = null;
                for (int i = 0; i < entries.Count; i++) {
                    ListEntry entry = entries[i];
                    ListBoxItem item = BuildListItem(entry);
                    packList.Items.Add(item);
                    if (KeepMatch(selectId, entry.SelectionId)) toSelect = item;
                }
                if (toSelect != null) {
                    packList.SelectedItem = toSelect;
                    packList.ScrollIntoView(toSelect);
                } else if (packList.Items.Count > 0) {
                    packList.SelectedIndex = 0;
                }
            }

            static bool KeepMatch(string target, string current) {
                return !String.IsNullOrEmpty(target) && String.Equals(target, current, StringComparison.OrdinalIgnoreCase);
            }

            ListBoxItem BuildListItem(ListEntry entry) {
                SkinPack activePack = CharacterCatalog.ActivePack;
                string activeId = CharacterCatalog.ActiveId ?? BuiltInId;
                bool isActive = entry.IsBuiltIn
                    ? (IsBuiltInId(activeId) && (activePack == null || !activePack.IsRole))
                    : (activePack != null && String.Equals(activePack.Key, entry.Pack.Key, StringComparison.OrdinalIgnoreCase));

                bool isIndented = !entry.IsBuiltIn && entry.Pack.IsExtension && !entry.MissingMain;
                var row = new DockPanel {
                    Margin = new Thickness(isIndented ? 22 : 0, 2, 0, 2)
                };

                ImageSource thumb = entry.IsBuiltIn
                    ? (CharacterCatalog.Head(BuiltInId) ?? Theme.AvatarHead)
                    : (entry.Pack.Avatar ?? entry.Pack.Idle);
                var avatar = Theme.AvatarBadge(isIndented ? 30 : 36, thumb);
                avatar.Margin = new Thickness(0, 0, 10, 0);
                DockPanel.SetDock(avatar, Dock.Left);
                row.Children.Add(avatar);

                var badges = new StackPanel {
                    Orientation = Orientation.Horizontal,
                    VerticalAlignment = VerticalAlignment.Center,
                    Margin = new Thickness(8, 0, 0, 0)
                };
                DockPanel.SetDock(badges, Dock.Right);

                if (isActive)
                    badges.Children.Add(MakePill("当前使用", Theme.AccentInk, Theme.AccentSoft, Theme.AccentSoftBorder));

                if (entry.MissingMain) {
                    badges.Children.Add(MakePill("缺少主包：" + entry.Pack.CharacterId, Theme.Danger, Theme.DangerSoft, Theme.Danger));
                } else if (entry.IsBuiltIn) {
                    badges.Children.Add(MakePill("内置角色", Theme.Muted, Theme.Paper, Theme.Border));
                } else if (entry.Pack.IsCharacter) {
                    badges.Children.Add(MakePill("角色主包", Theme.AccentInk, Theme.AccentSoft, Theme.AccentSoftBorder));
                    if (HasLocalPersona(dataDir, entry.Pack.CharacterId))
                        badges.Children.Add(MakePill("已改人设", Theme.Muted, Theme.Paper, Theme.Border));
                } else {
                    badges.Children.Add(MakePill("服装扩展", Theme.Muted, Theme.Paper, Theme.Border));
                }
                row.Children.Add(badges);

                var info = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
                string title = entry.IsBuiltIn ? "小丝侑" : entry.Pack.Name;
                var titleRow = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
                titleRow.Children.Add(new TextBlock {
                    Text = title,
                    FontSize = isIndented ? 13 : 14,
                    FontWeight = isIndented ? FontWeights.Medium : FontWeights.SemiBold,
                    Foreground = entry.MissingMain ? Theme.Muted : Theme.Ink,
                    TextTrimming = TextTrimming.CharacterEllipsis
                });
                if (!entry.IsBuiltIn && !String.IsNullOrWhiteSpace(entry.Pack.Version)) {
                    titleRow.Children.Add(new TextBlock {
                        Text = "v" + entry.Pack.Version.Trim(),
                        FontFamily = Theme.MonoFont,
                        FontSize = 11,
                        Foreground = Theme.Muted,
                        Margin = new Thickness(7, 2, 0, 0),
                        VerticalAlignment = VerticalAlignment.Center
                    });
                }
                info.Children.Add(titleRow);

                info.Children.Add(new TextBlock {
                    Text = BuildSubtitle(entry),
                    FontSize = 11.5,
                    Foreground = entry.MissingMain ? Theme.Danger : Theme.Muted,
                    TextTrimming = TextTrimming.CharacterEllipsis,
                    Margin = new Thickness(0, 2, 0, 0)
                });
                row.Children.Add(info);

                var item = new ListBoxItem {
                    Style = Theme.StyleOf("CardListBoxItemStyle"),
                    Content = row,
                    Tag = entry,
                    Padding = new Thickness(8, 6, 8, 6),
                    HorizontalContentAlignment = HorizontalAlignment.Stretch
                };
                item.MouseDoubleClick += delegate {
                    if (!busy && entry.CanApply) {
                        packList.SelectedItem = item;
                        ApplySelected();
                    }
                };
                return item;
            }

            string BuildSubtitle(ListEntry entry) {
                if (entry.IsBuiltIn)
                    return "ID: xiaosiyou · 本地人设: Memory.md";

                SkinPack p = entry.Pack;
                var parts = new List<string>();
                if (p.IsCharacter)
                    parts.Add("ID: " + p.CharacterId);
                else
                    parts.Add(p.CharacterId + " / " + p.OutfitId);

                if (!String.IsNullOrWhiteSpace(p.Author))
                    parts.Add("作者: " + p.Author.Trim());
                if (p.Actions != null && p.Actions.Length > 0)
                    parts.Add(p.Actions.Length + " 个自定义动作");
                if (entry.MissingMain)
                    parts.Add("需先安装主包 " + p.CharacterId + " 才可应用");
                return String.Join(" · ", parts.ToArray());
            }

            static Border MakePill(string text, Brush fg, Brush bg, Brush border) {
                return new Border {
                    Background = bg,
                    BorderBrush = border,
                    BorderThickness = new Thickness(1),
                    CornerRadius = new CornerRadius(10),
                    Padding = new Thickness(7, 2, 7, 2),
                    Margin = new Thickness(4, 0, 0, 0),
                    Child = new TextBlock {
                        Text = text,
                        FontSize = 11,
                        Foreground = fg
                    }
                };
            }

            void UpdateWarningBanner() {
                var notes = new List<string>();
                var missingMainIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                var mainIds = new HashSet<string>(
                    rolePacks.Where(p => p.IsCharacter).Select(p => p.CharacterId),
                    StringComparer.OrdinalIgnoreCase);

                for (int i = 0; i < rolePacks.Count; i++) {
                    SkinPack p = rolePacks[i];
                    if (p.IsExtension && !IsBuiltInId(p.CharacterId) && !mainIds.Contains(p.CharacterId))
                        missingMainIds.Add(p.CharacterId);
                }

                if (missingMainIds.Count > 0) {
                    string[] sorted = missingMainIds.OrderBy(s => s, StringComparer.OrdinalIgnoreCase).ToArray();
                    notes.Add("部分服装扩展缺少所属角色主包（" + String.Join("、", sorted) + "），暂不可应用，请先安装对应主包。");
                }
                if (scanErrors.Count > 0) {
                    List<string> dupErrors = scanErrors.Where(e => e != null && e.IndexOf("重复角色包标识", StringComparison.Ordinal) >= 0).ToList();
                    List<string> otherErrors = scanErrors.Where(e => e == null || e.IndexOf("重复角色包标识", StringComparison.Ordinal) < 0).ToList();
                    if (dupErrors.Count > 0)
                        notes.Add("检测到 " + dupErrors.Count + " 处重复角色包冲突，请清理重复目录：" + dupErrors[0]);
                    if (otherErrors.Count > 0)
                        notes.Add("扫描跳过 " + otherErrors.Count + " 个无效目录：" + otherErrors[0]);
                }

                if (notes.Count > 0) {
                    warningText.Text = String.Join("\n", notes.ToArray());
                    warningBanner.Visibility = Visibility.Visible;
                } else {
                    warningBanner.Visibility = Visibility.Collapsed;
                }
            }

            ListEntry SelectedEntry() {
                var item = packList.SelectedItem as ListBoxItem;
                return item != null ? (item.Tag as ListEntry) : null;
            }

            void UpdateActionButtons() {
                ListEntry entry = SelectedEntry();
                bool locked = busy;

                installBtn.IsEnabled = !locked;
                refreshBtn.IsEnabled = !locked;
                folderBtn.IsEnabled = !locked;
                closeBtn.IsEnabled = !locked;
                packList.IsEnabled = !locked;

                personaBtn.IsEnabled = !locked && entry != null && entry.CanEditPersona;
                personaBtn.ToolTip = (entry != null && !entry.CanEditPersona)
                    ? "服装扩展沿用所属角色的人设，不能单独修改人设"
                    : "打开本地人设文件（仅首次编辑时复制默认人设，更新包不覆盖）";

                uninstallBtn.IsEnabled = !locked && entry != null && entry.CanUninstall;
                uninstallBtn.ToolTip = (entry != null && entry.IsBuiltIn)
                    ? "内置角色小丝侑不可卸载"
                    : "移出 Skins 至专有备份目录，保留个人数据与人设";

                applyBtn.IsEnabled = !locked && entry != null && entry.CanApply;
                if (entry != null && entry.MissingMain)
                    applyBtn.ToolTip = "缺少所属主包（" + entry.Pack.CharacterId + "），暂不可应用";
                else if (entry != null && entry.IsBuiltIn)
                    applyBtn.ToolTip = "内置角色请在右键「换装」菜单切换";
                else
                    applyBtn.ToolTip = "切换到此角色或服装";
            }

            void SetBusy(bool value, string message) {
                busy = value;
                Cursor = value ? Cursors.Wait : null;
                if (!String.IsNullOrEmpty(message)) SetStatus(message, false);
                UpdateActionButtons();
            }

            void SetStatus(string message, bool isError) {
                string text = String.IsNullOrWhiteSpace(message) ? "就绪" : message;
                statusText.Text = text;
                statusText.ToolTip = text;
                statusText.Foreground = isError ? Theme.Danger : Theme.Muted;
            }

            async void InstallFromZipAsync() {
                if (busy) return;
                var dlg = new OpenFileDialog {
                    Title = "选择角色包或服装扩展 ZIP",
                    Filter = "角色/服装压缩包 (*.zip; *.skinkit)|*.zip;*.skinkit|所有文件 (*.*)|*.*",
                    CheckFileExists = true,
                    Multiselect = false
                };
                if (Directory.Exists(skinRoot)) dlg.InitialDirectory = skinRoot;
                if (dlg.ShowDialog(this) != true) return;

                string zipPath = dlg.FileName;
                string fileName = Path.GetFileName(zipPath);
                SetBusy(true, "正在读取压缩包：" + fileName + "…");

                SkinEditorDocument doc;
                try {
                    doc = await Task.Run<SkinEditorDocument>(delegate { return SkinEditorArchive.Open(zipPath); });
                } catch (Exception ex) {
                    if (Dispatcher.HasShutdownStarted || Dispatcher.HasShutdownFinished) return;
                    string msg = FormatError(ex);
                    SetBusy(false, null);
                    SetStatus("读取压缩包失败：" + msg, true);
                    Ui.Alert(this, "安装失败", msg);
                    return;
                }

                if (Dispatcher.HasShutdownStarted || Dispatcher.HasShutdownFinished) return;

                try {
                    ValidateRoleDocument(doc);
                } catch (Exception ex) {
                    string msg = FormatError(ex);
                    SetBusy(false, null);
                    SetStatus("不支持的压缩包：" + msg, true);
                    Ui.Alert(this, "无法安装", msg);
                    return;
                }

                string expectedKey = "role:" + doc.CharacterId + ":" + doc.OutfitId;
                bool hasMain;
                List<SkinPack> matches;
                try {
                    matches = ScanRoleInstallTargets(skinRoot, expectedKey, doc.CharacterId, out hasMain);
                } catch (Exception ex) {
                    string msg = FormatError(ex);
                    SetBusy(false, null);
                    SetStatus("扫描 Skins 目录失败：" + msg, true);
                    Ui.Alert(this, "扫描失败", msg);
                    return;
                }
                if (doc.IsExtension && !IsBuiltInId(doc.CharacterId) && !hasMain) {
                    string msg = "尚未安装对应的角色主包（" + doc.CharacterId + "），请先安装主包后再安装此服装扩展。";
                    SetBusy(false, null);
                    SetStatus(msg, true);
                    Ui.Alert(this, "缺少角色主包", msg);
                    return;
                }

                if (matches.Count > 1) {
                    string conflictMsg = BuildDuplicateConflictMessage(expectedKey, matches);
                    SetBusy(false, null);
                    SetStatus("检测到重复角色包冲突：" + expectedKey, true);
                    Ui.Alert(this, "检测到重复角色包冲突", conflictMsg);
                    return;
                }

                bool replace = false;
                if (matches.Count == 1) {
                    SkinPack oldPack = matches[0];
                    string oldVer = String.IsNullOrWhiteSpace(oldPack.Version) ? "未知" : oldPack.Version.Trim();
                    string newVer = String.IsNullOrWhiteSpace(doc.Version) ? "未知" : doc.Version.Trim();
                    string confirmMsg = "已安装同标识" + (doc.IsCharacter ? "角色主包" : "服装扩展") + "「" + oldPack.Name + "」"
                        + "（" + doc.CharacterId + (doc.IsExtension ? " / " + doc.OutfitId : "") + "）。\n"
                        + "版本：" + oldVer + " → " + newVer + "\n\n"
                        + "更新会先校验新包再替换，原目录将移入 " + BackupDirName + " 保留备份，失败自动恢复原包，且不会覆盖您的本地人设和个人数据。确定更新吗？";
                    SetBusy(false, null);
                    if (!Ui.Confirm(this, "确认更新角色包", confirmMsg, "更新替换", false)) {
                        SetStatus("已取消更新。", false);
                        return;
                    }
                    replace = true;
                    SetBusy(true, "正在更新「" + doc.Name + "」…");
                } else {
                    SetBusy(true, "正在安装「" + doc.Name + "」…");
                }

                SkinPack activeBefore = CharacterCatalog.ActivePack;
                bool wasActive = activeBefore != null
                    && String.Equals(activeBefore.Key, expectedKey, StringComparison.OrdinalIgnoreCase);

                string targetRoot = skinRoot;
                try {
                    SkinPack installed = await Task.Run<SkinPack>(delegate {
                        return Install(targetRoot, doc, replace);
                    });
                    if (Dispatcher.HasShutdownStarted || Dispatcher.HasShutdownFinished) return;
                    SetBusy(false, null);
                    NotifyHost(wasActive ? installed.Key : null);
                    Reload(installed.Key);
                    SetStatus(replace
                        ? ("已更新「" + installed.Name + "」，原目录已备份至 " + BackupDirName + "。")
                        : ("已安装「" + installed.Name + "」。"), false);
                } catch (Exception ex) {
                    if (Dispatcher.HasShutdownStarted || Dispatcher.HasShutdownFinished) return;
                    string msg = FormatError(ex);
                    SetBusy(false, null);
                    SetStatus((replace ? "更新失败：" : "安装失败：") + msg, true);
                    Ui.Alert(this, replace ? "更新角色包失败" : "安装角色包失败", msg);
                }
            }

            async void UninstallSelectedAsync() {
                if (busy) return;
                ListEntry entry = SelectedEntry();
                if (entry == null || !entry.CanUninstall) return;

                SkinPack pack = entry.Pack;
                SkinPack activePack = CharacterCatalog.ActivePack;
                bool isDirectActive = activePack != null
                    && String.Equals(activePack.Key, pack.Key, StringComparison.OrdinalIgnoreCase);
                bool isMainOfActiveExt = pack.IsCharacter && activePack != null && activePack.IsExtension
                    && String.Equals(activePack.CharacterId, pack.CharacterId, StringComparison.OrdinalIgnoreCase);

                var lines = new List<string>();
                lines.Add("确定卸载「" + pack.Name + "」吗？");
                lines.Add("该包会从 Skins 移入专有备份目录（" + BackupDirName + "），个人人设与对话记录全部保留。");
                if (pack.IsCharacter && entry.ExtensionCount > 0)
                    lines.Add("注意：该角色下有 " + entry.ExtensionCount + " 套服装扩展，卸载主包后扩展将暂不可用。");
                if (isDirectActive || isMainOfActiveExt)
                    lines.Add("当前正在使用此角色/服装，卸载后将自动回退。");

                if (!Ui.Confirm(this, "确认卸载", String.Join("\n\n", lines.ToArray()), "移出并备份", true))
                    return;

                string suggestedKey = null;
                if (isDirectActive && pack.IsExtension && !IsBuiltInId(pack.CharacterId)) {
                    SkinPack mainPack = FindMainCharacter(rolePacks, pack.CharacterId);
                    if (mainPack != null) suggestedKey = mainPack.Key;
                }

                SetBusy(true, "正在移出「" + pack.Name + "」至备份目录…");
                string targetRoot = skinRoot;
                try {
                    string backupPath = await Task.Run<string>(delegate {
                        return MovePackToBackup(targetRoot, pack);
                    });
                    if (Dispatcher.HasShutdownStarted || Dispatcher.HasShutdownFinished) return;
                    SetBusy(false, null);
                    NotifyHost(null);
                    Reload(suggestedKey);
                    SetStatus("已移出至备份：" + Path.GetFileName(backupPath), false);
                } catch (Exception ex) {
                    if (Dispatcher.HasShutdownStarted || Dispatcher.HasShutdownFinished) return;
                    string msg = FormatError(ex);
                    SetBusy(false, null);
                    SetStatus("卸载失败：" + msg, true);
                    Ui.Alert(this, "卸载失败", msg);
                }
            }

            void ApplySelected() {
                if (busy) return;
                ListEntry entry = SelectedEntry();
                if (entry == null || !entry.CanApply) return;
                NotifyHost(entry.Pack.Key);
                Reload(entry.SelectionId);
                SetStatus("已应用「" + entry.Pack.Name + "」。", false);
            }

            void EditSelectedPersona() {
                if (busy) return;
                ListEntry entry = SelectedEntry();
                if (entry == null || !entry.CanEditPersona) return;
                try {
                    string path = EnsureAndOpenLocalPersona(dataDir, entry.IsBuiltIn ? null : entry.Pack);
                    Reload(entry.SelectionId);
                    SetStatus("已打开本地人设：" + path, false);
                } catch (Exception ex) {
                    string msg = FormatError(ex);
                    SetStatus("打开本地人设失败：" + msg, true);
                    Ui.Alert(this, "编辑人设失败", msg);
                }
            }

            void OpenSkinsFolder() {
                try {
                    Directory.CreateDirectory(skinRoot);
                    Process.Start(new ProcessStartInfo(skinRoot) { UseShellExecute = true });
                } catch (Exception ex) {
                    Ui.Alert(this, "打开皮肤目录失败", FormatError(ex));
                }
            }

            void NotifyHost(string suggestedKey) {
                if (onChanged == null) return;
                suppressingNotify = true;
                try { onChanged(suggestedKey); } finally { suppressingNotify = false; }
            }

            void OnThemeOrOutfitChanged() {
                if (!Dispatcher.CheckAccess()) {
                    Dispatcher.BeginInvoke(new Action(OnThemeOrOutfitChanged));
                    return;
                }
                if (!busy && !suppressingNotify) Reload();
            }

            void OnPreviewKeyDown(object sender, KeyEventArgs e) {
                if (e.Key == Key.Escape && !busy) {
                    Close();
                    e.Handled = true;
                }
            }

            void OnClosing(object sender, CancelEventArgs e) {
                if (busy) {
                    e.Cancel = true;
                    SetStatus("正在执行安装或卸载操作，请稍候再关闭。", false);
                }
            }

            void OnClosed(object sender, EventArgs e) {
                Theme.ThemeChanged -= OnThemeOrOutfitChanged;
                Theme.OutfitChanged -= OnThemeOrOutfitChanged;
            }
        }
    }
}
