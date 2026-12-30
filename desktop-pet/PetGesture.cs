// 统一登记日常动作与表情的分类、缩略图帧、权重、聊天口令与 AI 隐藏标签解析。
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;

namespace Xiaosiyou {
    class PetGesture {
        public readonly string Name;
        readonly string reply;
        public string Title { get { return this == Prop ? CurrentProp.Title : Name; } }
        public string Reply { get { return this == Prop ? CurrentProp.Reply : reply; } }
        public readonly bool IsExpression;
        public readonly int PreviewFrame;
        public readonly int DayWeight, NightWeight;
        public readonly int[] Frames;
        public readonly int[] Delays;
        readonly string aliases;

        static readonly Dictionary<string, Motion> motions = LoadMotion();
        static readonly Regex TagRegex = new Regex(@"[\[【]\s*(?:动作|表情)\s*[:：]\s*([^\]】\r\n]+?)\s*[\]】]");
        static readonly Regex QuestionGuard = new Regex(@"为什么|怎么|什么|哪个|哪里|吗|呢|代码|解释|分析|意思|区别|原理");

        PetGesture(string name, string aliases, string reply, bool isExpression, int dayWeight, int nightWeight) {
            Name = name;
            this.aliases = aliases;
            this.reply = reply;
            IsExpression = isExpression;
            DayWeight = dayWeight;
            NightWeight = nightWeight;
            var motion = motions[name];
            PreviewFrame = motions.Values.Count(item => item.start < motion.start);
            Frames = motion.frames.Select(index => motion.start + index).ToArray();
            Delays = motion.delays;
        }

        static Dictionary<string, Motion> LoadMotion() {
            using (var reader = new StreamReader(Assembly.GetExecutingAssembly().GetManifestResourceStream("gesture-motion.json")))
                return new JavaScriptSerializer().Deserialize<Dictionary<string, Motion>>(reader.ReadToEnd());
        }

        public class Motion {
            public int start { get; set; }
            public int[] frames { get; set; }
            public int[] delays { get; set; }
        }

        // 共用一个图集位置，换装后只切换标题、口令、回应和对应的图集。
        class PropInfo {
            public string Title, Aliases, Reply;
            public PropInfo(string title, string aliases, string reply) {
                Title = title;
                Aliases = aliases;
                Reply = reply;
            }
        }
        static readonly Dictionary<string, PropInfo> Props = new Dictionary<string, PropInfo> {
            {"original", new PropInfo("抛橘子","抛橘子|接橘子|抛接橘子","接住啦！再抛一次！")},
            {"white", new PropInfo("送花","送花|递花|闻花香|闻花|捧花|闻闻花","这束花送给你，闻闻看香不香。")},
            {"navy", new PropInfo("递书","递书|送书|翻书|看书|读书|翻一页","这页很有意思，递给你一起看。")},
            {"star", new PropInfo("施法","施法|挥星杖|挥魔法棒|变魔法|画星星","星光魔法，送你一小片银河。")}
        };
        static PropInfo CurrentProp { get { return Props[Theme.CurrentOutfit ?? "original"]; } }
        public static readonly PetGesture Prop = new PetGesture("专属道具","专属道具|玩道具|展示道具|拿出道具","",false,12,9);

        public static readonly PetGesture Walk = new PetGesture(
            "慢走", "慢走|走|散步|走一走|走两步|走几步|遛弯", "我慢慢走几步。",
            false, 32, 18);

        // 以下内部状态、窗沿物理与精细互动动作不进入 All，避免污染菜单与随机待机。
        // 坐标系约定：单格 192x208，统一右向（左侧运行时镜像），脚底 y=198，抓边右手接触 x=168，垂腿坐臀 y=158，顶部悬挂手 y=14。
        public static readonly PetGesture Run = new PetGesture("小跑","","",false,0,0);
        public static readonly PetGesture Breath = new PetGesture("呼吸","","",false,0,0);
        public static readonly PetGesture Landing = new PetGesture("落地","","",false,0,0);
        public static readonly PetGesture Jump = new PetGesture("起跳","","",false,0,0);
        public static readonly PetGesture Thinking = new PetGesture("思考","","",false,0,0);
        public static readonly PetGesture Drag = new PetGesture("拖动","","",false,0,0);
        public static readonly PetGesture Gaze = new PetGesture("注视","","",false,0,0);
        public static readonly PetGesture EdgeGrab = new PetGesture("抓边","","",false,0,0);
        public static readonly PetGesture Climb = new PetGesture("攀爬","","",false,0,0);
        public static readonly PetGesture Vault = new PetGesture("翻上窗沿","","",false,0,0);
        public static readonly PetGesture DangleSit = new PetGesture("垂腿坐","","",false,0,0);
        public static readonly PetGesture TopHang = new PetGesture("顶部悬挂","","",false,0,0);
        public static readonly PetGesture Fall = new PetGesture("下落","","",false,0,0);
        public static readonly PetGesture ShakePanic = new PetGesture("甩动慌张","","",false,0,0);
        public static readonly PetGesture Dizzy = new PetGesture("晕眩","","",false,0,0);
        public static readonly PetGesture Headpat = new PetGesture("连续摸头","","",false,0,0);
        public static readonly PetGesture PokeCheek = new PetGesture("戳脸","","",false,0,0);
        public static readonly PetGesture FlickAhoge = new PetGesture("拨呆毛","","",false,0,0);
        public static readonly PetGesture Feed = new PetGesture("投喂","","",false,0,0);
        public static readonly PetGesture Peek = new PetGesture("靠近探头","","",false,0,0);

