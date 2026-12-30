// 管理第四五阶段桌面生活节律、四套共享轻养成状态、好感四级解锁与离线不扣持久化。
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;

namespace Xiaosiyou {
    public class PetLifeState {
        public int Mood { get; set; }
        public int Energy { get; set; }
        public int Affection { get; set; }
        public string FirstMetDate { get; set; }
        public string LastActiveDate { get; set; }
        public int TotalFocusMinutes { get; set; }
        public List<int> Milestones { get; set; }
        public string ActivityMode { get; set; }
        public bool GravityEnabled { get; set; }
        public bool LinkEnabled { get; set; }
        public bool FocusSynced { get; set; }
        public int FocusRewardCarryMinutes { get; set; }
        public string TodayDate { get; set; }
        public int TodayCasualAffection { get; set; }

        public PetLifeState() {
            Mood = 78;
            Energy = 85;
            Affection = 0;
            ActivityMode = "auto";
            GravityEnabled = true;
            LinkEnabled = true;
            Milestones = new List<int>();
        }
    }

    sealed class PetLife {
        internal sealed class MilestoneInfo {
            public readonly int Minutes;
            public readonly string Title;
            public readonly string ShortLabel;
            public MilestoneInfo(int minutes, string title, string shortLabel) {
                Minutes = minutes;
                Title = title;
                ShortLabel = shortLabel;
            }
        }

        internal static readonly MilestoneInfo[] FocusMilestones = {
            new MilestoneInfo(25, "初次同行", "25分钟"),
            new MilestoneInfo(120, "稳步成习", "2小时"),
            new MilestoneInfo(300, "沉心静气", "5小时"),
            new MilestoneInfo(600, "书案常伴", "10小时"),
            new MilestoneInfo(1500, "久伴成契", "25小时"),
            new MilestoneInfo(3000, "长风同行", "50小时")
        };

        internal static readonly int[] BondThresholds = { 0, 30, 90, 200 };
        internal static readonly string[] BondTitles = { "初识", "熟悉", "亲近", "默契" };
        internal static readonly string[] BondUnlocks = {
            "全部基础互动开放，日常轻声陪伴",
            "解锁熟悉阶台词、鞠躬彩蛋与点心/道具连贯表演",
            "解锁亲近台词、投喂/道具后主动靠近邀请与活力连招",
            "解锁默契专属台词、全表演组合与贴心主动邀约"
        };

        const int DailyCasualAffectionCap = 24;
        const uint IdleExploreThresholdMs = 90000;

        readonly LocalChat store;
        readonly PetLifeState state;
        readonly Random fallbackRandom = new Random();
        readonly Dictionary<string, DateTime> lastInteractAt = new Dictionary<string, DateTime>();

        DateTime lastUserInteractionUtc;
        DateTime lastPeekUtc = DateTime.MinValue;
        string lastFollowUpAction;
        int tickCount;
        bool dirty;
        bool closeHooked;

        public PetLife(LocalChat store) {
            this.store = store;
            state = LoadState();
            lastUserInteractionUtc = DateTime.UtcNow;
            NormalizeAndRollover(DateTime.Now, true);
        }

        public bool GravityEnabled { get { return state.GravityEnabled; } }
        public bool LinkEnabled { get { return state.LinkEnabled; } }
        public string ActivityMode { get { return state.ActivityMode; } }
        public int Mood { get { return state.Mood; } }
        public int Energy { get { return state.Energy; } }
        public int Affection { get { return state.Affection; } }
        public int TotalFocusMinutes { get { return state.TotalFocusMinutes; } }
        public string FirstMetDate { get { return state.FirstMetDate; } }

        public int BondLevel {
            get {
                int a = state.Affection;
                if (a >= BondThresholds[3]) return 4;
                if (a >= BondThresholds[2]) return 3;
                if (a >= BondThresholds[1]) return 2;
                return 1;
            }
        }

        public string BondTitle {
            get { return BondTitles[BondLevel - 1]; }
        }

        public int NextBondTarget {
            get {
                int lv = BondLevel;
                return lv >= 4 ? BondThresholds[3] : BondThresholds[lv];
            }
        }

        public int CurrentBondFloor {
            get { return BondThresholds[BondLevel - 1]; }
        }

