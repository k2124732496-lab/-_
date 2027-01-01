// 可视化皮肤编辑器文档模型：内存管理 PNG 快照、动作回退、角色扩展状态、图片撤销重做与安全另存/导出。
using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Text;
using System.Web.Script.Serialization;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Xiaosiyou {
    internal sealed partial class SkinEditorDocument {
        const string IdleKey = "idle";
        const int MaxUndoSteps = 40;
        const long MaxHistoryBytes = 64L * 1024 * 1024;
        const int MaxFolderSlugLength = 48;

        static readonly UTF8Encoding Utf8NoBom = new UTF8Encoding(false);
        static readonly Dictionary<string, PetGesture> KnownByName = BuildKnownMap();
        static readonly HashSet<string> ReservedDeviceNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase) {
            "CON", "PRN", "AUX", "NUL",
            "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9",
            "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9"
        };

        readonly object sync = new object();
        readonly string baseOutfit;
        readonly string sourceFolder;
        readonly byte[] framesJsonBytes;
        readonly Dictionary<string, object> extraManifest;
        readonly Dictionary<string, byte[]> initialFiles;

        Dictionary<string, byte[]> files;
        Dictionary<string, byte[]> cleanFiles;
        readonly LinkedList<Dictionary<string, byte[]>> undoStack = new LinkedList<Dictionary<string, byte[]>>();
        readonly Stack<Dictionary<string, byte[]>> redoStack = new Stack<Dictionary<string, byte[]>>();

        string name;
        string author;
        string fallback;
        string cleanName;
        string cleanAuthor;
        string cleanFallback;

        // 仅缓存最近一张冻结图集，避免同一动作被连续多次 GetSheet 重复解码。
        byte[] cachedBytes;
        PetGesture cachedClip;
        string cachedBaseResource;
        BitmapSource cachedSheet;

        SkinEditorDocument(string name, string author, string baseOutfit, string fallback, string sourceFolder,
            Dictionary<string, byte[]> files, byte[] framesJsonBytes, Dictionary<string, object> extraManifest, RoleState role) {
            this.name = name ?? "";
            this.author = author ?? "";
            this.baseOutfit = baseOutfit;
            this.fallback = fallback;
            this.sourceFolder = sourceFolder;
            this.files = CloneMap(files);
            this.initialFiles = CloneMap(files);
            this.cleanFiles = CloneMap(files);
            this.framesJsonBytes = framesJsonBytes;
            this.extraManifest = extraManifest;
            this.cleanName = this.name;
            this.cleanAuthor = this.author;
            this.cleanFallback = this.fallback;
            InitRoleState(role);
        }

        // 从程序集内嵌资源直接构建完整模板到内存（不落盘），含 idle 首格、34 动作图与 frames.json。
        public static SkinEditorDocument Create(string baseOutfit) {
            string baseLabel;
            if (String.IsNullOrEmpty(baseOutfit) || !SkinPack.BaseNames.TryGetValue(baseOutfit, out baseLabel))
                throw new ArgumentException("不支持的基底服装：" + (baseOutfit ?? ""), "baseOutfit");

            Assembly asm = Assembly.GetExecutingAssembly();
            var map = new Dictionary<string, byte[]>(StringComparer.Ordinal);
            map[IdleKey] = BuildEmbeddedIdlePng(asm, baseOutfit + ".png");

            PetGesture[] clips = SkinPack.KnownGestures;
            for (int i = 0; i < clips.Length; i++) {
                PetGesture clip = clips[i];
                map[clip.Name] = ReadResourceBytes(asm, baseOutfit + "-" + clip.Frames[0] + ".png");
            }

            string framesJson = SkinTemplate.BuildFramesJson(asm, new JavaScriptSerializer(), baseOutfit, clips);
            byte[] framesBytes = Utf8NoBom.GetBytes(framesJson);
            return new SkinEditorDocument(baseLabel + "自定义", "", baseOutfit, "idle", null, map, framesBytes, null, null);
        }

        // 通过 SkinPack.Load 校验并无损读入现有皮肤/角色目录（实解全部实存 PNG，未改原图不重编码，保留可选 frames.json 与角色扩展）。
        public static SkinEditorDocument Open(string folder) {
            SkinPack pack = SkinPack.Load(folder);
            var map = new Dictionary<string, byte[]>(StringComparer.Ordinal);
            byte[] idleBytes = ReadFileBytes(Path.Combine(pack.Folder, "idle.png"));
            ValidatePngPayload(idleBytes, null, "idle.png");
            map[IdleKey] = idleBytes;

            PetGesture[] clips = SkinPack.KnownGestures;
            for (int i = 0; i < clips.Length; i++) {
                PetGesture clip = clips[i];
                string actionPath = Path.Combine(pack.Folder, clip.Name + ".png");
                if (!File.Exists(actionPath)) continue;
                byte[] actionBytes = ReadFileBytes(actionPath);
                ValidatePngPayload(actionBytes, clip, clip.Name + ".png");
                map[clip.Name] = actionBytes;
            }

            string framesPath = Path.Combine(pack.Folder, "frames.json");
            byte[] framesBytes = File.Exists(framesPath) ? ReadFileBytes(framesPath) : null;
            RoleState role = pack.IsRole ? LoadRoleState(pack) : null;
            Dictionary<string, object> extra = ReadExtraManifestFields(Path.Combine(pack.Folder, "skin.json"), pack.IsRole);
            return new SkinEditorDocument(pack.Name, pack.Author, pack.BaseOutfit, pack.Fallback, pack.Folder, map, framesBytes, extra, role);
        }

        public string Name {
            get { lock (sync) { return name; } }
            set { lock (sync) { name = value ?? ""; } }
        }

        public string Author {
            get { lock (sync) { return author; } }
            set { lock (sync) { author = value ?? ""; } }
        }

        public string Fallback {
            get { lock (sync) { return fallback; } }
            set {
                if (value != "idle" && value != "base")
                    throw new ArgumentException("fallback 仅允许 idle 或 base。", "value");
                if (isRole && value != "idle")
                    throw new ArgumentException("新角色/服装包仅允许 fallback 为 idle。", "value");
                lock (sync) {
                    if (fallback != value) {
                        fallback = value;
                        if (cachedBaseResource != null) ClearSheetCacheLocked();
                    }
                }
            }
        }

        public string BaseOutfit {
            get { return baseOutfit; }
        }

        public bool IsDirty {
            get {
                lock (sync) {
                    if (!String.Equals(name, cleanName, StringComparison.Ordinal) ||
                        !String.Equals(author, cleanAuthor, StringComparison.Ordinal) ||
                        !String.Equals(fallback, cleanFallback, StringComparison.Ordinal))
                        return true;
                    if (IsRoleDirtyLocked()) return true;
                    return !AreMapsEqual(files, cleanFiles);
                }
            }
        }

        public bool CanUndo {
            get { lock (sync) { return undoStack.Count > 0; } }
        }

        public bool CanRedo {
            get { lock (sync) { return redoStack.Count > 0; } }
        }

        // 检查目标槽位是否存在实存 PNG（clip == null 表示 idle.png）。
        public bool Has(PetGesture clip) {
            string key = TryKeyOf(clip);
            if (key == null) return false;
            lock (sync) { return files.ContainsKey(key); }
        }

        // 返回槽位实际生效的冻结图集（缺失动作时按 idle/base 回退），仅缓存最近一张冻结结果。
        public BitmapSource GetSheet(PetGesture clip) {
            ValidateClip(clip);
            byte[] png = null;
            byte[] idlePng = null;
            string baseResource = null;
            lock (sync) {
                if (clip == null) {
                    files.TryGetValue(IdleKey, out png);
                } else if (!files.TryGetValue(clip.Name, out png)) {
                    if (fallback == "base")
                        baseResource = baseOutfit + "-" + clip.Frames[0] + ".png";
                    else
                        files.TryGetValue(IdleKey, out idlePng);
                }

                byte[] targetBytes = png ?? idlePng;
                PetGesture targetClip = png != null || baseResource != null ? clip : null;
                if (cachedSheet != null && ReferenceEquals(cachedClip, targetClip)) {
                    if (baseResource != null) {
                        if (String.Equals(cachedBaseResource, baseResource, StringComparison.Ordinal))
                            return cachedSheet;
                    } else if (targetBytes != null && cachedBaseResource == null && ReferenceEquals(cachedBytes, targetBytes)) {
                        return cachedSheet;
                    }
                }
            }

            BitmapSource decoded;
            byte[] cacheKeyBytes = null;
            PetGesture cacheKeyClip;
            if (png != null) {
                decoded = EnsureFrozen(SkinEditorBitmap.Decode(png, clip));
                cacheKeyBytes = png;
                cacheKeyClip = clip;
            } else if (clip == null) {
                throw new InvalidDataException("缺少 idle.png。");
            } else if (baseResource != null) {
                byte[] basePng = ReadResourceBytes(Assembly.GetExecutingAssembly(), baseResource);
                decoded = EnsureFrozen(SkinEditorBitmap.Decode(basePng, clip));
                cacheKeyClip = clip;
            } else {
                if (idlePng == null)
                    throw new InvalidDataException("缺少 idle.png。");
                decoded = EnsureFrozen(SkinEditorBitmap.Decode(idlePng, null));
                cacheKeyBytes = idlePng;
                cacheKeyClip = null;
            }

            lock (sync) {
                bool stillCurrent;
                if (baseResource != null) {
                    stillCurrent = fallback == "base" && !files.ContainsKey(clip.Name);
                } else {
                    byte[] currentBytes;
                    stillCurrent = files.TryGetValue(KeyOf(cacheKeyClip), out currentBytes) && ReferenceEquals(currentBytes, cacheKeyBytes);
                }
                if (stillCurrent) {
                    cachedBytes = cacheKeyBytes;
                    cachedClip = cacheKeyClip;
                    cachedBaseResource = baseResource;
                    cachedSheet = decoded;
                }
            }
            return decoded;
        }

        // 编码保存槽位图片修改，并记录一步撤销快照。
        public void SetSheet(PetGesture clip, BitmapSource sheet) {
            ValidateClip(clip);
            if (sheet == null) throw new ArgumentNullException("sheet");
            ValidateImageDimensions(clip, sheet.PixelWidth, sheet.PixelHeight);

            byte[] png = SkinEditorBitmap.Encode(sheet);
            if (png == null || png.Length == 0)
                throw new InvalidDataException(FileNameOfClip(clip) + " PNG 编码结果为空。");

            string key = KeyOf(clip);
            lock (sync) {
                byte[] existing;
                if (files.TryGetValue(key, out existing) && BytesEqual(existing, png))
                    return;
                var next = CloneMap(files);
                next[key] = png;
                CommitFilesLocked(next);
            }
        }

        // 恢复槽位为打开/新建时的原始图；原包未提供该动作时移除文件恢复回退。
        public void Reset(PetGesture clip) {
            ValidateClip(clip);
            string key = KeyOf(clip);
            lock (sync) {
                byte[] original;
                bool hasOriginal = initialFiles.TryGetValue(key, out original);
                byte[] current;
                bool hasCurrent = files.TryGetValue(key, out current);

                if (hasOriginal) {
                    if (hasCurrent && (ReferenceEquals(current, original) || BytesEqual(current, original)))
                        return;
                    var next = CloneMap(files);
                    next[key] = original;
                    CommitFilesLocked(next);
                } else {
                    if (!hasCurrent) return;
                    var next = CloneMap(files);
                    next.Remove(key);
                    CommitFilesLocked(next);
                }
            }
        }

        public void Undo() {
            lock (sync) {
                if (undoStack.Count == 0) return;
                redoStack.Push(files);
                files = undoStack.Last.Value;
                undoStack.RemoveLast();
                ClearSheetCacheLocked();
            }
        }

        public void Redo() {
            lock (sync) {
                if (redoStack.Count == 0) return;
                undoStack.AddLast(files);
                files = redoStack.Pop();
                TrimUndoHistoryLocked();
                ClearSheetCacheLocked();
            }
        }

        // 对所有实存 PNG 批量换色，无匹配图片保留原字节不重编码，整批记为一次撤销。
        public int RecolorAll(Color from, Color to, int tolerance) {
            Dictionary<string, byte[]> snapshot;
            lock (sync) { snapshot = CloneMap(files); }

            var keys = CollectOrderedKeys(snapshot);
            var replacements = new Dictionary<string, byte[]>(StringComparer.Ordinal);
            for (int i = 0; i < keys.Count; i++) {
                string key = keys[i];
                PetGesture clip = ClipOfKey(key);
                BitmapSource src = EnsureFrozen(SkinEditorBitmap.Decode(snapshot[key], clip));
                BitmapSource dst = SkinEditorBitmap.Recolor(src, from, to, tolerance);
                if (ReferenceEquals(src, dst)) continue;
                if (dst == null)
                    throw new InvalidDataException("批量换色结果为空：" + FileNameOfKey(key));
                ValidateImageDimensions(clip, dst.PixelWidth, dst.PixelHeight);
                byte[] encoded = SkinEditorBitmap.Encode(dst);
                if (encoded == null || encoded.Length == 0)
                    throw new InvalidDataException("批量换色编码失败：" + FileNameOfKey(key));
                replacements[key] = encoded;
            }

            if (replacements.Count == 0) return 0;

            lock (sync) {
                var next = CloneMap(files);
                foreach (KeyValuePair<string, byte[]> kv in replacements)
                    next[kv.Key] = kv.Value;
                CommitFilesLocked(next);
            }
            return replacements.Count;
        }

        // 在 Skins 根目录新建不重名子目录保存副本、校验加载并置干净；失败清理新建目录。
        public SkinPack SaveCopy(string root) {
            if (String.IsNullOrWhiteSpace(root))
                throw new ArgumentException("皮肤根目录不能为空。", "root");

            SaveSnapshot snap = CaptureValidatedSnapshot();
            string rootFull = Path.GetFullPath(root);
            if (rootFull.Length > 3)
                rootFull = rootFull.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            if (File.Exists(rootFull))
                throw new IOException("皮肤根目录路径已被文件占用：" + rootFull);
            Directory.CreateDirectory(rootFull);

            string slug = BuildFolderSlug(snap.TrimmedName, isRole ? (characterId + "-" + outfitId) : baseOutfit, rootFull);
            string targetDir = null;
            try {
                targetDir = CreateUniqueChildDirectory(rootFull, slug, sourceFolder);
                WriteSnapshotToDirectory(targetDir, snap);
                SkinPack saved = SkinPack.Load(targetDir);
                lock (sync) {
                    cleanFiles = snap.Files;
                    cleanName = snap.RawName;
                    cleanAuthor = snap.RawAuthor;
                    cleanFallback = snap.Fallback;
                    MarkRoleCleanLocked(snap.Role);
                }
                return saved;
            } catch {
                if (targetDir != null) TryDeleteDirectory(targetDir);
                throw;
            }
        }

        // 安装成功后将当前图像、元数据、人设与角色字段设为已保存基线，保留原 Reset 基线与撤销栈。
        public void MarkInstalled() {
            lock (sync) {
                cleanFiles = CloneMap(files);
                cleanName = name;
                cleanAuthor = author;
                cleanFallback = fallback;
                MarkRoleInstalledLocked();
            }
        }

        // 将全部皮肤文件写入空目录且不改变 IsDirty，供 ZIP 导出使用。
        public void WriteFiles(string emptyFolder) {
            if (String.IsNullOrWhiteSpace(emptyFolder))
                throw new ArgumentException("目标目录不能为空。", "emptyFolder");

            SaveSnapshot snap = CaptureValidatedSnapshot();
            string targetFull = Path.GetFullPath(emptyFolder);
            if (File.Exists(targetFull))
                throw new IOException("目标路径已被文件占用：" + targetFull);

            bool created = false;
            if (Directory.Exists(targetFull)) {
                if (HasAnyFileSystemEntry(targetFull))
                    throw new IOException("目标目录不为空：" + targetFull);
            } else {
                Directory.CreateDirectory(targetFull);
                created = true;
            }

            try {
                WriteSnapshotToDirectory(targetFull, snap);
            } catch {
                if (created) TryDeleteDirectory(targetFull);
                throw;
            }
        }

        void CommitFilesLocked(Dictionary<string, byte[]> nextFiles) {
            undoStack.AddLast(files);
            redoStack.Clear();
            files = nextFiles;
            TrimUndoHistoryLocked();
            ClearSheetCacheLocked();
        }

        void ClearSheetCacheLocked() {
            cachedBytes = null;
            cachedClip = null;
            cachedBaseResource = null;
            cachedSheet = null;
        }

        void TrimUndoHistoryLocked() {
            while (undoStack.Count > MaxUndoSteps)
                undoStack.RemoveFirst();
            while (undoStack.Count > 1 && EstimateHistoryBytesLocked() > MaxHistoryBytes)
                undoStack.RemoveFirst();
        }

        // 统计撤销/重做栈独占的去重 PNG 字节数，控制 32 位 WPF 内存峰值。
        long EstimateHistoryBytesLocked() {
            var pinned = new HashSet<byte[]>();
            AddMapArrays(pinned, files);
            AddMapArrays(pinned, initialFiles);
            AddMapArrays(pinned, cleanFiles);

            var counted = new HashSet<byte[]>();
            long total = 0;
            for (LinkedListNode<Dictionary<string, byte[]>> node = undoStack.First; node != null; node = node.Next) {
                foreach (byte[] arr in node.Value.Values) {
                    if (arr != null && !pinned.Contains(arr) && counted.Add(arr))
                        total += arr.Length;
                }
            }
            foreach (Dictionary<string, byte[]> snap in redoStack) {
                foreach (byte[] arr in snap.Values) {
                    if (arr != null && !pinned.Contains(arr) && counted.Add(arr))
                        total += arr.Length;
                }
            }
            return total;
        }

        SaveSnapshot CaptureValidatedSnapshot() {
            Dictionary<string, byte[]> snapFiles;
            string rawName, rawAuthor, snapFallback;
            RoleSnapshot roleSnap;
            lock (sync) {
                snapFiles = CloneMap(files);
                rawName = name;
                rawAuthor = author;
                snapFallback = fallback;
                roleSnap = CaptureRoleSnapshotLocked();
            }

            string trimmedName = rawName.Trim();
            if (String.IsNullOrEmpty(trimmedName))
                throw new InvalidOperationException("皮肤名称不能为空。");
            if (!SkinPack.BaseNames.ContainsKey(baseOutfit))
                throw new InvalidDataException("无效的基底服装：" + baseOutfit);
            if (isRole) {
                if (snapFallback != "idle")
                    throw new InvalidDataException("新角色/服装包仅允许 fallback 为 idle。");
                ValidateRoleSnapshot(roleSnap);
            } else if (snapFallback != "idle" && snapFallback != "base") {
                throw new InvalidDataException("无效的回退策略：" + snapFallback);
            }

            byte[] idleBytes;
            if (!snapFiles.TryGetValue(IdleKey, out idleBytes) || idleBytes == null || idleBytes.Length == 0)
                throw new InvalidDataException("缺少 idle.png。");

            // 第三方图已在 Open 实解校验，编辑器写入均经尺寸校验与 Encode，保存/导出不再重复全量解码。
            PetGesture[] clips = SkinPack.KnownGestures;
            for (int i = 0; i < clips.Length; i++) {
                PetGesture clip = clips[i];
                byte[] png;
                if (snapFiles.TryGetValue(clip.Name, out png) && (png == null || png.Length == 0))
                    throw new InvalidDataException(clip.Name + ".png 数据为空。");
            }

            return new SaveSnapshot(snapFiles, rawName, trimmedName, rawAuthor, rawAuthor.Trim(), snapFallback, roleSnap);
        }

        void WriteSnapshotToDirectory(string targetDir, SaveSnapshot snap) {
            File.WriteAllBytes(Path.Combine(targetDir, "idle.png"), snap.Files[IdleKey]);
            PetGesture[] clips = SkinPack.KnownGestures;
            for (int i = 0; i < clips.Length; i++) {
                PetGesture clip = clips[i];
                byte[] png;
                if (snap.Files.TryGetValue(clip.Name, out png))
                    File.WriteAllBytes(Path.Combine(targetDir, clip.Name + ".png"), png);
            }
            if (isRole)
                WriteRoleFilesToDirectory(targetDir, snap.Role);
            if (framesJsonBytes != null)
                File.WriteAllBytes(Path.Combine(targetDir, "frames.json"), framesJsonBytes);
            string manifestJson = BuildManifestJson(snap);
            File.WriteAllText(Path.Combine(targetDir, "skin.json"), manifestJson, Utf8NoBom);
        }

        string BuildManifestJson(SaveSnapshot snap) {
            if (isRole)
                return BuildRoleManifestJson(snap);
            var meta = new Dictionary<string, object>(StringComparer.Ordinal);
            meta["format"] = 1;
            meta["name"] = snap.TrimmedName;
            meta["author"] = snap.TrimmedAuthor;
            meta["baseOutfit"] = baseOutfit;
            meta["fallback"] = snap.Fallback;
            CopyExtraManifest(meta);
            return new JavaScriptSerializer().Serialize(meta);
        }

        void CopyExtraManifest(Dictionary<string, object> meta) {
            if (extraManifest == null) return;
            foreach (KeyValuePair<string, object> kv in extraManifest) {
                if (!meta.ContainsKey(kv.Key))
                    meta[kv.Key] = kv.Value;
            }
        }

        static Dictionary<string, PetGesture> BuildKnownMap() {
            var map = new Dictionary<string, PetGesture>(StringComparer.Ordinal);
            PetGesture[] clips = SkinPack.KnownGestures;
            for (int i = 0; i < clips.Length; i++)
                map[clips[i].Name] = clips[i];
            return map;
        }

        static string TryKeyOf(PetGesture clip) {
            if (clip == null) return IdleKey;
            PetGesture known;
            return KnownByName.TryGetValue(clip.Name, out known) && ReferenceEquals(known, clip) ? clip.Name : null;
        }

        static string KeyOf(PetGesture clip) {
            return clip == null ? IdleKey : clip.Name;
        }

        static PetGesture ClipOfKey(string key) {
            if (key == IdleKey) return null;
            return KnownByName[key];
        }

        static string FileNameOfClip(PetGesture clip) {
            return clip == null ? "idle.png" : clip.Name + ".png";
        }

        static string FileNameOfKey(string key) {
            return key == IdleKey ? "idle.png" : key + ".png";
        }

        static void ValidateClip(PetGesture clip) {
            if (clip != null && TryKeyOf(clip) == null)
                throw new ArgumentException("未知动作：" + clip.Name, "clip");
        }

        static void ValidateImageDimensions(PetGesture clip, int width, int height) {
            if (clip == null) {
                if (width != SkinPack.CellWidth || height != SkinPack.CellHeight)
                    throw new InvalidDataException("idle.png 像素尺寸必须为 192x208，实际为 " + width + "x" + height + "。");
                return;
            }
            bool validStatic = width == SkinPack.CellWidth && height == SkinPack.CellHeight;
            int expectedHeight = SkinPack.ExpectedSheetHeight(clip);
            bool validSheet = width == SkinPack.SheetWidth && height == expectedHeight;
            if (!validStatic && !validSheet)
                throw new InvalidDataException(clip.Name + ".png 像素尺寸必须为 192x208 或 1536x" + expectedHeight + "，实际为 " + width + "x" + height + "。");
        }

        static void ValidatePngPayload(byte[] png, PetGesture clip, string fileName) {
            if (png == null || png.Length == 0)
                throw new InvalidDataException(fileName + " 数据为空。");
            BitmapSource decoded;
            try {
                decoded = SkinEditorBitmap.Decode(png, clip);
            } catch (Exception ex) {
                throw new InvalidDataException(fileName + " 校验失败：" + ex.Message, ex);
            }
            if (decoded == null)
                throw new InvalidDataException(fileName + " 解码结果为空。");
            ValidateImageDimensions(clip, decoded.PixelWidth, decoded.PixelHeight);
        }

        static BitmapSource EnsureFrozen(BitmapSource image) {
            if (image == null) throw new InvalidDataException("图片解码结果为空。");
            if (!image.IsFrozen && image.CanFreeze) image.Freeze();
            return image;
        }

        static byte[] BuildEmbeddedIdlePng(Assembly asm, string resourceName) {
            using (Stream stream = OpenResource(asm, resourceName)) {
                BitmapFrame source = BitmapFrame.Create(stream, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
                if (source.PixelWidth < SkinPack.CellWidth || source.PixelHeight < SkinPack.CellHeight)
                    throw new InvalidDataException("内置基底图尺寸不足 192x208：" + resourceName);
                var cropped = new CroppedBitmap(source, new Int32Rect(0, 0, SkinPack.CellWidth, SkinPack.CellHeight));
                cropped.Freeze();
                byte[] png = SkinEditorBitmap.Encode(cropped);
                if (png == null || png.Length == 0)
                    throw new InvalidDataException("生成默认待机图失败：" + resourceName);
                return png;
            }
        }

        static Stream OpenResource(Assembly asm, string resourceName) {
            Stream stream = asm.GetManifestResourceStream(resourceName);
            if (stream == null) throw new InvalidDataException("缺少内置资源：" + resourceName);
            return stream;
        }

        static byte[] ReadResourceBytes(Assembly asm, string resourceName) {
            using (Stream stream = OpenResource(asm, resourceName))
            using (var ms = new MemoryStream()) {
                stream.CopyTo(ms);
                return ms.ToArray();
            }
        }

        static byte[] ReadFileBytes(string path) {
            using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
            using (var ms = new MemoryStream()) {
                fs.CopyTo(ms);
                return ms.ToArray();
            }
        }

        static Dictionary<string, object> ReadExtraManifestFields(string manifestPath, bool isRole) {
            string json;
            using (var fs = new FileStream(manifestPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
            using (var reader = new StreamReader(fs, Encoding.UTF8))
                json = reader.ReadToEnd();
            var raw = new JavaScriptSerializer().Deserialize<Dictionary<string, object>>(json);
            if (raw == null || raw.Count == 0) return null;
            Dictionary<string, object> extra = null;
            foreach (KeyValuePair<string, object> kv in raw) {
                if (IsManagedManifestKey(kv.Key, isRole))
                    continue;
                if (extra == null) extra = new Dictionary<string, object>(StringComparer.Ordinal);
                extra[kv.Key] = kv.Value;
            }
            return extra;
        }

        static bool IsManagedManifestKey(string key, bool isRole) {
            if (key == "format" || key == "name" || key == "author" || key == "baseOutfit" || key == "fallback")
                return true;
            if (!isRole) return false;
            return key == "kind" || key == "characterId" || key == "outfitId" || key == "version"
                || key == "propName" || key == "propReply" || key == "actions";
        }

        static List<string> CollectOrderedKeys(Dictionary<string, byte[]> map) {
            var keys = new List<string>(map.Count);
            if (map.ContainsKey(IdleKey)) keys.Add(IdleKey);
            PetGesture[] clips = SkinPack.KnownGestures;
            for (int i = 0; i < clips.Length; i++) {
                if (map.ContainsKey(clips[i].Name))
                    keys.Add(clips[i].Name);
            }
            return keys;
        }

        static Dictionary<string, byte[]> CloneMap(Dictionary<string, byte[]> source) {
            return new Dictionary<string, byte[]>(source, StringComparer.Ordinal);
        }

        static void AddMapArrays(HashSet<byte[]> target, Dictionary<string, byte[]> map) {
            foreach (byte[] arr in map.Values) {
                if (arr != null) target.Add(arr);
            }
        }

        static bool AreMapsEqual(Dictionary<string, byte[]> a, Dictionary<string, byte[]> b) {
            if (ReferenceEquals(a, b)) return true;
            if (a.Count != b.Count) return false;
            foreach (KeyValuePair<string, byte[]> kv in a) {
                byte[] other;
                if (!b.TryGetValue(kv.Key, out other)) return false;
                if (!ReferenceEquals(kv.Value, other) && !BytesEqual(kv.Value, other)) return false;
            }
            return true;
        }

        static bool BytesEqual(byte[] a, byte[] b) {
            if (ReferenceEquals(a, b)) return true;
            if (a == null || b == null || a.Length != b.Length) return false;
            for (int i = 0; i < a.Length; i++) {
                if (a[i] != b[i]) return false;
            }
            return true;
        }

        static string BuildFolderSlug(string trimmedName, string fallbackBase, string rootFull) {
            char[] invalid = Path.GetInvalidFileNameChars();
            var sb = new StringBuilder(trimmedName.Length);
            bool prevDash = false;
            for (int i = 0; i < trimmedName.Length; i++) {
                char c = trimmedName[i];
                bool bad = c < 32 || c == '/' || c == '\\' || c == ':' || c == '*' || c == '?' ||
                    c == '"' || c == '<' || c == '>' || c == '|' || Array.IndexOf(invalid, c) >= 0;
                if (bad) {
                    if (!prevDash && sb.Length > 0) {
                        sb.Append('-');
                        prevDash = true;
                    }
                } else {
                    sb.Append(c);
                    prevDash = (c == '-');
                }
            }

            string slug = sb.ToString().Trim(' ', '.', '-');
            int maxLen = MaxFolderSlugLength;
            int budget = 200 - rootFull.Length;
            if (budget < 12) budget = 12;
            if (maxLen > budget) maxLen = budget;
            if (slug.Length > maxLen)
                slug = slug.Substring(0, maxLen).Trim(' ', '.', '-');

            if (String.IsNullOrEmpty(slug) || IsReservedDeviceName(slug))
                slug = fallbackBase + "-custom";
            return slug;
        }

        static bool IsReservedDeviceName(string name) {
            string stem = name;
            int dot = stem.IndexOf('.');
            if (dot >= 0) stem = stem.Substring(0, dot);
            return ReservedDeviceNames.Contains(stem.Trim());
        }

        static string CreateUniqueChildDirectory(string rootFull, string baseSlug, string sourceFolder) {
            string rootPrefix = rootFull.EndsWith(Path.DirectorySeparatorChar.ToString(), StringComparison.Ordinal)
                ? rootFull : rootFull + Path.DirectorySeparatorChar;
            string sourceFull = String.IsNullOrEmpty(sourceFolder)
                ? null : Path.GetFullPath(sourceFolder).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);

            for (int suffix = 1; suffix <= 9999; suffix++) {
                string dirName = suffix == 1 ? baseSlug : baseSlug + "-" + suffix;
                string candidate = Path.GetFullPath(Path.Combine(rootFull, dirName))
                    .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                if (!candidate.StartsWith(rootPrefix, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException("目标皮肤目录越界：" + dirName);
                if (sourceFull != null && String.Equals(candidate, sourceFull, StringComparison.OrdinalIgnoreCase))
                    continue;
                if (Directory.Exists(candidate) || File.Exists(candidate))
                    continue;
                Directory.CreateDirectory(candidate);
                return candidate;
            }
            throw new IOException("无法在 Skins 目录下分配不重名的新目录。");
        }

        static bool HasAnyFileSystemEntry(string dir) {
            using (IEnumerator<string> e = Directory.EnumerateFileSystemEntries(dir).GetEnumerator())
                return e.MoveNext();
        }

        static void TryDeleteDirectory(string dir) {
            try {
                if (Directory.Exists(dir)) Directory.Delete(dir, true);
            } catch (Exception) { }
        }

        sealed class SaveSnapshot {
            public readonly Dictionary<string, byte[]> Files;
            public readonly string RawName;
            public readonly string TrimmedName;
            public readonly string RawAuthor;
            public readonly string TrimmedAuthor;
            public readonly string Fallback;
            public readonly RoleSnapshot Role;

            public SaveSnapshot(Dictionary<string, byte[]> files, string rawName, string trimmedName,
                string rawAuthor, string trimmedAuthor, string fallback, RoleSnapshot role) {
                Files = files;
                RawName = rawName;
                TrimmedName = trimmedName;
                RawAuthor = rawAuthor;
                TrimmedAuthor = trimmedAuthor;
                Fallback = fallback;
                Role = role;
            }
        }
    }
}
