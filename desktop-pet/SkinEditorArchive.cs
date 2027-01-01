// 皮肤与角色编辑器通用 ZIP 资源包导入与导出：按清单白名单处理已知文件，打开时经临时目录载入内存，导出时不覆盖已有文件。
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Text;
using System.Web.Script.Serialization;

namespace Xiaosiyou {
    internal static class SkinEditorArchive {
        const long MaxJsonBytes = 1024L * 1024L;
        const long MaxPersonaBytes = 1024L * 1024L;
        const long MaxImageBytes = 32L * 1024L * 1024L;
        const long MaxTotalBytes = 256L * 1024L * 1024L;

        // 解压 ZIP 中的白名单皮肤/角色文件到系统临时唯一子目录并载入内存文档，结束后仅删除本次临时目录。
        public static SkinEditorDocument Open(string zipPath) {
            if (String.IsNullOrWhiteSpace(zipPath))
                throw new ArgumentException("皮肤压缩包路径不能为空。", "zipPath");
            string fullZipPath = Path.GetFullPath(zipPath);
            if (!File.Exists(fullZipPath))
                throw new FileNotFoundException("找不到皮肤压缩包。", fullZipPath);

            string tempDir = null;
            try {
                using (var fs = new FileStream(fullZipPath, FileMode.Open, FileAccess.Read, FileShare.Read))
                using (var archive = new ZipArchive(fs, ZipArchiveMode.Read)) {
                    string skinPrefix;
                    ZipArchiveEntry skinEntry = FindSkinEntry(archive, out skinPrefix);
                    byte[] skinJsonBytes = ReadEntryBytes(skinEntry, "skin.json", MaxJsonBytes);
                    Dictionary<string, string> knownFiles = BuildImportKnownFileMap(skinJsonBytes);
                    List<KeyValuePair<ZipArchiveEntry, string>> matched = CollectImportEntries(archive, skinPrefix, knownFiles);

                    tempDir = CreateTempDirectory();
                    long totalBytes = skinJsonBytes.Length;
                    if (totalBytes > MaxTotalBytes)
                        throw new InvalidDataException("压缩包解压总大小超出限制。");
                    File.WriteAllBytes(Path.Combine(tempDir, "skin.json"), skinJsonBytes);

                    for (int i = 0; i < matched.Count; i++) {
                        ZipArchiveEntry entry = matched[i].Key;
                        string canonicalName = matched[i].Value;
                        if (StringComparer.OrdinalIgnoreCase.Equals(canonicalName, "skin.json"))
                            continue;
                        totalBytes = ExtractEntry(entry, Path.Combine(tempDir, canonicalName), canonicalName, MaxBytesForFile(canonicalName), totalBytes);
                    }
                }
                return SkinEditorDocument.Open(tempDir);
            } finally {
                TryDeleteDirectory(tempDir);
            }
        }

        // 将编辑文档写入临时目录，再把白名单皮肤/角色文件以 UTF-8 平铺写入新 ZIP，绝不覆盖已有文件。
        public static void Export(SkinEditorDocument doc, string zipPath) {
            if (doc == null) throw new ArgumentNullException("doc");
            if (String.IsNullOrWhiteSpace(zipPath))
                throw new ArgumentException("导出路径不能为空。", "zipPath");
            string fullZipPath = Path.GetFullPath(zipPath);
            if (Directory.Exists(fullZipPath))
                throw new IOException("导出路径不能是现有目录。");
            if (File.Exists(fullZipPath))
                throw new IOException("目标 ZIP 文件已存在，不能覆盖：" + fullZipPath);

            string parentDir = Path.GetDirectoryName(fullZipPath);
            if (!String.IsNullOrEmpty(parentDir) && !Directory.Exists(parentDir))
                Directory.CreateDirectory(parentDir);

            string tempDir = null;
            bool createdZip = false;
            bool completed = false;
            try {
                tempDir = CreateTempDirectory();
                doc.WriteFiles(tempDir);

                List<string> filesToPack = CollectExportFiles(tempDir, doc);
                using (var fs = new FileStream(fullZipPath, FileMode.CreateNew, FileAccess.Write, FileShare.None)) {
                    createdZip = true;
                    using (var archive = new ZipArchive(fs, ZipArchiveMode.Create, false, Encoding.UTF8)) {
                        for (int i = 0; i < filesToPack.Count; i++) {
                            string fileName = filesToPack[i];
                            string srcPath = Path.Combine(tempDir, fileName);
                            ZipArchiveEntry entry = archive.CreateEntry(fileName, CompressionLevel.Optimal);
                            using (var src = new FileStream(srcPath, FileMode.Open, FileAccess.Read, FileShare.Read))
                            using (var dst = entry.Open()) {
                                src.CopyTo(dst);
                            }
                        }
                    }
                }
                completed = true;
            } finally {
                TryDeleteDirectory(tempDir);
                if (createdZip && !completed) TryDeleteFile(fullZipPath);
            }
        }

