// 管理多角色独立养成状态持久化、运行时角色切换、后台定向奖励与非原装中性提示。
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text.RegularExpressions;

namespace Xiaosiyou {
    internal class CharacterLifeState {
        public int Mood { get; set; }
        public int Energy { get; set; }
        public int Affection { get; set; }
        public string FirstMetDate { get; set; }
        public string LastActiveDate { get; set; }
        public string TodayDate { get; set; }
        public int TodayCasualAffection { get; set; }

        public CharacterLifeState() {
            Mood = 78;
            Energy = 85;
            Affection = 0;
        }
    }

    sealed partial class PetLife {
        internal const string DefaultCharacterId = "xiaosiyou";
        static readonly Regex CharacterIdRegex = new Regex(@"\A[a-z][a-z0-9_-]{0,47}\z", RegexOptions.CultureInvariant);
        static readonly HashSet<string> ReservedWindowsNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase) {
            "con", "prn", "aux", "nul",
            "com1", "com2", "com3", "com4", "com5", "com6", "com7", "com8", "com9",
            "lpt1", "lpt2", "lpt3", "lpt4", "lpt5", "lpt6", "lpt7", "lpt8", "lpt9"
        };

        readonly Dictionary<string, CharacterLifeState> characterStates = new Dictionary<string, CharacterLifeState>(StringComparer.Ordinal);
        readonly HashSet<string> dirtyCharacters = new HashSet<string>(StringComparer.Ordinal);
        string activeCharacterId = DefaultCharacterId;
        CharacterLifeState activeState;

        public string CharacterId { get { return activeCharacterId; } }

        // 切换当前活跃角色并刷新其养成槽位；保持原 PetLife 实例、全局专注累计与菜单绑定不变。
        public void SwitchCharacter(string id) {
            string validId = RequireCharacterId(id);
            FlushAll();

            bool switched = !String.Equals(validId, activeCharacterId, StringComparison.Ordinal);
            activeCharacterId = validId;
            activeState = GetCharacterState(validId, true);

            if (NormalizeCharacterFields(activeState, DateTime.Now)) {
                SaveCharacter(validId, activeState);
            }

            lastFollowUpAction = null;
            if (switched) {
                lastPeekUtc = DateTime.MinValue;
                tickCount = 0;
                lastUserInteractionUtc = DateTime.UtcNow;
            }
        }

        // 按指定角色记账一次互动；后台角色入账不修改当前角色的瞬态计时、冷却或养成数值。
        public string InteractFor(string id, string actionName) {
            string validId = RequireCharacterId(id);
            string kind = NormalizeInteraction(actionName);
            if (kind == null) return null;

            bool isCurrent = String.Equals(validId, activeCharacterId, StringComparison.Ordinal);
            CharacterLifeState target = isCurrent ? activeState : GetCharacterState(validId, false);
            DateTime nowUtc = DateTime.UtcNow;
            DateTime nowLocal = DateTime.Now;
            bool rolled = NormalizeCharacterFields(target, nowLocal);

            if (isCurrent) {
                lastUserInteractionUtc = nowUtc;
                lastFollowUpAction = null;
            }

            int cooldownSec = kind == "聊天" ? 15 : 4;
            string cooldownKey = CooldownKey(validId, kind);
            DateTime prevUtc;
            if (lastInteractAt.TryGetValue(cooldownKey, out prevUtc) && (nowUtc - prevUtc).TotalSeconds < cooldownSec) {
                if (rolled) SaveCharacter(validId, target);
                return null;
            }
            lastInteractAt[cooldownKey] = nowUtc;

            int moodDelta = 0;
            int energyDelta = 0;
            int affectionDelta = 0;
            switch (kind) {
                case "连续摸头": moodDelta = 4; affectionDelta = 2; break;
                case "拨呆毛": moodDelta = 1; energyDelta = -1; affectionDelta = 1; break;
                case "戳脸": moodDelta = 3; affectionDelta = 2; break;
                case "投喂": moodDelta = 5; energyDelta = 8; affectionDelta = 2; break;
                case "专属道具": moodDelta = 3; energyDelta = -1; affectionDelta = 2; break;
                case "拖动": moodDelta = 1; energyDelta = -1; affectionDelta = 1; break;
                case "聊天": moodDelta = 2; affectionDelta = 2; break;
            }

            int beforeLevel = ComputeBondLevel(target.Affection);
            ApplyMoodTo(target, moodDelta);
            ApplyEnergyTo(target, energyDelta);
            ApplyCasualAffectionTo(target, affectionDelta);
            SaveCharacter(validId, target);

            int afterLevel = ComputeBondLevel(target.Affection);
            string levelNotice = afterLevel > beforeLevel ? BuildBondUpLineFor(validId, afterLevel) : null;

            // 聊天期间不打断对话弹日常气泡，仅在亲密升级时轻声提示。
            if (kind == "聊天") return levelNotice;

            string line = PickInteractionLineFor(validId, kind, afterLevel, fallbackRandom);
            if (String.IsNullOrEmpty(levelNotice)) return line;
            return String.IsNullOrEmpty(line) ? levelNotice : line + " " + levelNotice;
        }

