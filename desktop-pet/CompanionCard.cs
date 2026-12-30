// 右键陪伴卡片窗口：展示四套共享的心情、精力、好感四级、相识天数、专注里程碑与实时开关调节。
using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace Xiaosiyou {
    static class CompanionCard {
        public static void Show(Window owner, PetLife life) {
            if (life == null) return;
            try {
                var panel = new StackPanel();
                var dialog = Ui.Dialog(owner, "陪伴卡片", 548, panel);

                // 顶栏：当前换装头像 + 标题 + 亲密等级徽章
                var headerGrid = new Grid { Margin = new Thickness(0, 0, 0, 14) };
                headerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                headerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                headerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

                var avatar = Theme.AvatarBadge(54, Theme.AvatarHead);
                avatar.Margin = new Thickness(0, 0, 13, 0);
                Grid.SetColumn(avatar, 0);
                headerGrid.Children.Add(avatar);

                var titleCol = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
                titleCol.Children.Add(new TextBlock {
                    Text = "companion ledger · shared across outfits",
                    FontFamily = Theme.KickerFont,
                    FontStyle = FontStyles.Italic,
                    FontSize = 11.5,
                    Foreground = Theme.AccentInk,
                    Margin = new Thickness(0, 0, 0, 2)
                });
                titleCol.Children.Add(new TextBlock {
                    Text = "小丝侑的陪伴手账",
                    FontFamily = Theme.SerifFont,
                    FontSize = 19,
                    FontWeight = FontWeights.SemiBold,
                    Foreground = Theme.Ink
                });
                titleCol.Children.Add(new TextBlock {
                    Text = "四套换装共享进度 · 离线不扣状态",
                    FontSize = 11.5,
                    Foreground = Theme.Muted,
                    Margin = new Thickness(0, 2, 0, 0)
                });
                Grid.SetColumn(titleCol, 1);
                headerGrid.Children.Add(titleCol);

                var levelBadge = new Border {
                    Background = Theme.Accent,
                    BorderBrush = Theme.Accent,
                    BorderThickness = new Thickness(1),
                    CornerRadius = new CornerRadius(12),
                    Padding = new Thickness(11, 5, 11, 5),
                    VerticalAlignment = VerticalAlignment.Center,
                    Child = new TextBlock {
                        Text = "Lv." + life.BondLevel + " · " + life.BondTitle,
                        FontSize = 12,
                        FontWeight = FontWeights.SemiBold,
                        Foreground = Brushes.White
                    }
                };
                Grid.SetColumn(levelBadge, 2);
                headerGrid.Children.Add(levelBadge);
                panel.Children.Add(headerGrid);

                // 核心三指标栏：相识天数（主焦点卡）、累计专注时长、亲密好感
                var metricGrid = new Grid { Margin = new Thickness(0, 0, 0, 14) };
                for (int c = 0; c < 3; c++) {
                    metricGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                }

                var daysTile = MetricTile("相识天数", life.DaysMet.ToString(), "天", "初见于 " + life.FirstMetDate, true);
                daysTile.Margin = new Thickness(0, 0, 8, 0);
                Grid.SetColumn(daysTile, 0);
                metricGrid.Children.Add(daysTile);

                string focusSub = life.TotalFocusMinutes >= 60
                    ? String.Format("约 {0:0.0} 小时专注同行", life.TotalFocusMinutes / 60.0)
                    : "完成番茄钟持续累计";
                var focusTile = MetricTile("累计专注", life.TotalFocusMinutes.ToString(), "分钟", focusSub, false);
                focusTile.Margin = new Thickness(0, 0, 8, 0);
                Grid.SetColumn(focusTile, 1);
                metricGrid.Children.Add(focusTile);

                string bondSub = life.BondLevel >= 4
                    ? "已达最高默契等级"
                    : "距「" + PetLife.BondTitles[life.BondLevel] + "」还差 " + Math.Max(0, life.NextBondTarget - life.Affection) + " 点";
                var bondTile = MetricTile("亲密好感", life.Affection.ToString(), "点", bondSub, false);
                Grid.SetColumn(bondTile, 2);
                metricGrid.Children.Add(bondTile);
                panel.Children.Add(metricGrid);

                // 状态进度卡：心情、精力、亲密等级进度
                var statusCard = CardContainer(new Thickness(0, 0, 0, 12));
                var statusStack = new StackPanel();
                var statusHeader = new DockPanel { Margin = new Thickness(0, 0, 0, 10) };
                statusHeader.Children.Add(new TextBlock {
                    Text = "此刻状态",
                    FontSize = 13,
                    FontWeight = FontWeights.SemiBold,
                    Foreground = Theme.Ink
                });
                var rhythmText = new TextBlock {
                    Text = life.CurrentRhythmDescription(),
                    FontSize = 11.5,
                    Foreground = Theme.AccentInk,
                    HorizontalAlignment = HorizontalAlignment.Right,
                    VerticalAlignment = VerticalAlignment.Center
                };
                DockPanel.SetDock(rhythmText, Dock.Right);
                statusHeader.Children.Add(rhythmText);
                statusStack.Children.Add(statusHeader);

                statusStack.Children.Add(ProgressRow("心情", life.MoodWord, life.Mood + " / 100", life.Mood / 100.0, Theme.Accent, 40));
                statusStack.Children.Add(ProgressRow("精力", life.EnergyWord, life.Energy + " / 100", life.Energy / 100.0, Theme.AccentInk, 100));

                double bondRatio = life.BondLevel >= 4
                    ? 1.0
                    : (double)(life.Affection - life.CurrentBondFloor) / Math.Max(1, life.NextBondTarget - life.CurrentBondFloor);
                string bondRight = life.BondLevel >= 4
                    ? life.Affection + " · 满级"
                    : life.Affection + " / " + life.NextBondTarget;
                statusStack.Children.Add(ProgressRow("亲密", life.BondTitle, bondRight, Math.Max(0, Math.Min(1, bondRatio)), Theme.Accent, 160));

                statusCard.Child = statusStack;
                panel.Children.Add(statusCard);

                // 专注时长里程碑徽章卡
                var milestoneCard = CardContainer(new Thickness(0, 0, 0, 12));
                var milestoneStack = new StackPanel();
                var msHeader = new DockPanel { Margin = new Thickness(0, 0, 0, 9) };
                msHeader.Children.Add(new TextBlock {
                    Text = "专注时长里程碑",
                    FontSize = 13,
                    FontWeight = FontWeights.SemiBold,
                    Foreground = Theme.Ink
                });
                int unlockedCount = 0;
                for (int i = 0; i < PetLife.FocusMilestones.Length; i++) {
                    if (life.HasMilestone(PetLife.FocusMilestones[i].Minutes)) unlockedCount++;
                }
                var msCount = new TextBlock {
                    Text = unlockedCount + " / " + PetLife.FocusMilestones.Length + " 已点亮",
                    FontFamily = Theme.MonoFont,
                    FontSize = 11.5,
                    Foreground = Theme.Muted,
                    HorizontalAlignment = HorizontalAlignment.Right,
                    VerticalAlignment = VerticalAlignment.Center
                };
                DockPanel.SetDock(msCount, Dock.Right);
                msHeader.Children.Add(msCount);
                milestoneStack.Children.Add(msHeader);

                var msGrid = new Grid();
                for (int c = 0; c < 3; c++) {
                    msGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                }
                msGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                msGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

                for (int i = 0; i < PetLife.FocusMilestones.Length; i++) {
                    var m = PetLife.FocusMilestones[i];
                    bool done = life.HasMilestone(m.Minutes);
                    var badge = new Border {
                        Background = done ? Theme.AccentSoft : Theme.Paper,
                        BorderBrush = done ? Theme.AccentSoftBorder : Theme.Border,
                        BorderThickness = new Thickness(1),
                        CornerRadius = new CornerRadius(9),
                        Padding = new Thickness(10, 7, 10, 7),
                        Margin = new Thickness(i % 3 == 0 ? 0 : 4, i < 3 ? 0 : 6, i % 3 == 2 ? 0 : 4, 0)
                    };
                    var bStack = new StackPanel();
                    bStack.Children.Add(new TextBlock {
                        Text = (done ? "✓ " : "○ ") + m.Title,
                        FontSize = 12,
                        FontWeight = done ? FontWeights.SemiBold : FontWeights.Normal,
                        Foreground = done ? Theme.AccentInk : Theme.Muted
                    });
                    bStack.Children.Add(new TextBlock {
                        Text = "累计 " + m.ShortLabel,
                        FontFamily = Theme.MonoFont,
                        FontSize = 10.5,
                        Foreground = done ? Theme.Ink : Theme.Muted,
                        Opacity = done ? 0.85 : 0.72,
                        Margin = new Thickness(0, 2, 0, 0)
                    });
                    badge.Child = bStack;
                    Grid.SetRow(badge, i / 3);
                    Grid.SetColumn(badge, i % 3);
                    msGrid.Children.Add(badge);
                }
                milestoneStack.Children.Add(msGrid);
                milestoneCard.Child = milestoneStack;
                panel.Children.Add(milestoneCard);

                // 好感四级解锁说明
                var bondCard = CardContainer(new Thickness(0, 0, 0, 12));
                var bondStack = new StackPanel();
                bondStack.Children.Add(new TextBlock {
                    Text = "好感四级 · 陪伴解锁",
                    FontSize = 13,
                    FontWeight = FontWeights.SemiBold,
                    Foreground = Theme.Ink,
                    Margin = new Thickness(0, 0, 0, 8)
                });
                for (int i = 0; i < PetLife.BondTitles.Length; i++) {
                    int lv = i + 1;
                    bool unlocked = life.BondLevel >= lv;
                    var row = new Grid { Margin = new Thickness(0, i == 0 ? 0 : 5, 0, 0) };
                    row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(82) });
                    row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

                    var tag = new Border {
                        Background = unlocked ? Theme.AccentSoft : Theme.Paper,
                        BorderBrush = unlocked ? Theme.AccentSoftBorder : Theme.Border,
                        BorderThickness = new Thickness(1),
                        CornerRadius = new CornerRadius(8),
                        Padding = new Thickness(7, 2, 7, 2),
                        HorizontalAlignment = HorizontalAlignment.Left,
                        VerticalAlignment = VerticalAlignment.Center,
                        Child = new TextBlock {
                            Text = "Lv." + lv + " " + PetLife.BondTitles[i],
                            FontSize = 11,
                            FontWeight = unlocked ? FontWeights.SemiBold : FontWeights.Normal,
                            Foreground = unlocked ? Theme.AccentInk : Theme.Muted
                        }
                    };
                    Grid.SetColumn(tag, 0);
                    row.Children.Add(tag);

                    var desc = new TextBlock {
                        Text = PetLife.BondUnlocks[i],
                        FontSize = 11.5,
                        Foreground = unlocked ? Theme.Ink : Theme.Muted,
                        Opacity = unlocked ? 1.0 : 0.72,
                        TextWrapping = TextWrapping.Wrap,
                        VerticalAlignment = VerticalAlignment.Center
                    };
                    Grid.SetColumn(desc, 1);
                    row.Children.Add(desc);
                    bondStack.Children.Add(row);
                }
                bondCard.Child = bondStack;
                panel.Children.Add(bondCard);

                // 手动调节与联动开关快捷区
                var controlCard = CardContainer(new Thickness(0));
                var controlStack = new StackPanel();
                var modeRow = new DockPanel { Margin = new Thickness(0, 0, 0, 10) };
                modeRow.Children.Add(new TextBlock {
                    Text = "活跃节律",
                    FontSize = 12.5,
                    FontWeight = FontWeights.SemiBold,
                    Foreground = Theme.Ink,
                    VerticalAlignment = VerticalAlignment.Center
                });

                var modeButtons = new StackPanel {
                    Orientation = Orientation.Horizontal,
                    HorizontalAlignment = HorizontalAlignment.Right
                };
                DockPanel.SetDock(modeButtons, Dock.Right);

                Button btnAuto = ModeButton("自动");
                Button btnLively = ModeButton("活泼");
                Button btnQuiet = ModeButton("安静");
                btnLively.Margin = new Thickness(6, 0, 6, 0);
                modeButtons.Children.Add(btnAuto);
                modeButtons.Children.Add(btnLively);
                modeButtons.Children.Add(btnQuiet);
                modeRow.Children.Add(modeButtons);
                controlStack.Children.Add(modeRow);

                Action syncModeButtons = delegate {
                    ApplyModeButtonStyle(btnAuto, life.ActivityMode == "auto");
                    ApplyModeButtonStyle(btnLively, life.ActivityMode == "lively");
                    ApplyModeButtonStyle(btnQuiet, life.ActivityMode == "quiet");
                    rhythmText.Text = life.CurrentRhythmDescription();
                };
                btnAuto.Click += delegate { life.SetActivityMode("auto"); syncModeButtons(); };
                btnLively.Click += delegate { life.SetActivityMode("lively"); syncModeButtons(); };
                btnQuiet.Click += delegate { life.SetActivityMode("quiet"); syncModeButtons(); };
                syncModeButtons();

                var switchRow = new WrapPanel { Orientation = Orientation.Horizontal };
                var gravityBox = new CheckBox {
                    Content = "窗口重力（允许轻落与上窗）",
                    IsChecked = life.GravityEnabled,
                    Foreground = Theme.Ink,
                    FontSize = 12,
                    Margin = new Thickness(0, 2, 18, 2),
                    VerticalContentAlignment = VerticalAlignment.Center
                };
                gravityBox.Checked += delegate { life.SetGravityEnabled(true); };
                gravityBox.Unchecked += delegate { life.SetGravityEnabled(false); };

                var linkBox = new CheckBox {
                    Content = "AI 状态联动",
                    IsChecked = life.LinkEnabled,
                    Foreground = Theme.Ink,
                    FontSize = 12,
                    Margin = new Thickness(0, 2, 0, 2),
                    ToolTip = "开启后，仅在普通纯文字聊天附带装扮、心情、精力、关系四项状态，不新增额外 API 调用",
                    VerticalContentAlignment = VerticalAlignment.Center
                };
                linkBox.Checked += delegate { life.SetLinkEnabled(true); };
                linkBox.Unchecked += delegate { life.SetLinkEnabled(false); };

                switchRow.Children.Add(gravityBox);
                switchRow.Children.Add(linkBox);
                controlStack.Children.Add(switchRow);

                controlCard.Child = controlStack;
                panel.Children.Add(controlCard);

                dialog.ShowDialog();
            } catch (Exception error) {
                Ui.Alert(owner, "无法打开陪伴卡片", error.Message);
            }
        }

        static Border CardContainer(Thickness margin) {
            return new Border {
                Background = Theme.Surface,
                BorderBrush = Theme.Border,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(12),
                Padding = new Thickness(14, 12, 14, 12),
                Margin = margin
            };
        }

        static Border MetricTile(string label, string value, string unit, string sub, bool hero) {
            var card = new Border {
                Background = hero ? Theme.Accent : Theme.Surface,
                BorderBrush = hero ? Theme.Accent : Theme.Border,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(12),
                Padding = new Thickness(12, 10, 12, 10)
            };
            var stack = new StackPanel();
            stack.Children.Add(new TextBlock {
                Text = label,
                FontSize = 11,
                Foreground = hero ? Theme.Solid(Color.FromArgb(228, 255, 255, 255)) : Theme.Muted,
                Margin = new Thickness(0, 0, 0, 3)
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
                    Foreground = hero ? Theme.Solid(Color.FromArgb(222, 255, 255, 255)) : Theme.Muted,
                    Margin = new Thickness(4, 0, 0, 3),
                    VerticalAlignment = VerticalAlignment.Bottom
                });
            }
            stack.Children.Add(valRow);
            stack.Children.Add(new TextBlock {
                Text = sub,
                FontSize = 10.5,
                Foreground = hero ? Theme.Solid(Color.FromArgb(215, 255, 255, 255)) : Theme.Muted,
                Margin = new Thickness(0, 4, 0, 0),
                TextTrimming = TextTrimming.CharacterEllipsis
            });
            card.Child = stack;
            return card;
        }

        static StackPanel ProgressRow(string title, string stateText, string rightText, double ratio, Brush fill, int delayMs) {
            double clamped = Math.Max(0.0, Math.Min(1.0, ratio));
            var stack = new StackPanel { Margin = new Thickness(0, 0, 0, 9) };

            var top = new DockPanel { Margin = new Thickness(0, 0, 0, 4) };
            var left = new StackPanel { Orientation = Orientation.Horizontal };
            left.Children.Add(new TextBlock {
                Text = title,
                FontSize = 12,
                FontWeight = FontWeights.SemiBold,
                Foreground = Theme.Ink
            });
            left.Children.Add(new TextBlock {
                Text = " · " + stateText,
                FontSize = 11.5,
                Foreground = Theme.Muted
            });
            top.Children.Add(left);

            var right = new TextBlock {
                Text = rightText,
                FontFamily = Theme.MonoFont,
                FontSize = 11,
                Foreground = Theme.Muted,
                HorizontalAlignment = HorizontalAlignment.Right
            };
            DockPanel.SetDock(right, Dock.Right);
            top.Children.Add(right);
            stack.Children.Add(top);

            var track = new Grid { Height = 7 };
            track.Children.Add(new Border {
                Background = Theme.Paper,
                BorderBrush = Theme.Border,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(3.5)
            });

            var barGrid = new Grid();
            double fillStar = clamped <= 0.0 ? 0.0 : Math.Max(0.02, clamped);
            double restStar = Math.Max(0.0, 1.0 - fillStar);
            barGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(fillStar, GridUnitType.Star) });
            barGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(restStar, GridUnitType.Star) });

            var scale = new ScaleTransform(0, 1);
            var bar = new Border {
                Background = fill,
                CornerRadius = new CornerRadius(3.5),
                RenderTransformOrigin = new Point(0, 0.5),
                RenderTransform = scale
            };
            scale.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(0, 1, new Duration(TimeSpan.FromMilliseconds(360))) {
                BeginTime = TimeSpan.FromMilliseconds(delayMs),
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
            });
            Grid.SetColumn(bar, 0);
            barGrid.Children.Add(bar);
            track.Children.Add(barGrid);
            stack.Children.Add(track);
            return stack;
        }

        static Button ModeButton(string text) {
            return new Button {
                Content = text,
                FontSize = 11.5,
                Padding = new Thickness(10, 3.5, 10, 3.5),
                Style = Theme.StyleOf("PillButtonStyle")
            };
        }

        static void ApplyModeButtonStyle(Button btn, bool active) {
            btn.Background = active ? Theme.Accent : Theme.Paper;
            btn.BorderBrush = active ? Theme.Accent : Theme.Border;
            btn.Foreground = active ? Brushes.White : Theme.Ink;
            btn.FontWeight = active ? FontWeights.SemiBold : FontWeights.Normal;
        }
    }
}