        // 统一维护基础皮肤白名单（skin.json、idle.png 为必需，标准动作图与 frames.json 为可选）。
        static List<string> BuildBaseKnownFileList() {
            var files = new List<string>();
            files.Add("skin.json");
            files.Add("idle.png");
            PetGesture[] clips = SkinPack.KnownGestures;
            for (int i = 0; i < clips.Length; i++)
                files.Add(clips[i].Name + ".png");
            files.Add("frames.json");
            return files;
        }

        // 结合 skin.json 清单构造导入白名单：新角色包额外允许 avatar.png、主包 persona.md 与已声明动作图。
        static Dictionary<string, string> BuildImportKnownFileMap(byte[] skinJsonBytes) {
            List<string> list = BuildBaseKnownFileList();
            var map = new Dictionary<string, string>(list.Count + 8, StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < list.Count; i++)
                map[list[i]] = list[i];

            string json;
            using (var ms = new MemoryStream(skinJsonBytes, false))
            using (var reader = new StreamReader(ms, Encoding.UTF8, true))
                json = reader.ReadToEnd();

            Dictionary<string, object> raw;
            try {
                raw = new JavaScriptSerializer().Deserialize<Dictionary<string, object>>(json);
            } catch (Exception ex) {
                throw new InvalidDataException("skin.json 解析失败：" + ex.Message, ex);
            }
            if (raw == null)
                throw new InvalidDataException("skin.json 内容无效。");

            object kindObj;
            string kind = null;
            if (raw.TryGetValue("kind", out kindObj) && kindObj != null) {
                kind = kindObj as string;
                if (kind == null)
                    throw new InvalidDataException("skin.json 的 kind 必须为字符串。");
            }

            bool isCharacter = String.Equals(kind, "character", StringComparison.Ordinal);
            bool isExtension = String.Equals(kind, "outfit", StringComparison.Ordinal);
            if (!isCharacter && !isExtension)
                return map;

            map["avatar.png"] = "avatar.png";
            // 服装包同样提取 persona.md 以交给统一加载器明确拒绝，而非静默丢弃。
            map["persona.md"] = "persona.md";

            object actionsObj;
            if (raw.TryGetValue("actions", out actionsObj) && actionsObj != null) {
                var actionsList = actionsObj as IList;
                if (actionsList == null)
                    throw new InvalidDataException("skin.json 的 actions 必须为数组。");
                var seenIds = new HashSet<string>(StringComparer.Ordinal);
                for (int i = 0; i < actionsList.Count; i++) {
                    var item = actionsList[i] as Dictionary<string, object>;
                    if (item == null)
                        throw new InvalidDataException("skin.json 的 actions 项格式无效。");
                    object idObj;
                    string id = item.TryGetValue("id", out idObj) ? (idObj as string) : null;
                    if (!SkinEditorDocument.IsValidRoleId(id))
                        throw new InvalidDataException("skin.json 包含非法动作 ID：" + (id ?? ""));
                    if (!seenIds.Add(id))
                        throw new InvalidDataException("skin.json 包含重复动作 ID：" + id);
                    string actionFile = "action-" + id + ".png";
                    map[actionFile] = actionFile;
                }
            }
            return map;
        }