        public int DaysMet {
            get {
                DateTime first;
                if (!TryParseIsoDate(state.FirstMetDate, out first)) return 1;
                int days = (int)(DateTime.Today - first.Date).TotalDays + 1;
                return days < 1 ? 1 : days;
            }
        }

        public bool HasMilestone(int minutes) {
            return state.Milestones != null && state.Milestones.Contains(minutes);
        }

        public string MoodWord {
            get {
                if (state.Mood >= 82) return "明朗愉快";
                if (state.Mood >= 62) return "轻松平和";
                if (state.Mood >= 40) return "有点安静";
                return "略显倦意";
            }
        }

        public string EnergyWord {
            get {
                if (state.Energy >= 78) return "精力充沛";
                if (state.Energy >= 50) return "状态平稳";
                if (state.Energy >= 28) return "微微犯困";
                return "想眯一会";
            }
        }

        public string CurrentRhythmDescription() {
            if (state.ActivityMode == "lively") return "手动 · 活泼探索";
            if (state.ActivityMode == "quiet") return "手动 · 安静收敛";
            if (CompanionCare.Night(DateTime.Now)) return "自动 · 夜间轻缓";
            if (CompanionCare.IdleMilliseconds() >= IdleExploreThresholdMs) return "自动 · 空闲整屏探索";
            return "自动 · 工作轻量收敛";
        }

        // 提供给聊天层的四项纯文字状态（服装、心情、精力、关系）；关闭联动时返回 null。
        public string ChatState(string outfit) {
            if (!state.LinkEnabled) return null;
            return String.Format("装扮：{0}；心情：{1}；精力：{2}；关系：{3}",
                OutfitLabel(outfit), MoodWord, EnergyWord, BondTitle);
        }

        public void SetActivityMode(string mode) {
            string normalized = NormalizeActivityMode(mode);
            if (state.ActivityMode == normalized) return;
            state.ActivityMode = normalized;
            SaveNow();
        }

        public void SetGravityEnabled(bool enabled) {
            if (state.GravityEnabled == enabled) return;
            state.GravityEnabled = enabled;
            SaveNow();
        }

        public void SetLinkEnabled(bool enabled) {
            if (state.LinkEnabled == enabled) return;
            state.LinkEnabled = enabled;
            SaveNow();
        }

        // 挂接右键菜单：陪伴卡片、活跃节律（自动/活泼/安静）、窗口重力、AI 状态联动。
        public void AddMenu(ContextMenu menu, Window owner) {
            if (menu == null) return;

            var cardItem = Theme.MenuEntry("陪伴卡片…", "sparkle");
            cardItem.Click += delegate { CompanionCard.Show(owner, this); };
            menu.Items.Add(cardItem);

            var rhythmMenu = Theme.MenuEntry("活跃节律");
            var autoItem = Theme.MenuEntry("自动（随昼夜与忙闲）");
            var livelyItem = Theme.MenuEntry("活泼（更爱走动探索）");
            var quietItem = Theme.MenuEntry("安静（收敛少打扰）");
            autoItem.IsCheckable = true;
            livelyItem.IsCheckable = true;
            quietItem.IsCheckable = true;
            autoItem.Click += delegate { SetActivityMode("auto"); };
            livelyItem.Click += delegate { SetActivityMode("lively"); };
            quietItem.Click += delegate { SetActivityMode("quiet"); };
            rhythmMenu.Items.Add(autoItem);
            rhythmMenu.Items.Add(livelyItem);
            rhythmMenu.Items.Add(quietItem);
            menu.Items.Add(rhythmMenu);

            var gravityItem = Theme.MenuEntry("窗口重力");
            gravityItem.IsCheckable = true;
            gravityItem.Click += delegate { SetGravityEnabled(!state.GravityEnabled); };
            menu.Items.Add(gravityItem);

            var linkItem = Theme.MenuEntry("AI 状态联动");
            linkItem.IsCheckable = true;
            linkItem.Click += delegate { SetLinkEnabled(!state.LinkEnabled); };
            menu.Items.Add(linkItem);

            Action syncChecks = delegate {
                autoItem.IsChecked = state.ActivityMode == "auto";
                livelyItem.IsChecked = state.ActivityMode == "lively";
                quietItem.IsChecked = state.ActivityMode == "quiet";
                gravityItem.IsChecked = state.GravityEnabled;
                linkItem.IsChecked = state.LinkEnabled;
            };
            syncChecks();
            menu.Opened += delegate { syncChecks(); };
            if (owner != null && !closeHooked) {
                closeHooked = true;
                owner.Closed += delegate { Flush(); };
            }
        }

