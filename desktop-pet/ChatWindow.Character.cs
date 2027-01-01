// 聊天面板的角色身份解析、头像同步、可用动作裁剪、自定义口令与起始动作标签解析。
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using System.Windows.Media;

namespace Xiaosiyou {
    partial class ChatWindow {
        internal const string MissingMainPackHint = "该对话所属角色的主包未安装或已失效，暂不可继续发送或代答。请安装对应角色主包，或切换到其他角色对话。";
        static readonly Regex LocalQuestionGuard = new Regex(@"为什么|怎么|什么|哪个|哪里|吗|呢|代码|解释|分析|意思|区别|原理");

        string CharacterId {
            get { return LocalChat.NormalizeCharacterId(conversation != null ? conversation.CharacterId : null); }
        }

        bool IsBuiltInCharacter {
            get { return String.Equals(CharacterId, LocalChat.BuiltInCharacterId, StringComparison.Ordinal); }
        }

        bool IsCharacterAvailable() {
            return IsBuiltInCharacter || CharacterCatalog.Available(CharacterId);
        }

        SkinPack ResolveMainPack() {
            return IsBuiltInCharacter ? null : CharacterCatalog.Main(CharacterId);
        }

        SkinPack ResolveAppearancePack() {
            string id = CharacterId;
            SkinPack pack = CharacterCatalog.Appearance(id);
            if (!IsBuiltInCharacter && pack == null) pack = CharacterCatalog.Main(id);
            return pack;
        }

        string CharacterName() {
            string id = CharacterId;
            string name = CharacterCatalog.Name(id);
            if (!String.IsNullOrWhiteSpace(name)) return name.Trim();
            SkinPack mainPack = ResolveMainPack();
            if (mainPack != null && !String.IsNullOrWhiteSpace(mainPack.Name)) return mainPack.Name.Trim();
            return IsBuiltInCharacter ? "小丝侑" : id;
        }

        ImageSource CharacterHeadAvatar() {
            ImageSource head = CharacterCatalog.Head(CharacterId);
            if (head != null) return head;
            SkinPack pack = ResolveAppearancePack() ?? ResolveMainPack();
            if (pack != null) return pack.Avatar ?? pack.Idle;
            return Theme.AvatarHead;
        }

        ImageSource CharacterFullAvatar() {
            ImageSource full = CharacterCatalog.Full(CharacterId);
            if (full != null) return full;
            SkinPack pack = ResolveAppearancePack() ?? ResolveMainPack();
            if (pack != null) return pack.Idle;
            return Theme.AvatarFull;
        }

        ImageSource CharacterActionThumb(string actionKey, SkinPack pack) {
            if (IsBuiltInCharacter && (pack == null || !pack.IsRole)
                && String.Equals(CharacterCatalog.ActiveId, LocalChat.BuiltInCharacterId, StringComparison.Ordinal)) {
                return Theme.GestureThumb(actionKey);
            }
            return CharacterFullAvatar();
        }

        // 为 PetLife.ChatStateFor 提供本角色自身的装扮标签，避免跨角色串用当前桌宠全局服装。
        static string ResolveStateOutfit(string charId, SkinPack pack) {
            if (pack != null && pack.IsRole) {
                return !String.IsNullOrWhiteSpace(pack.Name) ? pack.Name.Trim() : (pack.OutfitId ?? "default");
            }
            if (pack != null) {
                return !String.IsNullOrWhiteSpace(pack.Name) ? pack.Name.Trim() : (pack.BaseOutfit ?? "original");
            }
            if (String.Equals(charId, LocalChat.BuiltInCharacterId, StringComparison.Ordinal)
                && String.Equals(CharacterCatalog.ActiveId, LocalChat.BuiltInCharacterId, StringComparison.Ordinal)) {
                return Theme.CurrentOutfit;
            }
            return "original";
        }

        // 判定该角色当前外观是否真实支持指定标准动作；新角色/扩展包缺图时不假装表演。
        internal static bool SupportsGesture(SkinPack pack, bool builtIn, PetGesture clip) {
            if (clip == null) return false;
            if (!builtIn && pack == null) return false;
            if (pack != null && pack.IsRole) {
                if (clip == PetGesture.Walk || clip == PetGesture.Run || clip == PetGesture.Jump) {
                    return pack.HasAnimation(clip);
                }
                return pack.Has(clip);
            }
            return builtIn;
        }

        bool SupportsGesture(SkinPack pack, PetGesture clip) {
            return SupportsGesture(pack, IsBuiltInCharacter, clip);
        }

