// 导出内置基底的完整可编辑皮肤模板与动作帧规格清单。
using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Text;
using System.Web.Script.Serialization;
using System.Windows;
using System.Windows.Media.Imaging;

namespace Xiaosiyou {
    static class SkinTemplate {
        // 在 Skins 目录下创建不重名子目录并导出完整模板，最后写入 skin.json。
        public static string Export(string root, string baseOutfit) {
            if (String.IsNullOrWhiteSpace(root)) throw new ArgumentException("皮肤根目录不能为空。", "root");
            string baseLabel;
            if (String.IsNullOrEmpty(baseOutfit) || !SkinPack.BaseNames.TryGetValue(baseOutfit, out baseLabel))
                throw new ArgumentException("不支持的基底服装：" + (baseOutfit ?? ""), "baseOutfit");

            string rootFull = Path.GetFullPath(root);
            Directory.CreateDirectory(rootFull);
            int suffix = 1;
            string targetDir = Path.Combine(rootFull, baseOutfit + "-template");
            while (Directory.Exists(targetDir) || File.Exists(targetDir)) {
                suffix++;
                targetDir = Path.Combine(rootFull, baseOutfit + "-template-" + suffix);
            }
            string displayName = baseLabel + "模板" + (suffix > 1 ? suffix.ToString() : "");
            Directory.CreateDirectory(targetDir);

            Assembly asm = Assembly.GetExecutingAssembly();
            ExportIdle(asm, baseOutfit + ".png", Path.Combine(targetDir, "idle.png"));
            PetGesture[] clips = SkinPack.KnownGestures;
            foreach (PetGesture clip in clips)
                CopyResource(asm, baseOutfit + "-" + clip.Frames[0] + ".png", Path.Combine(targetDir, clip.Name + ".png"));

            var serializer = new JavaScriptSerializer();
            var utf8 = new UTF8Encoding(false);
            File.WriteAllText(Path.Combine(targetDir, "frames.json"), BuildFramesJson(asm, serializer, baseOutfit, clips), utf8);
            var skinMeta = new Dictionary<string, object> {
                { "format", 1 }, { "name", displayName }, { "author", "" }, { "baseOutfit", baseOutfit }, { "fallback", "idle" }
            };
            File.WriteAllText(Path.Combine(targetDir, "skin.json"), serializer.Serialize(skinMeta), utf8);
            return targetDir;
        }

        static Stream OpenResource(Assembly asm, string resourceName) {
            Stream stream = asm.GetManifestResourceStream(resourceName);
            if (stream == null) throw new InvalidDataException("缺少内置资源：" + resourceName);
            return stream;
        }

        static T ReadJson<T>(Assembly asm, JavaScriptSerializer serializer, string resourceName) {
            using (var reader = new StreamReader(OpenResource(asm, resourceName), Encoding.UTF8))
                return serializer.Deserialize<T>(reader.ReadToEnd());
        }

        // 从内置基底图裁剪第一格（192x208）并编码保存为 idle.png。
        static void ExportIdle(Assembly asm, string resourceName, string destPath) {
            using (Stream stream = OpenResource(asm, resourceName)) {
                BitmapFrame source = BitmapFrame.Create(stream, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
                if (source.PixelWidth < SkinPack.CellWidth || source.PixelHeight < SkinPack.CellHeight)
                    throw new InvalidDataException("内置基底图尺寸不足 192x208：" + resourceName);
                var encoder = new PngBitmapEncoder();
                encoder.Frames.Add(BitmapFrame.Create(new CroppedBitmap(source, new Int32Rect(0, 0, SkinPack.CellWidth, SkinPack.CellHeight))));
                using (FileStream fs = File.Create(destPath)) encoder.Save(fs);
            }
        }

        static void CopyResource(Assembly asm, string resourceName, string destPath) {
            using (Stream stream = OpenResource(asm, resourceName))
            using (FileStream fs = File.Create(destPath))
                stream.CopyTo(fs);
        }

        internal static string BuildFramesJson(Assembly asm, JavaScriptSerializer serializer, string baseOutfit, PetGesture[] clips) {
            var motions = ReadJson<Dictionary<string, PetGesture.Motion>>(asm, serializer, "gesture-motion.json");
            var tracks = ReadJson<Dictionary<string, PetWalk.Track>>(asm, serializer, "walk-motion.json");
            var sb = new StringBuilder();
            sb.Append("{\r\n");
            sb.Append("  \"format\": 1,\r\n");
            sb.Append("  \"baseOutfit\": ").Append(serializer.Serialize(baseOutfit)).Append(",\r\n");
            sb.Append("  \"cellWidth\": ").Append(SkinPack.CellWidth).Append(",\r\n");
            sb.Append("  \"cellHeight\": ").Append(SkinPack.CellHeight).Append(",\r\n");
            sb.Append("  \"columns\": ").Append(SkinPack.SheetColumns).Append(",\r\n");
            sb.Append("  \"actions\": {\r\n");
            for (int i = 0; i < clips.Length; i++) {
                PetGesture clip = clips[i];
                PetGesture.Motion motion;
                if (!motions.TryGetValue(clip.Name, out motion) || motion == null) throw new InvalidDataException("动作元数据缺失：" + clip.Name);
                var info = new Dictionary<string, object> {
                    { "frameCount", SkinPack.FrameCount(clip) }, { "delays", motion.delays },
                    { "width", SkinPack.SheetWidth }, { "height", SkinPack.ExpectedSheetHeight(clip) }
                };
                if (motion.segments != null && motion.segments.Count > 0) info["segments"] = motion.segments;
                if (clip == PetGesture.Walk || clip == PetGesture.Run) {
                    string trackKey = clip == PetGesture.Run ? baseOutfit + "-run" : baseOutfit;
                    PetWalk.Track track;
                    if (!tracks.TryGetValue(trackKey, out track) || track == null) throw new InvalidDataException("步态轨道缺失：" + trackKey);
                    info["track"] = track;
                }
                sb.Append("    ").Append(serializer.Serialize(clip.Name)).Append(": ").Append(serializer.Serialize(info));
                if (i + 1 < clips.Length) sb.Append(",");
                sb.Append("\r\n");
            }
            sb.Append("  }\r\n}\r\n");
            return sb.ToString();
        }
    }
}