        // 读取指定角色的聊天四项纯文字状态（只读，不创建目录或切换当前角色）；关闭联动时返回 null。
        public string ChatStateFor(string id, string outfit) {
            string validId = RequireCharacterId(id);
            if (!state.LinkEnabled) return null;

            CharacterLifeState slot = PeekCharacterState(validId);
            return String.Format("装扮：{0}；心情：{1}；精力：{2}；关系：{3}",
                OutfitLabelFor(validId, outfit),
                MoodWordOf(slot.Mood),
                EnergyWordOf(slot.Energy),
                BondTitleOf(slot.Affection));
        }

        void InitDefaultCharacterState() {
            var slot = ExtractDefaultCharacter(state);
            characterStates[DefaultCharacterId] = slot;
            activeCharacterId = DefaultCharacterId;
            activeState = slot;
        }

        static CharacterLifeState ExtractDefaultCharacter(PetLifeState source) {
            return new CharacterLifeState {
                Mood = source.Mood,
                Energy = source.Energy,
                Affection = source.Affection,
                FirstMetDate = source.FirstMetDate,
                LastActiveDate = source.LastActiveDate,
                TodayDate = source.TodayDate,
                TodayCasualAffection = source.TodayCasualAffection
            };
        }

        void SyncDefaultCharacterToGlobal() {
            CharacterLifeState defSlot;
            if (!characterStates.TryGetValue(DefaultCharacterId, out defSlot) || defSlot == null) return;
            state.Mood = defSlot.Mood;
            state.Energy = defSlot.Energy;
            state.Affection = defSlot.Affection;
            state.FirstMetDate = defSlot.FirstMetDate;
            state.LastActiveDate = defSlot.LastActiveDate;
            state.TodayDate = defSlot.TodayDate;
            state.TodayCasualAffection = defSlot.TodayCasualAffection;
        }

        static bool IsDefaultCharacter(string id) {
            return String.Equals(id, DefaultCharacterId, StringComparison.Ordinal);
        }

        static string RequireCharacterId(string id) {
            if (String.IsNullOrEmpty(id) || !CharacterIdRegex.IsMatch(id) || ReservedWindowsNames.Contains(id)) {
                throw new ArgumentException("无效的角色标识：" + (id ?? ""), "id");
            }
            return id;
        }

        string CharacterStatePath(string id) {
            string validId = RequireCharacterId(id);
            if (store == null) return null;
            if (IsDefaultCharacter(validId)) {
                return Path.Combine(store.DataDirectory, "pet-state.json");
            }
            string charsRoot = Path.GetFullPath(Path.Combine(store.DataDirectory, "Characters"));
            string full = Path.GetFullPath(Path.Combine(charsRoot, validId, "pet-state.json"));
            string prefix = charsRoot.EndsWith(Path.DirectorySeparatorChar.ToString(), StringComparison.Ordinal)
                ? charsRoot
                : charsRoot + Path.DirectorySeparatorChar;
            if (!full.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) {
                throw new ArgumentException("非法的角色存储路径：" + validId, "id");
            }
            return full;
        }

        CharacterLifeState GetCharacterState(string id, bool refreshFromDisk) {
            CharacterLifeState existing;
            if (!refreshFromDisk && characterStates.TryGetValue(id, out existing) && existing != null) {
                return existing;
            }
            if (IsDefaultCharacter(id)) {
                if (store != null && !dirty && !dirtyCharacters.Contains(DefaultCharacterId)) {
                    string path = Path.Combine(store.DataDirectory, "pet-state.json");
                    if (File.Exists(path)) {
                        var reloaded = ExtractDefaultCharacter(LoadState());
                        characterStates[DefaultCharacterId] = reloaded;
                        return reloaded;
                    }
                }
                if (characterStates.TryGetValue(DefaultCharacterId, out existing) && existing != null) return existing;
                var created = ExtractDefaultCharacter(state);
                characterStates[DefaultCharacterId] = created;
                return created;
            }

            if (store != null && !dirtyCharacters.Contains(id)) {
                var loaded = LoadCharacterFromDisk(id);
                characterStates[id] = loaded;
                return loaded;
            }
            if (characterStates.TryGetValue(id, out existing) && existing != null) return existing;
            var fresh = new CharacterLifeState();
            characterStates[id] = fresh;
            return fresh;
        }