        public void Flush() {
            if (dirty) SaveNow();
        }

        // 返回下一次自主待机动作前的间隔（毫秒）。
        public int IdleDelay(Random rng, bool resting) {
            Random r = rng ?? fallbackRandom;
            bool night = CompanionCare.Night(DateTime.Now);
            bool idle = CompanionCare.IdleMilliseconds() >= IdleExploreThresholdMs;

            int minMs;
            int maxMs;
            if (resting) {
                if (state.ActivityMode == "quiet") { minMs = 18000; maxMs = 28000; }
                else { minMs = 10000; maxMs = 18000; }
            } else if (state.ActivityMode == "quiet") {
                minMs = 42000; maxMs = 74000;
            } else if (state.ActivityMode == "lively") {
                minMs = 12000; maxMs = 23000;
            } else {
                if (night) { minMs = 34000; maxMs = 58000; }
                else if (idle) { minMs = 13000; maxMs = 24000; }
                else { minMs = 28000; maxMs = 48000; }
            }

            double factor = 1.0;
            if (state.Energy < 30) factor *= 1.35;
            else if (state.Energy >= 70 && state.Mood >= 75) factor *= 0.88;
            if (state.Mood < 40) factor *= 1.15;

            int low = Math.Max(8000, (int)Math.Round(minMs * factor));
            int high = Math.Max(low + 2000, Math.Min(90000, (int)Math.Round(maxMs * factor)));
            return r.Next(low, high + 1);
        }

        // 判断当前是否允许整屏跑动/上窗探索；手动活泼档仅受低精力限制，自动夜间与普通工作时收敛。
        public bool CanExplore(bool resting) {
            if (state.Energy < 22) return false;
            if (state.ActivityMode == "quiet") return false;
            if (state.ActivityMode == "lively") return true;
            if (resting) return true;
            if (CompanionCare.Night(DateTime.Now)) return false;
            return CompanionCare.IdleMilliseconds() >= IdleExploreThresholdMs;
        }