        // 角色专属道具名称与回应：第三方角色及新角色/服装包绝不沿用小丝侑旧道具口吻。
        string ResolvePropTitle(SkinPack pack) {
            if (pack != null && !String.IsNullOrWhiteSpace(pack.PropName)) return pack.PropName.Trim();
            SkinPack mainPack = ResolveMainPack();
            if (mainPack != null && !String.IsNullOrWhiteSpace(mainPack.PropName)) return mainPack.PropName.Trim();
            if (!IsBuiltInCharacter || (pack != null && pack.IsRole)) return "专属道具";
            return PetGesture.Prop.Title;
        }

        string ResolvePropReply(SkinPack pack) {
            if (pack != null && !String.IsNullOrWhiteSpace(pack.PropReply)) return pack.PropReply.Trim();
            SkinPack mainPack = ResolveMainPack();
            if (mainPack != null && !String.IsNullOrWhiteSpace(mainPack.PropReply)) return mainPack.PropReply.Trim();
            if (!IsBuiltInCharacter || (pack != null && pack.IsRole)) {
                string title = ResolvePropTitle(pack);
                return title == "专属道具" ? "拿出专属道具展示了一下。" : ("拿出「" + title + "」展示了一下。");
            }
            return PetGesture.Prop.Reply;
        }

        // 收集当前角色允许 AI 在回复开头触发的表情与自定义动作名。
        internal static string[] CollectAvailableActionTags(SkinPack pack, bool builtIn) {
            var tags = new List<string>();
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (PetGesture g in PetGesture.All) {
                if (g.IsExpression && SupportsGesture(pack, builtIn, g) && seen.Add(g.Name)) {
                    tags.Add(g.Name);
                }
            }
            if (pack != null && pack.Actions != null) {
                for (int i = 0; i < pack.Actions.Length; i++) {
                    CharacterAction action = pack.Actions[i];
                    if (action == null) continue;
                    string tag = !String.IsNullOrWhiteSpace(action.name) ? action.name.Trim() : action.id;
                    if (!String.IsNullOrWhiteSpace(tag) && seen.Add(tag)) {
                        tags.Add(tag);
                    }
                }
            }
            return tags.ToArray();
        }

        static string BuildNamePrefixPattern(string charName, bool builtIn) {
            if (builtIn) return @"(?:小丝侑[，,、 ]*)?";
            if (String.IsNullOrWhiteSpace(charName)) return "";
            return @"(?:" + Regex.Escape(charName.Trim()) + @"[，,、 ]*)?";
        }

        static string StripCommandEnvelope(string text, string charName, bool builtIn) {
            string prefix = BuildNamePrefixPattern(charName, builtIn);
            string stripped = Regex.Replace(text,
                @"^" + prefix + @"(?:请你|请|你能不能|你能|你可以|给我|帮我|来个|来|做一个|做个)?\s*", "");
            stripped = Regex.Replace(stripped,
                @"(?:一下|两步|几步|一会儿|一点|一个)?(?:的表情|动作|样子)?(?:给我看(?:看)?|看看)?[吧呀啊好嘛啦！!。~～\s]*$", "");
            return stripped.Trim();
        }

