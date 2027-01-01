// 皮肤编辑器角色扩展：新建独立角色/服装向导、身份与人设/头像/道具编辑及 CharacterManager 安装。
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Win32;

namespace Xiaosiyou {
    sealed partial class SkinEditorWindow {
        static readonly Regex RoleIdRegex = new Regex("^[a-z][a-z0-9_-]{0,47}$", RegexOptions.Compiled);

        Image roleAvatarImage;
        TextBlock roleAvatarEmptyText;
        Button clearAvatarBtn;
        StackPanel roleCharOnlyPanel;
        TextBox propNameBox;
        TextBox propReplyBox;
        TextBlock personaSummaryText;
        TextBlock roleCustomCountText;

        sealed class NewPackageRequest {
            public string Mode; // "character" | "outfit" | "legacy"
            public string CharacterId;
            public string OutfitId;
            public string Name;
            public string BaseOutfit;
            public BitmapSource Idle;
        }

        sealed class RoleTargetOption {
            public readonly string Id;
            public readonly string Label;
            public readonly bool Installed;
            public RoleTargetOption(string id, string label, bool installed) {
                Id = id;
                Label = label;
                Installed = installed;
            }
            public override string ToString() { return Label; }
        }

        static bool IsValidRoleId(string value) {
            return !String.IsNullOrEmpty(value) && RoleIdRegex.IsMatch(value);
        }

        Border BuildRoleSectionCard() {
            var card = new Border {
                Background = Theme.Surface,
                BorderBrush = Theme.Border,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(11),
                Padding = new Thickness(12, 10, 12, 12),
                Margin = new Thickness(0, 10, 0, 0),
                Visibility = Visibility.Collapsed
            };
            var stack = new StackPanel();

            stack.Children.Add(new TextBlock {
                Text = "角色身份与扩展",
                FontFamily = Theme.SerifFont,
                FontSize = 14,
                FontWeight = FontWeights.SemiBold,
                Foreground = Theme.Ink,
                Margin = new Thickness(0, 0, 0, 8)
            });

            // 头像设置（120x120 可选）
            stack.Children.Add(MakeFieldLabel("角色头像（可选，120×120 PNG）"));
            var avatarRow = new Grid { Margin = new Thickness(0, 0, 0, 10) };
            avatarRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            avatarRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            roleAvatarImage = new Image {
                Stretch = Stretch.UniformToFill,
                Visibility = Visibility.Collapsed
            };
            RenderOptions.SetBitmapScalingMode(roleAvatarImage, BitmapScalingMode.HighQuality);
            roleAvatarEmptyText = new TextBlock {
                Text = "默认",
                FontSize = 11,
                Foreground = Theme.Muted,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            };
            var avatarBox = new Grid();
            avatarBox.Children.Add(roleAvatarEmptyText);
            avatarBox.Children.Add(roleAvatarImage);
            var avatarFrame = new Border {
                Width = 46,
                Height = 46,
                CornerRadius = new CornerRadius(10),
                Background = Theme.CodeBg,
                BorderBrush = Theme.BorderStrong,
                BorderThickness = new Thickness(1),
                ClipToBounds = true,
                Margin = new Thickness(0, 0, 10, 0),
                Child = avatarBox
            };
            Grid.SetColumn(avatarFrame, 0);
            avatarRow.Children.Add(avatarFrame);

            var avatarBtns = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            var avatarBtnRow = new StackPanel { Orientation = Orientation.Horizontal };
            var importAvatarBtn = new Button {
                Content = "导入头像",
                Style = Theme.StyleOf("SecondaryButtonStyle"),
                FontSize = 12,
                Padding = new Thickness(9, 4, 9, 4),
                Margin = new Thickness(0, 0, 6, 0),
                ToolTip = "导入 120×120 PNG 作为聊天与列表头像"
            };
            importAvatarBtn.Click += delegate { ImportRoleAvatar(); };
            clearAvatarBtn = new Button {
                Content = "清除",
                Style = Theme.StyleOf("GhostButtonStyle"),
                FontSize = 12,
                Padding = new Thickness(8, 4, 8, 4),
                ToolTip = "清除自定义头像，改为默认待机图裁切"
            };
            clearAvatarBtn.Click += delegate { ClearRoleAvatar(); };
            avatarBtnRow.Children.Add(importAvatarBtn);
            avatarBtnRow.Children.Add(clearAvatarBtn);
            avatarBtns.Children.Add(avatarBtnRow);
            avatarBtns.Children.Add(new TextBlock {
                Text = "未导入时自动裁切待机图头部",
                FontSize = 10.5,
                Foreground = Theme.Muted,
                Margin = new Thickness(0, 4, 0, 0)
            });
            Grid.SetColumn(avatarBtns, 1);
            avatarRow.Children.Add(avatarBtns);
            stack.Children.Add(avatarRow);

            // 主包专属：专属道具与默认人设
            roleCharOnlyPanel = new StackPanel();
            roleCharOnlyPanel.Children.Add(MakeFieldLabel("专属道具名称（可选）"));
            propNameBox = new TextBox {
                FontSize = 12.5,
                Padding = new Thickness(8, 5, 8, 5),
                Margin = new Thickness(0, 0, 0, 8),
                ToolTip = "角色中键互动时的专属道具名称"
            };
            propNameBox.TextChanged += OnRoleDetailTextChanged;
            roleCharOnlyPanel.Children.Add(propNameBox);

            roleCharOnlyPanel.Children.Add(MakeFieldLabel("专属道具回应（可选）"));
            propReplyBox = new TextBox {
                FontSize = 12.5,
                Padding = new Thickness(8, 5, 8, 5),
                Margin = new Thickness(0, 0, 0, 8),
                ToolTip = "触发专属道具时的气泡回应台词"
            };
            propReplyBox.TextChanged += OnRoleDetailTextChanged;
            roleCharOnlyPanel.Children.Add(propReplyBox);

            var personaRow = new DockPanel { Margin = new Thickness(0, 0, 0, 10) };
            var editPersonaBtn = new Button {
                Content = "编辑人设…",
                Style = Theme.StyleOf("SecondaryButtonStyle"),
                FontSize = 12,
                Padding = new Thickness(10, 4, 10, 4),
                VerticalAlignment = VerticalAlignment.Center
            };
            editPersonaBtn.Click += delegate { ShowPersonaDialog(); };
            DockPanel.SetDock(editPersonaBtn, Dock.Right);
            personaRow.Children.Add(editPersonaBtn);

            var personaInfo = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) };
            personaInfo.Children.Add(new TextBlock {
                Text = "默认人设 (persona.md)",
                FontSize = 12,
                FontWeight = FontWeights.SemiBold,
                Foreground = Theme.Ink
            });
            personaSummaryText = new TextBlock {
                Text = "未填写",
                FontSize = 11,
                Foreground = Theme.Muted,
                TextTrimming = TextTrimming.CharacterEllipsis
            };
            personaInfo.Children.Add(personaSummaryText);
            personaRow.Children.Add(personaInfo);
            roleCharOnlyPanel.Children.Add(personaRow);
            stack.Children.Add(roleCharOnlyPanel);