        // 根据昼夜、忙闲、精力心情与好感四级选择下一步安全动作（不含需特定支撑的动作）。
        public string ChooseAction(Random rng, string lastAction, bool resting) {
            Random r = rng ?? fallbackRandom;
            bool explore = CanExplore(resting);
            bool night = CompanionCare.Night(DateTime.Now);
            bool quiet = state.ActivityMode == "quiet";
            int bond = BondLevel;
            lastFollowUpAction = null;

            var names = new List<string>();
            var weights = new List<int>();

            // 触发「靠近探头」严格只根据用户与她的上次互动间隔，与全机键鼠空闲无关。
            int peekWeight = ComputePeekWeight(resting, quiet, bond);
            if (peekWeight > 0) AddChoice(names, weights, "靠近探头", peekWeight);

            if (state.Energy < 26) {
                AddChoice(names, weights, "睡觉", 34);
                AddChoice(names, weights, "打哈欠", 32);
                AddChoice(names, weights, "坐下", 22);
                AddChoice(names, weights, "微笑", 6);
            } else if (resting) {
                AddChoice(names, weights, "伸懒腰", 22);
                AddChoice(names, weights, "专属道具", 14 + bond * 3);
                AddChoice(names, weights, "吃糕点", 14 + bond * 2);
                AddChoice(names, weights, "微笑", 12);
                AddChoice(names, weights, "开心", 10 + bond * 3);
                AddChoice(names, weights, "坐下", 8);
                if (explore) {
                    AddChoice(names, weights, "慢走", 18);
                    AddChoice(names, weights, "jumping", 12 + bond * 2);
                    if (state.Energy >= 48) AddChoice(names, weights, "小跑", 10);
                }
                if (bond >= 2) {
                    AddChoice(names, weights, "鞠躬", 4 + bond * 2);
                    AddChoice(names, weights, "害羞", 4 + bond);
                }
            } else if (night && state.ActivityMode != "lively") {
                AddChoice(names, weights, "打哈欠", 34);
                AddChoice(names, weights, "睡觉", 30);
                AddChoice(names, weights, "坐下", 18);
                AddChoice(names, weights, "微笑", 8);
                AddChoice(names, weights, "吃糕点", 5);
                if (bond >= 3) {
                    AddChoice(names, weights, "害羞", 4);
                    AddChoice(names, weights, "挥手告别", 3);
                }
            } else if (explore) {
                AddChoice(names, weights, "慢走", 26);
                AddChoice(names, weights, "小跑", state.Energy >= 50 ? 16 : 4);
                AddChoice(names, weights, "jumping", state.Energy >= 45 ? 14 : 4);
                AddChoice(names, weights, "专属道具", 12 + bond * 2);
                AddChoice(names, weights, "吃糕点", 12 + bond * 2);
                AddChoice(names, weights, "开心", 10 + bond * 3);
                AddChoice(names, weights, "微笑", 10);
                AddChoice(names, weights, "伸懒腰", 8);
                AddChoice(names, weights, "坐下", 8);
                if (bond >= 2) {
                    AddChoice(names, weights, "鞠躬", 5 + bond * 2);
                    AddChoice(names, weights, "害羞", 4 + bond * 2);
                }
                if (bond >= 3) AddChoice(names, weights, "挥手告别", 5 + bond);
            } else {
                // 普通工作收敛或安静模式：仅做原地轻动作，不跑不跳不挡视线。
                AddChoice(names, weights, "坐下", 24);
                AddChoice(names, weights, "微笑", 18);
                AddChoice(names, weights, "伸懒腰", 12);
                AddChoice(names, weights, "吃糕点", 10 + bond * 2);
                AddChoice(names, weights, "专属道具", 10 + bond * 2);
                AddChoice(names, weights, "打哈欠", state.Energy < 65 ? 9 : 4);
                if (bond >= 2) {
                    AddChoice(names, weights, "开心", 6 + bond * 2);
                    AddChoice(names, weights, "害羞", 4 + bond);
                }
                if (bond >= 3) AddChoice(names, weights, "鞠躬", 5 + bond);
            }

            AdjustWeightsByMood(names, weights);

            int total = 0;
            for (int i = 0; i < names.Count; i++) {
                if (names.Count > 1 && names[i] == lastAction) continue;
                total += weights[i];
            }
            if (total <= 0) return "微笑";

            int roll = r.Next(total);
            for (int i = 0; i < names.Count; i++) {
                if (names.Count > 1 && names[i] == lastAction) continue;
                roll -= weights[i];
                if (roll < 0) {
                    if (names[i] == "靠近探头") lastPeekUtc = DateTime.UtcNow;
                    return names[i];
                }
            }
            return "微笑";
        }

        // 动作刚结束时判定好感等级解锁的额外连贯表演或主动邀请；通过单步防循环守卫避免循环触发。
        public string FollowUp(string completedAction, Random rng, bool resting) {
            if (String.IsNullOrEmpty(completedAction)) return null;
            string key = completedAction.Trim();
            if (key == lastFollowUpAction) {
                lastFollowUpAction = null;
                return null;
            }

            int bond = BondLevel;
            if (bond < 2 || state.ActivityMode == "quiet" || state.Energy < 30) return null;
            bool night = CompanionCare.Night(DateTime.Now);
            if (night && !resting && state.ActivityMode != "lively") return null;

            Random r = rng ?? fallbackRandom;
            bool explore = CanExplore(resting);
            bool canPeekInvite = (DateTime.UtcNow - lastPeekUtc).TotalMinutes >= 3.0 && state.Mood >= 45;
            string next = null;

            if (key == "吃糕点" || key == "投喂") {
                if (bond >= 4 && r.Next(100) < 72) {
                    next = canPeekInvite && r.Next(100) < 48 ? "靠近探头" : (r.Next(2) == 0 ? "害羞" : "鞠躬");
                } else if (bond >= 3 && r.Next(100) < 62) {
                    next = canPeekInvite && r.Next(100) < 40 ? "靠近探头" : (r.Next(2) == 0 ? "害羞" : "开心");
                } else if (r.Next(100) < 52) {
                    next = r.Next(2) == 0 ? "微笑" : "开心";
                }
            } else if (key == "专属道具") {
                if (bond >= 4 && r.Next(100) < 72) {
                    next = canPeekInvite && r.Next(100) < 48 ? "靠近探头" : (r.Next(2) == 0 ? "鞠躬" : "害羞");
                } else if (bond >= 3 && r.Next(100) < 60) {
                    next = canPeekInvite && r.Next(100) < 38 ? "靠近探头" : (r.Next(2) == 0 ? "鞠躬" : "害羞");
                } else if (r.Next(100) < 48) {
                    next = r.Next(2) == 0 ? "鞠躬" : "微笑";
                }
            } else if (key == "伸懒腰" && bond >= 3 && r.Next(100) < 48) {
                next = explore ? "jumping" : "微笑";
            } else if (key == "靠近探头" && bond >= 3 && r.Next(100) < 58) {
                next = r.Next(2) == 0 ? "害羞" : "挥手告别";
            } else if (key == "小跑" && bond >= 4 && explore && r.Next(100) < 50) {
                next = "jumping";
            } else if (key == "jumping" && bond >= 4 && r.Next(100) < 52) {
                next = r.Next(2) == 0 ? "开心" : "挥手告别";
            } else if (key == "鞠躬" && bond >= 4 && r.Next(100) < 55) {
                next = "微笑";
            }

            if (next != null) {
                lastFollowUpAction = next;
                if (next == "靠近探头") lastPeekUtc = DateTime.UtcNow;
            } else {
                lastFollowUpAction = null;
            }
            return next;
        }

