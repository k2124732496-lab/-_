// 从当前对话的旧消息提取简短上下文。只使用 Markdown 已有正文，不缓存附件和窗口内容。
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace Xiaosiyou {
    static class HistorySummary {
        public const int Recent = 24;
        static readonly Regex Decision = new Regex("决定|确定|选用|采用|改成|保留|不要|必须|需要|约定|最终|结论|已完成|下一步|待办|计划|方案");

        public static string Extract(IList<Line> history) {
            int end = history.Count - Recent;
            if (end <= 0) return "";
            // 保留开篇主题，优先选择近期约定，再用其余提问补足。输出按原始顺序排列。
            var selected = new SortedDictionary<int,string>();
            var unique = new HashSet<string>();
            for (int pass = 0; pass < 3 && selected.Count < 10; pass++) {
                for (int i = pass == 0 ? 0 : end-1; i >= 0 && selected.Count < 10; i--) {
                    var line = history[i];
                    if (selected.ContainsKey(i) || (pass == 2 && line.role != "user")) continue;
                    string text = line.content ?? "";
                    if (text.Length > 2000) text = text.Substring(0,2000);
                    var sentences = Regex.Split(text, @"[\r\n]+|(?<=[。！？])");
                    var sentence = sentences.FirstOrDefault(s => Decision.IsMatch(s));
                    if (sentence == null && pass == 1) continue;
                    if (sentence == null) sentence = sentences.FirstOrDefault(s => s.Trim().Length >= 4);
                    if (sentence == null) continue;
                    string part = Regex.Replace(sentence, @"\s+", " ").Trim();
                    if (part.Length > 100) part = part.Substring(0,99)+"…";
                    if (unique.Add(part)) selected[i] = (line.role=="user" ? "你：" : "小丝侑：")+part;
                }
            }
            return String.Join("\n",selected.Values);
        }
    }
}