        // 只读预览角色状态，用于后台聊天注入，避免无写入需求时创建空角色目录。
        CharacterLifeState PeekCharacterState(string id) {
            CharacterLifeState source;
            if (String.Equals(id, activeCharacterId, StringComparison.Ordinal)) {
                source = activeState;
            } else if (!characterStates.TryGetValue(id, out source) || source == null) {
                source = (store != null && !IsDefaultCharacter(id))
                    ? LoadCharacterFromDisk(id)
                    : new CharacterLifeState();
            }
            var copy = new CharacterLifeState {
                Mood = source.Mood,
                Energy = source.Energy,
                Affection = source.Affection,
                FirstMetDate = source.FirstMetDate,
                LastActiveDate = source.LastActiveDate,
                TodayDate = source.TodayDate,
                TodayCasualAffection = source.TodayCasualAffection
            };
            NormalizeCharacterFields(copy, DateTime.Now);
            return copy;
        }

        CharacterLifeState LoadCharacterFromDisk(string id) {
            string path = CharacterStatePath(id);
            if (String.IsNullOrEmpty(path) || !File.Exists(path)) return new CharacterLifeState();
            try {
                var loaded = store.Json.Deserialize<CharacterLifeState>(File.ReadAllText(path));
                return loaded != null ? loaded : new CharacterLifeState();
            } catch (Exception) {
                return new CharacterLifeState();
            }
        }

        void MarkCharacterDirty(string id) {
            dirtyCharacters.Add(id);
            if (IsDefaultCharacter(id)) dirty = true;
        }