        // 记录一次用户互动并返回对应台词；短窗内重复调用只计一次，避免单次互动重复记账。
        public string Interact(string actionName) {
            string kind = NormalizeInteraction(actionName);
            if (kind == null) return null;

            DateTime nowUtc = DateTime.UtcNow;
            DateTime nowLocal = DateTime.Now;
            NormalizeAndRollover(nowLocal, false);
            lastUserInteractionUtc = nowUtc;
            lastFollowUpAction = null;

            int cooldownSec = kind == "聊天" ? 15 : 4;
            DateTime prevUtc;
            if (lastInteractAt.TryGetValue(kind, out prevUtc) && (nowUtc - prevUtc).TotalSeconds < cooldownSec) {
                return null;
            }
            lastInteractAt[kind] = nowUtc;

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

            int beforeLevel = BondLevel;
            ApplyMood(moodDelta);
            ApplyEnergy(energyDelta);
            ApplyCasualAffection(affectionDelta);
            SaveNow();

            int afterLevel = BondLevel;
            string levelNotice = afterLevel > beforeLevel ? BuildBondUpLine(afterLevel) : null;

            // 聊天期间不打断对话弹日常气泡，仅在亲密升级时轻声提示。
            if (kind == "聊天") return levelNotice;

            string line = PickInteractionLine(kind, afterLevel, fallbackRandom);
            if (String.IsNullOrEmpty(levelNotice)) return line;
            return String.IsNullOrEmpty(line) ? levelNotice : line + " " + levelNotice;
        }

        // 每分钟由主定时驱动：更新在线精力与心情，跨日只温和恢复、绝不离线扣分。
        public void Tick(string actionName, bool resting) {
            NormalizeAndRollover(DateTime.Now, false);
            tickCount++;

            int prevMood = state.Mood;
            int prevEnergy = state.Energy;

            if (actionName == "睡觉") {
                ApplyEnergy(4);
                if (state.Mood < 75) ApplyMood(1);
            } else if (resting) {
                ApplyEnergy(3);
                if (state.Mood < 82) ApplyMood(1);
            } else if (actionName == "坐下") {
                ApplyEnergy(2);
            } else if (actionName == "小跑" || actionName == "jumping") {
                ApplyEnergy(-2, 18);
                if (state.Mood < 84) ApplyMood(1);
            } else if (actionName == "慢走") {
                ApplyEnergy(-1, 20);
            } else {
                bool night = CompanionCare.Night(DateTime.Now);
                if (tickCount % (night ? 2 : 3) == 0) {
                    ApplyEnergy(-1, night ? 20 : 25);
                }
                if (tickCount % 6 == 0 && state.Mood > 72) {
                    ApplyMood(-1);
                }
            }

            if (state.Mood != prevMood || state.Energy != prevEnergy) {
                dirty = true;
            }
            if (dirty) {
                SaveNow();
            }
        }

