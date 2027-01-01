// 第三方角色与服装扩展包辅助：提供稳定 ID 校验、PNG 完整性检查及头像、人设、自定义动作载入。
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Windows.Media.Imaging;

namespace Xiaosiyou {
    internal static class CharacterPack {
        public const string BuiltinCharacterId = "xiaosiyou";
        public const string DefaultOutfitId = "default";
        public const string KindSkin = "skin";
        public const string KindCharacter = "character";
        public const string KindOutfit = "outfit";
        public const int AvatarSize = 120;

        internal static readonly CharacterAction[] EmptyActions = new CharacterAction[0];

        static readonly byte[] PngIhdr = {
            0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0x00, 0x00, 0x00, 0x0D, 0x49, 0x48, 0x44, 0x52
        };

        // 严格校验 ASCII 稳定标识：^[a-z][a-z0-9_-]{0,47}$。
        public static bool IsValidId(string id) {
            if (String.IsNullOrEmpty(id) || id.Length > 48) return false;
            char first = id[0];
            if (first < 'a' || first > 'z') return false;
            for (int i = 1; i < id.Length; i++) {
                char c = id[i];
                bool ok = (c >= 'a' && c <= 'z') || (c >= '0' && c <= '9') || c == '_' || c == '-';
                if (!ok) return false;
            }
            return true;
        }

        // Windows 数据目录不能使用设备名（例如 con、nul、com1）。
        public static bool IsValidCharacterId(string id) {
            if (!IsValidId(id)) return false;
            string[] reserved = { "con", "prn", "aux", "nul", "com1", "com2", "com3", "com4", "com5", "com6", "com7", "com8", "com9", "lpt1", "lpt2", "lpt3", "lpt4", "lpt5", "lpt6", "lpt7", "lpt8", "lpt9" };
            return Array.IndexOf(reserved, id) < 0;
        }

        public static string RoleKey(string characterId, string outfitId) {
            if (!IsValidCharacterId(characterId)) throw new ArgumentException("无效的角色 id。", "characterId");
            if (!IsValidId(outfitId)) throw new ArgumentException("无效的服装 id。", "outfitId");
            return "role:" + characterId + ":" + outfitId;
        }

        public static string ActionFileName(string actionId) {
            if (!IsValidId(actionId)) throw new InvalidDataException("自定义动作 id 格式无效：" + (actionId ?? "") + "。");
            return "action-" + actionId + ".png";
        }

