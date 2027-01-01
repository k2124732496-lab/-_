// 管理第三方角色的专属自定义动作定义、PNG 校验解码、口令匹配、原地播放与右键动态子菜单。
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Xiaosiyou {
    internal sealed class CharacterAction {
        public string id { get; set; }
        public string name { get; set; }
        public string reply { get; set; }
        public string[] aliases { get; set; }
        public int[] delays { get; set; }
        public int idleWeight { get; set; }

        public CharacterAction() { }

        [ScriptIgnore]
        public string FileName {
            get { return String.IsNullOrEmpty(id) ? "" : "action-" + id + ".png"; }
        }

        [ScriptIgnore]
        public string Key {
            get { return String.IsNullOrEmpty(id) ? "" : CharacterActions.KeyPrefix + id; }
        }

        // 校验自定义动作元数据：标识格式、显示名、帧数与延时区间、空闲权重范围。
        public void Validate() {
            if (!CharacterPack.IsValidId(id))
                throw new InvalidDataException("自定义动作 id 无效，需满足 ^[a-z][a-z0-9_-]{0,47}$。");
            if (String.IsNullOrWhiteSpace(name))
                throw new InvalidDataException("自定义动作\"" + id + "\"缺少名称 name。");
            if (delays == null || delays.Length < CharacterActions.MinFrames || delays.Length > CharacterActions.MaxFrames)
                throw new InvalidDataException("自定义动作\"" + id + "\"的帧数必须在 1~120 之间。");
            for (int i = 0; i < delays.Length; i++) {
                if (delays[i] < CharacterActions.MinDelayMs || delays[i] > CharacterActions.MaxDelayMs)
                    throw new InvalidDataException("自定义动作\"" + id + "\"的第 " + (i + 1) + " 帧延时超出 20~5000ms 范围。");
            }
            if (idleWeight < 0 || idleWeight > 100)
                throw new InvalidDataException("自定义动作\"" + id + "\"的 idleWeight 必须在 0~100 之间。");
        }
    }

    internal static class CharacterActions {
        internal const string KeyPrefix = "custom:";
        internal const int CellWidth = 192;
        internal const int CellHeight = 208;
        internal const int SheetColumns = 8;
        internal const int SheetWidth = CellWidth * SheetColumns;
        internal const int MinFrames = 1;
        internal const int MaxFrames = 120;
        internal const int MinDelayMs = 20;
        internal const int MaxDelayMs = 5000;

        static readonly Regex SingleTagRegex = new Regex(@"^\s*[\[【]\s*(?:动作|表情)\s*[:：]\s*([^\]】\r\n]+?)\s*[\]】]\s*$");
        static readonly Regex QuestionGuard = new Regex(@"为什么|怎么|什么|哪个|哪里|吗|呢|代码|解释|分析|意思|区别|原理");
        static readonly byte[] PngIhdr = {
            0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A,
            0x00, 0x00, 0x00, 0x0D, 0x49, 0x48, 0x44, 0x52
        };
        static readonly object FallbackRandomLock = new object();
        static readonly Random FallbackRandom = new Random();

        internal static int ExpectedSheetHeight(int frameCount) {
            return ((frameCount + SheetColumns - 1) / SheetColumns) * CellHeight;
        }

        // 匹配完整 Key/id/名称/别名、单个动作标签值，或完整的用户中文触发口令。
        public static CharacterAction Match(SkinPack pack, string text) {
            if (pack == null || pack.Actions == null || pack.Actions.Length == 0 || String.IsNullOrWhiteSpace(text))
                return null;
            string trimmed = text.Trim();

            CharacterAction exact = FindExact(pack.Actions, trimmed);
            if (exact != null) return exact;

            if (trimmed[0] == '[' || trimmed[0] == '【') {
                Match tag = SingleTagRegex.Match(trimmed);
                return tag.Success ? FindExact(pack.Actions, tag.Groups[1].Value.Trim()) : null;
            }

            int maxLen = 18 + (String.IsNullOrWhiteSpace(pack.Name) ? 0 : Math.Min(12, pack.Name.Trim().Length));
            if (trimmed.Length > maxLen || QuestionGuard.IsMatch(trimmed)) return null;

            string addressPrefix = pack.CharacterId == CharacterPack.BuiltinCharacterId ? "小丝侑" : "(?!)";
            if (!String.IsNullOrWhiteSpace(pack.Name)) {
                string roleName = pack.Name.Trim();
                if (!String.Equals(roleName, "小丝侑", StringComparison.OrdinalIgnoreCase))
                    addressPrefix = addressPrefix + "|" + Regex.Escape(roleName);
            }

            for (int i = 0; i < pack.Actions.Length; i++) {
                CharacterAction act = pack.Actions[i];
                if (act == null || String.IsNullOrEmpty(act.id)) continue;
                string terms = BuildCommandTerms(act);
                if (terms.Length == 0) continue;
                string pattern = @"^(?:(?:" + addressPrefix + @")[，,、 ]*)?(?:请你|请|你能不能|你能|你可以|给我|帮我|来个|来|做一个|做个)?\s*(?:"
                    + terms + @")(?:一下|两步|几步|一会儿|一点|一个)?(?:的表情|动作|样子)?(?:给我看(?:看)?|看看)?[吧呀啊好嘛啦！!。~～\s]*$";
                if (Regex.IsMatch(trimmed, pattern, RegexOptions.IgnoreCase)) return act;
            }
            return null;
        }

        // 按 idleWeight 概率抽取一个专属动作；总权重不足 100 时剩余概率返回 null 交回内置动作。
        public static CharacterAction Pick(SkinPack pack, Random random) {
            if (pack == null || pack.Actions == null || pack.Actions.Length == 0) return null;
            int total = 0;
            for (int i = 0; i < pack.Actions.Length; i++) {
                CharacterAction act = pack.Actions[i];
                if (act == null || String.IsNullOrEmpty(act.id) || act.idleWeight <= 0) continue;
                total += act.idleWeight > 100 ? 100 : act.idleWeight;
            }
            if (total <= 0) return null;

            int pool = total > 100 ? total : 100;
            int roll;
            if (random != null) {
                roll = random.Next(pool);
            } else {
                lock (FallbackRandomLock) { roll = FallbackRandom.Next(pool); }
            }
            if (roll >= total) return null;

            for (int i = 0; i < pack.Actions.Length; i++) {
                CharacterAction act = pack.Actions[i];
                if (act == null || String.IsNullOrEmpty(act.id) || act.idleWeight <= 0) continue;
                int w = act.idleWeight > 100 ? 100 : act.idleWeight;
                roll -= w;
                if (roll < 0) return act;
            }
            return null;
        }

        // 严格校验 PNG/IHDR 头与期望像素尺寸，使用 PngBitmapDecoder 解码并确保返回已冻结图像。
        public static BitmapSource Decode(byte[] png, CharacterAction clip) {
            if (clip == null) throw new ArgumentNullException("clip");
            clip.Validate();
            if (png == null || png.Length < 24)
                throw new InvalidDataException("动作 PNG 数据无效或过短。");

            int ihdrW, ihdrH;
            if (!TryReadPngSize(png, out ihdrW, out ihdrH))
                throw new InvalidDataException("动作图像不是有效的 PNG 文件。");

            int frameCount = clip.delays.Length;
            int expectedW = frameCount == 1 ? CellWidth : SheetWidth;
            int expectedH = ExpectedSheetHeight(frameCount);
            if (ihdrW != expectedW || ihdrH != expectedH)
                throw new InvalidDataException(clip.FileName + " 像素尺寸必须为 " + expectedW + "x" + expectedH + "，实际为 " + ihdrW + "x" + ihdrH + "。");

            BitmapSource bmp;
            try {
                using (var ms = new MemoryStream(png, false)) {
                    var decoder = new PngBitmapDecoder(ms, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
                    if (decoder.Frames == null || decoder.Frames.Count == 0)
                        throw new InvalidDataException(clip.FileName + " 不包含有效图像帧。");
                    bmp = decoder.Frames[0];
                    if (bmp.CanFreeze && !bmp.IsFrozen) bmp.Freeze();
                }
            } catch (InvalidDataException) {
                throw;
            } catch (Exception ex) {
                throw new InvalidDataException(clip.FileName + " PNG 解码失败：" + ex.Message, ex);
            }

            if (bmp.PixelWidth != expectedW || bmp.PixelHeight != expectedH)
                throw new InvalidDataException(clip.FileName + " 解码像素尺寸无效，期望 " + expectedW + "x" + expectedH + "，实际为 " + bmp.PixelWidth + "x" + bmp.PixelHeight + "。");

            if (!bmp.IsFrozen) {
                var copy = new WriteableBitmap(bmp);
                copy.Freeze();
                bmp = copy;
            }
            return bmp;
        }

        internal static BitmapSource[] SliceFrames(BitmapSource sheet, int frameCount) {
            if (frameCount == 1) return new BitmapSource[] { sheet };
            var frames = new BitmapSource[frameCount];
            for (int i = 0; i < frameCount; i++) {
                var cell = new CroppedBitmap(sheet, new Int32Rect((i % SheetColumns) * CellWidth, (i / SheetColumns) * CellHeight, CellWidth, CellHeight));
                cell.Freeze();
                frames[i] = cell;
            }
            return frames;
        }

        static CharacterAction FindExact(CharacterAction[] actions, string key) {
            if (String.IsNullOrWhiteSpace(key)) return null;
            for (int i = 0; i < actions.Length; i++) {
                CharacterAction act = actions[i];
                if (act == null || String.IsNullOrEmpty(act.id)) continue;
                if (String.Equals(act.Key, key, StringComparison.OrdinalIgnoreCase) ||
                    String.Equals(act.id, key, StringComparison.OrdinalIgnoreCase)) {
                    return act;
                }
            }
            for (int i = 0; i < actions.Length; i++) {
                CharacterAction act = actions[i];
                if (act == null || String.IsNullOrWhiteSpace(act.name)) continue;
                if (String.Equals(act.name.Trim(), key, StringComparison.OrdinalIgnoreCase)) return act;
            }
            for (int i = 0; i < actions.Length; i++) {
                CharacterAction act = actions[i];
                if (act == null || act.aliases == null) continue;
                for (int j = 0; j < act.aliases.Length; j++) {
                    string alias = act.aliases[j];
                    if (!String.IsNullOrWhiteSpace(alias) &&
                        String.Equals(alias.Trim(), key, StringComparison.OrdinalIgnoreCase)) {
                        return act;
                    }
                }
            }
            return null;
        }

        static string BuildCommandTerms(CharacterAction act) {
            var terms = new List<string>();
            if (!String.IsNullOrWhiteSpace(act.name)) terms.Add(act.name.Trim());
            if (act.aliases != null) {
                for (int i = 0; i < act.aliases.Length; i++) {
                    string alias = act.aliases[i];
                    if (!String.IsNullOrWhiteSpace(alias)) terms.Add(alias.Trim());
                }
            }
            if (terms.Count == 0) return "";
            var ordered = terms.Distinct(StringComparer.OrdinalIgnoreCase)
                .OrderByDescending(t => t.Length)
                .Select(t => Regex.Escape(t))
                .ToArray();
            return String.Join("|", ordered);
        }

        static bool TryReadPngSize(byte[] buf, out int width, out int height) {
            width = 0;
            height = 0;
            if (buf == null || buf.Length < 24) return false;
            for (int i = 0; i < PngIhdr.Length; i++) {
                if (buf[i] != PngIhdr[i]) return false;
            }
            uint w = ((uint)buf[16] << 24) | ((uint)buf[17] << 16) | ((uint)buf[18] << 8) | buf[19];
            uint h = ((uint)buf[20] << 24) | ((uint)buf[21] << 16) | ((uint)buf[22] << 8) | buf[23];
            if (w == 0 || h == 0 || w > Int32.MaxValue || h > Int32.MaxValue) return false;
            width = (int)w;
            height = (int)h;
            return true;
        }
    }

    partial class Pet {
        readonly Dictionary<string, BitmapSource[]> customClips = new Dictionary<string, BitmapSource[]>(StringComparer.Ordinal);
        SkinPack customCacheSkin;
        int customCacheGeneration = -1;
        MenuItem customActionsMenu;
        ContextMenu customActionsHostMenu;

        // 仅处理 custom:<id> 动作：经 SkinPack.LoadActionSheet 安全装载并缓存切片帧，同时登记 timings[key]。
        public bool TryPrepareCustom(string key) {
            if (String.IsNullOrEmpty(key) || !key.StartsWith(CharacterActions.KeyPrefix, StringComparison.Ordinal))
                return false;
            SkinPack pack = activeSkin;
            if (pack == null || pack.Actions == null || pack.Actions.Length == 0) return false;

            CharacterAction clip = null;
            for (int i = 0; i < pack.Actions.Length; i++) {
                CharacterAction item = pack.Actions[i];
                if (item != null && String.Equals(item.Key, key, StringComparison.Ordinal)) {
                    clip = item;
                    break;
                }
            }
            if (clip == null) return false;

            if (!ReferenceEquals(customCacheSkin, pack) || customCacheGeneration != outfitGeneration) {
                ResetCustom();
                customCacheSkin = pack;
                customCacheGeneration = outfitGeneration;
            }

            BitmapSource[] frames;
            if (!customClips.TryGetValue(key, out frames)) {
                try {
                    clip.Validate();
                    BitmapSource sheet = pack.LoadActionSheet(clip);
                    if (sheet == null || ReferenceEquals(sheet, pack.Idle)) return false;
                    frames = CharacterActions.SliceFrames(sheet, clip.delays.Length);
                    customClips[key] = frames;
                } catch (Exception) {
                    return false;
                }
            }

            timings[key] = (int[])clip.delays.Clone();
            return true;
        }

        // 按当前 action 与 frame 原地绘制已准备的自定义动作帧，未命中时返回 false。
        public bool DisplayCustom() {
            if (String.IsNullOrEmpty(action) || !action.StartsWith(CharacterActions.KeyPrefix, StringComparison.Ordinal))
                return false;
            if (activeSkin == null || !ReferenceEquals(activeSkin, customCacheSkin) || customCacheGeneration != outfitGeneration)
                return false;
            BitmapSource[] frames;
            if (!customClips.TryGetValue(action, out frames) || frames == null) return false;
            if (frame < 0 || frame >= frames.Length) return false;

            sprite.RenderTransformOrigin = new Point(0.5, 0.5);
            sprite.RenderTransform = Transform.Identity;
            sprite.Source = frames[frame];
            return true;
        }

        // 切装或重置缓存时清理自定义帧缓存与对应的 timings 项。
        public void ResetCustom() {
            if (timings != null && customClips.Count > 0) {
                foreach (string key in customClips.Keys) timings.Remove(key);
            }
            customClips.Clear();
            customCacheSkin = null;
            customCacheGeneration = -1;
        }

        // 在右键菜单挂载稳定的「专属动作」动态子菜单（仅挂载一次，打开时按当前角色刷新）。
        public void AddCustomMenu(ContextMenu menu) {
            if (menu == null) return;
            if (customActionsMenu != null && customActionsHostMenu == menu) {
                RefreshCustomMenu();
                return;
            }
            customActionsHostMenu = menu;
            customActionsMenu = Theme.MenuEntry("专属动作", "sparkle");
            customActionsMenu.SubmenuOpened += delegate { RefreshCustomMenu(); };
            menu.Opened += delegate { RefreshCustomMenu(); };
            menu.Items.Add(customActionsMenu);
            RefreshCustomMenu();
        }

        void RefreshCustomMenu() {
            if (customActionsMenu == null) return;
            customActionsMenu.Items.Clear();
            SkinPack pack = activeSkin;
            if (pack == null || pack.Actions == null || pack.Actions.Length == 0) {
                customActionsMenu.Visibility = Visibility.Collapsed;
                return;
            }

            for (int i = 0; i < pack.Actions.Length; i++) {
                CharacterAction act = pack.Actions[i];
                if (act == null || String.IsNullOrEmpty(act.id)) continue;
                string actionKey = act.Key;
                string title = String.IsNullOrWhiteSpace(act.name) ? act.id : act.name.Trim();
                string reply = act.reply;
                var item = Theme.MenuEntry(title);
                item.Click += delegate { TriggerCustomActionFromMenu(actionKey, reply); };
                customActionsMenu.Items.Add(item);
            }
            customActionsMenu.Visibility = customActionsMenu.Items.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        }

        void TriggerCustomActionFromMenu(string actionKey, string reply) {
            if (dragging || waiting > 0) return;
            Play(actionKey);
            if ((action == actionKey || queuedAction == actionKey) &&
                !String.IsNullOrWhiteSpace(reply) && !quietMode && bubble != null) {
                bubble.Say(reply.Trim(), 2800);
            }
        }
    }
}