        // 专注真正完成时由 FocusController 回调；每累计 5 分钟加 1 好感（余数跨轮重启保留，独立于历史导入），并判定专注里程碑。
        public string OnFocusCompleted(int minutes) {
            if (minutes <= 0) return null;
            DateTime now = DateTime.Now;
            NormalizeAndRollover(now, false);
            lastUserInteractionUtc = DateTime.UtcNow;

            int beforeLevel = BondLevel;
            state.TotalFocusMinutes += minutes;
            state.FocusRewardCarryMinutes += minutes;

            int affectionGain = state.FocusRewardCarryMinutes / 5;
            state.FocusRewardCarryMinutes = state.FocusRewardCarryMinutes % 5;
            int moodGain = Math.Min(16, affectionGain * 2 + (minutes >= 15 ? 2 : 0));
            int energyCost = Math.Min(12, minutes / 6);

            state.Affection += affectionGain;
            ApplyMood(moodGain);
            ApplyEnergy(-energyCost, 25);

            var unlocked = new List<string>();
            if (state.Milestones == null) state.Milestones = new List<int>();
            for (int i = 0; i < FocusMilestones.Length; i++) {
                var m = FocusMilestones[i];
                if (state.TotalFocusMinutes >= m.Minutes && !state.Milestones.Contains(m.Minutes)) {
                    state.Milestones.Add(m.Minutes);
                    state.Affection += 5;
                    ApplyMood(6);
                    unlocked.Add(m.ShortLabel + "「" + m.Title + "」");
                }
            }

            SaveNow();

            int afterLevel = BondLevel;
            var parts = new List<string>();
            if (unlocked.Count > 0) {
                parts.Add("达成专注里程碑 " + String.Join("、", unlocked.ToArray()) + "！");
            }
            if (afterLevel > beforeLevel) {
                parts.Add(BuildBondUpLine(afterLevel));
            }
            return parts.Count > 0 ? String.Join(" ", parts.ToArray()) : null;
        }

        // 供主动靠近探头或里程碑后的可选邀请台词。
        public string InvitationLine(Random rng) {
            Random r = rng ?? fallbackRandom;
            string[] lines;
            switch (BondLevel) {
                case 4:
                    lines = new[] {
                        "悄悄凑过来看看你，累的话随时叫我歇一会儿。",
                        "好一会儿没搭话啦，要不要一起伸个懒腰？",
                        "我一直在旁边陪着你哦，有小事也可以丢给我。"
                    };
                    break;
                case 3:
                    lines = new[] {
                        "凑近瞅一眼，今天进展顺利吗？",
                        "忙完这一小段，记得喝口水呀。",
                        "要不要点我聊两句，或者看我表演个小动作？"
                    };
                    break;
                default:
                    lines = new[] {
                        "悄悄探个头，我还在桌上陪你呢。",
                        "工作辛苦啦，需要休息时随时告诉我。"
                    };
                    break;
            }
            return lines[r.Next(lines.Length)];
        }

        int ComputePeekWeight(bool resting, bool quiet, int bond) {
            if (quiet || state.Energy < 32 || state.Mood < 40) return 0;
            double sinceInteractMin = (DateTime.UtcNow - lastUserInteractionUtc).TotalMinutes;
            double sincePeekMin = (DateTime.UtcNow - lastPeekUtc).TotalMinutes;
            if (sincePeekMin < 5.0) return 0;

            if (bond >= 4 && sinceInteractMin >= 4.0) return resting ? 24 : 18;
            if (bond >= 3 && sinceInteractMin >= 7.0) return resting ? 18 : 13;
            if (bond >= 2 && sinceInteractMin >= 11.0) return resting ? 12 : 8;
            if (resting && sinceInteractMin >= 15.0) return 5;
            return 0;
        }

        void AdjustWeightsByMood(List<string> names, List<int> weights) {
            for (int i = 0; i < names.Count; i++) {
                string n = names[i];
                if (state.Mood < 45) {
                    if (n == "开心" || n == "jumping" || n == "小跑") weights[i] = Math.Max(1, weights[i] / 2);
                    else if (n == "坐下" || n == "打哈欠") weights[i] += 8;
                } else if (state.Mood >= 80) {
                    if (n == "开心" || n == "微笑") weights[i] += 6;
                }
            }
        }

        static void AddChoice(List<string> names, List<int> weights, string name, int weight) {
            if (weight <= 0) return;
            names.Add(name);
            weights.Add(weight);
        }