        void SaveCharacter(string id, CharacterLifeState slot) {
            if (IsDefaultCharacter(id)) {
                characterStates[DefaultCharacterId] = slot;
                SaveNow();
                return;
            }
            characterStates[id] = slot;
            if (store == null) {
                dirtyCharacters.Remove(id);
                return;
            }
            string path = CharacterStatePath(id);
            dirtyCharacters.Add(id);
            try {
                string dir = Path.GetDirectoryName(path);
                if (!String.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
                store.Save(Path.Combine("Characters", id, "pet-state"), slot);
                dirtyCharacters.Remove(id);
            } catch (IOException) {
            } catch (UnauthorizedAccessException) {
            }
        }

        void FlushAll() {
            if (dirty || dirtyCharacters.Contains(DefaultCharacterId)) {
                SaveNow();
            }
            if (dirtyCharacters.Count == 0) return;
            var pending = new List<string>(dirtyCharacters);
            for (int i = 0; i < pending.Count; i++) {
                string id = pending[i];
                if (IsDefaultCharacter(id)) continue;
                CharacterLifeState slot;
                if (characterStates.TryGetValue(id, out slot) && slot != null) {
                    SaveCharacter(id, slot);
                } else {
                    dirtyCharacters.Remove(id);
                }
            }
        }

        static bool NormalizeCharacterFields(CharacterLifeState slot, DateTime now) {
            bool changed = false;
            string today = now.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

            int clampedMood = Clamp(slot.Mood, 0, 100);
            int clampedEnergy = Clamp(slot.Energy, 0, 100);
            if (slot.Mood != clampedMood) { slot.Mood = clampedMood; changed = true; }
            if (slot.Energy != clampedEnergy) { slot.Energy = clampedEnergy; changed = true; }
            if (slot.Affection < 0) { slot.Affection = 0; changed = true; }
            if (slot.TodayCasualAffection < 0) { slot.TodayCasualAffection = 0; changed = true; }

            DateTime parsedFirst;
            if (!TryParseIsoDate(slot.FirstMetDate, out parsedFirst)) {
                slot.FirstMetDate = today;
                changed = true;
            }

            if (slot.TodayDate != today) {
                slot.TodayDate = today;
                slot.TodayCasualAffection = 0;
                changed = true;
            }

            if (slot.LastActiveDate != today) {
                bool hadPreviousDay = !String.IsNullOrWhiteSpace(slot.LastActiveDate);
                slot.LastActiveDate = today;
                if (hadPreviousDay) {
                    // 跨天或离线归来只回气不扣分。
                    if (slot.Energy < 82) slot.Energy = 82;
                    if (slot.Mood < 68) slot.Mood = 68;
                }
                changed = true;
            }

            return changed;
        }

        static int ComputeBondLevel(int affection) {
            if (affection >= BondThresholds[3]) return 4;
            if (affection >= BondThresholds[2]) return 3;
            if (affection >= BondThresholds[1]) return 2;
            return 1;
        }

        static string BondTitleOf(int affection) {
            return BondTitles[ComputeBondLevel(affection) - 1];
        }

        static string MoodWordOf(int mood) {
            if (mood >= 82) return "明朗愉快";
            if (mood >= 62) return "轻松平和";
            if (mood >= 40) return "有点安静";
            return "略显倦意";
        }

        static string EnergyWordOf(int energy) {
            if (energy >= 78) return "精力充沛";
            if (energy >= 50) return "状态平稳";
            if (energy >= 28) return "微微犯困";
            return "想眯一会";
        }

        static void ApplyMoodTo(CharacterLifeState slot, int delta) {
            slot.Mood = Clamp(slot.Mood + delta, 0, 100);
        }

        static void ApplyEnergyTo(CharacterLifeState slot, int delta, int floor = 0) {
            int next = slot.Energy + delta;
            if (delta < 0 && next < floor) next = Math.Min(slot.Energy, floor);
            slot.Energy = Clamp(next, 0, 100);
        }

        static void ApplyCasualAffectionTo(CharacterLifeState slot, int delta) {
            if (delta <= 0) return;
            int remain = DailyCasualAffectionCap - slot.TodayCasualAffection;
            if (remain <= 0) return;
            int actual = Math.Min(delta, remain);
            slot.Affection += actual;
            slot.TodayCasualAffection += actual;
        }

        static string CooldownKey(string id, string kind) {
            return id + "\n" + kind;
        }

        // 非内置角色不暴露原装及四套内置服装名，避免第三方人设串味。
        static string OutfitLabelFor(string id, string outfit) {
            string trimmed = outfit == null ? "" : outfit.Trim();
            if (IsDefaultCharacter(id)) {
                if (trimmed.Length == 0 || String.Equals(trimmed, "original", StringComparison.OrdinalIgnoreCase)) return "原装";
                if (String.Equals(trimmed, "white", StringComparison.OrdinalIgnoreCase)) return "白花礼裙";
                if (String.Equals(trimmed, "navy", StringComparison.OrdinalIgnoreCase)) return "海军蓝学院装";
                if (String.Equals(trimmed, "star", StringComparison.OrdinalIgnoreCase)) return "星夜紫短斗篷";
                if (trimmed.StartsWith("skin:", StringComparison.OrdinalIgnoreCase) ||
                    trimmed.StartsWith("role:", StringComparison.OrdinalIgnoreCase)) return "自定义装扮";
                return trimmed;
            }
            if (trimmed.Length == 0 ||
                trimmed == "原装" ||
                String.Equals(trimmed, "default", StringComparison.OrdinalIgnoreCase) ||
                String.Equals(trimmed, "original", StringComparison.OrdinalIgnoreCase) ||
                String.Equals(trimmed, "white", StringComparison.OrdinalIgnoreCase) ||
                String.Equals(trimmed, "navy", StringComparison.OrdinalIgnoreCase) ||
                String.Equals(trimmed, "star", StringComparison.OrdinalIgnoreCase) ||
                trimmed.StartsWith("skin:", StringComparison.OrdinalIgnoreCase) ||
                trimmed.StartsWith("role:", StringComparison.OrdinalIgnoreCase)) {
                return "当前装扮";
            }
            return trimmed;
        }

        static string BuildBondUpLineFor(string id, int level) {
            if (IsDefaultCharacter(id)) return BuildBondUpLine(level);
            if (level < 2 || level > BondTitles.Length) return null;
            return "关系提升至 Lv." + level + "「" + BondTitles[level - 1] + "」。";
        }

        string PickInteractionLineFor(string id, string kind, int bond, Random r) {
            if (IsDefaultCharacter(id)) return PickInteractionLine(kind, bond, r);
            switch (kind) {
                case "连续摸头": return "互动完成，心情与亲密度提升了。";
                case "拨呆毛": return "轻触互动完成，亲密度小幅提升了。";
                case "戳脸": return "互动回应：心情与亲密度提升了。";
                case "投喂": return "已投喂点心，精力与心情恢复了。";
                case "专属道具": return "道具互动完成，心情与亲密度提升了。";
                case "拖动": return "已移动到新位置。";
                default: return null;
            }
        }

        static string NeutralInvitationLine(int bond, Random r) {
            string[] lines = bond >= 3
                ? new[] {
                    "已陪伴一段时间，需要时可稍作休息。",
                    "当前状态平稳，有需要时可以直接对话。",
                    "工作辛苦了，记得适时活动一下。"
                }
                : new[] {
                    "当前状态平稳，需要休息时可以停下来歇一会儿。",
                    "仍在桌面陪伴中，随时可以开始对话。"
                };
            return lines[r.Next(lines.Length)];
        }
    }
}