        // 定位包内唯一的 skin.json 及其目录前缀，兼容平铺与单层模板目录（如 white-template/skin.json）。
        static ZipArchiveEntry FindSkinEntry(ZipArchive archive, out string skinPrefix) {
            ZipArchiveEntry foundEntry = null;
            skinPrefix = null;
            for (int i = 0; i < archive.Entries.Count; i++) {
                ZipArchiveEntry entry = archive.Entries[i];
                string normalized;
                bool isDirectory;
                if (!TryNormalizeEntryPath(entry.FullName, out normalized, out isDirectory))
                    throw new InvalidDataException("压缩包包含非法路径：" + entry.FullName);
                if (isDirectory || IsIgnoredMetadataPath(normalized)) continue;

                int slash = normalized.LastIndexOf('/');
                string fileName = slash >= 0 ? normalized.Substring(slash + 1) : normalized;
                if (!StringComparer.OrdinalIgnoreCase.Equals(fileName, "skin.json")) continue;

                if (foundEntry != null)
                    throw new InvalidDataException("压缩包中包含多个 skin.json，请仅打包单个皮肤。");
                foundEntry = entry;
                skinPrefix = slash >= 0 ? normalized.Substring(0, slash + 1) : "";
            }
            if (foundEntry == null)
                throw new InvalidDataException("压缩包中缺少 skin.json。");
            return foundEntry;
        }

        // 仅筛选皮肤目录顶层的已知文件，安全忽略 README.md 等非皮肤文件与子目录。
        static List<KeyValuePair<ZipArchiveEntry, string>> CollectImportEntries(
            ZipArchive archive, string skinPrefix, Dictionary<string, string> knownFiles) {
            var matched = new List<KeyValuePair<ZipArchiveEntry, string>>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            bool hasIdle = false;

            for (int i = 0; i < archive.Entries.Count; i++) {
                ZipArchiveEntry entry = archive.Entries[i];
                string normalized;
                bool isDirectory;
                if (!TryNormalizeEntryPath(entry.FullName, out normalized, out isDirectory))
                    throw new InvalidDataException("压缩包包含非法路径：" + entry.FullName);
                if (isDirectory || IsIgnoredMetadataPath(normalized)) continue;

                string rel;
                if (skinPrefix.Length == 0) {
                    rel = normalized;
                } else {
                    if (!normalized.StartsWith(skinPrefix, StringComparison.OrdinalIgnoreCase)) continue;
                    rel = normalized.Substring(skinPrefix.Length);
                }
                if (rel.IndexOf('/') >= 0) continue;

                string canonicalName;
                if (!knownFiles.TryGetValue(rel, out canonicalName)) continue;

                if (!seen.Add(canonicalName))
                    throw new InvalidDataException("压缩包中存在重复文件：" + canonicalName);
                if (StringComparer.OrdinalIgnoreCase.Equals(canonicalName, "idle.png"))
                    hasIdle = true;
                matched.Add(new KeyValuePair<ZipArchiveEntry, string>(entry, canonicalName));
            }

            if (!hasIdle)
                throw new InvalidDataException("压缩包中缺少 idle.png。");
            return matched;
        }

        static List<string> CollectExportFiles(string folder, SkinEditorDocument doc) {
            if (!File.Exists(Path.Combine(folder, "skin.json")))
                throw new InvalidDataException("导出的皮肤数据缺少 skin.json。");
            if (!File.Exists(Path.Combine(folder, "idle.png")))
                throw new InvalidDataException("导出的皮肤数据缺少 idle.png。");

            var files = new List<string>();
            var added = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            List<string> baseKnown = BuildBaseKnownFileList();
            for (int i = 0; i < baseKnown.Count; i++) {
                string name = baseKnown[i];
                if (File.Exists(Path.Combine(folder, name)) && added.Add(name))
                    files.Add(name);
            }

            if (doc.IsRole) {
                if (File.Exists(Path.Combine(folder, "avatar.png")) && added.Add("avatar.png"))
                    files.Add("avatar.png");
                if (doc.IsCharacter && File.Exists(Path.Combine(folder, "persona.md")) && added.Add("persona.md"))
                    files.Add("persona.md");

                CharacterAction[] actions = doc.Actions;
                for (int i = 0; i < actions.Length; i++) {
                    CharacterAction action = actions[i];
                    if (action == null || !SkinEditorDocument.IsValidRoleId(action.id))
                        throw new InvalidDataException("导出的自定义动作 ID 无效。");
                    string fileName = action.FileName;
                    if (!File.Exists(Path.Combine(folder, fileName)))
                        throw new InvalidDataException("导出的皮肤数据缺少 " + fileName + "。");
                    if (added.Add(fileName))
                        files.Add(fileName);
                }
            }
            return files;
        }

        static long MaxBytesForFile(string fileName) {
            if (fileName.EndsWith(".json", StringComparison.OrdinalIgnoreCase))
                return MaxJsonBytes;
            if (fileName.EndsWith(".md", StringComparison.OrdinalIgnoreCase))
                return MaxPersonaBytes;
            return MaxImageBytes;
        }

