// 第三方皮肤与角色资源包：负责目录发现、manifest 与 PNG 完整性校验、扩展动作及运行时安全读图。
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Web.Script.Serialization;
using System.Windows.Media.Imaging;

namespace Xiaosiyou {
    internal class SkinPack {
        internal const int CellWidth = 192, CellHeight = 208, SheetColumns = 8, SheetWidth = CellWidth * SheetColumns;
        internal static readonly Dictionary<string, string> BaseNames = new Dictionary<string, string>(StringComparer.Ordinal) {
            { "original", "原装" }, { "white", "白花礼裙" }, { "navy", "海军蓝学院装" }, { "star", "星夜紫短斗篷" }
        };
        internal static readonly PetGesture[] KnownGestures = PetGesture.All.Concat(PetGesture.BuiltIn).ToArray();

        readonly Dictionary<PetGesture, string> actionFiles;
        readonly HashSet<PetGesture> animatedClips;
        readonly Dictionary<string, string> customActionFiles;
        readonly object verifySync = new object();
        readonly Dictionary<PetGesture, AnimationCheck> verifiedAnimations = new Dictionary<PetGesture, AnimationCheck>();

        public string Key { get; private set; }
        public string Name { get; private set; }
        public string Author { get; private set; }
        public string BaseOutfit { get; private set; }
        public string Fallback { get; private set; }
        public string Folder { get; private set; }
        public BitmapSource Idle { get; private set; }

        public string Kind { get; private set; }
        public string CharacterId { get; private set; }
        public string OutfitId { get; private set; }
        public string Version { get; private set; }
        public string Persona { get; private set; }
        public string PropName { get; private set; }
        public string PropReply { get; private set; }
        public bool IsCharacter { get { return Kind == CharacterPack.KindCharacter; } }
        public bool IsExtension { get { return Kind == CharacterPack.KindOutfit; } }
        public bool IsRole { get { return IsCharacter || IsExtension; } }
        public BitmapSource Avatar { get; private set; }
        public CharacterAction[] Actions { get; private set; }

        SkinPack(string key, string name, string author, string baseOutfit, string fallback, string folder,
            BitmapSource idle, string kind, string characterId, string outfitId, string version,
            string persona, string propName, string propReply, BitmapSource avatar,
            CharacterAction[] actions, Dictionary<PetGesture, string> actionFiles,
            HashSet<PetGesture> animatedClips, Dictionary<string, string> customActionFiles) {
            Key = key; Name = name; Author = author; BaseOutfit = baseOutfit;
            Fallback = fallback; Folder = folder; Idle = idle;
            Kind = kind; CharacterId = characterId; OutfitId = outfitId; Version = version;
            Persona = persona; PropName = propName; PropReply = propReply;
            Avatar = avatar; Actions = actions ?? CharacterPack.EmptyActions;
            this.actionFiles = actionFiles;
            this.animatedClips = animatedClips;
            this.customActionFiles = customActionFiles;
        }

        // 动作总帧数，慢走与小跑包含末尾 4 张正面转身附帧。
        public static int FrameCount(PetGesture clip) {
            if (clip == null) throw new ArgumentNullException("clip");
            return clip.Frames.Length + (clip == PetGesture.Walk || clip == PetGesture.Run ? 4 : 0);
        }

        // 仅枚举一级子目录，不创建目录；返回全部有效包（含缺主包扩展），坏包与重复新 Key 跳过并记录原因。
        public static List<SkinPack> Discover(string root, List<string> errors) {
            var packs = new List<SkinPack>();
            if (String.IsNullOrWhiteSpace(root) || !Directory.Exists(root)) return packs;
            string[] dirs;
            try { dirs = Directory.GetDirectories(root); } catch (Exception ex) {
                if (errors != null) errors.Add("读取皮肤目录失败：" + ex.Message);
                return packs;
            }
            Array.Sort(dirs, StringComparer.OrdinalIgnoreCase);
            var seenRoleKeys = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < dirs.Length; i++) {
                string dirName = Path.GetFileName(dirs[i]);
                SkinPack pack;
                try { pack = Load(dirs[i]); } catch (Exception ex) {
                    if (errors != null) errors.Add(dirName + "：" + ex.Message);
                    continue;
                }
                if (pack.IsRole) {
                    string existingDir;
                    if (seenRoleKeys.TryGetValue(pack.Key, out existingDir)) {
                        if (errors != null)
                            errors.Add(dirName + "：与「" + existingDir + "」存在重复角色包标识 " + pack.Key + "，已跳过。");
                        continue;
                    }
                    seenRoleKeys[pack.Key] = dirName;
                }
                packs.Add(pack);
            }
            return packs;
        }

