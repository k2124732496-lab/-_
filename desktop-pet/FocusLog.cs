// 本地专注账本与按本地自然日、周一至周日汇总的统计卡片。
using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;

namespace Xiaosiyou {
    class FocusEntry {
        public string CompletedAt { get; set; }
        public int Minutes { get; set; }
        public string Goal { get; set; }
        public int Checks { get; set; }
        public int Focused { get; set; }
        public int? Rate { get; set; }
    }

    static class FocusLog {
        static List<FocusEntry> Read(LocalChat store) {
            string path = System.IO.Path.Combine(store.DataDirectory,"focus-log.json");
            return File.Exists(path) ? store.Json.Deserialize<List<FocusEntry>>(File.ReadAllText(path)) : new List<FocusEntry>();
        }

        public static void Record(LocalChat store, string goal, int minutes, int checks, int focused) {
            var rows = Read(store);
            rows.Add(new FocusEntry {
                CompletedAt = DateTimeOffset.Now.ToString("o"), Goal = goal, Minutes = minutes,
                Checks = checks, Focused = focused,
                Rate = checks == 0 ? (int?)null : (int)Math.Round(100.0*focused/checks)
            });
            store.Save("focus-log", rows);
        }

        public static int Streak(IEnumerable<DateTime> dates, DateTime today) {
            var days = new HashSet<DateTime>(dates);
            DateTime end = days.Contains(today) ? today : today.AddDays(-1);
            int count = 0;
            while (days.Contains(end.AddDays(-count))) count++;
            return count;
        }

        public static void Show(Window owner, LocalChat store) {
            try {
                var entries = Read(store);
                var days = entries.GroupBy(e => DateTimeOffset.Parse(e.CompletedAt).Date)
                    .ToDictionary(group => group.Key, group => group.Sum(e => e.Minutes));
                DateTime today = DateTime.Today;
                DateTime monday = today.AddDays(-((int)today.DayOfWeek+6)%7);
                int[] week = Enumerable.Range(0,7).Select(i => {
                    int minutes;
                    days.TryGetValue(monday.AddDays(i),out minutes);
                    return minutes;
                }).ToArray();
                var panel = new StackPanel();
                var dialog = Ui.Dialog(owner,"专注账本",440,panel);
                panel.Children.Add(new TextBlock {
                    Text = "今日 " + week[(today-monday).Days] + " 分钟     连续 " + Streak(days.Keys,today) + " 天",
                    FontSize = 20, FontWeight = FontWeights.SemiBold, Foreground = Theme.AccentInk
                });
                panel.Children.Add(Ui.MutedLabel("本周累计 " + week.Sum() + " 分钟 · 按完成日期统计"));
                var chart = new Canvas { Width = 336, Height = 148, Margin = new Thickness(0,12,0,8) };
                var line = new Polyline { Stroke = Theme.Accent, StrokeThickness = 2.5 };
                chart.Children.Add(line);
                for (int i = 0; i < 7; i++) {
                    double x = 24+48*i, y = 106-78.0*week[i]/Math.Max(1,week.Max());
                    line.Points.Add(new Point(x,y));
                    var dot = new Ellipse { Width = 8, Height = 8, Fill = Theme.Accent };
                    Canvas.SetLeft(dot,x-4); Canvas.SetTop(dot,y-4); chart.Children.Add(dot);
                    LabelAt(chart,week[i].ToString(),x,y-24);
                    LabelAt(chart,"周"+"一二三四五六日"[i],x,119);
                }
                panel.Children.Add(new Border { Background=Theme.Surface, CornerRadius=new CornerRadius(12), Child=chart });
                panel.Children.Add(Ui.Label("最近完成 · " + entries.Count + " 轮"));
                if (entries.Count == 0) panel.Children.Add(Ui.MutedLabel("完成第一轮专注后，记录会出现在这里。"));
                foreach (var e in entries.AsEnumerable().Reverse().Take(30)) {
                    panel.Children.Add(Ui.Label(e.CompletedAt.Substring(0,16).Replace('T',' ') + "   " +
                        (String.IsNullOrWhiteSpace(e.Goal) ? "自由专注" : e.Goal)));
                    panel.Children.Add(Ui.MutedLabel(e.Minutes+" 分钟   ·   "+(e.Rate.HasValue ?
                        "巡检 "+e.Checks+" 次   ·   专注率 "+e.Rate+"%" : "未巡检")));
                }
                dialog.ShowDialog();
            } catch (Exception error) { Ui.Alert(owner,"无法读取专注账本",error.Message); }
        }
        static void LabelAt(Canvas chart, string text, double x, double y) {
            var label = new TextBlock { Text=text, Width=48, TextAlignment=TextAlignment.Center, Foreground=Theme.Ink };
            Canvas.SetLeft(label,x-24); Canvas.SetTop(label,y);
            chart.Children.Add(label);
        }
    }
}
