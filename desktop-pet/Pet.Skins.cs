// 管理角色与第三方皮肤包的发现、角色菜单与分角色衣柜、持久化恢复、刷新重载与模板导出。
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace Xiaosiyou {
    partial class Pet {
        const string CharacterOutfitsStoreName = "character-outfits";
        string skinRootDir, outfitSettingPath, characterOutfitsPath;
        string lastBuiltInOutfit = "original";
        string preservedRoleKey;
        MenuItem characterMenu;
        MenuItem wardrobeMenu;
        SkinEditorWindow skinEditor;
        bool skinClosingHooked;
        bool exportingTemplate;
        List<SkinPack> discoveredSkins = new List<SkinPack>();
        readonly Dictionary<string, string> savedOutfitsByCharacter = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        string ActiveOutfitKey { get { return activeSkin != null ? activeSkin.Key : outfit; } }

        // 枚举 Skins 并更新角色目录，加载分角色持久化外观并按 outfit.txt 恢复；缺服装回主包、缺主包暂回内置且保留原选择。
        void InitSkins(string dataDirectory) {
            if (!skinClosingHooked) {
                skinClosingHooked = true;
                Closing += OnPetClosingForSkinEditor;
            }
            skinRootDir = Path.Combine(dataDirectory, "Skins");
            outfitSettingPath = Path.Combine(dataDirectory, "outfit.txt");
            characterOutfitsPath = Path.Combine(dataDirectory, CharacterOutfitsStoreName + ".json");
            LoadSavedCharacterOutfits();
            discoveredSkins = SkinPack.Discover(skinRootDir, new List<string>());
            CharacterCatalog.Refresh(discoveredSkins);
            CharacterCatalog.RestoreAppearances(savedOutfitsByCharacter, false);

            string saved = "original";
            bool hasFile = false;
            try { if (File.Exists(outfitSettingPath)) { hasFile = true; saved = File.ReadAllText(outfitSettingPath).Trim(); } } catch (Exception) { }

            string builtIn = FindBuiltInKey(saved);
            if (builtIn != null) {
                Wear(builtIn);
                SeedSavedCharacterOutfit(CharacterCatalog.BuiltInId, builtIn);
                return;
            }

            string roleCid, roleOid;
            if (TryParseRoleKey(saved, out roleCid, out roleOid)) {
                string normalizedCid = CharacterCatalog.NormalizeId(roleCid);
                SeedSavedCharacterOutfit(normalizedCid, saved);
                SkinPack matchedRole = FindDiscoveredSkin(saved);
                if (matchedRole != null && CharacterCatalog.IsPackAvailable(matchedRole)) {
                    ApplySkin(matchedRole.BaseOutfit, matchedRole);
                    return;
                }
                preservedRoleKey = saved;
                if (!CharacterCatalog.IsBuiltIn(normalizedCid)) {
                    SkinPack main = CharacterCatalog.Main(normalizedCid);
                    if (main != null) {
                        ApplySkin(main.BaseOutfit, main);
                        return;
                    }
                }
                Wear(lastBuiltInOutfit);
                return;
            }

            SkinPack matchedLegacy = FindDiscoveredSkin(saved);
            if (matchedLegacy != null && !matchedLegacy.IsRole) {
                ApplySkin(matchedLegacy.BaseOutfit, matchedLegacy);
                SeedSavedCharacterOutfit(CharacterCatalog.BuiltInId, matchedLegacy.Key);
                return;
            }

            Wear(lastBuiltInOutfit);
            if (hasFile && !String.Equals(saved, "original", StringComparison.OrdinalIgnoreCase)) SaveOutfitKey(lastBuiltInOutfit);
        }

        // 在右键菜单挂载「角色」与分角色的「换装」子菜单，保留旧版换装入口与内置四装。
        void AddSkinMenu(ContextMenu menu) {
            characterMenu = Theme.MenuEntry("角色", "smile");
            menu.Items.Add(characterMenu);
            wardrobeMenu = Theme.MenuEntry("换装", "shirt");
            menu.Items.Add(wardrobeMenu);
            RebuildCharacterAndSkinMenus();
        }

        void RebuildCharacterAndSkinMenus() {
            RebuildCharacterMenu();
            RebuildSkinMenu();
        }

        void RebuildCharacterMenu() {
            if (characterMenu == null) return;
            characterMenu.Items.Clear();

            string activeCid = CharacterCatalog.ActiveId;
            var builtInItem = Theme.MenuEntry("小丝侑（内置）");
            builtInItem.IsCheckable = true;
            builtInItem.IsChecked = CharacterCatalog.IsBuiltIn(activeCid);
            builtInItem.Click += delegate { SwitchToCharacter(CharacterCatalog.BuiltInId); };
            characterMenu.Items.Add(builtInItem);

            List<SkinPack> characters = CharacterCatalog.Characters();
            if (characters.Count > 0) {
                characterMenu.Items.Add(new Separator());
                for (int i = 0; i < characters.Count; i++) {
                    SkinPack pack = characters[i];
                    string cid = pack.CharacterId;
                    var item = Theme.MenuEntry(PackLabel(pack));
                    item.IsCheckable = true;
                    item.IsChecked = String.Equals(activeCid, cid, StringComparison.OrdinalIgnoreCase);
                    item.Click += delegate { SwitchToCharacter(cid); };
                    characterMenu.Items.Add(item);
                }
            }

            List<SkinPack> orphans = CharacterCatalog.OrphanExtensions();
            if (orphans.Count > 0) {
                characterMenu.Items.Add(new Separator());
                for (int i = 0; i < orphans.Count; i++) {
                    SkinPack orphan = orphans[i];
                    var disabled = Theme.MenuEntry(PackLabel(orphan) + "（缺主包：" + orphan.CharacterId + "）");
                    disabled.IsEnabled = false;
                    characterMenu.Items.Add(disabled);
                }
            }

            characterMenu.Items.Add(new Separator());
            var manager = Theme.MenuEntry("角色管理…", "settings");
            manager.Click += delegate { OpenCharacterManager(); };
            characterMenu.Items.Add(manager);

            var refresh = Theme.MenuEntry("刷新角色与皮肤", "refresh");
            refresh.Click += delegate { RefreshSkins(true); };
            characterMenu.Items.Add(refresh);
        }

        void RebuildSkinMenu() {
            if (wardrobeMenu == null) return;
            wardrobeMenu.Items.Clear();

            string activeCid = CharacterCatalog.ActiveId;
            if (CharacterCatalog.IsBuiltIn(activeCid)) {
                foreach (var pair in SkinPack.BaseNames)
                    AddOutfitMenuItem(pair.Value, pair.Key, null);

                List<SkinPack> roleOutfits = CharacterCatalog.ExtensionsFor(CharacterCatalog.BuiltInId);
                if (roleOutfits.Count > 0) {
                    wardrobeMenu.Items.Add(new Separator());
                    for (int i = 0; i < roleOutfits.Count; i++) {
                        SkinPack ext = roleOutfits[i];
                        AddOutfitMenuItem(PackLabel(ext), ext.BaseOutfit, ext);
                    }
                }

                List<SkinPack> legacySkins = discoveredSkins.Where(p => p != null && !p.IsRole).ToList();
                if (legacySkins.Count > 0) {
                    wardrobeMenu.Items.Add(new Separator());
                    for (int i = 0; i < legacySkins.Count; i++) {
                        SkinPack pack = legacySkins[i];
                        AddOutfitMenuItem(PackLabel(pack), pack.BaseOutfit, pack);
                    }
                }

                wardrobeMenu.Items.Add(new Separator());
                var editor = Theme.MenuEntry("皮肤编辑器", "edit");
                editor.Click += delegate { OpenSkinEditor(); };
                wardrobeMenu.Items.Add(editor);

                var refresh = Theme.MenuEntry("刷新皮肤", "refresh");
                refresh.Click += delegate { RefreshSkins(true); };
                wardrobeMenu.Items.Add(refresh);

                var exportMenu = Theme.MenuEntry("导出皮肤模板");
                foreach (var pair in SkinPack.BaseNames) {
                    string baseKey = pair.Key, baseLabel = pair.Value;
                    var sub = Theme.MenuEntry(baseLabel);
                    sub.Click += delegate { ExportSkinTemplateAsync(baseKey, baseLabel); };
                    exportMenu.Items.Add(sub);
                }
                wardrobeMenu.Items.Add(exportMenu);

                var openDir = Theme.MenuEntry("打开皮肤目录");
                openDir.Click += delegate { OpenSkinsFolder(); };
                wardrobeMenu.Items.Add(openDir);
            } else {
                SkinPack main = CharacterCatalog.Main(activeCid);
                if (main != null) AddOutfitMenuItem(main.Name + "（默认装）", main.BaseOutfit, main);

                List<SkinPack> roleOutfits = CharacterCatalog.ExtensionsFor(activeCid);
                if (roleOutfits.Count > 0) {
                    wardrobeMenu.Items.Add(new Separator());
                    for (int i = 0; i < roleOutfits.Count; i++) {
                        SkinPack ext = roleOutfits[i];
                        AddOutfitMenuItem(PackLabel(ext), ext.BaseOutfit, ext);
                    }
                }

                wardrobeMenu.Items.Add(new Separator());
                var manager = Theme.MenuEntry("角色管理…", "settings");
                manager.Click += delegate { OpenCharacterManager(); };
                wardrobeMenu.Items.Add(manager);

                var editor = Theme.MenuEntry("皮肤编辑器", "edit");
                editor.Click += delegate { OpenSkinEditor(); };
                wardrobeMenu.Items.Add(editor);

                var refresh = Theme.MenuEntry("刷新皮肤", "refresh");
                refresh.Click += delegate { RefreshSkins(true); };
                wardrobeMenu.Items.Add(refresh);

                var openDir = Theme.MenuEntry("打开皮肤目录");
                openDir.Click += delegate { OpenSkinsFolder(); };
                wardrobeMenu.Items.Add(openDir);
            }

            UpdateSkinMenuChecks();
        }

        void AddOutfitMenuItem(string title, string baseKey, SkinPack pack) {
            var item = Theme.MenuEntry(title);
            item.IsCheckable = true;
            item.Tag = pack != null ? pack.Key : baseKey;
            item.Click += delegate { SwitchToOutfit(baseKey, pack, true); };
            wardrobeMenu.Items.Add(item);
        }

        void UpdateSkinMenuChecks() {
            if (wardrobeMenu == null) return;
            string current = ActiveOutfitKey;
            foreach (MenuItem item in wardrobeMenu.Items.OfType<MenuItem>().Where(m => m.IsCheckable))
                item.IsChecked = String.Equals(item.Tag as string, current, StringComparison.OrdinalIgnoreCase);
        }

        // 手动切换角色，优先恢复该角色持久化记录的最后一套；若目标套装临时缺失则回退默认装且不覆盖用户选择。
        void SwitchToCharacter(string characterId) {
            string cid = CharacterCatalog.NormalizeId(characterId);
            string savedKey;
            bool hasSaved = savedOutfitsByCharacter.TryGetValue(cid, out savedKey) && !String.IsNullOrWhiteSpace(savedKey);

            if (CharacterCatalog.IsBuiltIn(cid)) {
                if (hasSaved) {
                    string builtIn = FindBuiltInKey(savedKey);
                    if (builtIn != null) {
                        SwitchToOutfit(builtIn, null, true);
                        return;
                    }
                    SkinPack savedPack = FindDiscoveredSkin(savedKey);
                    if (savedPack != null && CharacterCatalog.IsPackAvailable(savedPack) && CharacterCatalog.IsBuiltIn(savedPack.CharacterId)) {
                        SwitchToOutfit(savedPack.BaseOutfit, savedPack, true);
                        return;
                    }
                    // 已保存的套装临时缺失：回退内置服装，保留角色持久化选择不覆盖。
                    SwitchToOutfit(lastBuiltInOutfit, null, false);
                    string rCid, rOid;
                    if (TryParseRoleKey(savedKey, out rCid, out rOid)) {
                        preservedRoleKey = savedKey;
                        SaveOutfitKey(savedKey);
                    } else {
                        preservedRoleKey = null;
                        SaveOutfitKey(lastBuiltInOutfit);
                    }
                    return;
                }
                SkinPack last = CharacterCatalog.Appearance(CharacterCatalog.BuiltInId);
                if (last != null && CharacterCatalog.IsPackAvailable(last)) SwitchToOutfit(last.BaseOutfit, last, true);
                else SwitchToOutfit(lastBuiltInOutfit, null, true);
                return;
            }

            SkinPack main = CharacterCatalog.Main(cid);
            if (main == null) return;
            if (hasSaved) {
                SkinPack savedPack = FindDiscoveredSkin(savedKey);
                if (savedPack != null && CharacterCatalog.IsPackAvailable(savedPack) &&
                    String.Equals(CharacterCatalog.NormalizeId(savedPack.CharacterId), cid, StringComparison.OrdinalIgnoreCase)) {
                    SwitchToOutfit(savedPack.BaseOutfit, savedPack, true);
                    return;
                }
                // 扩展服装临时缺失：暂用主包默认装，保留该角色原选择与全局 outfit.txt 中的原 key。
                SwitchToOutfit(main.BaseOutfit, main, false);
                string rCid, rOid;
                if (TryParseRoleKey(savedKey, out rCid, out rOid)) {
                    preservedRoleKey = savedKey;
                    SaveOutfitKey(savedKey);
                } else {
                    preservedRoleKey = null;
                    SaveOutfitKey(main.Key);
                }
                return;
            }
            SkinPack target = CharacterCatalog.Appearance(cid);
            if (target == null || !CharacterCatalog.IsPackAvailable(target)) target = main;
            SwitchToOutfit(target.BaseOutfit, target, true);
        }

        void SwitchToOutfit(string baseKey, SkinPack pack) {
            SwitchToOutfit(baseKey, pack, true);
        }

        // 切角/切装前停止物理、互动与当前动作，切后按当前角色 waiting 状态对齐动作并同步菜单。
        void SwitchToOutfit(string baseKey, SkinPack pack, bool save) {
            if (pack != null && !CharacterCatalog.IsPackAvailable(pack)) return;

            InterruptSurface();
            StopInteractionTimers();
            timer.Stop();
            CompositionTarget.Rendering -= MoveFrame;
            if (action == "jumping") Top = originY;
            walk = null;
            gesture = null;
            queuedAction = null;
            releaseOffset = 0;
            followLanding = false;
            cruiseAccelAt = 0;
            action = "idle";

            if (pack != null) ApplySkin(baseKey, pack);
            else Wear(baseKey);

            Play(waiting > 0 ? "running" : "idle");

            if (save) {
                preservedRoleKey = null;
                string activeKey = ActiveOutfitKey;
                SaveOutfitKey(activeKey);
                SaveCharacterOutfitKey(CharacterCatalog.ActiveId, activeKey);
            }
            RebuildCharacterAndSkinMenus();
        }

        void RefreshSkins(bool interactive) {
            RefreshCatalog(interactive, interactive, null);
        }

        // 刷新角色与皮肤目录：支持按 key 指定切换、当前包热重载及缺服装/缺主包时的无损回退。
        void RefreshCatalog(bool interactive, bool reloadActive, string selectKey) {
            var errors = new List<string>();
            discoveredSkins = SkinPack.Discover(skinRootDir, errors);
            CharacterCatalog.Refresh(discoveredSkins);
            CharacterCatalog.RestoreAppearances(savedOutfitsByCharacter, true);

            string fallbackNotice = null;
            if (!String.IsNullOrWhiteSpace(selectKey)) {
                if (!TrySelectByKey(selectKey, true)) {
                    SkinPack rawTarget = FindDiscoveredSkin(selectKey);
                    if (rawTarget != null && rawTarget.IsExtension && !CharacterCatalog.Available(rawTarget.CharacterId)) {
                        fallbackNotice = "服装扩展「" + rawTarget.Name + "」缺少角色主包「" + rawTarget.CharacterId + "」，暂未切换。";
                    }
                    ReconcileActiveSkin(reloadActive, ref fallbackNotice);
                }
            } else if (reloadActive && !String.IsNullOrEmpty(preservedRoleKey) && TryRestorePreservedRole()) {
                // 原先暂退的角色包恢复可用时自动切回并沿用原 outfit.txt。
            } else {
                ReconcileActiveSkin(reloadActive, ref fallbackNotice);
            }

            RebuildCharacterAndSkinMenus();
            if (!interactive) {
                if (!String.IsNullOrEmpty(fallbackNotice) && bubble != null) bubble.Say(fallbackNotice, 3600);
                return;
            }
            if (!String.IsNullOrEmpty(fallbackNotice) || errors.Count > 0) {
                var lines = new List<string>();
                if (!String.IsNullOrEmpty(fallbackNotice)) lines.Add(fallbackNotice);
                if (errors.Count > 0) { lines.Add("以下资源包未能加载："); lines.AddRange(errors.Select(e => "· " + e)); }
                Ui.Alert(this, "刷新角色与皮肤提示", String.Join("\n", lines.ToArray()));
            } else if (bubble != null) {
                int roles = CharacterCatalog.Characters().Count;
                int legacy = discoveredSkins.Count(p => p != null && !p.IsRole);
                bubble.Say("已刷新（第三方角色 " + roles + " 位，旧版皮肤 " + legacy + " 套）。", 2400);
            }
        }

        bool TrySelectByKey(string key, bool save) {
            string builtIn = FindBuiltInKey(key);
            if (builtIn != null) {
                SwitchToOutfit(builtIn, null, save);
                return true;
            }
            SkinPack target = FindDiscoveredSkin(key);
            if (target != null) {
                if (!CharacterCatalog.IsPackAvailable(target)) return false;
                SwitchToOutfit(target.BaseOutfit, target, save);
                return true;
            }
            string cid, oid;
            if (TryParseRoleKey(key, out cid, out oid) && !CharacterCatalog.IsBuiltIn(cid)) {
                SkinPack main = CharacterCatalog.Main(cid);
                if (main != null) {
                    SwitchToOutfit(main.BaseOutfit, main, false);
                    return true;
                }
            }
            return false;
        }

        bool TryRestorePreservedRole() {
            SkinPack exact = FindDiscoveredSkin(preservedRoleKey);
            if (exact != null && CharacterCatalog.IsPackAvailable(exact)) {
                preservedRoleKey = null;
                SwitchToOutfit(exact.BaseOutfit, exact, false);
                return true;
            }
            string cid, oid;
            if (activeSkin == null && TryParseRoleKey(preservedRoleKey, out cid, out oid) && !CharacterCatalog.IsBuiltIn(cid)) {
                SkinPack main = CharacterCatalog.Main(cid);
                if (main != null) {
                    SwitchToOutfit(main.BaseOutfit, main, false);
                    return true;
                }
            }
            return false;
        }

        void ReconcileActiveSkin(bool reloadActive, ref string fallbackNotice) {
            if (activeSkin == null) return;
            SkinPack reloaded = FindDiscoveredSkin(activeSkin.Key);
            if (reloaded != null && CharacterCatalog.IsPackAvailable(reloaded)) {
                if (reloadActive) SwitchToOutfit(reloaded.BaseOutfit, reloaded, false);
                return;
            }
            if (activeSkin.IsRole) {
                if (String.IsNullOrEmpty(preservedRoleKey)) preservedRoleKey = activeSkin.Key;
                SkinPack main = !CharacterCatalog.IsBuiltIn(activeSkin.CharacterId) ? CharacterCatalog.Main(activeSkin.CharacterId) : null;
                if (main != null) {
                    SwitchToOutfit(main.BaseOutfit, main, false);
                    fallbackNotice = "当前服装已失效或不存在，已暂用「" + main.Name + "」默认装并保留原选择。";
                } else {
                    SwitchToOutfit(lastBuiltInOutfit, null, false);
                    fallbackNotice = "当前角色主包已失效或不存在，已暂回内置小丝侑并保留原选择与存档。";
                }
            } else {
                SwitchToOutfit("original", null, true);
                fallbackNotice = "当前皮肤包已失效或不存在，已自动切换回原装。";
            }
        }

        void OpenCharacterManager() {
            CharacterManager.Show(this, skinRootDir, OnCharacterManagerChanged);
        }

        void OnCharacterManagerChanged(string key) {
            if (Dispatcher.HasShutdownStarted || Dispatcher.HasShutdownFinished) return;
            if (!Dispatcher.CheckAccess()) {
                Dispatcher.BeginInvoke(new Action(delegate { OnCharacterManagerChanged(key); }));
                return;
            }
            RefreshCatalog(false, true, key);
        }

        void OpenSkinsFolder() {
            try { Directory.CreateDirectory(skinRootDir); Process.Start(new ProcessStartInfo(skinRootDir) { UseShellExecute = true }); }
            catch (Exception ex) { Ui.Alert(this, "打开皮肤目录失败", ex.Message); }
        }

        // 单实例打开可视化皮肤编辑器，默认载入当前外置皮肤或内置服装基底。
        void OpenSkinEditor() {
            if (skinEditor != null) {
                if (skinEditor.WindowState == WindowState.Minimized) skinEditor.WindowState = WindowState.Normal;
                skinEditor.Show();
                skinEditor.Activate();
                return;
            }
            string initialFolder = activeSkin != null ? activeSkin.Folder : null;
            string initialBase = activeSkin != null ? activeSkin.BaseOutfit : outfit;
            skinEditor = new SkinEditorWindow(skinRootDir, initialFolder, initialBase, OnSkinEditorSaved);
            skinEditor.Closed += delegate { skinEditor = null; };
            skinEditor.Show();
        }

        void OnSkinEditorSaved(SkinPack saved, bool applyNow) {
            if (Dispatcher.HasShutdownStarted || Dispatcher.HasShutdownFinished) return;
            if (applyNow && saved != null) {
                RefreshCatalog(false, false, saved.Key);
                SkinPack current = activeSkin;
                if (bubble != null && current != null && String.Equals(current.Key, saved.Key, StringComparison.OrdinalIgnoreCase)) {
                    bubble.Say("已换上「" + current.Name + "」。", 2600);
                }
                return;
            }
            bool reloadSame = activeSkin != null && saved != null && String.Equals(activeSkin.Key, saved.Key, StringComparison.OrdinalIgnoreCase);
            RefreshCatalog(false, reloadSame, null);
        }

        // 主窗退出前先请求关闭皮肤编辑器，沿用其未保存确认与忙碌拦截。
        void OnPetClosingForSkinEditor(object sender, CancelEventArgs e) {
            if (e.Cancel || skinEditor == null) return;
            SkinEditorWindow editor = skinEditor;
            editor.Close();
            if (skinEditor != null) {
                e.Cancel = true;
                if (editor.WindowState == WindowState.Minimized) editor.WindowState = WindowState.Normal;
                editor.Show();
                editor.Activate();
            }
        }

        async void ExportSkinTemplateAsync(string baseKey, string baseLabel) {
            if (exportingTemplate) { Ui.Alert(this, "导出皮肤模板", "正在导出皮肤模板，请稍候。"); return; }
            exportingTemplate = true;
            string root = skinRootDir;
            try {
                string exported = await Task.Run<string>(delegate { return SkinTemplate.Export(root, baseKey); });
                if (Dispatcher.HasShutdownStarted || Dispatcher.HasShutdownFinished) return;
                RefreshCatalog(false, false, null);
                Ui.Alert(this, "导出皮肤模板完成", "已导出「" + baseLabel + "」完整模板并刷新列表，可直接选用或改图后刷新：\n" + exported);
            } catch (Exception ex) {
                if (!Dispatcher.HasShutdownStarted && !Dispatcher.HasShutdownFinished)
                    Ui.Alert(this, "导出皮肤模板失败", ex.GetBaseException().Message);
            } finally {
                exportingTemplate = false;
            }
        }

        void SaveOutfitKey(string key) {
            try { File.WriteAllText(outfitSettingPath, key); }
            catch (Exception ex) { Ui.Alert(IsVisible ? this : null, "保存服装设置失败", ex.Message); }
        }

        void LoadSavedCharacterOutfits() {
            savedOutfitsByCharacter.Clear();
            if (String.IsNullOrEmpty(characterOutfitsPath) || !File.Exists(characterOutfitsPath)) return;
            try {
                var loaded = local.Json.Deserialize<Dictionary<string, string>>(File.ReadAllText(characterOutfitsPath, Encoding.UTF8));
                if (loaded == null) return;
                foreach (KeyValuePair<string, string> pair in loaded) {
                    if (String.IsNullOrWhiteSpace(pair.Key) || String.IsNullOrWhiteSpace(pair.Value)) continue;
                    string cid = CharacterCatalog.NormalizeId(pair.Key);
                    string key = pair.Value.Trim();
                    savedOutfitsByCharacter[cid] = key;
                }
                string builtInSaved;
                if (savedOutfitsByCharacter.TryGetValue(CharacterCatalog.BuiltInId, out builtInSaved)) {
                    string builtIn = FindBuiltInKey(builtInSaved);
                    if (builtIn != null) lastBuiltInOutfit = builtIn;
                }
            } catch (Exception) {
            }
        }

        void SeedSavedCharacterOutfit(string characterId, string key) {
            if (String.IsNullOrWhiteSpace(key)) return;
            string cid = CharacterCatalog.NormalizeId(characterId);
            if (!savedOutfitsByCharacter.ContainsKey(cid)) savedOutfitsByCharacter[cid] = key.Trim();
        }

        void SaveCharacterOutfitKey(string characterId, string key) {
            if (String.IsNullOrWhiteSpace(key)) return;
            string cid = CharacterCatalog.NormalizeId(characterId);
            savedOutfitsByCharacter[cid] = key.Trim();
            if (local == null) return;
            try {
                local.Save(CharacterOutfitsStoreName, new Dictionary<string, string>(savedOutfitsByCharacter, StringComparer.Ordinal));
            } catch (IOException) {
            } catch (UnauthorizedAccessException) {
            }
        }

        static string FindBuiltInKey(string key) {
            return String.IsNullOrEmpty(key) ? null : SkinPack.BaseNames.Keys.FirstOrDefault(k => String.Equals(k, key, StringComparison.OrdinalIgnoreCase));
        }

        static bool TryParseRoleKey(string key, out string characterId, out string outfitId) {
            characterId = null;
            outfitId = null;
            if (String.IsNullOrEmpty(key) || !key.StartsWith("role:", StringComparison.OrdinalIgnoreCase)) return false;
            string[] parts = key.Split(':');
            if (parts.Length != 3 || String.IsNullOrWhiteSpace(parts[1]) || String.IsNullOrWhiteSpace(parts[2])) return false;
            characterId = parts[1].Trim();
            outfitId = parts[2].Trim();
            return true;
        }

        static string PackLabel(SkinPack pack) {
            return String.IsNullOrWhiteSpace(pack.Author) ? pack.Name : pack.Name + " · " + pack.Author;
        }

        SkinPack FindDiscoveredSkin(string key) {
            return String.IsNullOrEmpty(key) ? null : discoveredSkins.FirstOrDefault(p => String.Equals(p.Key, key, StringComparison.OrdinalIgnoreCase));
        }
    }
}