        // 校验 PNG/IHDR 头、像素宽高及完整块链（含有效 IDAT 与完整 IEND），拦截截断图集。
        public static bool TryInspectPng(string path, out int width, out int height) {
            width = 0; height = 0;
            using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite)) {
                long fileLength = fs.Length;
                if (fileLength < 33 || fileLength > 32L * 1024 * 1024) return false;
                var head = new byte[24];
                if (!ReadExact(fs, head, 24)) return false;
                for (int i = 0; i < PngIhdr.Length; i++)
                    if (head[i] != PngIhdr[i]) return false;

                uint w = ((uint)head[16] << 24) | ((uint)head[17] << 16) | ((uint)head[18] << 8) | head[19];
                uint h = ((uint)head[20] << 24) | ((uint)head[21] << 16) | ((uint)head[22] << 8) | head[23];
                if (w == 0 || h == 0 || w > int.MaxValue || h > int.MaxValue) return false;

                // 跳过 IHDR 剩余 5 字节与 4 字节 CRC，逐块检查长度边界直至 IEND。
                fs.Seek(33, SeekOrigin.Begin);
                var chunkHeader = new byte[8];
                bool hasIdat = false;
                while (ReadExact(fs, chunkHeader, 8)) {
                    uint chunkLen = ((uint)chunkHeader[0] << 24) | ((uint)chunkHeader[1] << 16)
                        | ((uint)chunkHeader[2] << 8) | chunkHeader[3];
                    for (int i = 4; i < 8; i++) {
                        byte b = chunkHeader[i];
                        bool letter = (b >= 65 && b <= 90) || (b >= 97 && b <= 122);
                        if (!letter) return false;
                    }
                    long need = (long)chunkLen + 4L;
                    if (fs.Position + need > fileLength) return false;

                    if (chunkHeader[4] == 'I' && chunkHeader[5] == 'D' && chunkHeader[6] == 'A' && chunkHeader[7] == 'T') {
                        if (chunkLen > 0) hasIdat = true;
                    } else if (chunkHeader[4] == 'I' && chunkHeader[5] == 'E' && chunkHeader[6] == 'N' && chunkHeader[7] == 'D') {
                        if (chunkLen != 0 || !hasIdat || fs.Position + 4 != fileLength) return false;
                        width = (int)w; height = (int)h;
                        return true;
                    }
                    fs.Seek(need, SeekOrigin.Current);
                }
                return false;
            }
        }

        public static BitmapSource DecodePng(string path) {
            using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite)) {
                var image = new BitmapImage();
                image.BeginInit();
                image.CacheOption = BitmapCacheOption.OnLoad;
                image.StreamSource = fs;
                image.EndInit();
                image.Freeze();
                return image;
            }
        }

        public static byte[] ReadFileBytes(string path) {
            using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
            using (var ms = new MemoryStream()) {
                if (fs.Length > 32L * 1024 * 1024) throw new InvalidDataException("图片资源超过 32 MiB。");
                fs.CopyTo(ms);
                return ms.ToArray();
            }
        }

        public static string ReadUtf8Text(string path) {
            using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
            {
                if (fs.Length > 1024L * 1024) throw new InvalidDataException("文本资源超过 1 MiB。");
                using (var reader = new StreamReader(fs, new UTF8Encoding(false, true), true))
                    return reader.ReadToEnd();
            }
        }

        // 加载可选 avatar.png（须为 120x120 有效 PNG），缺省返回 null。
        public static BitmapSource LoadAvatar(string folder) {
            string avatarPath = Path.Combine(folder, "avatar.png");
            if (!File.Exists(avatarPath)) return null;
            int w, h;
            if (!TryInspectPng(avatarPath, out w, out h))
                throw new InvalidDataException("avatar.png 不是有效的 PNG 文件或已截断。");
            if (w != AvatarSize || h != AvatarSize)
                throw new InvalidDataException("avatar.png 像素尺寸必须为 120x120，实际为 " + w + "x" + h + "。");
            BitmapSource bmp;
            try { bmp = DecodePng(avatarPath); }
            catch (Exception ex) { throw new InvalidDataException("avatar.png 解码失败：" + ex.Message, ex); }
            if (bmp.PixelWidth != AvatarSize || bmp.PixelHeight != AvatarSize)
                throw new InvalidDataException("avatar.png 解码像素尺寸无效。");
            return bmp;
        }

        // 仅主包调用：读取可选 persona.md 默认人设文本，缺失返回空字符串。
        public static string LoadPersona(string folder) {
            string personaPath = Path.Combine(folder, "persona.md");
            if (!File.Exists(personaPath)) return "";
            return ReadUtf8Text(personaPath);
        }

        // 校验新包自定义动作清单与对应 action-<id>.png：仅按合法 id 拼路径，并复用 CharacterAction.Validate 与 Decode。
        public static CharacterAction[] LoadCustomActions(string folder, CharacterAction[] rawActions,
            out Dictionary<string, string> customFiles) {
            customFiles = new Dictionary<string, string>(StringComparer.Ordinal);
            if (rawActions == null || rawActions.Length == 0) return EmptyActions;

            var seen = new HashSet<string>(StringComparer.Ordinal);
            var list = new List<CharacterAction>(rawActions.Length);
            for (int i = 0; i < rawActions.Length; i++) {
                CharacterAction act = rawActions[i];
                if (act == null) throw new InvalidDataException("skin.json 的 actions 包含空项。");
                act.Validate();
                if (!IsValidId(act.id))
                    throw new InvalidDataException("自定义动作 id 格式无效：" + (act.id ?? "") + "。");
                if (!seen.Add(act.id))
                    throw new InvalidDataException("skin.json 包含重复的自定义动作 id：" + act.id + "。");

                string fileName = ActionFileName(act.id);
                if (!String.Equals(act.FileName, fileName, StringComparison.Ordinal))
                    throw new InvalidDataException("自定义动作文件名与 id 不一致：" + (act.FileName ?? "") + "。");

                string filePath = Path.Combine(folder, fileName);
                if (!File.Exists(filePath))
                    throw new FileNotFoundException("缺少自定义动作图：" + fileName, filePath);
                int w, h;
                if (!TryInspectPng(filePath, out w, out h))
                    throw new InvalidDataException(fileName + " 不是有效的 PNG 文件或已截断。");

                byte[] pngBytes = ReadFileBytes(filePath);
                BitmapSource decoded;
                try { decoded = CharacterActions.Decode(pngBytes, act); }
                catch (Exception ex) { throw new InvalidDataException(fileName + " 校验失败：" + ex.Message, ex); }
                if (decoded == null)
                    throw new InvalidDataException(fileName + " 解码结果为空。");

                customFiles[act.id] = filePath;
                list.Add(act);
            }
            return list.ToArray();
        }

        static bool ReadExact(Stream stream, byte[] buffer, int count) {
            int offset = 0;
            while (offset < count) {
                int n = stream.Read(buffer, offset, count - offset);
                if (n <= 0) return false;
                offset += n;
            }
            return true;
        }
    }
}
