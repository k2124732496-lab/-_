// 皮肤编辑器角色扩展文档逻辑：支持新角色主包/服装扩展新建、人设/头像/自定义动作往返及受控校验。
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Xiaosiyou {
    internal sealed partial class SkinEditorDocument {
        const string BuiltInCharacterId = "xiaosiyou";
        const string DefaultOutfitId = "default";
        const string DefaultVersion = "1.0";
        const int AvatarSize = 120;
        const int MaxCustomActionFrames = 120;
        const int MinCustomFrameDelayMs = 20;
        const int MaxCustomFrameDelayMs = 5000;
        const int MaxCustomIdleWeight = 100;
        const int MaxCustomSheetHeight = ((MaxCustomActionFrames + SkinPack.SheetColumns - 1) / SkinPack.SheetColumns) * SkinPack.CellHeight;

        static readonly Regex RoleIdRegex = new Regex("^[a-z][a-z0-9_-]{0,47}\\z", RegexOptions.CultureInvariant);
        static readonly byte[] AvatarPngIhdr = {
            0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0x00, 0x00, 0x00, 0x0D, 0x49, 0x48, 0x44, 0x52
        };

        string kind;
        string characterId;
        string outfitId;
        bool isRole;

        string version;
        string persona;
        string propName;
        string propReply;
        byte[] avatarBytes;
        List<CustomActionEntry> customActions;

        string cleanVersion;
        string cleanPersona;
        string cleanPropName;
        string cleanPropReply;
        byte[] cleanAvatarBytes;
        List<CustomActionEntry> cleanCustomActions;

        byte[] cachedAvatarBytes;
        BitmapSource cachedAvatar;

        // 从单张 192x208 待机图新建角色主包或服装扩展（不带内置旧动作图，强制 fallback=idle）。
        public static SkinEditorDocument CreateRole(string kind, string characterId, string outfitId,
            string name, string baseOutfit, BitmapSource idle) {
            if (kind != "character" && kind != "outfit")
                throw new ArgumentException("kind 仅允许 character 或 outfit。", "kind");
            if (!CharacterPack.IsValidCharacterId(characterId))
                throw new ArgumentException("无效的 characterId：" + (characterId ?? ""), "characterId");
            if (kind == "character" && String.Equals(characterId, BuiltInCharacterId, StringComparison.Ordinal))
                throw new ArgumentException("角色主包不能占用内置角色 ID：" + BuiltInCharacterId + "。", "characterId");

            string resolvedOutfitId = outfitId;
            if (kind == "character") {
                if (String.IsNullOrWhiteSpace(resolvedOutfitId))
                    resolvedOutfitId = DefaultOutfitId;
                else if (!String.Equals(resolvedOutfitId, DefaultOutfitId, StringComparison.Ordinal))
                    throw new ArgumentException("角色主包的 outfitId 必须为 default。", "outfitId");
            } else {
                if (!IsValidRoleId(resolvedOutfitId))
                    throw new ArgumentException("无效的 outfitId：" + (outfitId ?? ""), "outfitId");
                if (String.Equals(resolvedOutfitId, DefaultOutfitId, StringComparison.Ordinal))
                    throw new ArgumentException("服装扩展的 outfitId 不能为 default。", "outfitId");
            }

            if (String.IsNullOrWhiteSpace(name))
                throw new ArgumentException("名称不能为空。", "name");

            string resolvedBase = String.IsNullOrWhiteSpace(baseOutfit) ? "original" : baseOutfit;
            if (!SkinPack.BaseNames.ContainsKey(resolvedBase))
                throw new ArgumentException("不支持的基底服装：" + resolvedBase, "baseOutfit");

            if (idle == null)
                throw new ArgumentNullException("idle");
            ValidateImageDimensions(null, idle.PixelWidth, idle.PixelHeight);
            byte[] idlePng = SkinEditorBitmap.Encode(idle);
            if (idlePng == null || idlePng.Length == 0)
                throw new InvalidDataException("idle.png PNG 编码结果为空。");

            var map = new Dictionary<string, byte[]>(StringComparer.Ordinal);
            map[IdleKey] = idlePng;
            var role = new RoleState(kind, characterId, resolvedOutfitId, DefaultVersion, "", "", "", null, new List<CustomActionEntry>());
            return new SkinEditorDocument(name.Trim(), "", resolvedBase, "idle", null, map, null, null, role);
        }

        public string Kind {
            get { return kind; }
        }

        public string CharacterId {
            get { return characterId; }
        }

        public string OutfitId {
            get { return outfitId; }
        }

        public bool IsRole {
            get { return isRole; }
        }

        public bool IsCharacter {
            get { return kind == "character"; }
        }

        public bool IsExtension {
            get { return kind == "outfit"; }
        }

        public string Version {
            get { lock (sync) { return version; } }
            set {
                if (!isRole) {
                    if (!String.IsNullOrEmpty(value))
                        throw new InvalidOperationException("旧皮肤包不支持版本号。");
                    return;
                }
                lock (sync) { version = value ?? ""; }
            }
        }

        public string Persona {
            get { lock (sync) { return persona; } }
            set {
                if (!IsCharacter) {
                    if (!String.IsNullOrEmpty(value))
                        throw new InvalidOperationException("仅角色主包允许设置人设。");
                    return;
                }
                lock (sync) { persona = value ?? ""; }
            }
        }

        public string PropName {
            get { lock (sync) { return propName; } }
            set {
                if (!IsCharacter) {
                    if (!String.IsNullOrEmpty(value))
                        throw new InvalidOperationException("仅角色主包支持自定义道具名称。");
                    return;
                }
                lock (sync) { propName = value ?? ""; }
            }
        }

        public string PropReply {
            get { lock (sync) { return propReply; } }
            set {
                if (!IsCharacter) {
                    if (!String.IsNullOrEmpty(value))
                        throw new InvalidOperationException("仅角色主包支持自定义道具回应。");
                    return;
                }
                lock (sync) { propReply = value ?? ""; }
            }
        }

        public BitmapSource Avatar {
            get {
                byte[] bytes;
                lock (sync) {
                    bytes = avatarBytes;
                    if (bytes == null) return null;
                    if (cachedAvatar != null && ReferenceEquals(cachedAvatarBytes, bytes))
                        return cachedAvatar;
                }
                BitmapSource decoded = DecodeAvatarPng(bytes);
                lock (sync) {
                    if (ReferenceEquals(avatarBytes, bytes)) {
                        cachedAvatarBytes = bytes;
                        cachedAvatar = decoded;
                    }
                }
                return decoded;
            }
            set {
                if (!isRole) {
                    if (value != null)
                        throw new InvalidOperationException("旧皮肤包不支持设置头像。");
                    return;
                }
                if (value == null) {
                    lock (sync) {
                        avatarBytes = null;
                        cachedAvatarBytes = null;
                        cachedAvatar = null;
                    }
                    return;
                }
                if (value.PixelWidth != AvatarSize || value.PixelHeight != AvatarSize)
                    throw new InvalidDataException("avatar.png 像素尺寸必须为 120x120，实际为 " + value.PixelWidth + "x" + value.PixelHeight + "。");
                byte[] png = SkinEditorBitmap.Encode(value);
                if (png == null || png.Length == 0)
                    throw new InvalidDataException("avatar.png PNG 编码结果为空。");
                lock (sync) {
                    if (avatarBytes != null && BytesEqual(avatarBytes, png)) return;
                    avatarBytes = png;
                    cachedAvatarBytes = null;
                    cachedAvatar = null;
                }
            }
        }

        public CharacterAction[] Actions {
            get {
                lock (sync) {
                    if (!isRole || customActions == null || customActions.Count == 0)
                        return new CharacterAction[0];
                    var result = new CharacterAction[customActions.Count];
                    for (int i = 0; i < customActions.Count; i++)
                        result[i] = CloneAction(customActions[i].Action);
                    return result;
                }
            }
        }

        // 新增或更新新角色/服装包的自定义动作及其图集，按 CharacterActions.Decode 校验尺寸。
        public void SetAction(CharacterAction action, BitmapSource sheet) {
            if (!isRole)
                throw new InvalidOperationException("仅新角色/服装包支持自定义动作。");
            if (action == null) throw new ArgumentNullException("action");
            if (sheet == null) throw new ArgumentNullException("sheet");

            CharacterAction copy = CloneAction(action);
            ValidateCustomAction(copy);
            if (sheet.PixelWidth <= 0 || sheet.PixelHeight <= 0
                || sheet.PixelWidth > SkinPack.SheetWidth || sheet.PixelHeight > MaxCustomSheetHeight)
                throw new InvalidDataException(copy.FileName + " 像素尺寸超出允许范围：" + sheet.PixelWidth + "x" + sheet.PixelHeight + "。");

            byte[] png = SkinEditorBitmap.Encode(sheet);
            ValidateCustomActionPng(png, copy);

            lock (sync) {
                for (int i = 0; i < customActions.Count; i++) {
                    if (!String.Equals(customActions[i].Action.id, copy.id, StringComparison.Ordinal))
                        continue;
                    if (AreActionsEqual(customActions[i].Action, copy) && BytesEqual(customActions[i].Png, png))
                        return;
                    customActions[i] = new CustomActionEntry(copy, png);
                    return;
                }
                customActions.Add(new CustomActionEntry(copy, png));
            }
        }

        public void RemoveAction(string id) {
            if (!isRole)
                throw new InvalidOperationException("仅新角色/服装包支持自定义动作。");
            if (String.IsNullOrEmpty(id)) return;
            lock (sync) {
                for (int i = 0; i < customActions.Count; i++) {
                    if (String.Equals(customActions[i].Action.id, id, StringComparison.Ordinal)) {
                        customActions.RemoveAt(i);
                        return;
                    }
                }
            }
        }

        public BitmapSource GetActionSheet(string id) {
            if (!isRole || String.IsNullOrEmpty(id)) return null;
            CustomActionEntry found = null;
            lock (sync) {
                for (int i = 0; i < customActions.Count; i++) {
                    if (String.Equals(customActions[i].Action.id, id, StringComparison.Ordinal)) {
                        found = customActions[i];
                        break;
                    }
                }
            }
            if (found == null) return null;
            return ValidateCustomActionPng(found.Png, found.Action);
        }

        internal static bool IsValidRoleId(string id) {
            return !String.IsNullOrEmpty(id) && RoleIdRegex.IsMatch(id);
        }

        void InitRoleState(RoleState role) {
            if (role == null) {
                kind = "skin";
                characterId = BuiltInCharacterId;
                outfitId = "";
                isRole = false;
                version = "";
                persona = "";
                propName = "";
                propReply = "";
                avatarBytes = null;
                customActions = new List<CustomActionEntry>();
            } else {
                kind = role.Kind;
                characterId = role.CharacterId;
                outfitId = role.OutfitId;
                isRole = true;
                version = role.Version ?? DefaultVersion;
                persona = kind == "character" ? (role.Persona ?? "") : "";
                propName = role.PropName ?? "";
                propReply = role.PropReply ?? "";
                avatarBytes = role.AvatarBytes;
                customActions = CloneCustomActionEntries(role.CustomActions);
            }
            cleanVersion = version;
            cleanPersona = persona;
            cleanPropName = propName;
            cleanPropReply = propReply;
            cleanAvatarBytes = avatarBytes;
            cleanCustomActions = CloneCustomActionEntries(customActions);
        }

        static RoleState LoadRoleState(SkinPack pack) {
            if (pack.Kind != "character" && pack.Kind != "outfit")
                throw new InvalidDataException("不支持的角色包类型：" + (pack.Kind ?? ""));
            if (!CharacterPack.IsValidCharacterId(pack.CharacterId))
                throw new InvalidDataException("无效的 characterId：" + (pack.CharacterId ?? ""));
            if (pack.Kind == "character" && String.Equals(pack.CharacterId, BuiltInCharacterId, StringComparison.Ordinal))
                throw new InvalidDataException("角色主包不能占用内置角色 ID：" + BuiltInCharacterId + "。");
            if (!IsValidRoleId(pack.OutfitId))
                throw new InvalidDataException("无效的 outfitId：" + (pack.OutfitId ?? ""));
            if (pack.Kind == "character" && !String.Equals(pack.OutfitId, DefaultOutfitId, StringComparison.Ordinal))
                throw new InvalidDataException("角色主包的 outfitId 必须为 default。");
            if (pack.Kind == "outfit" && String.Equals(pack.OutfitId, DefaultOutfitId, StringComparison.Ordinal))
                throw new InvalidDataException("服装扩展的 outfitId 不能为 default。");
            if (pack.Fallback != "idle")
                throw new InvalidDataException("新角色/服装包仅允许 fallback 为 idle。");

            byte[] loadedAvatar = null;
            string avatarPath = Path.Combine(pack.Folder, "avatar.png");
            if (File.Exists(avatarPath)) {
                loadedAvatar = ReadFileBytes(avatarPath);
                DecodeAvatarPng(loadedAvatar);
            }

            string loadedPersona = "";
            if (pack.Kind == "character") {
                string personaPath = Path.Combine(pack.Folder, "persona.md");
                loadedPersona = File.Exists(personaPath) ? ReadUtf8Text(personaPath) : (pack.Persona ?? "");
            }

            var actions = new List<CustomActionEntry>();
            var seenIds = new HashSet<string>(StringComparer.Ordinal);
            CharacterAction[] packActions = pack.Actions;
            if (packActions != null) {
                for (int i = 0; i < packActions.Length; i++) {
                    CharacterAction copy = CloneAction(packActions[i]);
                    ValidateCustomAction(copy);
                    if (!seenIds.Add(copy.id))
                        throw new InvalidDataException("skin.json 包含重复动作 ID：" + copy.id);
                    string filePath = Path.Combine(pack.Folder, copy.FileName);
                    if (!File.Exists(filePath))
                        throw new FileNotFoundException("缺少自定义动作图：" + copy.FileName, filePath);
                    byte[] png = ReadFileBytes(filePath);
                    ValidateCustomActionPng(png, copy);
                    actions.Add(new CustomActionEntry(copy, png));
                }
            }

            string ver = String.IsNullOrWhiteSpace(pack.Version) ? DefaultVersion : pack.Version.Trim();
            return new RoleState(pack.Kind, pack.CharacterId, pack.OutfitId, ver, loadedPersona,
                pack.PropName ?? "", pack.PropReply ?? "", loadedAvatar, actions);
        }

        bool IsRoleDirtyLocked() {
            if (!isRole) return false;
            if (!String.Equals(version, cleanVersion, StringComparison.Ordinal) ||
                !String.Equals(persona, cleanPersona, StringComparison.Ordinal) ||
                !String.Equals(propName, cleanPropName, StringComparison.Ordinal) ||
                !String.Equals(propReply, cleanPropReply, StringComparison.Ordinal))
                return true;
            if (!ReferenceEquals(avatarBytes, cleanAvatarBytes) && !BytesEqual(avatarBytes, cleanAvatarBytes))
                return true;
            return !AreCustomActionListsEqual(customActions, cleanCustomActions);
        }

        void MarkRoleCleanLocked(RoleSnapshot roleSnap) {
            if (!isRole || roleSnap == null) return;
            cleanVersion = roleSnap.RawVersion;
            cleanPersona = roleSnap.Persona;
            cleanPropName = roleSnap.RawPropName;
            cleanPropReply = roleSnap.RawPropReply;
            cleanAvatarBytes = roleSnap.AvatarBytes;
            cleanCustomActions = CloneCustomActionEntries(roleSnap.CustomActions);
        }

        void MarkRoleInstalledLocked() {
            if (!isRole) return;
            cleanVersion = version;
            cleanPersona = persona;
            cleanPropName = propName;
            cleanPropReply = propReply;
            cleanAvatarBytes = avatarBytes;
            cleanCustomActions = CloneCustomActionEntries(customActions);
        }

        RoleSnapshot CaptureRoleSnapshotLocked() {
            if (!isRole) return null;
            string rawVer = version ?? "";
            string normVer = String.IsNullOrWhiteSpace(rawVer) ? DefaultVersion : rawVer.Trim();
            string rawPropName = propName ?? "";
            string rawPropReply = propReply ?? "";
            return new RoleSnapshot(rawVer, normVer, persona ?? "", rawPropName, rawPropName.Trim(),
                rawPropReply, rawPropReply.Trim(), avatarBytes, CloneCustomActionEntries(customActions));
        }

        void ValidateRoleSnapshot(RoleSnapshot roleSnap) {
            if (roleSnap == null)
                throw new InvalidDataException("角色扩展元数据缺失。");
            if (kind != "character" && kind != "outfit")
                throw new InvalidDataException("不支持的角色包类型：" + (kind ?? ""));
            if (!CharacterPack.IsValidCharacterId(characterId))
                throw new InvalidDataException("无效的 characterId：" + (characterId ?? ""));
            if (kind == "character" && String.Equals(characterId, BuiltInCharacterId, StringComparison.Ordinal))
                throw new InvalidDataException("角色主包不能占用内置角色 ID：" + BuiltInCharacterId + "。");
            if (!IsValidRoleId(outfitId))
                throw new InvalidDataException("无效的 outfitId：" + (outfitId ?? ""));
            if (kind == "character" && !String.Equals(outfitId, DefaultOutfitId, StringComparison.Ordinal))
                throw new InvalidDataException("角色主包的 outfitId 必须为 default。");
            if (kind == "outfit" && String.Equals(outfitId, DefaultOutfitId, StringComparison.Ordinal))
                throw new InvalidDataException("服装扩展的 outfitId 不能为 default。");
            if (!IsCharacter && !String.IsNullOrEmpty(roleSnap.Persona))
                throw new InvalidDataException("服装扩展包不允许包含人设。");
            if (roleSnap.AvatarBytes != null && roleSnap.AvatarBytes.Length == 0)
                throw new InvalidDataException("avatar.png 数据为空。");

            var seen = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < roleSnap.CustomActions.Count; i++) {
                CustomActionEntry entry = roleSnap.CustomActions[i];
                ValidateCustomAction(entry.Action);
                if (!seen.Add(entry.Action.id))
                    throw new InvalidDataException("存在重复自定义动作 ID：" + entry.Action.id);
                if (entry.Png == null || entry.Png.Length == 0)
                    throw new InvalidDataException(entry.Action.FileName + " 数据为空。");
            }
        }

        void WriteRoleFilesToDirectory(string targetDir, RoleSnapshot roleSnap) {
            if (roleSnap == null) return;
            if (roleSnap.AvatarBytes != null)
                File.WriteAllBytes(Path.Combine(targetDir, "avatar.png"), roleSnap.AvatarBytes);
            if (IsCharacter && !String.IsNullOrWhiteSpace(roleSnap.Persona))
                File.WriteAllText(Path.Combine(targetDir, "persona.md"), roleSnap.Persona, Utf8NoBom);
            for (int i = 0; i < roleSnap.CustomActions.Count; i++) {
                CustomActionEntry entry = roleSnap.CustomActions[i];
                File.WriteAllBytes(Path.Combine(targetDir, entry.Action.FileName), entry.Png);
            }
        }

        // 显式序列化新角色清单，不写入 CharacterAction 的派生属性 FileName / Key。
        string BuildRoleManifestJson(SaveSnapshot snap) {
            RoleSnapshot roleSnap = snap.Role;
            var meta = new Dictionary<string, object>(StringComparer.Ordinal);
            meta["format"] = 1;
            meta["kind"] = kind;
            meta["characterId"] = characterId;
            meta["outfitId"] = outfitId;
            meta["name"] = snap.TrimmedName;
            meta["author"] = snap.TrimmedAuthor;
            meta["version"] = roleSnap.NormalizedVersion;
            meta["baseOutfit"] = baseOutfit;
            meta["fallback"] = "idle";
            if (!String.IsNullOrEmpty(roleSnap.TrimmedPropName))
                meta["propName"] = roleSnap.TrimmedPropName;
            if (!String.IsNullOrEmpty(roleSnap.TrimmedPropReply))
                meta["propReply"] = roleSnap.TrimmedPropReply;
            if (roleSnap.CustomActions != null && roleSnap.CustomActions.Count > 0) {
                var serialized = new List<Dictionary<string, object>>(roleSnap.CustomActions.Count);
                for (int i = 0; i < roleSnap.CustomActions.Count; i++)
                    serialized.Add(SerializeCustomAction(roleSnap.CustomActions[i].Action));
                meta["actions"] = serialized;
            }
            CopyExtraManifest(meta);
            return new JavaScriptSerializer().Serialize(meta);
        }

        static Dictionary<string, object> SerializeCustomAction(CharacterAction action) {
            var dict = new Dictionary<string, object>(StringComparer.Ordinal);
            dict["id"] = action.id;
            dict["name"] = action.name;
            dict["aliases"] = action.aliases != null ? action.aliases : new string[0];
            dict["delays"] = action.delays;
            dict["idleWeight"] = action.idleWeight;
            dict["reply"] = action.reply ?? "";
            return dict;
        }

        static CharacterAction CloneAction(CharacterAction src) {
            if (src == null) throw new ArgumentNullException("src");
            return new CharacterAction {
                id = src.id,
                name = src.name,
                reply = src.reply ?? "",
                aliases = src.aliases != null ? (string[])src.aliases.Clone() : new string[0],
                delays = src.delays != null ? (int[])src.delays.Clone() : null,
                idleWeight = src.idleWeight
            };
        }

        static void ValidateCustomAction(CharacterAction action) {
            if (action == null) throw new ArgumentNullException("action");
            if (!IsValidRoleId(action.id))
                throw new InvalidDataException("无效的自定义动作 ID：" + (action.id ?? ""));
            if (String.IsNullOrWhiteSpace(action.name))
                throw new InvalidDataException("自定义动作名称不能为空：" + action.id);
            if (action.delays == null || action.delays.Length < 1 || action.delays.Length > MaxCustomActionFrames)
                throw new InvalidDataException("自定义动作帧数必须在 1~120 之间：" + action.id);
            for (int i = 0; i < action.delays.Length; i++) {
                if (action.delays[i] < MinCustomFrameDelayMs || action.delays[i] > MaxCustomFrameDelayMs)
                    throw new InvalidDataException("自定义动作帧延时必须在 20~5000ms 之间：" + action.id);
            }
            if (action.idleWeight < 0 || action.idleWeight > MaxCustomIdleWeight)
                throw new InvalidDataException("自定义动作空闲权重必须在 0~100 之间：" + action.id);
            action.Validate();
        }

        static BitmapSource ValidateCustomActionPng(byte[] png, CharacterAction action) {
            if (png == null || png.Length == 0)
                throw new InvalidDataException(action.FileName + " 数据为空。");
            BitmapSource decoded;
            try {
                decoded = CharacterActions.Decode(png, action);
            } catch (Exception ex) {
                throw new InvalidDataException(action.FileName + " 校验失败：" + ex.Message, ex);
            }
            if (decoded == null)
                throw new InvalidDataException(action.FileName + " 解码结果为空。");
            return EnsureFrozen(decoded);
        }

        static BitmapSource DecodeAvatarPng(byte[] png) {
            if (png == null || png.Length < 24)
                throw new InvalidDataException("avatar.png 不是有效的 PNG 文件。");
            for (int i = 0; i < AvatarPngIhdr.Length; i++) {
                if (png[i] != AvatarPngIhdr[i])
                    throw new InvalidDataException("avatar.png 不是有效的 PNG 文件。");
            }
            uint w = ((uint)png[16] << 24) | ((uint)png[17] << 16) | ((uint)png[18] << 8) | png[19];
            uint h = ((uint)png[20] << 24) | ((uint)png[21] << 16) | ((uint)png[22] << 8) | png[23];
            if (w != AvatarSize || h != AvatarSize)
                throw new InvalidDataException("avatar.png 像素尺寸必须为 120x120，实际为 " + w + "x" + h + "。");

            try {
                using (var ms = new MemoryStream(png, false)) {
                    var decoder = new PngBitmapDecoder(
                        ms,
                        BitmapCreateOptions.PreservePixelFormat | BitmapCreateOptions.IgnoreColorProfile,
                        BitmapCacheOption.OnLoad);
                    if (decoder.Frames == null || decoder.Frames.Count == 0)
                        throw new InvalidDataException("avatar.png 不包含图像帧。");
                    BitmapSource frame = decoder.Frames[0];
                    if (frame.PixelWidth != AvatarSize || frame.PixelHeight != AvatarSize)
                        throw new InvalidDataException("avatar.png 解码像素尺寸无效。");
                    BitmapSource bgra = frame.Format == PixelFormats.Bgra32
                        ? frame
                        : new FormatConvertedBitmap(frame, PixelFormats.Bgra32, null, 0);
                    int stride = AvatarSize * 4;
                    var pixels = new byte[stride * AvatarSize];
                    bgra.CopyPixels(pixels, stride, 0);
                    BitmapSource frozen = BitmapSource.Create(AvatarSize, AvatarSize, 96.0, 96.0, PixelFormats.Bgra32, null, pixels, stride);
                    frozen.Freeze();
                    return frozen;
                }
            } catch (InvalidDataException) {
                throw;
            } catch (Exception ex) {
                throw new InvalidDataException("avatar.png 解码失败：" + ex.Message, ex);
            }
        }

        static string ReadUtf8Text(string path) {
            using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
            using (var reader = new StreamReader(fs, Encoding.UTF8, true))
                return reader.ReadToEnd();
        }

        static List<CustomActionEntry> CloneCustomActionEntries(List<CustomActionEntry> src) {
            var list = new List<CustomActionEntry>(src != null ? src.Count : 0);
            if (src == null) return list;
            for (int i = 0; i < src.Count; i++)
                list.Add(new CustomActionEntry(CloneAction(src[i].Action), src[i].Png));
            return list;
        }

        static bool AreCustomActionListsEqual(List<CustomActionEntry> a, List<CustomActionEntry> b) {
            if (ReferenceEquals(a, b)) return true;
            if (a == null || b == null || a.Count != b.Count) return false;
            for (int i = 0; i < a.Count; i++) {
                if (!AreActionsEqual(a[i].Action, b[i].Action)) return false;
                if (!ReferenceEquals(a[i].Png, b[i].Png) && !BytesEqual(a[i].Png, b[i].Png)) return false;
            }
            return true;
        }

        static bool AreActionsEqual(CharacterAction a, CharacterAction b) {
            if (ReferenceEquals(a, b)) return true;
            if (a == null || b == null) return false;
            if (!String.Equals(a.id, b.id, StringComparison.Ordinal) ||
                !String.Equals(a.name, b.name, StringComparison.Ordinal) ||
                !String.Equals(a.reply ?? "", b.reply ?? "", StringComparison.Ordinal) ||
                a.idleWeight != b.idleWeight)
                return false;
            if (!IntsEqual(a.delays, b.delays)) return false;
            return StringsEqual(a.aliases, b.aliases);
        }

        static bool IntsEqual(int[] a, int[] b) {
            if (ReferenceEquals(a, b)) return true;
            if (a == null || b == null || a.Length != b.Length) return false;
            for (int i = 0; i < a.Length; i++) {
                if (a[i] != b[i]) return false;
            }
            return true;
        }

        static bool StringsEqual(string[] a, string[] b) {
            int lenA = a != null ? a.Length : 0;
            int lenB = b != null ? b.Length : 0;
            if (lenA != lenB) return false;
            for (int i = 0; i < lenA; i++) {
                if (!String.Equals(a[i], b[i], StringComparison.Ordinal)) return false;
            }
            return true;
        }

        sealed class CustomActionEntry {
            public readonly CharacterAction Action;
            public readonly byte[] Png;

            public CustomActionEntry(CharacterAction action, byte[] png) {
                Action = action;
                Png = png;
            }
        }

        sealed class RoleState {
            public readonly string Kind;
            public readonly string CharacterId;
            public readonly string OutfitId;
            public readonly string Version;
            public readonly string Persona;
            public readonly string PropName;
            public readonly string PropReply;
            public readonly byte[] AvatarBytes;
            public readonly List<CustomActionEntry> CustomActions;

            public RoleState(string kind, string characterId, string outfitId, string version, string persona,
                string propName, string propReply, byte[] avatarBytes, List<CustomActionEntry> customActions) {
                Kind = kind;
                CharacterId = characterId;
                OutfitId = outfitId;
                Version = version;
                Persona = persona;
                PropName = propName;
                PropReply = propReply;
                AvatarBytes = avatarBytes;
                CustomActions = customActions;
            }
        }

        sealed class RoleSnapshot {
            public readonly string RawVersion;
            public readonly string NormalizedVersion;
            public readonly string Persona;
            public readonly string RawPropName;
            public readonly string TrimmedPropName;
            public readonly string RawPropReply;
            public readonly string TrimmedPropReply;
            public readonly byte[] AvatarBytes;
            public readonly List<CustomActionEntry> CustomActions;

            public RoleSnapshot(string rawVersion, string normalizedVersion, string persona,
                string rawPropName, string trimmedPropName, string rawPropReply, string trimmedPropReply,
                byte[] avatarBytes, List<CustomActionEntry> customActions) {
                RawVersion = rawVersion;
                NormalizedVersion = normalizedVersion;
                Persona = persona;
                RawPropName = rawPropName;
                TrimmedPropName = trimmedPropName;
                RawPropReply = rawPropReply;
                TrimmedPropReply = trimmedPropReply;
                AvatarBytes = avatarBytes;
                CustomActions = customActions;
            }
        }
    }
}