        static byte[] ReadEntryBytes(ZipArchiveEntry entry, string displayName, long maxBytes) {
            if (entry.Length < 0 || entry.Length > maxBytes)
                throw new InvalidDataException("压缩包中文件过大：" + displayName);
            var buffer = new byte[16384];
            long total = 0;
            using (Stream src = entry.Open())
            using (var ms = new MemoryStream()) {
                int read;
                while ((read = src.Read(buffer, 0, buffer.Length)) > 0) {
                    total += read;
                    if (total > maxBytes)
                        throw new InvalidDataException("压缩包中文件过大：" + displayName);
                    ms.Write(buffer, 0, read);
                }
                return ms.ToArray();
            }
        }

        static bool TryNormalizeEntryPath(string fullName, out string normalized, out bool isDirectory) {
            normalized = null;
            isDirectory = false;
            if (String.IsNullOrEmpty(fullName)) return false;

            string p = fullName.Replace('\\', '/');
            if (p.IndexOf('\0') >= 0 || p.IndexOf(':') >= 0) return false;
            if (p[0] == '/') return false;
            if (p[p.Length - 1] == '/') {
                isDirectory = true;
                p = p.TrimEnd('/');
                if (p.Length == 0) {
                    normalized = "";
                    return true;
                }
            }

            string[] parts = p.Split('/');
            var clean = new List<string>(parts.Length);
            for (int i = 0; i < parts.Length; i++) {
                string seg = parts[i];
                if (seg.Length == 0 || seg == "..") return false;
                if (seg == ".") continue;
                clean.Add(seg);
            }
            if (clean.Count == 0) {
                if (isDirectory) {
                    normalized = "";
                    return true;
                }
                return false;
            }
            normalized = String.Join("/", clean.ToArray());
            return true;
        }

        static bool IsIgnoredMetadataPath(string normalized) {
            if (normalized.StartsWith("__MACOSX/", StringComparison.OrdinalIgnoreCase)) return true;
            int slash = normalized.LastIndexOf('/');
            string fileName = slash >= 0 ? normalized.Substring(slash + 1) : normalized;
            return fileName.StartsWith("._", StringComparison.Ordinal);
        }

        static long ExtractEntry(ZipArchiveEntry entry, string destPath, string displayName, long maxFileBytes, long totalBytes) {
            if (entry.Length < 0 || entry.Length > maxFileBytes)
                throw new InvalidDataException("压缩包中文件过大：" + displayName);
            if (totalBytes + entry.Length > MaxTotalBytes)
                throw new InvalidDataException("压缩包解压总大小超出限制。");

            var buffer = new byte[81920];
            long fileBytes = 0;
            using (Stream src = entry.Open())
            using (var dst = new FileStream(destPath, FileMode.CreateNew, FileAccess.Write, FileShare.None)) {
                int read;
                while ((read = src.Read(buffer, 0, buffer.Length)) > 0) {
                    fileBytes += read;
                    totalBytes += read;
                    if (fileBytes > maxFileBytes)
                        throw new InvalidDataException("压缩包中文件过大：" + displayName);
                    if (totalBytes > MaxTotalBytes)
                        throw new InvalidDataException("压缩包解压总大小超出限制。");
                    dst.Write(buffer, 0, read);
                }
            }
            return totalBytes;
        }

        static string CreateTempDirectory() {
            string baseTemp = Path.GetTempPath();
            for (int i = 0; i < 8; i++) {
                string dir = Path.Combine(baseTemp, "Xiaosiyou-Skin-" + Guid.NewGuid().ToString("N"));
                if (!Directory.Exists(dir) && !File.Exists(dir)) {
                    Directory.CreateDirectory(dir);
                    return dir;
                }
            }
            throw new IOException("无法创建皮肤编辑临时目录。");
        }

        static void TryDeleteDirectory(string path) {
            if (String.IsNullOrEmpty(path)) return;
            try {
                if (Directory.Exists(path)) Directory.Delete(path, true);
            } catch (Exception) { }
        }

        static void TryDeleteFile(string path) {
            if (String.IsNullOrEmpty(path)) return;
            try {
                if (File.Exists(path)) File.Delete(path);
            } catch (Exception) { }
        }
    }
}
