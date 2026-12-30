// 本地专注账本与按本地自然日、周一至周日汇总的统计卡片。
using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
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

        // 汇总本地专注账本累计分钟数，供生活模块首次同步里程碑而不追溯奖励。
        public static int TotalMinutes(LocalChat store) {
            if (store == null) return 0;
            try {
                var rows = Read(store);
                if (rows == null || rows.Count == 0) return 0;
                int total = 0;
                foreach (var row in rows) {
                    if (row != null && row.Minutes > 0) total += row.Minutes;
                }
                return total;
            } catch (Exception) {
                return 0;
            }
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
                var dialog = Ui.Dialog(owner, "专注账本", 548, panel);

                panel.Children.Add(new TextBlock {
                    Text = "focus ledger · weekly rhythm",
                    FontFamily = Theme.KickerFont,
                    FontStyle = FontStyles.Italic,
                    FontSize = 11.5,
                    Foreground = Theme.AccentInk,
                    Margin = new Thickness(0, 0, 0, 2)
                });
                panel.Children.Add(new TextBlock {
                    Text = "专注时间与节奏记录",
                    FontFamily = Theme.SerifFont,
                    FontSize = 19,
                    FontWeight = FontWeights.SemiBold,
                    Foreground = Theme.Ink,
                    Margin = new Thickness(0, 0, 0, 12)
                });

                // 平衡指标栏：1 张主强调色焦点卡 + 3 张纯色细框次卡
                int todayIdx = (today - monday).Days;
                int todayMins = week[todayIdx];
                int streakDays = Streak(days.Keys, today);
                int weekTotal = week.Sum();
                var rated = entries.Where(e => e.Rate.HasValue).ToList();
                string avgRateText = rated.Count > 0 ? ((int)Math.Round(rated.Average(e => e.Rate.Value))) + "%" : "—";

                var metricGrid = new Grid { Margin = new Thickness(0, 0, 0, 14) };
                for (int c = 0; c < 4; c++) {
                    metricGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                }

                var heroTile = MetricTile("今日专注", todayMins.ToString(), "分钟", true);
                heroTile.Margin = new Thickness(0, 0, 8, 0);
                Grid.SetColumn(heroTile, 0);
                metricGrid.Children.Add(heroTile);

                var streakTile = MetricTile("连续打卡", streakDays.ToString(), "天", false);
                streakTile.Margin = new Thickness(0, 0, 8, 0);
                Grid.SetColumn(streakTile, 1);
                metricGrid.Children.Add(streakTile);

                var weekTile = MetricTile("本周累计", weekTotal.ToString(), "分钟", false);
                weekTile.Margin = new Thickness(0, 0, 8, 0);
                Grid.SetColumn(weekTile, 2);
                metricGrid.Children.Add(weekTile);

                var rateTile = MetricTile("平均专注率", avgRateText, "", false);
                Grid.SetColumn(rateTile, 3);
                metricGrid.Children.Add(rateTile);

                panel.Children.Add(metricGrid);

                // 本周柱状分布卡（圆角柱体 + 柔和水平导引线 + 当日高亮）
                var chartCard = new Border {
                    Background = Theme.Surface,
                    BorderBrush = Theme.Border,
                    BorderThickness = new Thickness(1),
                    CornerRadius = new CornerRadius(12),
                    Padding = new Thickness(16, 14, 16, 12),
                    Margin = new Thickness(0, 0, 0, 14)
                };
                var chartStack = new StackPanel();
                var chartHeader = new DockPanel { Margin = new Thickness(0, 0, 0, 10) };
                chartHeader.Children.Add(new TextBlock {
                    Text = "本周每日时长",
                    FontSize = 13,
                    FontWeight = FontWeights.SemiBold,
                    Foreground = Theme.Ink
                });
                var chartSub = new TextBlock {
                    Text = "周一至周日 · 按完成日汇总",
                    FontSize = 11.5,
                    Foreground = Theme.Muted,
                    HorizontalAlignment = HorizontalAlignment.Right
                };
                DockPanel.SetDock(chartSub, Dock.Right);
                chartHeader.Children.Add(chartSub);
                chartStack.Children.Add(chartHeader);

                var barGrid = new Grid { Height = 128 };
                // 水平导引线
                var guideGrid = new Grid { Margin = new Thickness(0, 18, 0, 24) };
                for (int g = 0; g < 3; g++) {
                    var guideLine = new Border {
                        Height = 1,
                        Background = Theme.Border,
                        Opacity = g == 2 ? 0.9 : 0.45,
                        VerticalAlignment = g == 0 ? VerticalAlignment.Top : (g == 1 ? VerticalAlignment.Center : VerticalAlignment.Bottom)
                    };
                    guideGrid.Children.Add(guideLine);
                }
                barGrid.Children.Add(guideGrid);

                var cols = new Grid();
                int maxVal = Math.Max(25, week.Max());
                string dayNames = "一二三四五六日";
                for (int i = 0; i < 7; i++) {
                    cols.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                    var colStack = new StackPanel { VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(4, 0, 4, 0) };
                    bool isToday = i == todayIdx;
                    double barHeight = week[i] > 0 ? Math.Max(10, 82.0 * week[i] / maxVal) : 4;

                    colStack.Children.Add(new TextBlock {
                        Text = week[i] > 0 ? week[i].ToString() : "0",
                        FontFamily = Theme.MonoFont,
                        FontSize = 11,
                        FontWeight = isToday ? FontWeights.SemiBold : FontWeights.Normal,
                        Foreground = isToday ? Theme.AccentInk : Theme.Muted,
                        HorizontalAlignment = HorizontalAlignment.Center,
                        Margin = new Thickness(0, 0, 0, 4),
                        Opacity = week[i] > 0 ? 1 : 0.55
                    });

                    var barScale = new ScaleTransform(1, 0);
                    var bar = new Border {
                        Width = 28,
                        Height = barHeight,
                        CornerRadius = new CornerRadius(6, 6, 2, 2),
                        Background = week[i] == 0 ? Theme.Border : (isToday ? Theme.Accent : Theme.AccentSoftBorder),
                        HorizontalAlignment = HorizontalAlignment.Center,
                        RenderTransformOrigin = new Point(0.5, 1),
                        RenderTransform = barScale
                    };
                    barScale.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(0, 1, new Duration(TimeSpan.FromMilliseconds(360))) {
                        BeginTime = TimeSpan.FromMilliseconds(60 + i * 42),
                        EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
                    });
                    colStack.Children.Add(bar);

                    colStack.Children.Add(new TextBlock {
                        Text = "周" + dayNames[i],
                        FontSize = 11.5,
                        FontWeight = isToday ? FontWeights.SemiBold : FontWeights.Normal,
                        Foreground = isToday ? Theme.AccentInk : Theme.Muted,
                        HorizontalAlignment = HorizontalAlignment.Center,
                        Margin = new Thickness(0, 7, 0, 0)
                    });

                    Grid.SetColumn(colStack, i);
                    cols.Children.Add(colStack);
                }
                barGrid.Children.Add(cols);
                chartStack.Children.Add(barGrid);
                chartCard.Child = chartStack;
                panel.Children.Add(chartCard);

                // 最近完成记录列表
                var histHeader = new DockPanel { Margin = new Thickness(2, 0, 2, 8) };
                histHeader.Children.Add(new TextBlock {
                    Text = "最近完成",
                    FontSize = 13.5,
                    FontWeight = FontWeights.SemiBold,
                    Foreground = Theme.Ink
                });
                var countTag = new TextBlock {
                    Text = entries.Count + " 轮",
                    FontFamily = Theme.MonoFont,
                    FontSize = 11.5,
                    Foreground = Theme.Muted,
                    HorizontalAlignment = HorizontalAlignment.Right,
                    VerticalAlignment = VerticalAlignment.Center
                };
                DockPanel.SetDock(countTag, Dock.Right);
                histHeader.Children.Add(countTag);
                panel.Children.Add(histHeader);

                if (entries.Count == 0) {
                    var emptyRow = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center };
                    var ic = Theme.Icon("clock", 14, Theme.Muted);
                    ic.Margin = new Thickness(0, 0, 7, 0);
                    emptyRow.Children.Add(ic);
                    emptyRow.Children.Add(new TextBlock {
                        Text = "完成第一轮专注后，记录会安静地留在这里。",
                        Foreground = Theme.Muted,
                        FontSize = 12.5,
                        VerticalAlignment = VerticalAlignment.Center
                    });
                    panel.Children.Add(new Border {
                        Background = Theme.Surface,
                        BorderBrush = Theme.Border,
                        BorderThickness = new Thickness(1),
                        CornerRadius = new CornerRadius(10),
                        Padding = new Thickness(16, 22, 16, 22),
                        Child = emptyRow
                    });
                } else {
                    foreach (var e in entries.AsEnumerable().Reverse().Take(30)) {
                        var rowCard = new Border {
                            Background = Theme.Surface,
                            BorderBrush = Theme.Border,
                            BorderThickness = new Thickness(1),
                            CornerRadius = new CornerRadius(10),
                            Padding = new Thickness(12, 9, 12, 9),
                            Margin = new Thickness(0, 0, 0, 6)
                        };
                        var rowGrid = new Grid();
                        rowGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                        rowGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

                        var leftCol = new StackPanel { Margin = new Thickness(0, 0, 10, 0) };
                        leftCol.Children.Add(new TextBlock {
                            Text = String.IsNullOrWhiteSpace(e.Goal) ? "自由专注" : e.Goal,
                            FontSize = 13,
                            FontWeight = FontWeights.Medium,
                            Foreground = Theme.Ink,
                            TextTrimming = TextTrimming.CharacterEllipsis
                        });
                        string stamp = e.CompletedAt != null && e.CompletedAt.Length >= 16
                            ? e.CompletedAt.Substring(0, 16).Replace('T', ' ')
                            : (e.CompletedAt ?? "");
                        leftCol.Children.Add(new TextBlock {
                            Text = stamp,
                            FontFamily = Theme.MonoFont,
                            FontSize = 11,
                            Foreground = Theme.Muted,
                            Margin = new Thickness(0, 2, 0, 0)
                        });
                        Grid.SetColumn(leftCol, 0);
                        rowGrid.Children.Add(leftCol);

                        var badges = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
                        badges.Children.Add(PillBadge(e.Minutes + " min", Theme.AccentSoft, Theme.AccentSoftBorder, Theme.AccentInk));
                        string rateStr = e.Rate.HasValue ? ("专注 " + e.Rate + "%") : "未巡检";
                        var ratePill = PillBadge(rateStr, Theme.Paper, Theme.Border, e.Rate.HasValue ? Theme.Ink : Theme.Muted);
                        ratePill.Margin = new Thickness(6, 0, 0, 0);
                        badges.Children.Add(ratePill);
                        Grid.SetColumn(badges, 1);
                        rowGrid.Children.Add(badges);

                        rowCard.Child = rowGrid;
                        panel.Children.Add(rowCard);
                    }
                }

                dialog.ShowDialog();
            } catch (Exception error) { Ui.Alert(owner, "无法读取专注账本", error.Message); }
        }

        static Border MetricTile(string label, string value, string unit, bool hero) {
            var card = new Border {
                Background = hero ? Theme.Accent : Theme.Surface,
                BorderBrush = hero ? Theme.Accent : Theme.Border,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(12),
                Padding = new Thickness(12, 11, 12, 11)
            };
            var stack = new StackPanel();
            stack.Children.Add(new TextBlock {
                Text = label,
                FontSize = 11,
                Foreground = hero ? Theme.Solid(Color.FromArgb(225, 255, 255, 255)) : Theme.Muted,
                Margin = new Thickness(0, 0, 0, 4)
            });
            var valRow = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Bottom };
            valRow.Children.Add(new TextBlock {
                Text = value,
                FontFamily = Theme.MonoFont,
                FontSize = 21,
                FontWeight = FontWeights.SemiBold,
                Foreground = hero ? Brushes.White : Theme.Ink,
                VerticalAlignment = VerticalAlignment.Bottom
            });
            if (!String.IsNullOrEmpty(unit)) {
                valRow.Children.Add(new TextBlock {
                    Text = unit,
                    FontSize = 11,
                    Foreground = hero ? Theme.Solid(Color.FromArgb(220, 255, 255, 255)) : Theme.Muted,
                    Margin = new Thickness(4, 0, 0, 3),
                    VerticalAlignment = VerticalAlignment.Bottom
                });
            }
            stack.Children.Add(valRow);
            card.Child = stack;
            return card;
        }

        static Border PillBadge(string text, Brush bg, Brush border, Brush fg) {
            return new Border {
                Background = bg,
                BorderBrush = border,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(10),
                Padding = new Thickness(8, 2.5, 8, 2.5),
                Child = new TextBlock {
                    Text = text,
                    FontFamily = Theme.MonoFont,
                    FontSize = 11,
                    Foreground = fg
                }
            };
        }
    }
}