        // 校验单个皮肤或角色包目录：兼容旧包，支持独立角色主包、服装扩展、头像、人设与自定义动作。
        public static SkinPack Load(string folder) {
            if (String.IsNullOrWhiteSpace(folder) || !Directory.Exists(folder))
                throw new DirectoryNotFoundException("皮肤目录不存在。");
            string full = Path.GetFullPath(folder).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            string dirName = Path.GetFileName(full);
            if (String.IsNullOrEmpty(dirName)) throw new InvalidDataException("无效的皮肤目录名。");

            string manifestPath = Path.Combine(full, "skin.json");
            if (!File.Exists(manifestPath)) throw new FileNotFoundException("缺少 skin.json。", manifestPath);
            Manifest m;
            try { m = new JavaScriptSerializer().Deserialize<Manifest>(CharacterPack.ReadUtf8Text(manifestPath)); }
            catch (Exception ex) { throw new InvalidDataException("skin.json 解析失败：" + ex.Message, ex); }
            if (m == null || !m.format.HasValue || m.format.Value != 1)
                throw new InvalidDataException("skin.json 的 format 必须为 1。");
            if (String.IsNullOrWhiteSpace(m.name))
                throw new InvalidDataException("skin.json 缺少 name。");

            string kind = ResolveKind(m.kind);
            bool isRole = kind == CharacterPack.KindCharacter || kind == CharacterPack.KindOutfit;

            string key, characterId, outfitId, version, baseOutfit, fallback, persona, propName, propReply;
            if (!isRole) {
                if (String.IsNullOrEmpty(m.baseOutfit) || !BaseNames.ContainsKey(m.baseOutfit))
                    throw new InvalidDataException("skin.json 的 baseOutfit 仅允许 original/white/navy/star。");
                fallback = m.fallback == null ? "idle" : m.fallback;
                if (fallback != "idle" && fallback != "base")
                    throw new InvalidDataException("skin.json 的 fallback 仅允许 idle 或 base。");
                key = "skin:" + dirName;
                characterId = CharacterPack.BuiltinCharacterId;
                outfitId = "";
                version = "";
                baseOutfit = m.baseOutfit;
                persona = "";
                propName = "";
                propReply = "";
            } else {
                characterId = m.characterId;
                if (!CharacterPack.IsValidCharacterId(characterId))
                    throw new InvalidDataException("skin.json 的 characterId 格式无效。");
                if (kind == CharacterPack.KindCharacter && characterId == CharacterPack.BuiltinCharacterId)
                    throw new InvalidDataException("角色主包的 characterId 不能占用内置角色 xiaosiyou。");

                if (kind == CharacterPack.KindCharacter) {
                    outfitId = String.IsNullOrEmpty(m.outfitId) ? CharacterPack.DefaultOutfitId : m.outfitId;
                    if (outfitId != CharacterPack.DefaultOutfitId)
                        throw new InvalidDataException("角色主包的 outfitId 必须为 default。");
                } else {
                    outfitId = m.outfitId;
                    if (!CharacterPack.IsValidId(outfitId))
                        throw new InvalidDataException("服装扩展包缺少有效的 outfitId。");
                    if (outfitId == CharacterPack.DefaultOutfitId)
                        throw new InvalidDataException("服装扩展包的 outfitId 不能为 default。");
                }

                baseOutfit = String.IsNullOrEmpty(m.baseOutfit) ? "original" : m.baseOutfit;
                if (!BaseNames.ContainsKey(baseOutfit))
                    throw new InvalidDataException("skin.json 的 baseOutfit 仅允许 original/white/navy/star。");
                if (m.fallback != null && m.fallback != "idle")
                    throw new InvalidDataException("新格式角色包的 fallback 必须为 idle。");
                if (kind == CharacterPack.KindOutfit &&
                    (File.Exists(Path.Combine(full, "persona.md")) || m.propName != null || m.propReply != null))
                    throw new InvalidDataException("服装扩展不能包含 persona.md、propName 或 propReply。");
                fallback = "idle";
                key = CharacterPack.RoleKey(characterId, outfitId);
                version = String.IsNullOrWhiteSpace(m.version) ? "1.0" : m.version.Trim();
                persona = kind == CharacterPack.KindCharacter ? CharacterPack.LoadPersona(full) : "";
                propName = m.propName == null ? "" : m.propName.Trim();
                propReply = m.propReply == null ? "" : m.propReply.Trim();
            }

            string idlePath = Path.Combine(full, "idle.png");
            if (!File.Exists(idlePath)) throw new FileNotFoundException("缺少 idle.png。", idlePath);
            int iw, ih;
            if (!CharacterPack.TryInspectPng(idlePath, out iw, out ih))
                throw new InvalidDataException("idle.png 不是有效的 PNG 文件或已截断。");
            if (iw != CellWidth || ih != CellHeight)
                throw new InvalidDataException("idle.png 像素尺寸必须为 192x208，实际为 " + iw + "x" + ih + "。");
            BitmapSource idle;
            try { idle = CharacterPack.DecodePng(idlePath); }
            catch (Exception ex) { throw new InvalidDataException("idle.png 解码失败：" + ex.Message, ex); }
            if (idle.PixelWidth != CellWidth || idle.PixelHeight != CellHeight)
                throw new InvalidDataException("idle.png 解码像素尺寸无效。");

            BitmapSource avatar = isRole ? CharacterPack.LoadAvatar(full) : null;

            var files = new Dictionary<PetGesture, string>();
            var animated = new HashSet<PetGesture>();
            for (int i = 0; i < KnownGestures.Length; i++) {
                PetGesture clip = KnownGestures[i];
                string fileName = clip.Name + ".png", filePath = Path.Combine(full, fileName);
                if (!File.Exists(filePath)) continue;
                int w, h;
                if (!CharacterPack.TryInspectPng(filePath, out w, out h))
                    throw new InvalidDataException(fileName + " 不是有效的 PNG 文件或已截断。");
                if (!IsValidActionSize(clip, w, h))
                    throw new InvalidDataException(fileName + " 像素尺寸必须为 192x208 或 1536x" + ExpectedSheetHeight(clip) + "，实际为 " + w + "x" + h + "。");
                if (isRole) {
                    try {
                        BitmapSource verified = CharacterPack.DecodePng(filePath);
                        if (verified.PixelWidth != w || verified.PixelHeight != h) throw new InvalidDataException("PNG 解码尺寸不匹配。");
                    } catch (Exception ex) { throw new InvalidDataException(fileName + " 解码失败：" + ex.Message, ex); }
                }
                files[clip] = filePath;
                if (w == SheetWidth && h == ExpectedSheetHeight(clip)) animated.Add(clip);
            }

            Dictionary<string, string> customFiles;
            CharacterAction[] actions = isRole
                ? CharacterPack.LoadCustomActions(full, m.actions, out customFiles)
                : EmptyCustomFiles(out customFiles);

            string author = m.author == null ? "" : m.author.Trim();
            return new SkinPack(key, m.name.Trim(), author, baseOutfit, fallback, full, idle,
                kind, characterId, outfitId, version, persona, propName, propReply, avatar,
                actions, files, animated, customFiles);
        }