        static string NormalizeActivityMode(string mode) {
            if (String.Equals(mode, "lively", StringComparison.OrdinalIgnoreCase) || mode == "活泼") return "lively";
            if (String.Equals(mode, "quiet", StringComparison.OrdinalIgnoreCase) || mode == "安静") return "quiet";
            return "auto";
        }

        static string NormalizeInteraction(string actionName) {
            if (String.IsNullOrWhiteSpace(actionName)) return null;
            string key = actionName.Trim();
            switch (key) {
                case "连续摸头":
                case "摸头":
                    return "连续摸头";
                case "拨呆毛":
                case "戳呆毛":
                case "呆毛":
                    return "拨呆毛";
                case "戳脸":
                    return "戳脸";
                case "投喂":
                case "吃糕点":
                    return "投喂";
                case "专属道具":
                case "玩道具":
                    return "专属道具";
                case "拖动":
                    return "拖动";
                case "聊天":
                    return "聊天";
                default:
                    return null;
            }
        }

        static string OutfitLabel(string outfit) {
            switch (outfit) {
                case "white": return "白花礼裙";
                case "navy": return "海军蓝学院装";
                case "star": return "星夜紫短斗篷";
                default: return "原装";
            }
        }

        static string BuildBondUpLine(int level) {
            if (level == 2) return "我们更熟悉啦，解锁了新的小互动和台词～";
            if (level == 3) return "和你的关系变得更亲近了，以后我也会悄悄凑近看看你。";
            if (level == 4) return "已经很有默契啦，随时都在桌角陪着你！";
            return null;
        }

        string PickInteractionLine(string kind, int bond, Random r) {
            string[] lines;
            switch (kind) {
                case "连续摸头":
                    if (bond >= 4) lines = new[] { "嘿嘿，被你摸头总是特别安心。", "手暖暖的，再多顺两下也没关系哦～", "默契满分！今天也会元气满满陪你。" };
                    else if (bond >= 3) lines = new[] { "嗯……有点开心，尾巴都要翘起来啦。", "被你这样摸着，一下子就不困了～", "嘿嘿，今天也想多陪陪你。" };
                    else if (bond >= 2) lines = new[] { "嘿嘿，再摸一下也可以～", "心情一下子变好了！" };
                    else lines = new[] { "嗯……有点不好意思。", "谢谢你的顺毛呀。" };
                    break;
                case "拨呆毛":
                    if (bond >= 3) lines = new[] { "又拨我呆毛！算啦，看在你平时对我不错的份上～", "弹回去啦！你是不是觉得它很好玩呀？" };
                    else lines = new[] { "喂，别老按我头顶的呆毛啦……反正一松手还是会弹回去的。", "再戳呆毛的话，我真要鼓脸了哦。" };
                    break;
                case "戳脸":
                    if (bond >= 4) lines = new[] { "软软的对吧？不许趁我发呆偷戳第二次哦～", "嘿嘿，被你戳到笑场啦。" };
                    else if (bond >= 2) lines = new[] { "唔，脸颊要被你戳扁啦～", "怎么突然戳我呀，找我有事吗？" };
                    else lines = new[] { "哇，突然戳脸会害羞的！", "唔……请轻一点呀。" };
                    break;
                case "投喂":
                    if (bond >= 4) lines = new[] { "哇，正好是我最喜欢的那一口，精力全回来啦！", "啊呜——和你一起分享点心最开心了。" };
                    else if (bond >= 2) lines = new[] { "啊呜！甜甜的，瞬间恢复元气～", "谢谢投喂，感觉又可以陪你忙很久啦！" };
                    else lines = new[] { "啊呜，吃一口！味道真不错。", "谢谢你的小点心～" };
                    break;
                case "专属道具":
                    if (bond >= 3) lines = new[] { "看好了哦，这套拿手小表演只给你看！", "陪你换换心情，接着加油吧～" };
                    else lines = new[] { "给你看我的小道具！", "玩一下道具放松放松～" };
                    break;
                case "拖动":
                    if (bond >= 3) lines = new[] { "换到这边视野更好，正好看着你～", "安全着陆！新位置也很舒服。" };
                    else lines = new[] { "换个新地方坐着啦！", "哇，飞起来啦！" };
                    break;
                default:
                    return null;
            }
            return lines[r.Next(lines.Length)];
        }

        void ApplyMood(int delta) {
            state.Mood = Clamp(state.Mood + delta, 0, 100);
        }

