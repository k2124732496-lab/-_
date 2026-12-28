// 聊天窗口共用的圆角弹窗：窗口选择、API 设置、单次截图确认、长期记忆与重命名。
using System;
using System.Collections.Generic;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Xiaosiyou {
    static class Ui {
        public static readonly Brush Paper = Theme.Paper;
        public static readonly Brush Ink = Theme.Ink;
        public static readonly Brush Accent = Theme.Accent;

        public static TextBlock Label(string value) {
            return new TextBlock {
                Text = value,
                Foreground = Theme.Ink,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 4, 0, 4)
            };
        }

        public static TextBlock MutedLabel(string value) {
            return new TextBlock {
                Text = value,
                Foreground = Theme.Muted,
                FontSize = 12.5,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 2, 0, 6)
            };
        }

        public static Button Button(string title, RoutedEventHandler click, bool primary = false) {
            var button = new Button {
                Content = title,
                Margin = new Thickness(0, 2, 6, 2),
                Style = Theme.StyleOf(primary ? "PrimaryButtonStyle" : "SecondaryButtonStyle")
            };
            button.Click += click;
            return button;
        }

        public static Window Dialog(Window owner, string title, double width, StackPanel panel) {
            var dialog = new Window {
                Title = title,
                Owner = owner,
                Width = width,
                SizeToContent = SizeToContent.Height,
                MaxHeight = Math.Min(760, SystemParameters.WorkArea.Height - 30),
                WindowStartupLocation = owner != null && owner.IsVisible ? WindowStartupLocation.CenterOwner : WindowStartupLocation.CenterScreen,
                ShowInTaskbar = false
            };

            var shell = Theme.AttachChrome(dialog, 40, false);
            dialog.Content = shell;

            var dock = new DockPanel();
            shell.Child = dock;

            var topBar = new Border {
                Height = 40,
                Background = Theme.Paper,
                BorderBrush = Theme.Border,
                BorderThickness = new Thickness(0, 0, 0, 1),
                Padding = new Thickness(16, 0, 8, 0)
            };
            DockPanel.SetDock(topBar, Dock.Top);
            dock.Children.Add(topBar);

            var topRow = new DockPanel { VerticalAlignment = VerticalAlignment.Center };
            topBar.Child = topRow;

            var closeBtn = Theme.IconBtn("close", "关闭", delegate { dialog.DialogResult = false; }, true, 28, 12);
            Theme.ChromeInteractive(closeBtn);
            DockPanel.SetDock(closeBtn, Dock.Right);
            topRow.Children.Add(closeBtn);

            topRow.Children.Add(new TextBlock {
                Text = title,
                FontFamily = Theme.SerifFont,
                FontSize = 15,
                FontWeight = FontWeights.SemiBold,
                Foreground = Theme.Ink,
                VerticalAlignment = VerticalAlignment.Center
            });

            panel.Margin = new Thickness(18, 14, 18, 18);
            dock.Children.Add(new ScrollViewer {
                Content = panel,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled
            });

            dialog.PreviewKeyDown += delegate(object s, KeyEventArgs e) {
                if (e.Key == Key.Escape) {
                    dialog.DialogResult = false;
                    e.Handled = true;
                }
            };

            return dialog;
        }

        public static bool Confirm(Window owner, string title, string message, string confirmText = "确认", bool danger = false) {
            var panel = new StackPanel();
            var dialog = Dialog(owner, title, 400, panel);
            panel.Children.Add(new TextBlock {
                Text = message,
                Foreground = Theme.Ink,
                FontSize = 13.5,
                TextWrapping = TextWrapping.Wrap,
                LineHeight = 21,
                Margin = new Thickness(0, 2, 0, 16)
            });

            var actions = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
            actions.Children.Add(Button("取消", delegate { dialog.DialogResult = false; }));
            var ok = Button(confirmText, delegate { dialog.DialogResult = true; }, !danger);
            ok.Margin = new Thickness(6, 2, 0, 2);
            if (danger) {
                ok.Background = Theme.Danger;
                ok.BorderBrush = Theme.Danger;
                ok.Foreground = Brushes.White;
                ok.FontWeight = FontWeights.SemiBold;
            }
            actions.Children.Add(ok);
            panel.Children.Add(actions);

            return dialog.ShowDialog() == true;
        }

        public static void Alert(Window owner, string title, string message) {
            var panel = new StackPanel();
            var dialog = Dialog(owner, title, 400, panel);
            panel.Children.Add(new TextBlock {
                Text = message,
                Foreground = Theme.Ink,
                FontSize = 13.5,
                TextWrapping = TextWrapping.Wrap,
                LineHeight = 21,
                Margin = new Thickness(0, 2, 0, 16)
            });

            var actions = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
            var ok = Button("知道了", delegate { dialog.DialogResult = true; }, true);
            ok.Margin = new Thickness(0, 2, 0, 2);
            actions.Children.Add(ok);
            panel.Children.Add(actions);

            dialog.ShowDialog();
        }

        public static string Rename(Window owner, string current) {
            var panel = new StackPanel();
            var dialog = Dialog(owner, "修改对话名称", 380, panel);
            panel.Children.Add(MutedLabel("输入新的对话标题（对应 Markdown 文件也会同步重命名）。"));
            var field = new TextBox { Text = current ?? "", Margin = new Thickness(0, 4, 0, 14) };
            panel.Children.Add(field);

            var actions = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
            var cancel = Button("取消", delegate { dialog.DialogResult = false; });
            var save = Button("保存", delegate {
                if (!String.IsNullOrWhiteSpace(field.Text)) dialog.DialogResult = true;
            }, true);
            save.Margin = new Thickness(6, 2, 0, 2);
            actions.Children.Add(cancel);
            actions.Children.Add(save);
            panel.Children.Add(actions);

            dialog.Loaded += delegate {
                field.Focus();
                field.SelectAll();
            };
            field.KeyDown += delegate(object s, KeyEventArgs e) {
                if (e.Key == Key.Enter && !String.IsNullOrWhiteSpace(field.Text)) {
                    dialog.DialogResult = true;
                    e.Handled = true;
                }
            };

            return dialog.ShowDialog() == true ? field.Text.Trim() : null;
        }

        public static TargetWindow ChooseWindow(Window owner) {
            var panel = new StackPanel();
            var dialog = Dialog(owner, "一起看哪个窗口？", 480, panel);
            panel.Children.Add(MutedLabel("每次提问时，从所选窗口读取文字并随问题发送。双击列表项可直接确认。"));

            var list = new ListBox {
                Style = Theme.StyleOf("CleanListBoxStyle"),
                Height = 250,
                Margin = new Thickness(0, 4, 0, 12)
            };

            var confirm = Button("一起看这个窗口", delegate {
                if (list.SelectedItem != null) dialog.DialogResult = true;
            }, true);
            confirm.IsEnabled = false;
            confirm.Margin = new Thickness(6, 2, 0, 2);

            Action loadWindows = delegate {
                list.Items.Clear();
                foreach (var win in WindowReader.List()) {
                    var row = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
                    var ic = Theme.Icon("window", 14, Theme.Muted);
                    ic.Margin = new Thickness(0, 0, 8, 0);
                    row.Children.Add(ic);
                    row.Children.Add(new TextBlock {
                        Text = win.Title,
                        TextTrimming = TextTrimming.CharacterEllipsis,
                        VerticalAlignment = VerticalAlignment.Center,
                        MaxWidth = 370
                    });
                    var item = new ListBoxItem {
                        Style = Theme.StyleOf("CardListBoxItemStyle"),
                        Content = row,
                        Tag = win,
                        ToolTip = win.Title
                    };
                    item.MouseDoubleClick += delegate {
                        list.SelectedItem = item;
                        dialog.DialogResult = true;
                    };
                    list.Items.Add(item);
                }
                confirm.IsEnabled = list.SelectedItem != null;
            };

            list.SelectionChanged += delegate {
                confirm.IsEnabled = list.SelectedItem != null;
            };
            loadWindows();
            panel.Children.Add(list);

            var footer = new DockPanel();
            var refresh = Theme.ActionBtn("刷新列表", "refresh", delegate { loadWindows(); }, false);
            refresh.Style = Theme.StyleOf("GhostButtonStyle");
            DockPanel.SetDock(refresh, Dock.Left);
            footer.Children.Add(refresh);

            var right = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
            right.Children.Add(Button("取消", delegate { dialog.DialogResult = false; }));
            right.Children.Add(confirm);
            footer.Children.Add(right);
            panel.Children.Add(footer);

            if (dialog.ShowDialog() == true) {
                var selected = list.SelectedItem as ListBoxItem;
                return selected != null ? selected.Tag as TargetWindow : null;
            }
            return null;
        }

        public static bool ConfirmImage(Window owner, Endpoint endpoint, byte[] picture) {
            var panel = new StackPanel();
            var dialog = Dialog(owner, "确认本次截图", 640, panel);

            var badge = new Border {
                Background = Theme.Sidebar,
                BorderBrush = Theme.Border,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(8),
                Padding = new Thickness(10, 6, 10, 6),
                HorizontalAlignment = HorizontalAlignment.Left
            };
            var badgeRow = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            var camIc = Theme.Icon("camera", 13, Theme.Accent);
            camIc.Margin = new Thickness(0, 0, 7, 0);
            badgeRow.Children.Add(camIc);
            badgeRow.Children.Add(new TextBlock {
                Text = "接收方  " + endpoint.Address().Authority + "  ·  " + endpoint.Model,
                FontSize = 12.5,
                Foreground = Theme.Ink,
                VerticalAlignment = VerticalAlignment.Center
            });
            badge.Child = badgeRow;
            panel.Children.Add(badge);

            var preview = new BitmapImage();
            using (var stream = new MemoryStream(picture)) {
                preview.BeginInit();
                preview.CacheOption = BitmapCacheOption.OnLoad;
                preview.StreamSource = stream;
                preview.EndInit();
            }

            var frame = new Border {
                Background = Theme.CodeBg,
                BorderBrush = Theme.Border,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(10),
                Padding = new Thickness(6),
                Margin = new Thickness(0, 10, 0, 14)
            };
            var img = new Image { Source = preview, MaxHeight = 380, Stretch = Stretch.Uniform };
            RenderOptions.SetBitmapScalingMode(img, BitmapScalingMode.HighQuality);
            frame.Child = img;
            panel.Children.Add(frame);

            var actions = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
            actions.Children.Add(Button("取消", delegate { dialog.DialogResult = false; }));
            var send = Button("发送本次截图", delegate { dialog.DialogResult = true; }, true);
            send.Margin = new Thickness(6, 2, 0, 2);
            actions.Children.Add(send);
            panel.Children.Add(actions);

            return dialog.ShowDialog() == true;
        }

        sealed class EndpointEditor {
            public Func<bool, Endpoint> Read;
            public Action<Endpoint> Load;
        }

        static EndpointEditor EndpointFields(StackPanel panel, Endpoint endpoint) {
            panel.Children.Add(FieldLabel("服务地址（例如 https://api.deepseek.com）"));
            var url = new TextBox { Text = endpoint.BaseUrl ?? "", Margin = new Thickness(0, 0, 0, 8) };
            panel.Children.Add(url);

            panel.Children.Add(FieldLabel("模型名"));
            var model = new TextBox { Text = endpoint.Model ?? "", Margin = new Thickness(0, 0, 0, 8) };
            panel.Children.Add(model);

            panel.Children.Add(FieldLabel("API 密钥"));
            var keyGrid = new Grid();
            keyGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            keyGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            string initialKey = endpoint.Key();
            var passBox = new PasswordBox { Password = initialKey };
            var plainBox = new TextBox { Text = initialKey, Visibility = Visibility.Collapsed };
            Grid.SetColumn(passBox, 0);
            Grid.SetColumn(plainBox, 0);
            keyGrid.Children.Add(passBox);
            keyGrid.Children.Add(plainBox);

            bool revealed = false;
            var eyeIconHost = new ContentControl { Content = Theme.Icon("eye", 14, Theme.Muted) };
            var toggleBtn = new Button {
                Width = 34,
                Height = 34,
                Margin = new Thickness(6, 0, 0, 0),
                ToolTip = "显示 / 隐藏密钥",
                Content = eyeIconHost,
                Style = Theme.StyleOf("IconButtonStyle")
            };
            toggleBtn.Click += delegate {
                revealed = !revealed;
                if (revealed) {
                    plainBox.Text = passBox.Password;
                    passBox.Visibility = Visibility.Collapsed;
                    plainBox.Visibility = Visibility.Visible;
                    eyeIconHost.Content = Theme.Icon("eye-off", 14, Theme.AccentInk);
                } else {
                    passBox.Password = plainBox.Text;
                    plainBox.Visibility = Visibility.Collapsed;
                    passBox.Visibility = Visibility.Visible;
                    eyeIconHost.Content = Theme.Icon("eye", 14, Theme.Muted);
                }
            };
            Grid.SetColumn(toggleBtn, 1);
            keyGrid.Children.Add(toggleBtn);
            panel.Children.Add(keyGrid);

            return new EndpointEditor {
                Read = delegate(bool validate) {
                    string rawKey = revealed ? plainBox.Text : passBox.Password;
                    var value = new Endpoint { BaseUrl = url.Text.Trim(), Model = model.Text.Trim() };
                    value.SetKey(rawKey);
                    if (validate && (rawKey.Length > 0 || value.BaseUrl.Length > 0 || value.Model.Length > 0)) value.Address();
                    return value;
                },
                Load = delegate(Endpoint next) {
                    url.Text = next != null ? (next.BaseUrl ?? "") : "";
                    model.Text = next != null ? (next.Model ?? "") : "";
                    string k = next != null ? next.Key() : "";
                    passBox.Password = k;
                    plainBox.Text = k;
                }
            };
        }

        static TextBlock FieldLabel(string text) {
            return new TextBlock {
                Text = text,
                FontSize = 12.5,
                Foreground = Theme.Muted,
                Margin = new Thickness(0, 2, 0, 4)
            };
        }

        public static void Settings(Window owner, LocalChat chat) {
            var panel = new StackPanel();
            var dialog = Dialog(owner, "API 设置", 480, panel);

            var textCard = new Border {
                Background = Theme.Surface,
                BorderBrush = Theme.Border,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(12),
                Padding = new Thickness(14, 12, 14, 14)
            };
            var textStack = new StackPanel();
            textStack.Children.Add(new TextBlock {
                Text = "文字对话",
                FontFamily = Theme.SerifFont,
                FontSize = 15.5,
                FontWeight = FontWeights.SemiBold,
                Foreground = Theme.Ink,
                Margin = new Thickness(0, 0, 0, 8)
            });

            var drafts = new List<ModelPreset>();
            if (chat.Settings.Presets != null && chat.Settings.Presets.Count > 0) {
                foreach (var p in chat.Settings.Presets) {
                    var ep = new Endpoint {
                        BaseUrl = p.Endpoint != null ? p.Endpoint.BaseUrl : "",
                        Model = p.Endpoint != null ? p.Endpoint.Model : "",
                        ProtectedKey = p.Endpoint != null ? p.Endpoint.ProtectedKey : ""
                    };
                    drafts.Add(new ModelPreset { Name = String.IsNullOrWhiteSpace(p.Name) ? "预设" : p.Name, Endpoint = ep });
                }
            } else {
                drafts.Add(new ModelPreset { Name = "默认", Endpoint = chat.Settings.Text ?? new Endpoint() });
            }
            int activeIdx = Math.Max(0, Math.Min(drafts.Count - 1, chat.Settings.ActivePreset));

            var presetRow = new DockPanel { Margin = new Thickness(0, 0, 0, 8) };
            var delPresetBtn = Theme.IconBtn("trash", "删除当前预设", null, true, 26, 13);
            DockPanel.SetDock(delPresetBtn, Dock.Right);
            presetRow.Children.Add(delPresetBtn);

            var presetPills = new WrapPanel { VerticalAlignment = VerticalAlignment.Center };
            presetRow.Children.Add(presetPills);
            textStack.Children.Add(presetRow);

            textStack.Children.Add(FieldLabel("预设名称"));
            var presetNameBox = new TextBox { Text = drafts[activeIdx].Name, Margin = new Thickness(0, 0, 0, 8) };
            textStack.Children.Add(presetNameBox);

            var textEditor = EndpointFields(textStack, drafts[activeIdx].Endpoint);

            Action saveActiveDraft = delegate {
                string pName = presetNameBox.Text.Trim();
                drafts[activeIdx].Name = pName.Length > 0 ? pName : ("预设 " + (activeIdx + 1));
                drafts[activeIdx].Endpoint = textEditor.Read(false);
            };

            Action renderPresets = null;
            renderPresets = delegate {
                presetPills.Children.Clear();
                for (int i = 0; i < drafts.Count; i++) {
                    int idx = i;
                    bool isCur = idx == activeIdx;
                    var pill = new Button {
                        Content = drafts[idx].Name,
                        Style = Theme.StyleOf("PillButtonStyle"),
                        Padding = new Thickness(10, 4, 10, 4),
                        Margin = new Thickness(0, 2, 6, 2),
                        FontSize = 12
                    };
                    if (isCur) {
                        pill.Background = Theme.AccentSoft;
                        pill.BorderBrush = Theme.AccentSoftBorder;
                        pill.Foreground = Theme.AccentInk;
                        pill.FontWeight = FontWeights.SemiBold;
                    }
                    pill.Click += delegate {
                        if (idx == activeIdx) return;
                        saveActiveDraft();
                        activeIdx = idx;
                        presetNameBox.Text = drafts[activeIdx].Name;
                        textEditor.Load(drafts[activeIdx].Endpoint);
                        renderPresets();
                    };
                    presetPills.Children.Add(pill);
                }

                var addRow = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
                var plusIc = Theme.Icon("plus", 11, Theme.Muted);
                plusIc.Margin = new Thickness(0, 0, 4, 0);
                addRow.Children.Add(plusIc);
                addRow.Children.Add(new TextBlock { Text = "新增", FontSize = 12, VerticalAlignment = VerticalAlignment.Center });
                var addPreset = new Button {
                    Content = addRow,
                    Style = Theme.StyleOf("GhostButtonStyle"),
                    Padding = new Thickness(8, 4, 8, 4),
                    Margin = new Thickness(0, 2, 0, 2)
                };
                addPreset.Click += delegate {
                    saveActiveDraft();
                    drafts.Add(new ModelPreset {
                        Name = "预设 " + (drafts.Count + 1),
                        Endpoint = new Endpoint { BaseUrl = drafts[activeIdx].Endpoint.BaseUrl, Model = "" }
                    });
                    activeIdx = drafts.Count - 1;
                    presetNameBox.Text = drafts[activeIdx].Name;
                    textEditor.Load(drafts[activeIdx].Endpoint);
                    renderPresets();
                    presetNameBox.Focus();
                    presetNameBox.SelectAll();
                };
                presetPills.Children.Add(addPreset);
                delPresetBtn.IsEnabled = drafts.Count > 1;
            };

            delPresetBtn.Click += delegate {
                if (drafts.Count <= 1) return;
                drafts.RemoveAt(activeIdx);
                if (activeIdx >= drafts.Count) activeIdx = drafts.Count - 1;
                presetNameBox.Text = drafts[activeIdx].Name;
                textEditor.Load(drafts[activeIdx].Endpoint);
                renderPresets();
            };

            presetNameBox.TextChanged += delegate {
                string pName = presetNameBox.Text.Trim();
                if (pName.Length > 0 && activeIdx < drafts.Count) {
                    drafts[activeIdx].Name = pName;
                    if (activeIdx < presetPills.Children.Count) {
                        var b = presetPills.Children[activeIdx] as Button;
                        if (b != null) b.Content = pName;
                    }
                }
            };

            renderPresets();
            textCard.Child = textStack;
            panel.Children.Add(textCard);

            var optional = new StackPanel();
            bool hasVision = !String.IsNullOrEmpty(chat.Settings.Vision.BaseUrl) || !String.IsNullOrEmpty(chat.Settings.Vision.ProtectedKey);
            var expand = new Expander {
                Header = "视觉模型（可选）",
                Content = optional,
                IsExpanded = hasVision,
                Margin = new Thickness(0, 12, 0, 0)
            };
            var visionEditor = EndpointFields(optional, chat.Settings.Vision);
            panel.Children.Add(expand);

            var habitCard = new Border {
                Background = Theme.Surface,
                BorderBrush = Theme.Border,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(12),
                Padding = new Thickness(14, 11, 14, 12),
                Margin = new Thickness(0, 12, 0, 0)
            };
            var habitStack = new StackPanel();
            habitStack.Children.Add(new TextBlock {
                Text = "交互与阅读",
                FontFamily = Theme.SerifFont,
                FontSize = 15,
                FontWeight = FontWeights.SemiBold,
                Foreground = Theme.Ink,
                Margin = new Thickness(0, 0, 0, 8)
            });
            var enterCheck = new CheckBox {
                Content = "按 Enter 直接发送消息（Shift+Enter 换行）",
                IsChecked = chat.Ui.EnterToSend,
                HorizontalAlignment = HorizontalAlignment.Left,
                Margin = new Thickness(0, 0, 0, 10)
            };
            habitStack.Children.Add(enterCheck);

            habitStack.Children.Add(FieldLabel("默认阅读字号"));
            int selectedFontScale = Math.Max(0, Math.Min(2, chat.Ui.FontScale));
            var scaleRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 10) };
            string[] scaleLabels = { "标准", "大号", "特大" };
            var scaleBtns = new List<Button>();
            Action syncScaleBtns = delegate {
                for (int i = 0; i < scaleBtns.Count; i++) {
                    bool active = i == selectedFontScale;
                    scaleBtns[i].Background = active ? Theme.AccentSoft : Theme.Paper;
                    scaleBtns[i].BorderBrush = active ? Theme.AccentSoftBorder : Theme.Border;
                    scaleBtns[i].Foreground = active ? Theme.AccentInk : Theme.Ink;
                    scaleBtns[i].FontWeight = active ? FontWeights.SemiBold : FontWeights.Normal;
                }
            };
            for (int i = 0; i < scaleLabels.Length; i++) {
                int lv = i;
                var sb = new Button {
                    Content = scaleLabels[i],
                    Style = Theme.StyleOf("PillButtonStyle"),
                    Padding = new Thickness(12, 4, 12, 4),
                    Margin = new Thickness(0, 0, 6, 0)
                };
                sb.Click += delegate { selectedFontScale = lv; syncScaleBtns(); };
                scaleBtns.Add(sb);
                scaleRow.Children.Add(sb);
            }
            syncScaleBtns();
            habitStack.Children.Add(scaleRow);

            var contrastCheck = new CheckBox {
                Content = "高对比度模式（加深正文与边框，阅读更清晰）",
                IsChecked = chat.Ui.HighContrast,
                HorizontalAlignment = HorizontalAlignment.Left
            };
            habitStack.Children.Add(contrastCheck);
            habitCard.Child = habitStack;
            panel.Children.Add(habitCard);

            var errorBanner = new Border {
                Background = Theme.DangerSoft,
                BorderBrush = Theme.Danger,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(8),
                Padding = new Thickness(10, 7, 10, 7),
                Margin = new Thickness(0, 10, 0, 0),
                Visibility = Visibility.Collapsed
            };
            var errorText = new TextBlock {
                Foreground = Theme.Danger,
                FontSize = 12.5,
                TextWrapping = TextWrapping.Wrap
            };
            errorBanner.Child = errorText;
            panel.Children.Add(errorBanner);

            var actions = new StackPanel {
                Orientation = Orientation.Horizontal,
                HorizontalAlignment = HorizontalAlignment.Right,
                Margin = new Thickness(0, 14, 0, 0)
            };
            actions.Children.Add(Button("取消", delegate { dialog.DialogResult = false; }));
            var save = Button("保存设置", delegate {
                try {
                    saveActiveDraft();
                    for (int i = 0; i < drafts.Count; i++) {
                        var ep = drafts[i].Endpoint;
                        if (i == activeIdx || !String.IsNullOrEmpty(ep.BaseUrl) || !String.IsNullOrEmpty(ep.Model) || !String.IsNullOrEmpty(ep.ProtectedKey)) {
                            if (i == activeIdx) ep = textEditor.Read(true);
                            else ep.Address();
                        }
                    }
                    var next = new Preferences {
                        Text = drafts[activeIdx].Endpoint,
                        Vision = visionEditor.Read(true),
                        Presets = drafts,
                        ActivePreset = activeIdx
                    };
                    chat.Save("settings", next);
                    chat.Settings = next;
                    chat.Ui.EnterToSend = enterCheck.IsChecked == true;
                    chat.Ui.FontScale = selectedFontScale;
                    chat.Ui.HighContrast = contrastCheck.IsChecked == true;
                    chat.SaveUi();
                    Theme.ApplyReadability(selectedFontScale, chat.Ui.HighContrast);
                    chat.NotifySettingsChanged();
                    dialog.DialogResult = true;
                } catch (Exception ex) {
                    errorText.Text = ex.Message;
                    errorBanner.Visibility = Visibility.Visible;
                }
            }, true);
            save.Margin = new Thickness(6, 2, 0, 2);
            actions.Children.Add(save);
            panel.Children.Add(actions);

            dialog.ShowDialog();
        }

        public static void Memories(Window owner, LocalChat chat) {
            var panel = new StackPanel();
            var dialog = Dialog(owner, "长期记忆", 460, panel);
            panel.Children.Add(MutedLabel("聊天时输入「记住：内容」即可保存一条记忆，小丝侑会在对话中参考它们。"));

            var listPanel = new StackPanel();
            var scroller = new ScrollViewer {
                Content = listPanel,
                MaxHeight = 280,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
                Margin = new Thickness(0, 4, 0, 14)
            };
            panel.Children.Add(scroller);

            Action rebuild = null;
            rebuild = delegate {
                listPanel.Children.Clear();
                if (chat.Memories.Count == 0) {
                    listPanel.Children.Add(new Border {
                        Background = Theme.Surface,
                        BorderBrush = Theme.Border,
                        BorderThickness = new Thickness(1),
                        CornerRadius = new CornerRadius(10),
                        Padding = new Thickness(16, 22, 16, 22),
                        Child = new TextBlock {
                            Text = "还没有保存任何长期记忆。",
                            Foreground = Theme.Muted,
                            HorizontalAlignment = HorizontalAlignment.Center
                        }
                    });
                    return;
                }

                for (int i = 0; i < chat.Memories.Count; i++) {
                    int index = i;
                    var card = new Border {
                        Background = Theme.Surface,
                        BorderBrush = Theme.Border,
                        BorderThickness = new Thickness(1),
                        CornerRadius = new CornerRadius(9),
                        Padding = new Thickness(12, 8, 8, 8),
                        Margin = new Thickness(0, 0, 0, 6)
                    };
                    var row = new Grid();
                    row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                    row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

                    var text = new TextBlock {
                        Text = chat.Memories[index],
                        Foreground = Theme.Ink,
                        TextWrapping = TextWrapping.Wrap,
                        VerticalAlignment = VerticalAlignment.Center,
                        Margin = new Thickness(0, 0, 8, 0)
                    };
                    Grid.SetColumn(text, 0);
                    row.Children.Add(text);

                    var delBtn = Theme.IconBtn("trash", "删除这条记忆", delegate {
                        var next = new List<string>(chat.Memories);
                        next.RemoveAt(index);
                        try {
                            chat.Save("memories", next);
                            chat.Memories = next;
                            rebuild();
                        } catch (IOException ex) {
                            Alert(dialog, "保存失败", ex.Message);
                        }
                    }, true, 26, 13);
                    Grid.SetColumn(delBtn, 1);
                    row.Children.Add(delBtn);

                    card.Child = row;
                    listPanel.Children.Add(card);
                }
            };

            rebuild();

            var actions = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
            var close = Button("关闭", delegate { dialog.DialogResult = true; }, true);
            close.Margin = new Thickness(0, 2, 0, 2);
            actions.Children.Add(close);
            panel.Children.Add(actions);

            dialog.ShowDialog();
        }

        public static FocusConfig StartFocusDialog(Window owner, string lastGoal, int defaultMinutes, UiState preferences, bool hasVision, bool hasText) {
            var panel = new StackPanel();
            var dialog = Dialog(owner, "开启专注番茄钟", 420, panel);

            panel.Children.Add(FieldLabel("专注时长（分钟）"));
            var presetRow = new StackPanel {
                Orientation = Orientation.Horizontal,
                Margin = new Thickness(0, 0, 0, 8)
            };
            var minutesBox = new TextBox {
                Text = Math.Max(1, Math.Min(180, defaultMinutes)).ToString(),
                Width = 68,
                HorizontalContentAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            };
            int[] presets = { 15, 25, 45, 60 };
            var presetButtons = new List<Button>();
            Action syncPresetHighlight = delegate {
                int current;
                Int32.TryParse(minutesBox.Text.Trim(), out current);
                for (int i = 0; i < presets.Length; i++) {
                    bool match = current == presets[i];
                    presetButtons[i].BorderBrush = match ? Theme.Accent : Theme.Border;
                    presetButtons[i].Foreground = match ? Theme.Accent : Theme.Ink;
                }
            };
            foreach (int pVal in presets) {
                int mins = pVal;
                var pb = new Button {
                    Content = mins + " 分钟",
                    Style = Theme.StyleOf("PillButtonStyle"),
                    Margin = new Thickness(0, 0, 6, 0),
                    Padding = new Thickness(10, 4, 10, 4)
                };
                pb.Click += delegate {
                    minutesBox.Text = mins.ToString();
                    syncPresetHighlight();
                };
                presetButtons.Add(pb);
                presetRow.Children.Add(pb);
            }
            minutesBox.TextChanged += delegate { syncPresetHighlight(); };
            syncPresetHighlight();
            presetRow.Children.Add(minutesBox);
            panel.Children.Add(presetRow);

            var breaks = new Grid { Margin = new Thickness(0, 4, 0, 2) };
            breaks.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            breaks.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            var shortBox = new TextBox { Text = (preferences.ShortBreak > 0 ? preferences.ShortBreak : 5).ToString() };
            var longBox = new TextBox { Text = (preferences.LongBreak > 0 ? preferences.LongBreak : 15).ToString() };
            var shortCol = new StackPanel { Margin = new Thickness(0, 0, 6, 0) };
            shortCol.Children.Add(FieldLabel("短休息（分钟）"));
            shortCol.Children.Add(shortBox);
            Grid.SetColumn(shortCol, 0);
            breaks.Children.Add(shortCol);
            var longCol = new StackPanel { Margin = new Thickness(6, 0, 0, 0) };
            longCol.Children.Add(FieldLabel("每 4 轮长休息（分钟）"));
            longCol.Children.Add(longBox);
            Grid.SetColumn(longCol, 1);
            breaks.Children.Add(longCol);
            panel.Children.Add(breaks);
            panel.Children.Add(MutedLabel("自动循环，直到手动暂停或结束。每轮沿用目标和巡检设置，休息期间不巡检。"));
            panel.Children.Add(FieldLabel("专注目标（选填）"));
            var goalBox = new TextBox {
                Text = lastGoal ?? "",
                Margin = new Thickness(0, 0, 0, 4)
            };
            panel.Children.Add(goalBox);
            panel.Children.Add(MutedLabel("例如“写论文”“刷算法题”。留空时按通用规则区分办公/学习与娱乐摸鱼。"));

            panel.Children.Add(FieldLabel("监督与巡检频率"));
            var radioRegular = new RadioButton {
                Content = "常规巡检（5–10 分钟随机抽查）",
                Foreground = Theme.Ink,
                IsChecked = true,
                Margin = new Thickness(0, 2, 0, 4)
            };
            var radioStrict = new RadioButton {
                Content = "严格巡检（3–5 分钟高频抽查）",
                Foreground = Theme.Ink,
                Margin = new Thickness(0, 2, 0, 4)
            };
            var radioSilent = new RadioButton {
                Content = "仅倒计时（不截屏不抽查）",
                Foreground = Theme.Ink,
                Margin = new Thickness(0, 2, 0, 8)
            };
            panel.Children.Add(radioRegular);
            panel.Children.Add(radioStrict);
            panel.Children.Add(radioSilent);

            var scope = new ComboBox { Margin = new Thickness(0,4,0,6) };
            scope.Items.Add(new ComboBoxItem { Content = "轻度 · 只发前台程序名和标题", IsEnabled = hasText });
            scope.Items.Add(new ComboBoxItem { Content = "标准 · 加发前台窗口 OCR 文字（最多 1400 字）", IsEnabled = hasText });
            scope.Items.Add(new ComboBoxItem { Content = "严格 · 加发前台所在整屏截图（含其他窗口）", IsEnabled = hasVision });
            scope.SelectedIndex = hasText ? 1 : -1;
            if (!hasText) radioSilent.IsChecked = true;
            radioRegular.IsEnabled = radioStrict.IsEnabled = hasVision || hasText;
            panel.Children.Add(scope);
            panel.Children.Add(MutedLabel("巡检自动发送目标和所选内容到对应文字或视觉 API。仅倒计时不联网。"));
            panel.Children.Add(FieldLabel("每轮跳过的前台进程名（逗号分隔，不含 .exe）"));
            var excluded = new TextBox { Text = "KeePass, KeePassXC, 1Password, Bitwarden" };
            panel.Children.Add(excluded);
            var minimize = new CheckBox { Content = "允许连续三次分心后最小化前台窗口", Margin = new Thickness(0,8,0,8) };
            panel.Children.Add(minimize);
            Action update = () => scope.IsEnabled = excluded.IsEnabled = minimize.IsEnabled = radioSilent.IsChecked != true;
            radioSilent.Checked += delegate { update(); };
            radioSilent.Unchecked += delegate { update(); };
            update();

            FocusConfig chosen = null;
            var actions = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
            actions.Children.Add(Button("取消", delegate { dialog.DialogResult = false; }));
            var start = Button("开始专注", delegate {
                int mins;
                if (!Int32.TryParse(minutesBox.Text.Trim(), out mins) || mins < 1 || mins > 180) {
                    Alert(dialog, "时长无效", "请输入 1 到 180 之间的整数分钟数。");
                    return;
                }
                int shortMinutes, longMinutes;
                if (!Int32.TryParse(shortBox.Text, out shortMinutes) || !Int32.TryParse(longBox.Text, out longMinutes)
                    || shortMinutes < 1 || shortMinutes > 180 || longMinutes < 1 || longMinutes > 180) {
                    Alert(dialog, "休息时长无效", "请为两种休息输入 1 到 180 之间的整数分钟数。");
                    return;
                }
                int minSec = 300;
                int maxSec = 600;
                if (radioStrict.IsChecked == true) {
                    minSec = 180;
                    maxSec = 300;
                } else if (radioSilent.IsChecked == true) {
                    minSec = 0;
                    maxSec = 0;
                }
                if (maxSec > 0 && scope.SelectedIndex < 0) {
                    Alert(dialog,"请选择巡检范围","请选择发送给模型的内容，或使用仅倒计时。");
                    return;
                }
                chosen = new FocusConfig {
                    TitleOnly = scope.SelectedIndex == 0,
                    FullScreen = scope.SelectedIndex == 2,
                    AllowMinimize = minimize.IsChecked == true,
                    Excluded = (excluded.Text ?? "").Split(new[] { ',', '，', ' ' }, StringSplitOptions.RemoveEmptyEntries),
                    Minutes = mins, ShortBreak = shortMinutes, LongBreak = longMinutes,
                    Goal = (goalBox.Text ?? "").Trim(),
                    MinIntervalSec = minSec,
                    MaxIntervalSec = maxSec
                };
                dialog.DialogResult = true;
            }, true);
            start.IsDefault = true;
            start.Margin = new Thickness(6, 2, 0, 2);
            actions.Children.Add(start);
            panel.Children.Add(actions);

            dialog.Loaded += delegate {
                goalBox.Focus();
                goalBox.SelectAll();
            };

            return dialog.ShowDialog() == true ? chosen : null;
        }

        public static bool ConfirmStopFocus(Window owner, string goal, string remainingClock) {
            var panel = new StackPanel();
            var dialog = Dialog(owner, "结束番茄钟循环", 410, panel);

            string summary = String.IsNullOrWhiteSpace(goal)
                ? "这轮专注还剩 " + remainingClock + " 才结束哦，结束循环将不记录本轮。"
                : "「" + goal + "」还剩 " + remainingClock + " 才结束哦，结束循环将不记录本轮。";
            panel.Children.Add(new TextBlock {
                Text = summary,
                Foreground = Theme.Ink,
                FontSize = 13.5,
                TextWrapping = TextWrapping.Wrap,
                LineHeight = 21,
                Margin = new Thickness(0, 2, 0, 10)
            });

            panel.Children.Add(FieldLabel("写下放弃理由（至少 4 个字，或等 5 秒冷静倒数）"));
            var reasonBox = new TextBox { Margin = new Thickness(0, 0, 0, 14) };
            panel.Children.Add(reasonBox);

            var actions = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
            var keepBtn = Button("继续专注", delegate { dialog.DialogResult = false; }, true);
            keepBtn.IsDefault = true;

            int cooldown = 5;
            var quitBtn = Button("冷静一下 (" + cooldown + "s)", delegate { dialog.DialogResult = true; });
            quitBtn.IsEnabled = false;
            quitBtn.Foreground = Theme.Danger;
            quitBtn.Margin = new Thickness(0, 2, 8, 2);

            Action syncQuitButton = delegate {
                bool unlocked = cooldown <= 0 || (reasonBox.Text ?? "").Trim().Length >= 4;
                quitBtn.IsEnabled = unlocked;
                quitBtn.Content = unlocked ? "结束循环" : "冷静一下 (" + cooldown + "s)";
            };

            reasonBox.TextChanged += delegate { syncQuitButton(); };

            var timer = new System.Windows.Threading.DispatcherTimer {
                Interval = TimeSpan.FromSeconds(1)
            };
            timer.Tick += delegate {
                if (cooldown > 0) cooldown--;
                syncQuitButton();
                if (cooldown <= 0) timer.Stop();
            };
            timer.Start();
            dialog.Closed += delegate { timer.Stop(); };

            actions.Children.Add(quitBtn);
            actions.Children.Add(keepBtn);
            panel.Children.Add(actions);

            return dialog.ShowDialog() == true;
        }

        public static void ShowExcerpt(Window owner, string windowTitle, WindowReadResult result) {
            var panel = new StackPanel();
            var dialog = Dialog(owner, "已读取窗口原文", 540, panel);
            string badgeText = result.UsedOcr
                ? "来源：本地 OCR 识别 · 共 " + result.LineCount + " 行（换行与排版可能存在误差，请以原窗口为准）"
                : "来源：UI 正文直读 · 共 " + result.LineCount + " 行（保留原窗口换行）";
            panel.Children.Add(new Border {
                Background = result.UsedOcr ? Theme.DangerSoft : Theme.AccentSoft,
                BorderBrush = result.UsedOcr ? Theme.Danger : Theme.AccentSoftBorder,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(8),
                Padding = new Thickness(10, 6, 10, 6),
                Margin = new Thickness(0, 0, 0, 8),
                Child = new TextBlock {
                    Text = badgeText,
                    FontSize = 12,
                    Foreground = result.UsedOcr ? Theme.Danger : Theme.AccentInk,
                    TextWrapping = TextWrapping.Wrap
                }
            });
            panel.Children.Add(MutedLabel("窗口：" + (String.IsNullOrWhiteSpace(windowTitle) ? "当前陪读窗口" : windowTitle)));

            var numbered = new System.Text.StringBuilder();
            string[] lines = (result.Text ?? "").Split('\n');
            for (int i = 0; i < lines.Length; i++) {
                numbered.Append((i + 1).ToString("00"));
                numbered.Append(" │ ");
                numbered.AppendLine(lines[i]);
            }
            panel.Children.Add(new TextBox {
                Text = numbered.ToString().TrimEnd('\r', '\n'),
                IsReadOnly = true,
                FontFamily = Theme.MonoFont,
                FontSize = 12.5 * Theme.ReadScale,
                TextWrapping = TextWrapping.NoWrap,
                MaxHeight = 360,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Auto
            });

            var actions = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 12, 0, 0) };
            actions.Children.Add(Button("复制原文", delegate { MarkdownView.CopyText(result.Text ?? ""); }));
            var close = Button("关闭", delegate { dialog.DialogResult = true; }, true);
            close.Margin = new Thickness(6, 2, 0, 2);
            actions.Children.Add(close);
            panel.Children.Add(actions);
            dialog.ShowDialog();
        }

        public static void PreviewImage(Window owner, string fullPath, string caption) {
            var panel = new StackPanel();
            var dialog = Dialog(owner, "查看历史截图", 720, panel);
            if (!String.IsNullOrWhiteSpace(caption)) {
                panel.Children.Add(new Border {
                    Background = Theme.Sidebar,
                    BorderBrush = Theme.Border,
                    BorderThickness = new Thickness(1),
                    CornerRadius = new CornerRadius(8),
                    Padding = new Thickness(10, 5, 10, 5),
                    HorizontalAlignment = HorizontalAlignment.Left,
                    Margin = new Thickness(0, 0, 0, 10),
                    Child = new TextBlock { Text = caption, FontSize = 12.5, Foreground = Theme.Ink }
                });
            }
            var bmp = new BitmapImage();
            using (var ms = new MemoryStream(File.ReadAllBytes(fullPath))) {
                bmp.BeginInit();
                bmp.CacheOption = BitmapCacheOption.OnLoad;
                bmp.StreamSource = ms;
                bmp.EndInit();
                bmp.Freeze();
            }
            var img = new Image { Source = bmp, MaxHeight = 460, Stretch = Stretch.Uniform };
            RenderOptions.SetBitmapScalingMode(img, BitmapScalingMode.HighQuality);
            panel.Children.Add(new Border {
                Background = Theme.CodeBg,
                BorderBrush = Theme.Border,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(10),
                Padding = new Thickness(6),
                Margin = new Thickness(0, 0, 0, 12),
                Child = img
            });
            var actions = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
            actions.Children.Add(Button("打开所在目录", delegate {
                try { System.Diagnostics.Process.Start("explorer.exe", "/select,\"" + fullPath + "\""); } catch (Exception) { }
            }));
            var close = Button("关闭", delegate { dialog.DialogResult = true; }, true);
            close.Margin = new Thickness(6, 2, 0, 2);
            actions.Children.Add(close);
            panel.Children.Add(actions);
            dialog.ShowDialog();
        }

        public static void ShowGuide(Window owner) {
            var panel = new StackPanel();
            var dialog = Dialog(owner, "小丝侑功能速查", 540, panel);
            panel.Children.Add(new TextBlock {
                Text = "quick guide · controls & shortcuts",
                FontFamily = Theme.KickerFont,
                FontStyle = FontStyles.Italic,
                FontSize = 11.5,
                Foreground = Theme.AccentInk,
                Margin = new Thickness(0, 0, 0, 2)
            });
            panel.Children.Add(MutedLabel("点击输入框下方按钮即可调用对应功能；聊天记录里也保留了缩略图与窗口原文回查入口。"));

            AddGuideRow(panel, "sparkle", "深入思考", "勾选后开启模型深度推理，回复顶部会保留可折叠的「已思考 X.X 秒」过程。");
            AddGuideRow(panel, "window", "一起看 / 查看原文", "选定记事本、浏览器或 PDF 后提问会读取正文；陪读条点「查看原文」可核对真实行数与来源（UI 直读 / 本地 OCR）。");
            AddGuideRow(panel, "camera", "看图（含粘贴/拖拽）", "点击框选屏幕区域或截取陪读窗口，也支持 Ctrl+V 粘贴截图和拖入文件；发送后的缩略图会保留在消息里，点击可放大。");
            AddGuideRow(panel, "smile", "动作", "打开表情与动作面板立即让桌宠表演，或直接发送「跳一下」「伸懒腰」「吃块糕点」「玩道具」。");
            AddGuideRow(panel, "slash", "短语（含 /润色）", "快速插入 /总结当前窗口、/解释代码、/润色（支持 /润色 正式、/润色 简洁）。示例：/润色 简洁 这段话有点啰嗦…");
            AddGuideRow(panel, "terminal", "电脑助手与 ADMIN 模式", "普通模式：输入任务 → 点「电脑助手」→ 选工作目录 →「生成计划」→ 核对后「授权并加入队列」。右侧「ADMIN」开关按对话独立仅存内存，开启后新任务可直接「执行（ADMIN）」入队，支持应用发现、跨窗、跨目录指定文件和可验证 PowerShell/Git Bash 命令；外发、发布、永删、付款仍必经逐次确认。Ctrl+Alt+D 单独关闭本对话 ADMIN，Ctrl+Alt+Esc 全部急停。");
            AddGuideRow(panel, "search", "顶栏与快捷键", "图钉切换聊天窗置顶（默认不遮挡其他窗口）；「Aa」切换大号/特大字号与高对比度；Ctrl+F 搜索并高亮跳转；Alt+Space 呼出/隐藏聊天窗；Ctrl+Alt+Esc 电脑助手急停。");

            var actions = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 10, 0, 0) };
            actions.Children.Add(Button("知道了", delegate { dialog.DialogResult = true; }, true));
            panel.Children.Add(actions);
            dialog.ShowDialog();
        }

        static void AddGuideRow(StackPanel parent, string iconName, string title, string desc) {
            var card = new Border {
                Background = Theme.Surface,
                BorderBrush = Theme.Border,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(10),
                Padding = new Thickness(12, 9, 12, 9),
                Margin = new Thickness(0, 0, 0, 6)
            };
            var grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            var iconBox = new Border {
                Width = 28,
                Height = 28,
                CornerRadius = new CornerRadius(7),
                Background = Theme.AccentSoft,
                Margin = new Thickness(0, 1, 10, 0),
                VerticalAlignment = VerticalAlignment.Top,
                Child = Theme.Icon(iconName, 14, Theme.AccentInk)
            };
            Grid.SetColumn(iconBox, 0);
            grid.Children.Add(iconBox);
            var textCol = new StackPanel();
            textCol.Children.Add(new TextBlock { Text = title, FontSize = 13, FontWeight = FontWeights.SemiBold, Foreground = Theme.Ink });
            textCol.Children.Add(new TextBlock { Text = desc, FontSize = 12, Foreground = Theme.Muted, TextWrapping = TextWrapping.Wrap, LineHeight = 18, Margin = new Thickness(0, 2, 0, 0) });
            Grid.SetColumn(textCol, 1);
            grid.Children.Add(textCol);
            card.Child = grid;
            parent.Children.Add(card);
        }
    }
}