        // 检查标准动作图像是否实存于本包。
        public bool Has(PetGesture clip) {
            return clip != null && actionFiles.ContainsKey(clip);
        }

        // 检查标准动作是否为实存且未截断/损坏的合规多帧整图，避免运行时退回静态图导致走路飘。
        public bool HasAnimation(PetGesture clip) {
            if (clip == null || !animatedClips.Contains(clip)) return false;
            string path;
            if (!actionFiles.TryGetValue(clip, out path)) return false;
            return VerifyAnimationFile(clip, path);
        }

        // 返回冻结的静态帧或图集；缺失或运行时文件损坏/被删/截断时按 fallback 安全回退（base 返回 null）。
        public BitmapSource LoadSheet(PetGesture clip) {
            BitmapSource fallbackBmp = Fallback == "base" ? null : Idle;
            string path;
            if (clip == null || !actionFiles.TryGetValue(clip, out path)) return fallbackBmp;
            try {
                int w, h;
                if (!CharacterPack.TryInspectPng(path, out w, out h) || !IsValidActionSize(clip, w, h)) {
                    InvalidateAnimationCache(clip);
                    return fallbackBmp;
                }
                BitmapSource bmp = CharacterPack.DecodePng(path);
                if (IsValidActionSize(clip, bmp.PixelWidth, bmp.PixelHeight)) return bmp;
                InvalidateAnimationCache(clip);
                return fallbackBmp;
            } catch (Exception) {
                InvalidateAnimationCache(clip);
                return fallbackBmp;
            }
        }