            // 自定义动作快捷入口
            var divider = new Border {
                Height = 1,
                Background = Theme.Border,
                Margin = new Thickness(0, 0, 0, 9)
            };
            stack.Children.Add(divider);

            var actionSummaryRow = new DockPanel { Margin = new Thickness(0, 0, 0, 7) };
            roleCustomCountText = new TextBlock {
                Text = "0 个动作",
                FontFamily = Theme.MonoFont,
                FontSize = 11.5,
                Foreground = Theme.Muted,
                VerticalAlignment = VerticalAlignment.Center
            };
            DockPanel.SetDock(roleCustomCountText, Dock.Right);
            actionSummaryRow.Children.Add(roleCustomCountText);
            actionSummaryRow.Children.Add(new TextBlock {
                Text = "自定义动作",
                FontSize = 12.5,
                FontWeight = FontWeights.SemiBold,
                Foreground = Theme.Ink,
                VerticalAlignment = VerticalAlignment.Center
            });
            stack.Children.Add(actionSummaryRow);

            var actionBtns = new Grid();
            actionBtns.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            actionBtns.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(6) });
            actionBtns.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            var addCustomBtn = new Button {
                Content = "新增动作…",
                Style = Theme.StyleOf("PrimaryButtonStyle"),
                FontSize = 12,
                Padding = new Thickness(6, 6, 6, 6),
                ToolTip = "导入新自定义动作图集并配置口令与时长"
            };
            addCustomBtn.Click += delegate { ShowCustomActionsDialog(null, true); };

            var manageCustomBtn = new Button {
                Content = "管理与预览…",
                Style = Theme.StyleOf("SecondaryButtonStyle"),
                FontSize = 12,
                Padding = new Thickness(6, 6, 6, 6),
                ToolTip = "打开自定义动作编辑与调试预览窗口"
            };
            manageCustomBtn.Click += delegate { ShowCustomActionsDialog(null, false); };

            Grid.SetColumn(addCustomBtn, 0);
            Grid.SetColumn(manageCustomBtn, 2);
            actionBtns.Children.Add(addCustomBtn);
            actionBtns.Children.Add(manageCustomBtn);
            stack.Children.Add(actionBtns);

            card.Child = stack;
            return card;
        }

        void SyncRoleMetaControls() {
            bool isRole = doc != null && doc.IsRole;
            bool isChar = doc != null && doc.IsCharacter;
            bool isExt = doc != null && doc.IsExtension;

            if (roleTypeBadge != null) {
                roleTypeBadge.Visibility = isRole ? Visibility.Visible : Visibility.Collapsed;
                if (isRole) roleTypeBadgeText.Text = isChar ? "角色主包" : "独立服装";
            }

            if (metaCardTitleText != null)
                metaCardTitleText.Text = isChar ? "角色属性" : (isExt ? "服装属性" : "皮肤属性");
            if (nameFieldLabel != null)
                nameFieldLabel.Text = isChar ? "角色名称" : (isExt ? "服装名称" : "皮肤名称");

            if (versionFieldLabel != null) versionFieldLabel.Visibility = isRole ? Visibility.Visible : Visibility.Collapsed;
            if (versionBox != null) versionBox.Visibility = isRole ? Visibility.Visible : Visibility.Collapsed;

            if (fallbackFieldLabel != null) fallbackFieldLabel.Visibility = isRole ? Visibility.Collapsed : Visibility.Visible;
            if (fallbackBox != null) fallbackBox.Visibility = isRole ? Visibility.Collapsed : Visibility.Visible;
            if (roleFallbackLock != null) roleFallbackLock.Visibility = isRole ? Visibility.Visible : Visibility.Collapsed;

            if (roleIdentityText != null) {
                if (isRole) {
                    roleIdentityText.Text = (isChar ? "角色 ID: " : "目标角色: ") + (doc.CharacterId ?? "")
                        + " · 服装 ID: " + (doc.OutfitId ?? "");
                    roleIdentityText.Visibility = Visibility.Visible;
                } else {
                    roleIdentityText.Text = "";
                    roleIdentityText.Visibility = Visibility.Collapsed;
                }
            }

            UpdateRoleMainWarning();

            if (roleSectionCard != null) roleSectionCard.Visibility = isRole ? Visibility.Visible : Visibility.Collapsed;
            if (roleCharOnlyPanel != null) roleCharOnlyPanel.Visibility = isChar ? Visibility.Visible : Visibility.Collapsed;

            if (isRole) {
                UpdateRoleAvatarUi();
                if (isChar) {
                    propNameBox.Text = doc.PropName ?? "";
                    propReplyBox.Text = doc.PropReply ?? "";
                    UpdatePersonaSummaryUi();
                } else {
                    propNameBox.Text = "";
                    propReplyBox.Text = "";
                }
            }
        }

        void UpdateRoleMainWarning() {
            if (roleMainMissingText == null) return;
            if (doc != null && doc.IsExtension
                && !String.Equals(doc.CharacterId, "xiaosiyou", StringComparison.OrdinalIgnoreCase)
                && !HasInstalledCharacterMain(skinRootDir, doc.CharacterId)) {
                roleMainMissingText.Text = "目标角色「" + doc.CharacterId + "」尚未安装主包，可先保存，安装主包后才能直接切装。";
                roleMainMissingText.Visibility = Visibility.Visible;
            } else {
                roleMainMissingText.Text = "";
                roleMainMissingText.Visibility = Visibility.Collapsed;
            }
        }

        void UpdateRoleAvatarUi() {
            BitmapSource avatar = doc != null && doc.IsRole ? doc.Avatar : null;
            if (roleAvatarImage != null) {
                roleAvatarImage.Source = avatar;
                roleAvatarImage.Visibility = avatar != null ? Visibility.Visible : Visibility.Collapsed;
            }
            if (roleAvatarEmptyText != null)
                roleAvatarEmptyText.Visibility = avatar == null ? Visibility.Visible : Visibility.Collapsed;
            if (clearAvatarBtn != null)
                clearAvatarBtn.IsEnabled = avatar != null;
        }

        void UpdatePersonaSummaryUi() {
            if (personaSummaryText == null || doc == null) return;
            string text = doc.Persona ?? "";
            string trimmed = text.Trim();
            if (trimmed.Length == 0) {
                personaSummaryText.Text = "未填写（点击编辑）";
                return;
            }
            string firstLine = trimmed;
            int nl = firstLine.IndexOfAny(new char[] { '\r', '\n' });
            if (nl >= 0) firstLine = firstLine.Substring(0, nl).Trim();
            if (firstLine.Length > 18) firstLine = firstLine.Substring(0, 18) + "…";
            personaSummaryText.Text = "已写 " + trimmed.Length + " 字 · " + firstLine;
        }

        void UpdateFooterButtons() {
            if (saveBtn == null || applyBtn == null) return;
            bool isRole = doc != null && doc.IsRole;
            SetActionButtonLabel(saveBtn, isRole ? "安装保存" : "另存皮肤");
            SetActionButtonLabel(applyBtn, isRole ? "安装并应用" : "另存并应用");
            saveBtn.ToolTip = isRole
                ? "通过角色管理器安装保存到 Skins（同 ID 时会先询问是否覆盖）"
                : "在 Skins 目录另存为新皮肤包（不覆盖原皮肤）";
            applyBtn.ToolTip = isRole
                ? "安装保存并立即切换应用（未装主包的独立服装不允许直接切装）"
                : "另存为新皮肤包并立即让小丝侑换上";
        }

        static void SetActionButtonLabel(Button btn, string text) {
            var panel = btn != null ? btn.Content as StackPanel : null;
            if (panel == null) return;
            for (int i = 0; i < panel.Children.Count; i++) {
                var tb = panel.Children[i] as TextBlock;
                if (tb != null) {
                    tb.Text = text;
                    return;
                }
            }
        }

        void OnRoleDetailTextChanged(object sender, TextChangedEventArgs e) {
            if (suppressMetaSync || doc == null || !doc.IsCharacter) return;
            if (sender == propNameBox) doc.PropName = propNameBox.Text;
            else if (sender == propReplyBox) doc.PropReply = propReplyBox.Text;
            UpdateDocumentHeader();
        }

        void ImportRoleAvatar() {
            if (IsBusy || doc == null || !doc.IsRole) return;
            var dlg = new OpenFileDialog {
                Title = "选择角色头像 (120×120 PNG)",
                Filter = "PNG 图片 (*.png)|*.png",
                CheckFileExists = true
            };
            if (dlg.ShowDialog(this) != true) return;
            try {
                BitmapSource avatar = DecodeFixedPng(dlg.FileName, 120, 120, "avatar.png");
                doc.Avatar = avatar;
                UpdateRoleAvatarUi();
                UpdateDocumentHeader();
                SetStatus("已导入 120×120 角色头像。", false);
            } catch (Exception ex) {
                string msg = FormatError(ex);
                SetStatus("导入头像失败：" + msg, true);
                Ui.Alert(this, "导入头像失败", msg);
            }
        }

        void ClearRoleAvatar() {
            if (IsBusy || doc == null || !doc.IsRole || doc.Avatar == null) return;
            doc.Avatar = null;
            UpdateRoleAvatarUi();
            UpdateDocumentHeader();
            SetStatus("已清除自定义头像，将使用待机图默认裁切。", false);
        }

        void ShowPersonaDialog() {
            if (IsBusy || doc == null || !doc.IsCharacter) return;
            preview.Pause();

            var panel = new StackPanel();
            var dialog = Ui.Dialog(this, "编辑角色默认人设 (persona.md)", 560, panel);
            panel.Children.Add(Ui.MutedLabel("用于角色主包的默认人设（Markdown 文本）。用户日后手动修改的个人人设会保存在角色独立数据目录，不会改动主包原稿。"));

            var editor = new TextBox {
                Text = doc.Persona ?? "",
                FontSize = 13,
                Padding = new Thickness(10, 8, 10, 8),
                Height = 300,
                AcceptsReturn = true,
                AcceptsTab = true,
                TextWrapping = TextWrapping.Wrap,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                VerticalContentAlignment = VerticalAlignment.Top,
                Margin = new Thickness(0, 4, 0, 12)
            };
            panel.Children.Add(editor);

            var footer = new DockPanel();
            var importBtn = Ui.Button("从文件导入…", delegate {
                var dlg = new OpenFileDialog {
                    Title = "导入人设文本 (.md / .txt)",
                    Filter = "Markdown 与文本 (*.md;*.txt)|*.md;*.txt|所有文件 (*.*)|*.*",
                    CheckFileExists = true
                };
                if (dlg.ShowDialog(dialog) != true) return;
                try {
                    editor.Text = File.ReadAllText(dlg.FileName, Encoding.UTF8);
                } catch (Exception ex) {
                    Ui.Alert(dialog, "读取文件失败", FormatError(ex));
                }
            });
            DockPanel.SetDock(importBtn, Dock.Left);
            footer.Children.Add(importBtn);

            var rightBtns = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
            rightBtns.Children.Add(Ui.Button("取消", delegate { dialog.DialogResult = false; }));
            var okBtn = Ui.Button("应用人设", delegate { dialog.DialogResult = true; }, true);
            okBtn.Margin = new Thickness(6, 2, 0, 2);
            rightBtns.Children.Add(okBtn);
            footer.Children.Add(rightBtns);
            panel.Children.Add(footer);

            if (dialog.ShowDialog() != true) return;
            doc.Persona = editor.Text ?? "";
            UpdatePersonaSummaryUi();
            UpdateDocumentHeader();
            SetStatus("已更新角色默认人设。", false);
        }

        async void NewSkinOrRole() {
            if (IsBusy) return;
            if (!ConfirmDiscardChanges("新建角色或皮肤")) return;

            NewPackageRequest req = ShowNewPackageDialog(doc != null ? doc.BaseOutfit : initialBaseOutfit);
            if (req == null) return;

            preview.Pause();
            if (req.Mode == "legacy") {
                SetWindowBusy(true, "正在创建「" + BaseOutfitLabel(req.BaseOutfit) + "」皮肤模板…");
                try {
                    string baseKey = req.BaseOutfit;
                    SkinEditorDocument created = await Task.Run<SkinEditorDocument>(delegate { return SkinEditorDocument.Create(baseKey); });
                    if (Dispatcher.HasShutdownStarted || Dispatcher.HasShutdownFinished) return;
                    SetWindowBusy(false, null);
                    AttachDocument(created, "已新建「" + BaseOutfitLabel(baseKey) + "」旧版模板皮肤。", false);
                } catch (Exception ex) {
                    if (!Dispatcher.HasShutdownStarted && !Dispatcher.HasShutdownFinished) {
                        string msg = FormatError(ex);
                        SetWindowBusy(false, null);
                        SetStatus("新建皮肤失败：" + msg, true);
                        Ui.Alert(this, "新建皮肤失败", msg);
                    }
                }
                return;
            }

            string modeLabel = req.Mode == "character" ? "角色主包" : "独立服装";
            SetWindowBusy(true, "正在创建" + modeLabel + "「" + req.Name + "」…");
            try {
                SkinEditorDocument created = await Task.Run<SkinEditorDocument>(delegate {
                    return SkinEditorDocument.CreateRole(req.Mode, req.CharacterId, req.OutfitId, req.Name, req.BaseOutfit, req.Idle);
                });
                if (Dispatcher.HasShutdownStarted || Dispatcher.HasShutdownFinished) return;
                SetWindowBusy(false, null);
                AttachDocument(created,
                    "已新建" + modeLabel + "「" + req.Name + "」。缺省标准动作仅显示待机图，可在右侧完善属性与自定义动作。",
                    false);
            } catch (Exception ex) {
                if (!Dispatcher.HasShutdownStarted && !Dispatcher.HasShutdownFinished) {
                    string msg = FormatError(ex);
                    SetWindowBusy(false, null);
                    SetStatus("新建" + modeLabel + "失败：" + msg, true);
                    Ui.Alert(this, "新建" + modeLabel + "失败", msg);
                }
            }
        }

        NewPackageRequest ShowNewPackageDialog(string currentBase) {
            var panel = new StackPanel();
            var dialog = Ui.Dialog(this, "新建角色 / 皮肤包", 500, panel);

            string mode = "character";
            BitmapSource pickedIdle = null;
            string pickedIdleName = null;

            var modeRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 10) };
            var btnChar = MakeDialogModePill("独立角色主包");
            var btnOutfit = MakeDialogModePill("独立角色服装");
            var btnLegacy = MakeDialogModePill("旧版内置模板");
            modeRow.Children.Add(btnChar);
            modeRow.Children.Add(btnOutfit);
            modeRow.Children.Add(btnLegacy);
            panel.Children.Add(modeRow);

            var guideText = new TextBlock {
                FontSize = 12,
                Foreground = Theme.Muted,
                TextWrapping = TextWrapping.Wrap,
                LineHeight = 18
            };
            var guideCard = new Border {
                Background = Theme.CodeBg,
                BorderBrush = Theme.Border,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(8),
                Padding = new Thickness(10, 8, 10, 8),
                Margin = new Thickness(0, 0, 0, 12),
                Child = guideText
            };
            panel.Children.Add(guideCard);

            // 新角色 / 独立服装表单
            var roleForm = new StackPanel();

            var charIdLabel = MakeFieldLabel("角色 ID（小写字母开头，仅含 a-z / 0-9 / _ / -）");
            roleForm.Children.Add(charIdLabel);
            var charIdBox = new TextBox {
                FontFamily = Theme.MonoFont,
                FontSize = 12.5,
                Padding = new Thickness(8, 5, 8, 5),
                Margin = new Thickness(0, 0, 0, 8),
                ToolTip = "如 cloud；主包不可占用 xiaosiyou"
            };
            roleForm.Children.Add(charIdBox);

            var targetRolePanel = new StackPanel { Visibility = Visibility.Collapsed };
            targetRolePanel.Children.Add(MakeFieldLabel("目标角色 ID（选择已有角色或直接输入 ID）"));
            var targetCombo = new ComboBox {
                IsEditable = true,
                FontFamily = Theme.MonoFont,
                FontSize = 12.5,
                Padding = new Thickness(8, 5, 8, 5),
                Margin = new Thickness(0, 0, 0, 4)
            };
            List<RoleTargetOption> targets = BuildRoleTargetOptions();
            for (int i = 0; i < targets.Count; i++) targetCombo.Items.Add(targets[i]);
            if (targets.Count > 0) targetCombo.SelectedIndex = 0;
            targetRolePanel.Children.Add(targetCombo);

            var targetHintText = new TextBlock {
                FontSize = 11,
                Foreground = Theme.Muted,
                Margin = new Thickness(0, 0, 0, 8),
                TextWrapping = TextWrapping.Wrap
            };
            targetRolePanel.Children.Add(targetHintText);
            roleForm.Children.Add(targetRolePanel);

            var outfitIdPanel = new StackPanel();
            var outfitIdLabel = MakeFieldLabel("服装 ID（扩展服装禁止使用 default）");
            outfitIdPanel.Children.Add(outfitIdLabel);
            var outfitIdBox = new TextBox {
                FontFamily = Theme.MonoFont,
                FontSize = 12.5,
                Padding = new Thickness(8, 5, 8, 5),
                Margin = new Thickness(0, 0, 0, 8),
                ToolTip = "如 rain、winter；不可为 default"
            };
            outfitIdPanel.Children.Add(outfitIdBox);
            roleForm.Children.Add(outfitIdPanel);

            var nameLabel = MakeFieldLabel("角色名称");
            roleForm.Children.Add(nameLabel);
            var roleNameBox = new TextBox {
                FontSize = 12.5,
                Padding = new Thickness(8, 5, 8, 5),
                Margin = new Thickness(0, 0, 0, 8)
            };
            roleForm.Children.Add(roleNameBox);

            roleForm.Children.Add(MakeFieldLabel("物理与界面配色参考（不回退其图像）"));
            var baseCombo = new ComboBox {
                FontSize = 12.5,
                Padding = new Thickness(8, 5, 8, 5),
                Margin = new Thickness(0, 0, 0, 10)
            };
            int defaultBaseIdx = 0;
            int idxCounter = 0;
            foreach (KeyValuePair<string, string> pair in SkinPack.BaseNames) {
                baseCombo.Items.Add(new ComboBoxItem { Content = pair.Value + " (" + pair.Key + ")", Tag = pair.Key });
                if (String.Equals(pair.Key, currentBase, StringComparison.OrdinalIgnoreCase)) defaultBaseIdx = idxCounter;
                idxCounter++;
            }
            baseCombo.SelectedIndex = defaultBaseIdx;
            roleForm.Children.Add(baseCombo);

            roleForm.Children.Add(MakeFieldLabel("必需：待机图 idle.png（192×208 透明 PNG）"));
            var idleRow = new Grid { Margin = new Thickness(0, 0, 0, 10) };
            idleRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            idleRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            idleRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var idlePreviewImg = new Image { Width = 48, Height = 52, Stretch = Stretch.Uniform };
            RenderOptions.SetBitmapScalingMode(idlePreviewImg, BitmapScalingMode.HighQuality);
            var idlePreviewBox = new Border {
                Width = 52,
                Height = 56,
                CornerRadius = new CornerRadius(8),
                Background = Theme.CodeBg,
                BorderBrush = Theme.BorderStrong,
                BorderThickness = new Thickness(1),
                Margin = new Thickness(0, 0, 10, 0),
                Child = idlePreviewImg
            };
            Grid.SetColumn(idlePreviewBox, 0);
            idleRow.Children.Add(idlePreviewBox);

            var idleStatusText = new TextBlock {
                Text = "尚未选择 idle.png（只需这一张图即可创建）",
                FontSize = 12,
                Foreground = Theme.Muted,
                TextWrapping = TextWrapping.Wrap,
                VerticalAlignment = VerticalAlignment.Center
            };
            Grid.SetColumn(idleStatusText, 1);
            idleRow.Children.Add(idleStatusText);

            var pickIdleBtn = Ui.Button("选择 idle.png…", delegate {
                var dlg = new OpenFileDialog {
                    Title = "选择待机图 (192×208 PNG)",
                    Filter = "PNG 图片 (*.png)|*.png",
                    CheckFileExists = true
                };
                if (dlg.ShowDialog(dialog) != true) return;
                try {
                    byte[] bytes = File.ReadAllBytes(dlg.FileName);
                    BitmapSource bmp = SkinEditorBitmap.Decode(bytes, null);
                    pickedIdle = bmp;
                    pickedIdleName = Path.GetFileName(dlg.FileName);
                    idlePreviewImg.Source = bmp;
                    idleStatusText.Text = "已就绪：" + pickedIdleName + "（192×208）";
                    idleStatusText.Foreground = Theme.AccentInk;
                } catch (Exception ex) {
                    Ui.Alert(dialog, "idle.png 校验失败", FormatError(ex));
                }
            });
            pickIdleBtn.Margin = new Thickness(8, 0, 0, 0);
            pickIdleBtn.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn(pickIdleBtn, 2);
            idleRow.Children.Add(pickIdleBtn);
            roleForm.Children.Add(idleRow);

            panel.Children.Add(roleForm);

            // 旧版模板选择列表
            var legacyList = new ListBox {
                Style = Theme.StyleOf("CleanListBoxStyle"),
                Margin = new Thickness(0, 2, 0, 12),
                Visibility = Visibility.Collapsed
            };
            ListBoxItem initialLegacyItem = null;
            foreach (KeyValuePair<string, string> pair in SkinPack.BaseNames) {
                var row = new DockPanel();
                var code = new TextBlock {
                    Text = pair.Key,
                    FontFamily = Theme.MonoFont,
                    FontSize = 11.5,
                    Foreground = Theme.Muted,
                    VerticalAlignment = VerticalAlignment.Center
                };
                DockPanel.SetDock(code, Dock.Right);
                row.Children.Add(code);
                row.Children.Add(new TextBlock {
                    Text = pair.Value,
                    FontSize = 13.5,
                    VerticalAlignment = VerticalAlignment.Center
                });
                var item = new ListBoxItem {
                    Style = Theme.StyleOf("CardListBoxItemStyle"),
                    Content = row,
                    Tag = pair.Key
                };
                legacyList.Items.Add(item);
                if (String.Equals(pair.Key, currentBase, StringComparison.OrdinalIgnoreCase)) initialLegacyItem = item;
            }
            legacyList.SelectedItem = initialLegacyItem ?? (legacyList.Items.Count > 0 ? legacyList.Items[0] : null);
            panel.Children.Add(legacyList);

            var errorText = new TextBlock {
                FontSize = 11.5,
                Foreground = Theme.Danger,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 0, 0, 10),
                Visibility = Visibility.Collapsed
            };
            panel.Children.Add(errorText);

            Action updateTargetHint = delegate {
                string tid = ExtractTargetRoleId(targetCombo);
                if (String.IsNullOrEmpty(tid)) {
                    targetHintText.Text = "请输入目标角色 ID（如 xiaosiyou 或已有角色 ID）。";
                    targetHintText.Foreground = Theme.Muted;
                } else if (String.Equals(tid, "xiaosiyou", StringComparison.OrdinalIgnoreCase)) {
                    targetHintText.Text = "指向内置角色「小丝侑」，保存后可直接应用。";
                    targetHintText.Foreground = Theme.AccentInk;
                } else if (HasInstalledCharacterMain(skinRootDir, tid)) {
                    targetHintText.Text = "目标角色主包已安装，保存后可直接切装。";
                    targetHintText.Foreground = Theme.AccentInk;
                } else {
                    targetHintText.Text = "目标角色「" + tid + "」尚未安装主包：仍可制作保存，但需先安装主包后才能切装。";
                    targetHintText.Foreground = Theme.Muted;
                }
            };
            targetCombo.SelectionChanged += delegate {
                var opt = targetCombo.SelectedItem as RoleTargetOption;
                if (opt != null) {
                    string chosenId = opt.Id;
                    dialog.Dispatcher.BeginInvoke(new Action(delegate {
                        targetCombo.Text = chosenId;
                        updateTargetHint();
                    }));
                } else {
                    updateTargetHint();
                }
            };
            targetCombo.AddHandler(System.Windows.Controls.Primitives.TextBoxBase.TextChangedEvent,
                new TextChangedEventHandler(delegate { updateTargetHint(); }));

            Action syncModeUi = delegate {
                ApplyFilterButtonState(btnChar, mode == "character");
                ApplyFilterButtonState(btnOutfit, mode == "outfit");
                ApplyFilterButtonState(btnLegacy, mode == "legacy");
                errorText.Visibility = Visibility.Collapsed;

                bool isRoleMode = mode != "legacy";
                roleForm.Visibility = isRoleMode ? Visibility.Visible : Visibility.Collapsed;
                legacyList.Visibility = isRoleMode ? Visibility.Collapsed : Visibility.Visible;

                if (mode == "character") {
                    guideText.Text = "1. 填写角色 ID、名称并导入一张 192×208 透明 PNG 待机图即可创建。\n2. 服装 ID 自动设为 default；创建后可在右侧编辑默认人设、头像、道具与自定义动作，缺失动作仅显示待机图。";
                    charIdLabel.Visibility = Visibility.Visible;
                    charIdBox.Visibility = Visibility.Visible;
                    targetRolePanel.Visibility = Visibility.Collapsed;
                    outfitIdPanel.Visibility = Visibility.Collapsed;
                    nameLabel.Text = "角色名称";
                } else if (mode == "outfit") {
                    guideText.Text = "1. 选择目标角色 ID（含内置 xiaosiyou）并填写服装 ID（不可为 default）与名称。\n2. 仅需一张 192×208 透明 PNG 待机图即可创建；服装不能修改角色人设，缺失动作仅显示本服装待机图。";
                    charIdLabel.Visibility = Visibility.Collapsed;
                    charIdBox.Visibility = Visibility.Collapsed;
                    targetRolePanel.Visibility = Visibility.Visible;
                    outfitIdPanel.Visibility = Visibility.Visible;
                    nameLabel.Text = "服装名称";
                    updateTargetHint();
                } else {
                    guideText.Text = "基于小丝侑内置四套服装生成旧版兼容模板（含 34 套标准动作图，支持直接改色与回退基底）。";
                }
            };

            btnChar.Click += delegate { mode = "character"; syncModeUi(); };
            btnOutfit.Click += delegate { mode = "outfit"; syncModeUi(); };
            btnLegacy.Click += delegate { mode = "legacy"; syncModeUi(); };
            syncModeUi();

            NewPackageRequest result = null;
            var actions = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
            actions.Children.Add(Ui.Button("取消", delegate { dialog.DialogResult = false; }));
            var okBtn = Ui.Button("创建", delegate {
                errorText.Visibility = Visibility.Collapsed;
                if (mode == "legacy") {
                    var selected = legacyList.SelectedItem as ListBoxItem;
                    string baseKey = selected != null ? (selected.Tag as string) : null;
                    if (String.IsNullOrEmpty(baseKey)) return;
                    result = new NewPackageRequest { Mode = "legacy", BaseOutfit = baseKey };
                    dialog.DialogResult = true;
                    return;
                }

                string cid = mode == "character"
                    ? (charIdBox.Text ?? "").Trim()
                    : ExtractTargetRoleId(targetCombo);
                string oid = mode == "character" ? "default" : (outfitIdBox.Text ?? "").Trim();
                string displayName = (roleNameBox.Text ?? "").Trim();
                var baseItem = baseCombo.SelectedItem as ComboBoxItem;
                string baseOutfit = baseItem != null ? (baseItem.Tag as string) : "original";

                string err = ValidateNewRoleRequest(mode, cid, oid, displayName, pickedIdle);
                if (err != null) {
                    errorText.Text = err;
                    errorText.Visibility = Visibility.Visible;
                    return;
                }

                result = new NewPackageRequest {
                    Mode = mode,
                    CharacterId = cid,
                    OutfitId = oid,
                    Name = displayName,
                    BaseOutfit = NormalizeBaseOutfit(baseOutfit),
                    Idle = pickedIdle
                };
                dialog.DialogResult = true;
            }, true);
            okBtn.Margin = new Thickness(6, 2, 0, 2);
            actions.Children.Add(okBtn);
            panel.Children.Add(actions);

            legacyList.MouseDoubleClick += delegate {
                if (mode == "legacy" && legacyList.SelectedItem != null) okBtn.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            };

            return dialog.ShowDialog() == true ? result : null;
        }

        static Button MakeDialogModePill(string label) {
            return new Button {
                Content = label,
                Style = Theme.StyleOf("PillButtonStyle"),
                Padding = new Thickness(12, 5, 12, 5),
                Margin = new Thickness(0, 0, 6, 0),
                FontSize = 12
            };
        }

        static string ValidateNewRoleRequest(string mode, string cid, string oid, string name, BitmapSource idle) {
            if (!IsValidRoleId(cid))
                return "角色 ID 无效：必须以小写字母开头，仅含小写字母/数字/_/-，长度 1~48。";
            if (mode == "character" && String.Equals(cid, "xiaosiyou", StringComparison.OrdinalIgnoreCase))
                return "角色主包不能占用内置角色 ID「xiaosiyou」。";
            if (mode == "outfit") {
                if (!IsValidRoleId(oid))
                    return "服装 ID 无效：必须以小写字母开头，仅含小写字母/数字/_/-，长度 1~48。";
                if (String.Equals(oid, "default", StringComparison.OrdinalIgnoreCase))
                    return "独立服装 ID 禁止使用 default（default 为角色主包保留）。";
            }
            if (String.IsNullOrWhiteSpace(name))
                return mode == "character" ? "请填写角色名称。" : "请填写服装名称。";
            if (idle == null)
                return "请先选择一张 192×208 透明 PNG 作为待机图 (idle.png)。";
            return null;
        }

        static string ExtractTargetRoleId(ComboBox combo) {
            if (combo == null) return "";
            var opt = combo.SelectedItem as RoleTargetOption;
            string text = (combo.Text ?? "").Trim();
            if (opt != null && String.Equals(text, opt.Label, StringComparison.Ordinal))
                return opt.Id;
            return text;
        }

        List<RoleTargetOption> BuildRoleTargetOptions() {
            var list = new List<RoleTargetOption>();
            list.Add(new RoleTargetOption("xiaosiyou", "xiaosiyou — 小丝侑（内置）", true));
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            seen.Add("xiaosiyou");

            List<SkinPack> packs = DiscoverPacksQuietly(skinRootDir);
            for (int i = 0; i < packs.Count; i++) {
                SkinPack p = packs[i];
                if (p == null || !p.IsCharacter || String.IsNullOrWhiteSpace(p.CharacterId)) continue;
                if (!seen.Add(p.CharacterId)) continue;
                list.Add(new RoleTargetOption(p.CharacterId, p.CharacterId + " — " + p.Name + "（已装主包）", true));
            }
            return list;
        }

        async void InstallRoleAsync(bool applyNow) {
            if (IsBusy || doc == null || !doc.IsRole) return;
            if (!EnsureValidSkinName()) return;

            string ver = (doc.Version ?? "").Trim();
            if (ver.Length == 0) {
                ver = "1.0";
                doc.Version = ver;
                suppressMetaSync = true;
                versionBox.Text = ver;
                suppressMetaSync = false;
            }

            preview.Pause();
            SetWindowBusy(true, applyNow ? "正在安装并应用角色包…" : "正在安装保存角色包…");
            SkinEditorDocument current = doc;
            string root = skinRootDir;
            SkinPack saved = null;

            try {
                string conflictMsg = null;
                try {
                    saved = await Task.Run<SkinPack>(delegate { return CharacterManager.Install(root, current, false); });
                } catch (Exception firstEx) {
                    if (Dispatcher.HasShutdownStarted || Dispatcher.HasShutdownFinished) return;
                    string firstMsg = FormatError(firstEx);
                    bool conflict = IsSameRoleIdInstalled(root, current.CharacterId, current.OutfitId)
                        || LooksLikeConflictError(firstMsg);
                    if (!conflict) throw;
                    conflictMsg = firstMsg;
                }

                // C#5 禁止在 catch 块中 await，将同 ID 覆盖确认与重试放在 catch 外执行。
                if (conflictMsg != null) {
                    if (Dispatcher.HasShutdownStarted || Dispatcher.HasShutdownFinished) return;
                    SetWindowBusy(false, null);
                    string kindText = current.IsCharacter ? "角色主包" : "独立服装";
                    bool overwrite = Ui.Confirm(this, "覆盖已有" + kindText,
                        "已存在相同 ID 的" + kindText + "（" + current.CharacterId + " / " + current.OutfitId + "）。\n"
                        + conflictMsg + "\n\n是否覆盖更新现有包？",
                        "覆盖更新", true);
                    if (!overwrite) {
                        SetStatus("已取消安装保存。", false);
                        return;
                    }

                    SetWindowBusy(true, "正在覆盖更新" + kindText + "…");
                    saved = await Task.Run<SkinPack>(delegate { return CharacterManager.Install(root, current, true); });
                }

                if (Dispatcher.HasShutdownStarted || Dispatcher.HasShutdownFinished) return;
                current.MarkInstalled();
                SetWindowBusy(false, null);
                UpdateDocumentHeader();
                UpdateRoleMainWarning();

                bool canApply = applyNow;
                bool blockedByMissingMain = false;
                if (applyNow && saved != null && saved.IsExtension
                    && !String.Equals(saved.CharacterId, "xiaosiyou", StringComparison.OrdinalIgnoreCase)
                    && !HasInstalledCharacterMain(root, saved.CharacterId)) {
                    canApply = false;
                    blockedByMissingMain = true;
                }

                if (onSaved != null) onSaved(saved, canApply);
                RenderSelectedAction(true);

                string savedName = saved != null && !String.IsNullOrWhiteSpace(saved.Name) ? saved.Name : current.Name;
                if (blockedByMissingMain) {
                    SetStatus("已安装服装「" + savedName + "」，因目标角色主包未安装未直接切装。", false);
                    Ui.Alert(this, "暂不允许直接切装",
                        "独立服装「" + savedName + "」已安装保存，但目标角色「" + saved.CharacterId + "」尚未安装主包，不允许直接切装。\n请先安装该角色主包后再切换。");
                } else if (canApply) {
                    SetStatus("已安装「" + savedName + "」并立即应用。", false);
                } else {
                    SetStatus("已安装保存「" + savedName + "」（" + current.CharacterId + " / " + current.OutfitId + "）。", false);
                }
            } catch (Exception ex) {
                if (!Dispatcher.HasShutdownStarted && !Dispatcher.HasShutdownFinished) {
                    string msg = FormatError(ex);
                    SetWindowBusy(false, null);
                    SetStatus("安装保存失败：" + msg, true);
                    Ui.Alert(this, "安装保存失败", msg);
                }
            }
        }

        static List<SkinPack> DiscoverPacksQuietly(string root) {
            if (String.IsNullOrWhiteSpace(root) || !Directory.Exists(root)) return new List<SkinPack>();
            try { return SkinPack.Discover(root, null); } catch (Exception) { return new List<SkinPack>(); }
        }

        static bool HasInstalledCharacterMain(string root, string characterId) {
            if (String.IsNullOrWhiteSpace(characterId)) return false;
            if (String.Equals(characterId, "xiaosiyou", StringComparison.OrdinalIgnoreCase)) return true;
            try {
                if (CharacterCatalog.Main(characterId) != null) return true;
            } catch (Exception) { }
            List<SkinPack> packs = DiscoverPacksQuietly(root);
            for (int i = 0; i < packs.Count; i++) {
                SkinPack p = packs[i];
                if (p != null && p.IsCharacter && String.Equals(p.CharacterId, characterId, StringComparison.OrdinalIgnoreCase))
                    return true;
            }
            return false;
        }

        static bool IsSameRoleIdInstalled(string root, string characterId, string outfitId) {
            if (String.IsNullOrWhiteSpace(characterId) || String.IsNullOrWhiteSpace(outfitId)) return false;
            List<SkinPack> packs = DiscoverPacksQuietly(root);
            for (int i = 0; i < packs.Count; i++) {
                SkinPack p = packs[i];
                if (p != null && p.IsRole
                    && String.Equals(p.CharacterId, characterId, StringComparison.OrdinalIgnoreCase)
                    && String.Equals(p.OutfitId, outfitId, StringComparison.OrdinalIgnoreCase))
                    return true;
            }
            return false;
        }

        static bool LooksLikeConflictError(string msg) {
            if (String.IsNullOrEmpty(msg)) return false;
            return msg.IndexOf("已存在", StringComparison.OrdinalIgnoreCase) >= 0
                || msg.IndexOf("覆盖", StringComparison.OrdinalIgnoreCase) >= 0
                || (msg.IndexOf("同", StringComparison.OrdinalIgnoreCase) >= 0 && msg.IndexOf("ID", StringComparison.OrdinalIgnoreCase) >= 0)
                || msg.IndexOf("exists", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        static BitmapSource DecodeFixedPng(string path, int expectedW, int expectedH, string label) {
            byte[] bytes = File.ReadAllBytes(path);
            int w, h;
            if (!TryReadPngDimensions(bytes, out w, out h))
                throw new InvalidDataException(label + " 不是有效的 PNG 文件。");
            if (w != expectedW || h != expectedH)
                throw new InvalidDataException(label + " 像素尺寸必须为 " + expectedW + "×" + expectedH + "，实际为 " + w + "×" + h + "。");

            using (var ms = new MemoryStream(bytes, false)) {
                var decoder = new PngBitmapDecoder(
                    ms,
                    BitmapCreateOptions.PreservePixelFormat | BitmapCreateOptions.IgnoreColorProfile,
                    BitmapCacheOption.OnLoad);
                if (decoder.Frames == null || decoder.Frames.Count == 0)
                    throw new InvalidDataException(label + " 不包含图像帧。");
                BitmapSource frame = decoder.Frames[0];
                if (frame.PixelWidth != expectedW || frame.PixelHeight != expectedH)
                    throw new InvalidDataException(label + " 解码尺寸无效。");
                if (frame.CanFreeze && !frame.IsFrozen) frame.Freeze();
                return frame;
            }
        }

        static bool TryReadPngDimensions(byte[] png, out int width, out int height) {
            width = 0;
            height = 0;
            if (png == null || png.Length < 24) return false;
            byte[] sig = { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0x00, 0x00, 0x00, 0x0D, 0x49, 0x48, 0x44, 0x52 };
            for (int i = 0; i < sig.Length; i++) {
                if (png[i] != sig[i]) return false;
            }
            uint w = ((uint)png[16] << 24) | ((uint)png[17] << 16) | ((uint)png[18] << 8) | png[19];
            uint h = ((uint)png[20] << 24) | ((uint)png[21] << 16) | ((uint)png[22] << 8) | png[23];
            if (w == 0 || h == 0 || w > int.MaxValue || h > int.MaxValue) return false;
            width = (int)w;
            height = (int)h;
            return true;
        }
    }
}