        // 供状态机批量登记帧间隔与按名取帧的内置动作总表（不含 All 中常规动作）。
        public static readonly PetGesture[] BuiltIn = {
            Run, Breath, Landing, Jump, Thinking, Drag, Gaze,
            EdgeGrab, Climb, Vault, DangleSit, TopHang, Fall, ShakePanic, Dizzy,
            Headpat, PokeCheek, FlickAhoge, Feed, Peek
        };

        public static readonly PetGesture[] All = {
            Walk, Prop,
            new PetGesture("伸懒腰","伸懒腰|伸个懒腰|伸展","舒展一下，一起放松肩膀吧。",false,7,4),
            new PetGesture("坐下","坐下|坐一会|坐着","坐下来陪你。",false,24,12),
            new PetGesture("睡觉","睡觉|睡一会|打盹","我眯一会儿。",false,3,26),
            new PetGesture("鞠躬", "鞠躬|鞠个躬|行礼|行个礼|弯腰敬礼", "向你行个礼。", false, 0, 0),
            new PetGesture("吃糕点", "吃糕点|吃块糕点|吃点心|吃蛋糕|吃块蛋糕|吃甜点|吃一口", "啊呜，吃一口！", false, 14, 8),
            new PetGesture("微笑", "微笑|笑一笑|笑一个|露个笑|笑一下|笑笑", "给你一个微笑。", true, 20, 14),
            new PetGesture("被吓一跳", "被吓一跳|吓一跳|受惊|吓一吓", "哇，吓我一跳！", true, 0, 0),
            new PetGesture("生气", "生气|气鼓鼓|鼓起脸|发脾气|哼一下", "哼！", true, 0, 0),
            new PetGesture("开心", "开心|欢呼|高兴|乐一个|蹦起来|耶", "好耶！", true, 12, 4),
            new PetGesture("挥手告别", "挥手告别|挥手|挥挥手|招手|告别|拜拜|再见", "回头见！", false, 0, 0),
            new PetGesture("害羞", "害羞|害羞一点|脸红|不好意思|羞羞", "嗯……有点不好意思。", true, 4, 4),
            new PetGesture("打哈欠", "打哈欠|打个哈欠|伸个懒腰打哈欠|哈欠|困了", "哈啊……有点困了。", true, 5, 40)
        };

        public static PetGesture Find(string name) {
            if (String.IsNullOrWhiteSpace(name)) return null;
            string key = name.Trim();
            var exact = All.FirstOrDefault(g => String.Equals(g.Name, key, StringComparison.Ordinal));
            if (exact != null) return exact;
            switch (key) {
                case "吓一跳": return All.FirstOrDefault(g => g.Name == "被吓一跳");
                case "挥手":
                case "告别":
                case "挥挥手": return All.FirstOrDefault(g => g.Name == "挥手告别");
                case "散步": return Walk;
                default: return null;
            }
        }

        // 同时检索常规动作与内置物理/互动动作，供状态机按动作名直接取用。
        public static PetGesture FindAny(string name) {
            var found = Find(name);
            if (found != null) return found;
            if (String.IsNullOrWhiteSpace(name)) return null;
            string key = name.Trim();
            return BuiltIn.FirstOrDefault(g => String.Equals(g.Name, key, StringComparison.Ordinal));
        }

        public static PetGesture Command(string text) {
            if (String.IsNullOrWhiteSpace(text)) return null;
            string trimmed = text.Trim();
            if (trimmed.Length > 18 || QuestionGuard.IsMatch(trimmed)) return null;
            return All.FirstOrDefault(g => Regex.IsMatch(trimmed,
                @"^(?:小丝侑[，,、 ]*)?(?:请你|请|你能不能|你能|你可以|给我|帮我|来个|来|做一个|做个)?\s*(?:" + g.aliases + (g == Prop ? "|" + CurrentProp.Aliases : "") +
                @")(?:一下|两步|几步|一会儿|一点|一个)?(?:的表情|动作|样子)?(?:给我看(?:看)?|看看)?[吧呀啊好嘛啦！!。~～\s]*$"));
        }

        public static PetGesture ExtractTag(string reply, out string cleanReply) {
            if (String.IsNullOrEmpty(reply)) {
                cleanReply = reply;
                return null;
            }
            PetGesture matched = null;
            string stripped = TagRegex.Replace(reply, delegate(Match m) {
                if (matched == null) matched = Find(m.Groups[1].Value);
                return "";
            });
            cleanReply = Regex.Replace(stripped, @"^\s*\r?\n+", "").Trim();
            return matched;
        }
    }
}