        // 按合法 id 安全加载并解码自定义动作图集，失败时回退至待机图。
        public BitmapSource LoadActionSheet(CharacterAction clip) {
            if (clip == null || !CharacterPack.IsValidId(clip.id)) return Idle;
            string path;
            if (!customActionFiles.TryGetValue(clip.id, out path)) return Idle;
            try {
                int w, h;
                if (!CharacterPack.TryInspectPng(path, out w, out h)) return Idle;
                BitmapSource bmp = CharacterActions.Decode(CharacterPack.ReadFileBytes(path), clip);
                return bmp ?? Idle;
            } catch (Exception) { return Idle; }
        }

        internal static int ExpectedSheetHeight(PetGesture clip) {
            return ((FrameCount(clip) + SheetColumns - 1) / SheetColumns) * CellHeight;
        }

        static string ResolveKind(string rawKind) {
            if (String.IsNullOrEmpty(rawKind) || rawKind == CharacterPack.KindSkin)
                return CharacterPack.KindSkin;
            if (rawKind == CharacterPack.KindCharacter || rawKind == CharacterPack.KindOutfit)
                return rawKind;
            throw new InvalidDataException("skin.json 的 kind 仅允许 character 或 outfit。");
        }

        static CharacterAction[] EmptyCustomFiles(out Dictionary<string, string> customFiles) {
            customFiles = new Dictionary<string, string>(StringComparer.Ordinal);
            return CharacterPack.EmptyActions;
        }

        static bool IsValidActionSize(PetGesture clip, int width, int height) {
            return (width == CellWidth && height == CellHeight) || (width == SheetWidth && height == ExpectedSheetHeight(clip));
        }

        bool VerifyAnimationFile(PetGesture clip, string path) {
            try {
                if (!File.Exists(path)) return false;
                var info = new FileInfo(path);
                long len = info.Length;
                long ticks = info.LastWriteTimeUtc.Ticks;
                lock (verifySync) {
                    AnimationCheck cached;
                    if (verifiedAnimations.TryGetValue(clip, out cached) && cached.Length == len && cached.Ticks == ticks)
                        return cached.Valid;
                }

                int w, h;
                int expectedH = ExpectedSheetHeight(clip);
                bool valid = CharacterPack.TryInspectPng(path, out w, out h) && w == SheetWidth && h == expectedH;
                if (valid) {
                    BitmapSource bmp = CharacterPack.DecodePng(path);
                    valid = bmp != null && bmp.PixelWidth == SheetWidth && bmp.PixelHeight == expectedH;
                }

                lock (verifySync) {
                    verifiedAnimations[clip] = new AnimationCheck(len, ticks, valid);
                }
                return valid;
            } catch (Exception) {
                return false;
            }
        }

        void InvalidateAnimationCache(PetGesture clip) {
            if (clip == null) return;
            lock (verifySync) { verifiedAnimations.Remove(clip); }
        }

        struct AnimationCheck {
            public readonly long Length;
            public readonly long Ticks;
            public readonly bool Valid;

            public AnimationCheck(long length, long ticks, bool valid) {
                Length = length;
                Ticks = ticks;
                Valid = valid;
            }
        }

        class Manifest {
            public int? format { get; set; }
            public string kind { get; set; }
            public string characterId { get; set; }
            public string outfitId { get; set; }
            public string name { get; set; }
            public string author { get; set; }
            public string version { get; set; }
            public string baseOutfit { get; set; }
            public string fallback { get; set; }
            public string propName { get; set; }
            public string propReply { get; set; }
            public CharacterAction[] actions { get; set; }
        }
    }
}