        void ApplyEnergy(int delta, int floor = 0) {
            int next = state.Energy + delta;
            if (delta < 0 && next < floor) next = Math.Min(state.Energy, floor);
            state.Energy = Clamp(next, 0, 100);
        }

        void ApplyCasualAffection(int delta) {
            if (delta <= 0) return;
            int remain = DailyCasualAffectionCap - state.TodayCasualAffection;
            if (remain <= 0) return;
            int actual = Math.Min(delta, remain);
            state.Affection += actual;
            state.TodayCasualAffection += actual;
        }

        static int Clamp(int value, int min, int max) {
            if (value < min) return min;
            if (value > max) return max;
            return value;
        }

        static bool TryParseIsoDate(string text, out DateTime parsed) {
            if (String.IsNullOrWhiteSpace(text)) {
                parsed = DateTime.MinValue;
                return false;
            }
            if (DateTime.TryParseExact(text.Trim(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out parsed)) {
                return true;
            }
            return DateTime.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.None, out parsed)
                || DateTime.TryParse(text, out parsed);
        }

        // 启动与跨日规整：离线天数不扣任何数值，只刷新自然日与柔和恢复精力；首次静默同步已有专注日志。
        void NormalizeAndRollover(DateTime now, bool onStartup) {
            bool changed = false;
            string today = now.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

            int clampedMood = Clamp(state.Mood, 0, 100);
            int clampedEnergy = Clamp(state.Energy, 0, 100);
            if (state.Mood != clampedMood) { state.Mood = clampedMood; changed = true; }
            if (state.Energy != clampedEnergy) { state.Energy = clampedEnergy; changed = true; }
            if (state.Affection < 0) { state.Affection = 0; changed = true; }
            if (state.TotalFocusMinutes < 0) { state.TotalFocusMinutes = 0; changed = true; }
            if (state.FocusRewardCarryMinutes < 0) { state.FocusRewardCarryMinutes = 0; changed = true; }
            if (state.Milestones == null) { state.Milestones = new List<int>(); changed = true; }

            string normMode = NormalizeActivityMode(state.ActivityMode);
            if (state.ActivityMode != normMode) { state.ActivityMode = normMode; changed = true; }

            DateTime parsedFirst;
            if (!TryParseIsoDate(state.FirstMetDate, out parsedFirst)) {
                state.FirstMetDate = today;
                changed = true;
            }

            if (state.TodayDate != today) {
                state.TodayDate = today;
                state.TodayCasualAffection = 0;
                changed = true;
            }

            if (state.LastActiveDate != today) {
                bool hadPreviousDay = !String.IsNullOrWhiteSpace(state.LastActiveDate);
                state.LastActiveDate = today;
                if (hadPreviousDay) {
                    // 跨天或离线归来只回气不扣分。
                    if (state.Energy < 82) state.Energy = 82;
                    if (state.Mood < 68) state.Mood = 68;
                }
                changed = true;
            }

            if (onStartup && !state.FocusSynced) {
                int loggedMinutes = FocusLog.TotalMinutes(store);
                if (loggedMinutes > state.TotalFocusMinutes) {
                    state.TotalFocusMinutes = loggedMinutes;
                }
                // 静默标记既有专注日志已跨过的里程碑，不追溯发放心情或好感奖励。
                for (int i = 0; i < FocusMilestones.Length; i++) {
                    int target = FocusMilestones[i].Minutes;
                    if (state.TotalFocusMinutes >= target && !state.Milestones.Contains(target)) {
                        state.Milestones.Add(target);
                    }
                }
                state.FocusSynced = true;
                changed = true;
            }

            if (changed) SaveNow();
        }

        PetLifeState LoadState() {
            if (store == null) return new PetLifeState();
            string path = Path.Combine(store.DataDirectory, "pet-state.json");
            if (!File.Exists(path)) return new PetLifeState();
            try {
                var loaded = store.Json.Deserialize<PetLifeState>(File.ReadAllText(path));
                return loaded != null ? loaded : new PetLifeState();
            } catch (Exception) {
                return new PetLifeState();
            }
        }

        void SaveNow() {
            if (store == null) {
                dirty = false;
                return;
            }
            dirty = true;
            try {
                store.Save("pet-state", state);
                dirty = false;
            } catch (IOException) {
            } catch (UnauthorizedAccessException) {
            }
        }
    }
}