        // 统一匹配本地动作口令：先查自定义动作，再查实存的跑跳、角色道具与标准动作。
        bool TryMatchLocalAction(string question, SkinPack pack, bool builtIn, string charName, out string actionKey, out string replyText) {
            actionKey = null;
            replyText = null;
            if (String.IsNullOrWhiteSpace(question)) return false;
            if (!builtIn && pack == null) return false;

            string trimmed = question.Trim();
            if (!builtIn && trimmed.StartsWith("小丝侑", StringComparison.Ordinal) && charName != "小丝侑") return false;

            // 1) 自定义动作口令（支持原样、id、Key、别名及带礼貌前后缀的简短指令）。
            if (pack != null && pack.Actions != null && pack.Actions.Length > 0) {
                CharacterAction custom = CharacterActions.Match(pack, trimmed);
                if (custom == null && trimmed.Length <= 24 && !LocalQuestionGuard.IsMatch(trimmed)) {
                    string core = StripCommandEnvelope(trimmed, charName, builtIn);
                    if (core.Length > 0 && !String.Equals(core, trimmed, StringComparison.Ordinal)) {
                        custom = CharacterActions.Match(pack, core);
                    }
                }
                if (custom != null) {
                    actionKey = custom.Key;
                    replyText = !String.IsNullOrWhiteSpace(custom.reply) ? custom.reply.Trim() : (custom.name + "！");
                    return true;
                }
            }

            // 2) 跑/跳口令：使用当前角色名称前缀，并校验该角色是否实存对应运动动画。
            string namePrefix = BuildNamePrefixPattern(charName, builtIn);
            Match moveMatch = Regex.Match(trimmed,
                @"^" + namePrefix + @"(?:请你|请|你能不能|你能|你可以|给我|你|快点|快|来)?\s*(?<direction>[向往]?[左右])?(?<verb>跑|跳)(?:一跑|一跳|跑|跳|起来|一下|一段|几步|两步|一步|步)?(?:给我看(?:看)?)?[吧呀啊好吗嘛！!？?。~～\s]*$");
            if (moveMatch.Success) {
                bool jump = moveMatch.Groups["verb"].Value == "跳";
                if (jump) {
                    if (!SupportsGesture(pack, builtIn, PetGesture.Jump)) return false;
                    actionKey = "jumping";
                    replyText = "跳一下！";
                    return true;
                }
                if (!SupportsGesture(pack, builtIn, PetGesture.Run)) return false;
                string direction = moveMatch.Groups["direction"].Value;
                actionKey = direction.EndsWith("左") ? "running-left" : direction.EndsWith("右") ? "running-right" : "run";
                replyText = "我开跑啦！";
                return true;
            }

            if (trimmed.Length > 24 || LocalQuestionGuard.IsMatch(trimmed)) return false;

            // 3) 角色专属道具：非内置或新角色/服装包仅匹配通用词与本包 PropName，绝不触发旧服装道具词。
            if ((!builtIn || (pack != null && pack.IsRole)) && SupportsGesture(pack, builtIn, PetGesture.Prop)) {
                string propAliases = "专属道具|玩道具|展示道具|拿出道具";
                string customPropName = ResolvePropTitle(pack);
                if (!String.IsNullOrWhiteSpace(customPropName) && customPropName != "专属道具") {
                    propAliases = Regex.Escape(customPropName) + "|" + propAliases;
                }
                if (Regex.IsMatch(trimmed,
                    @"^" + namePrefix + @"(?:请你|请|你能不能|你能|你可以|给我|帮我|来个|来|做一个|做个)?\s*(?:" + propAliases +
                    @")(?:一下|一会儿|一点|一个)?(?:的表情|动作|样子)?(?:给我看(?:看)?|看看)?[吧呀啊好嘛啦！!。~～\s]*$")) {
                    actionKey = PetGesture.Prop.Name;
                    replyText = ResolvePropReply(pack);
                    return true;
                }
            }

            // 4) 其他标准动作：非内置角色去除本角色名前缀后再匹配，禁止误用「小丝侑」前缀或旧道具词。
            string probe = trimmed;
            if (!builtIn) {
                if (trimmed.StartsWith("小丝侑", StringComparison.Ordinal)) return false;
                if (!String.IsNullOrWhiteSpace(charName)) {
                    probe = Regex.Replace(trimmed, @"^" + Regex.Escape(charName.Trim()) + @"[，,、 ]*", "").Trim();
                    if (probe.Length == 0) return false;
                }
            }
            PetGesture matched = PetGesture.Command(probe);
            if (matched == null) return false;
            if (matched == PetGesture.Prop && (!builtIn || (pack != null && pack.IsRole))) return false;
            if (!SupportsGesture(pack, builtIn, matched)) return false;
            actionKey = matched.Name;
            replyText = matched == PetGesture.Prop ? ResolvePropReply(pack) : matched.Reply;
            return true;
        }

        // 同步本对话所属角色的头像（覆盖消息气泡构建时的全局默认头像）。
        void SyncCharacterAvatars() {
            ImageSource head = CharacterHeadAvatar();
            for (int i = 0; i < headAvatars.Count; i++) {
                headAvatars[i].Source = head;
            }
            ImageSource full = CharacterFullAvatar();
            for (int i = 0; i < fullAvatars.Count; i++) {
                fullAvatars[i].Source = full;
            }
        }

        // 同步角色名称、头像、占位符、动作面板与缺主包状态提示。
        void SyncCharacterUi() {
            SyncCharacterAvatars();
            SyncComposerShortcut();
            if (gesturePopup != null) {
                gesturePopup.IsOpen = false;
                gesturePopup = null;
            }
            if (showingWelcome && !busy) {
                turns.Children.Clear();
                fullAvatars.Clear();
                portraitGlow = null;
                welcomeTitle = null;
                turns.Children.Add(BuildWelcomeCard());
            } else if (welcomeTitle != null) {
                welcomeTitle.Text = "嗨，我是" + CharacterName();
            }
            SyncMissingMainPackBanner();
        }

        void SyncMissingMainPackBanner() {
            if (busy) return;
            if (!IsCharacterAvailable()) {
                if (statusBanner.Visibility == System.Windows.Visibility.Collapsed || statusText.Text == MissingMainPackHint) {
                    SetStatus(MissingMainPackHint, true);
                }
            } else if (statusText.Text == MissingMainPackHint) {
                SetStatus("", false);
            }
        }
    }
}
