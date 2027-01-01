// 管理运行时角色目录、活跃角色状态、按角色记忆的外观与独立头像缓存。
using System;
using System.Collections.Generic;
using System.Reflection;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Xiaosiyou {
    static class CharacterCatalog {
        internal const string BuiltInId = "xiaosiyou";
        const string BuiltInName = "小丝侑";

        static readonly object sync = new object();
        static readonly Dictionary<string, SkinPack> mains = new Dictionary<string, SkinPack>(StringComparer.OrdinalIgnoreCase);
        static readonly List<SkinPack> orderedCharacters = new List<SkinPack>();
        static readonly Dictionary<string, List<SkinPack>> extensions = new Dictionary<string, List<SkinPack>>(StringComparer.OrdinalIgnoreCase);
        static readonly Dictionary<string, SkinPack> packsByKey = new Dictionary<string, SkinPack>(StringComparer.OrdinalIgnoreCase);
        static readonly Dictionary<string, SkinPack> appearances = new Dictionary<string, SkinPack>(StringComparer.OrdinalIgnoreCase);
        static readonly Dictionary<string, string> appearanceKeys = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        static readonly Dictionary<string, ImageSource> headCache = new Dictionary<string, ImageSource>(StringComparer.OrdinalIgnoreCase);
        static readonly Dictionary<string, ImageSource> fullCache = new Dictionary<string, ImageSource>(StringComparer.OrdinalIgnoreCase);

        static string activeId = BuiltInId;
        static SkinPack activePack;
        static string builtInOutfitKey = "original";
        static ImageSource builtInHead;
        static ImageSource builtInFull;

        public static string ActiveId {
            get { lock (sync) { return activeId; } }
        }

        public static SkinPack ActivePack {
            get { lock (sync) { return activePack; } }
        }

        internal static string NormalizeId(string id) {
            if (String.IsNullOrWhiteSpace(id)) return BuiltInId;
            string trimmed = id.Trim();
            return String.Equals(trimmed, BuiltInId, StringComparison.OrdinalIgnoreCase) ? BuiltInId : trimmed;
        }

        internal static bool IsBuiltIn(string id) {
            return String.Equals(NormalizeId(id), BuiltInId, StringComparison.OrdinalIgnoreCase);
        }

        public static SkinPack Main(string id) {
            string cid = NormalizeId(id);
            if (IsBuiltIn(cid)) return null;
            lock (sync) {
                SkinPack pack;
                return mains.TryGetValue(cid, out pack) ? pack : null;
            }
        }

        public static SkinPack Appearance(string id) {
            string cid = NormalizeId(id);
            lock (sync) {
                SkinPack pack;
                if (appearances.TryGetValue(cid, out pack)) {
                    if (IsBuiltIn(cid)) return pack;
                    if (pack != null) return pack;
                }
                if (IsBuiltIn(cid)) return null;
                return mains.TryGetValue(cid, out pack) ? pack : null;
            }
        }

        public static string Name(string id) {
            string cid = NormalizeId(id);
            if (IsBuiltIn(cid)) return BuiltInName;
            lock (sync) {
                SkinPack pack;
                if (mains.TryGetValue(cid, out pack) && !String.IsNullOrWhiteSpace(pack.Name)) return pack.Name;
                if (appearances.TryGetValue(cid, out pack) && pack != null && pack.IsCharacter && !String.IsNullOrWhiteSpace(pack.Name)) return pack.Name;
                return cid;
            }
        }

        public static bool Available(string id) {
            string cid = NormalizeId(id);
            if (IsBuiltIn(cid)) return true;
            lock (sync) {
                return mains.ContainsKey(cid);
            }
        }

        public static ImageSource Head(string id) {
            string cid = NormalizeId(id);
            lock (sync) {
                ImageSource cached;
                if (headCache.TryGetValue(cid, out cached)) return cached;

                ImageSource resolved = ResolveHeadLocked(cid);
                if (resolved != null) headCache[cid] = resolved;
                return resolved;
            }
        }

        public static ImageSource Full(string id) {
            string cid = NormalizeId(id);
            lock (sync) {
                ImageSource cached;
                if (fullCache.TryGetValue(cid, out cached)) return cached;

                ImageSource resolved = ResolveFullLocked(cid);
                if (resolved != null) fullCache[cid] = resolved;
                return resolved;
            }
        }

        // 重建角色主包与服装扩展索引，按新实例同步已记录外观并清空头像缓存。
        public static void Refresh(IEnumerable<SkinPack> packs) {
            lock (sync) {
                mains.Clear();
                orderedCharacters.Clear();
                extensions.Clear();
                packsByKey.Clear();
                headCache.Clear();
                fullCache.Clear();

                if (packs != null) {
                    foreach (SkinPack pack in packs) {
                        if (pack == null || String.IsNullOrWhiteSpace(pack.Key)) continue;
                        packsByKey[pack.Key] = pack;

                        string cid = NormalizeId(pack.CharacterId);
                        if (pack.IsCharacter) {
                            if (IsBuiltIn(cid) || mains.ContainsKey(cid)) continue;
                            mains[cid] = pack;
                            orderedCharacters.Add(pack);
                        } else if (pack.IsExtension) {
                            List<SkinPack> list;
                            if (!extensions.TryGetValue(cid, out list)) {
                                list = new List<SkinPack>();
                                extensions[cid] = list;
                            }
                            list.Add(pack);
                        }
                    }
                }

                var staleIds = new List<string>();
                var keysSnapshot = new List<KeyValuePair<string, string>>(appearanceKeys);
                for (int i = 0; i < keysSnapshot.Count; i++) {
                    string cid = keysSnapshot[i].Key;
                    string key = keysSnapshot[i].Value;
                    if (IsBuiltIn(cid)) {
                        if (String.IsNullOrEmpty(key)) {
                            appearances[cid] = null;
                        } else {
                            SkinPack refreshed;
                            if (packsByKey.TryGetValue(key, out refreshed)) appearances[cid] = refreshed;
                            else staleIds.Add(cid);
                        }
                        continue;
                    }
                    if (!mains.ContainsKey(cid)) {
                        staleIds.Add(cid);
                        continue;
                    }
                    SkinPack extOrMain;
                    if (!String.IsNullOrEmpty(key) && packsByKey.TryGetValue(key, out extOrMain)) {
                        appearances[cid] = extOrMain;
                    } else {
                        staleIds.Add(cid);
                    }
                }
                for (int i = 0; i < staleIds.Count; i++) {
                    appearances.Remove(staleIds[i]);
                    appearanceKeys.Remove(staleIds[i]);
                }

                if (activePack != null) {
                    SkinPack refreshedActive;
                    if (packsByKey.TryGetValue(activePack.Key, out refreshedActive) && IsPackAvailableLocked(refreshedActive)) {
                        activePack = refreshedActive;
                    }
                }
            }
        }

        // 设置当前活跃角色与皮肤包并刷新该角色缓存，不串改其他后台角色的外观与头像。
        public static void Select(SkinPack pack) {
            lock (sync) {
                if (pack == null) {
                    activeId = BuiltInId;
                    activePack = null;
                    appearances[BuiltInId] = null;
                    appearanceKeys[BuiltInId] = null;
                    headCache.Remove(BuiltInId);
                    fullCache.Remove(BuiltInId);
                    return;
                }
                string cid = NormalizeId(pack.CharacterId);
                activeId = cid;
                activePack = pack;
                appearances[cid] = pack;
                appearanceKeys[cid] = pack.Key;
                headCache.Remove(cid);
                fullCache.Remove(cid);
            }
        }

        internal static void SetBuiltInSheet(string baseKey, BitmapSource sheet) {
            if (sheet == null) return;
            lock (sync) {
                string builtIn = FindBuiltInKey(baseKey);
                if (builtIn != null) builtInOutfitKey = builtIn;
                builtInHead = Theme.CropHead(sheet);
                builtInFull = Theme.CropFull(sheet);
                headCache.Remove(BuiltInId);
                fullCache.Remove(BuiltInId);
            }
        }

        // 按持久化的角色外观映射恢复各角色记忆外观与小丝侑内置装，供切回与后台头像使用。
        internal static void RestoreAppearances(IDictionary<string, string> savedKeys, bool skipActive) {
            if (savedKeys == null || savedKeys.Count == 0) return;
            lock (sync) {
                foreach (KeyValuePair<string, string> pair in savedKeys) {
                    if (String.IsNullOrWhiteSpace(pair.Value)) continue;
                    string cid = NormalizeId(pair.Key);
                    if (skipActive && String.Equals(cid, activeId, StringComparison.OrdinalIgnoreCase)) continue;
                    string key = pair.Value.Trim();

                    if (IsBuiltIn(cid)) {
                        string builtIn = FindBuiltInKey(key);
                        if (builtIn != null) {
                            if (!String.Equals(builtInOutfitKey, builtIn, StringComparison.OrdinalIgnoreCase)) {
                                builtInOutfitKey = builtIn;
                                builtInHead = null;
                                builtInFull = null;
                            }
                            appearances[BuiltInId] = null;
                            appearanceKeys[BuiltInId] = null;
                            headCache.Remove(BuiltInId);
                            fullCache.Remove(BuiltInId);
                            continue;
                        }
                        SkinPack builtInPack;
                        if (packsByKey.TryGetValue(key, out builtInPack) && IsPackAvailableLocked(builtInPack) && IsBuiltIn(builtInPack.CharacterId)) {
                            appearances[BuiltInId] = builtInPack;
                            appearanceKeys[BuiltInId] = builtInPack.Key;
                            headCache.Remove(BuiltInId);
                            fullCache.Remove(BuiltInId);
                        }
                        continue;
                    }

                    if (!mains.ContainsKey(cid)) continue;
                    SkinPack pack;
                    if (packsByKey.TryGetValue(key, out pack) && IsPackAvailableLocked(pack) && String.Equals(NormalizeId(pack.CharacterId), cid, StringComparison.OrdinalIgnoreCase)) {
                        appearances[cid] = pack;
                        appearanceKeys[cid] = pack.Key;
                        headCache.Remove(cid);
                        fullCache.Remove(cid);
                    }
                }
            }
        }

        internal static bool IsPackAvailable(SkinPack pack) {
            lock (sync) {
                return IsPackAvailableLocked(pack);
            }
        }

        internal static List<SkinPack> Characters() {
            lock (sync) {
                return new List<SkinPack>(orderedCharacters);
            }
        }

        internal static List<SkinPack> ExtensionsFor(string characterId) {
            string cid = NormalizeId(characterId);
            lock (sync) {
                List<SkinPack> list;
                return extensions.TryGetValue(cid, out list) ? new List<SkinPack>(list) : new List<SkinPack>();
            }
        }

        internal static List<SkinPack> OrphanExtensions() {
            var orphans = new List<SkinPack>();
            lock (sync) {
                foreach (KeyValuePair<string, List<SkinPack>> pair in extensions) {
                    if (IsBuiltIn(pair.Key) || mains.ContainsKey(pair.Key)) continue;
                    orphans.AddRange(pair.Value);
                }
            }
            return orphans;
        }

        static bool IsPackAvailableLocked(SkinPack pack) {
            if (pack == null) return false;
            if (!pack.IsRole) return true;
            string cid = NormalizeId(pack.CharacterId);
            if (pack.IsCharacter) return !IsBuiltIn(cid);
            if (pack.IsExtension) return IsBuiltIn(cid) || mains.ContainsKey(cid);
            return false;
        }

        static SkinPack AppearanceLocked(string cid) {
            SkinPack pack;
            if (appearances.TryGetValue(cid, out pack)) {
                if (IsBuiltIn(cid)) return pack;
                if (pack != null) return pack;
            }
            if (IsBuiltIn(cid)) return null;
            return mains.TryGetValue(cid, out pack) ? pack : null;
        }

        static ImageSource ResolveHeadLocked(string cid) {
            SkinPack pack = AppearanceLocked(cid);
            if (pack != null) {
                if (pack.Avatar != null) return pack.Avatar;
                if (pack.Idle != null) return Theme.CropHead(pack.Idle);
            }
            if (IsBuiltIn(cid)) {
                EnsureBuiltInAvatarLocked();
                return builtInHead;
            }
            return null;
        }

        static ImageSource ResolveFullLocked(string cid) {
            SkinPack pack = AppearanceLocked(cid);
            if (pack != null && pack.Idle != null) return Theme.CropFull(pack.Idle);
            if (IsBuiltIn(cid)) {
                EnsureBuiltInAvatarLocked();
                return builtInFull;
            }
            return null;
        }

        // 若启动直接进入第三方角色，后台会话查询小丝侑头像时按需从内嵌图集补齐。
        static void EnsureBuiltInAvatarLocked() {
            if (builtInHead != null && builtInFull != null) return;
            try {
                string key = !String.IsNullOrEmpty(builtInOutfitKey) ? builtInOutfitKey : "original";
                var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(key + ".png");
                if (stream == null && key != "original") {
                    stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("original.png");
                }
                if (stream == null) return;
                using (stream) {
                    var image = new BitmapImage();
                    image.BeginInit();
                    image.CacheOption = BitmapCacheOption.OnLoad;
                    image.StreamSource = stream;
                    image.EndInit();
                    image.Freeze();
                    if (builtInHead == null) builtInHead = Theme.CropHead(image);
                    if (builtInFull == null) builtInFull = Theme.CropFull(image);
                }
            } catch (Exception) {
            }
        }

        static string FindBuiltInKey(string key) {
            if (String.IsNullOrWhiteSpace(key)) return null;
            foreach (string candidate in SkinPack.BaseNames.Keys) {
                if (String.Equals(candidate, key, StringComparison.OrdinalIgnoreCase)) return candidate;
            }
            return null;
        }
    }
}
