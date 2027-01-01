// 皮肤编辑器纯内存位图工具：提供无损 PNG 编解码、图集切帧、单帧替换、像素偏移与保明暗换色。
using System;
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Xiaosiyou {
    internal static class SkinEditorBitmap {
        static readonly byte[] PngIhdr = {
            0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0x00, 0x00, 0x00, 0x0D, 0x49, 0x48, 0x44, 0x52
        };

        // 严格校验 PNG 头与目标动作允许的像素尺寸，解码为冻结的 96 DPI 直通 Bgra32 位图。
        public static BitmapSource Decode(byte[] png, PetGesture clip) {
            if (png == null) throw new ArgumentNullException("png");
            int width, height;
            if (!TryReadPngHeader(png, out width, out height))
                throw new InvalidDataException("不是有效的 PNG 文件。");
            if (!IsValidSize(clip, width, height)) {
                if (clip == null)
                    throw new InvalidDataException("idle.png 像素尺寸必须为 192x208，实际为 " + width + "x" + height + "。");
                throw new InvalidDataException("动作图像素尺寸必须为 192x208 或 1536x" + SkinPack.ExpectedSheetHeight(clip) + "，实际为 " + width + "x" + height + "。");
            }

            try {
                using (var ms = new MemoryStream(png, false)) {
                    var decoder = new PngBitmapDecoder(
                        ms,
                        BitmapCreateOptions.PreservePixelFormat | BitmapCreateOptions.IgnoreColorProfile,
                        BitmapCacheOption.OnLoad);
                    if (decoder.Frames == null || decoder.Frames.Count == 0)
                        throw new InvalidDataException("PNG 不包含图像帧。");
                    BitmapSource decoded = decoder.Frames[0];
                    if (decoded.PixelWidth != width || decoded.PixelHeight != height)
                        throw new InvalidDataException("PNG 解码像素尺寸与文件头不一致。");
                    return CreateFrozen(width, height, CopyBgra32Pixels(decoded));
                }
            } catch (InvalidDataException) {
                throw;
            } catch (Exception ex) {
                throw new InvalidDataException("PNG 解码失败：" + ex.Message, ex);
            }
        }

        // 将位图以直通 Bgra32 无损编码为 PNG 字节数组。
        public static byte[] Encode(BitmapSource image) {
            if (image == null) throw new ArgumentNullException("image");
            if (image.PixelWidth <= 0 || image.PixelHeight <= 0)
                throw new ArgumentException("图像像素尺寸无效。", "image");

            BitmapSource normalized = NormalizeBgra32(image);
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(normalized));
            using (var ms = new MemoryStream()) {
                encoder.Save(ms);
                return ms.ToArray();
            }
        }

        // 按 0 基格子索引切出 192x208 单帧；静态单图对任意非负索引均复用该帧。
        public static BitmapSource Frame(BitmapSource sheet, int index) {
            if (sheet == null) throw new ArgumentNullException("sheet");
            if (index < 0) throw new ArgumentOutOfRangeException("index", "帧索引不能小于 0。");

            int w = sheet.PixelWidth, h = sheet.PixelHeight;
            if (w == SkinPack.CellWidth && h == SkinPack.CellHeight)
                return NormalizeBgra32(sheet);
            if (w != SkinPack.SheetWidth || h < SkinPack.CellHeight || (h % SkinPack.CellHeight) != 0)
                throw new ArgumentException("图集尺寸必须为 192x208 或 1536x(208 的整数倍)。", "sheet");

            int rows = h / SkinPack.CellHeight;
            int col = index % SkinPack.SheetColumns;
            int row = index / SkinPack.SheetColumns;
            if (row >= rows)
                throw new ArgumentOutOfRangeException("index", "帧索引超出图集格子范围。");

            BitmapSource bgra = ToBgra32Source(sheet);
            int stride = SkinPack.CellWidth * 4;
            var pixels = new byte[stride * SkinPack.CellHeight];
            bgra.CopyPixels(
                new Int32Rect(col * SkinPack.CellWidth, row * SkinPack.CellHeight, SkinPack.CellWidth, SkinPack.CellHeight),
                pixels, stride, 0);
            return CreateFrozen(SkinPack.CellWidth, SkinPack.CellHeight, pixels);
        }

        // 替换指定格子的单帧：clip 为 null 时直接返回单帧；静态动作先平铺为完整图集再覆写目标格。
        public static BitmapSource Replace(BitmapSource sheet, PetGesture clip, int index, BitmapSource frame) {
            if (frame == null) throw new ArgumentNullException("frame");
            if (frame.PixelWidth != SkinPack.CellWidth || frame.PixelHeight != SkinPack.CellHeight)
                throw new ArgumentException("替换帧像素尺寸必须为 192x208。", "frame");

            if (clip == null) {
                if (index != 0) throw new ArgumentOutOfRangeException("index", "待机图仅包含第 0 帧。");
                return NormalizeBgra32(frame);
            }

            if (sheet == null) throw new ArgumentNullException("sheet");
            int frameCount = SkinPack.FrameCount(clip);
            if (index < 0 || index >= frameCount)
                throw new ArgumentOutOfRangeException("index", "帧索引超出动作总帧数 " + frameCount + "。");

            int expectedHeight = SkinPack.ExpectedSheetHeight(clip);
            int sw = sheet.PixelWidth, sh = sheet.PixelHeight;
            byte[] framePixels = CopyBgra32Pixels(frame);
            byte[] sheetPixels;

            if (sw == SkinPack.CellWidth && sh == SkinPack.CellHeight) {
                sheetPixels = new byte[SkinPack.SheetWidth * expectedHeight * 4];
                byte[] baseCell = CopyBgra32Pixels(sheet);
                for (int i = 0; i < frameCount; i++)
                    BlitCell(i == index ? framePixels : baseCell, sheetPixels, i);
            } else if (sw == SkinPack.SheetWidth && sh == expectedHeight) {
                sheetPixels = CopyBgra32Pixels(sheet);
                BlitCell(framePixels, sheetPixels, index);
            } else {
                throw new ArgumentException("动作图集像素尺寸必须为 192x208 或 1536x" + expectedHeight + "。", "sheet");
            }
            return CreateFrozen(SkinPack.SheetWidth, expectedHeight, sheetPixels);
        }

        // 按像素偏移单帧内容，超出画布部分裁切，空出区域保持全透明。
        public static BitmapSource Shift(BitmapSource frame, int dx, int dy) {
            if (frame == null) throw new ArgumentNullException("frame");
            int w = frame.PixelWidth, h = frame.PixelHeight;
            if (w <= 0 || h <= 0) throw new ArgumentException("图像像素尺寸无效。", "frame");
            if (dx == 0 && dy == 0) return NormalizeBgra32(frame);

            int stride = w * 4;
            var dstPixels = new byte[stride * h];
            if (dx > -w && dx < w && dy > -h && dy < h) {
                int srcX = dx < 0 ? -dx : 0;
                int dstX = dx > 0 ? dx : 0;
                int copyW = w - (dx < 0 ? -dx : dx);
                int srcY = dy < 0 ? -dy : 0;
                int dstY = dy > 0 ? dy : 0;
                int copyH = h - (dy < 0 ? -dy : dy);

                if (copyW > 0 && copyH > 0) {
                    BitmapSource bgra = ToBgra32Source(frame);
                    int copyBytes = copyW * 4;
                    var srcPixels = new byte[copyBytes * copyH];
                    bgra.CopyPixels(new Int32Rect(srcX, srcY, copyW, copyH), srcPixels, copyBytes, 0);
                    for (int row = 0; row < copyH; row++)
                        Buffer.BlockCopy(srcPixels, row * copyBytes, dstPixels, (dstY + row) * stride + dstX * 4, copyBytes);
                }
            }
            return CreateFrozen(w, h, dstPixels);
        }

        // 在颜色距离容差（0~255）内换色，跳过全透明像素并保留原有透明度与明暗层次；无变化返回原引用。
        public static BitmapSource Recolor(BitmapSource image, Color from, Color to, int tolerance) {
            if (image == null) throw new ArgumentNullException("image");
            if (image.PixelWidth <= 0 || image.PixelHeight <= 0)
                throw new ArgumentException("图像像素尺寸无效。", "image");
            if (tolerance < 0 || tolerance > 255)
                throw new ArgumentOutOfRangeException("tolerance", "颜色容差必须在 0~255 之间。");
            if (from.R == to.R && from.G == to.G && from.B == to.B)
                return image;

            byte[] pixels = CopyBgra32Pixels(image);
            int maxDistSq = tolerance * tolerance;
            double fH, fS, fL, tH, tS, tL;
            RgbToHsl(from.R, from.G, from.B, out fH, out fS, out fL);
            RgbToHsl(to.R, to.G, to.B, out tH, out tS, out tL);

            bool changed = false;
            for (int i = 0; i < pixels.Length; i += 4) {
                if (pixels[i + 3] == 0) continue;
                byte b = pixels[i], g = pixels[i + 1], r = pixels[i + 2];
                int dr = r - from.R, dg = g - from.G, db = b - from.B;
                if (dr * dr + dg * dg + db * db > maxDistSq) continue;

                byte nr, ng, nb;
                if (dr == 0 && dg == 0 && db == 0) {
                    nr = to.R; ng = to.G; nb = to.B;
                } else {
                    MapColor(r, g, b, fH, fS, fL, tH, tS, tL, out nr, out ng, out nb);
                }
                if (nr != r || ng != g || nb != b) {
                    pixels[i] = nb;
                    pixels[i + 1] = ng;
                    pixels[i + 2] = nr;
                    changed = true;
                }
            }
            if (!changed) return image;
            return CreateFrozen(image.PixelWidth, image.PixelHeight, pixels);
        }

        static bool TryReadPngHeader(byte[] png, out int width, out int height) {
            width = 0; height = 0;
            if (png.Length < 24) return false;
            for (int i = 0; i < PngIhdr.Length; i++)
                if (png[i] != PngIhdr[i]) return false;
            uint w = ((uint)png[16] << 24) | ((uint)png[17] << 16) | ((uint)png[18] << 8) | png[19];
            uint h = ((uint)png[20] << 24) | ((uint)png[21] << 16) | ((uint)png[22] << 8) | png[23];
            if (w == 0 || h == 0 || w > int.MaxValue || h > int.MaxValue) return false;
            width = (int)w; height = (int)h;
            return true;
        }

        static bool IsValidSize(PetGesture clip, int width, int height) {
            if (width == SkinPack.CellWidth && height == SkinPack.CellHeight) return true;
            if (clip == null) return false;
            return width == SkinPack.SheetWidth && height == SkinPack.ExpectedSheetHeight(clip);
        }

        static BitmapSource NormalizeBgra32(BitmapSource source) {
            if (source.IsFrozen && source.Format == PixelFormats.Bgra32
                && Math.Abs(source.DpiX - 96.0) < 0.01 && Math.Abs(source.DpiY - 96.0) < 0.01)
                return source;
            return CreateFrozen(source.PixelWidth, source.PixelHeight, CopyBgra32Pixels(source));
        }

        static BitmapSource ToBgra32Source(BitmapSource source) {
            if (source.Format == PixelFormats.Bgra32) return source;
            var converted = new FormatConvertedBitmap();
            converted.BeginInit();
            converted.Source = source;
            converted.DestinationFormat = PixelFormats.Bgra32;
            converted.EndInit();
            return converted;
        }

        static byte[] CopyBgra32Pixels(BitmapSource source) {
            BitmapSource bgra = ToBgra32Source(source);
            int stride = bgra.PixelWidth * 4;
            var pixels = new byte[stride * bgra.PixelHeight];
            bgra.CopyPixels(pixels, stride, 0);
            return pixels;
        }

        static BitmapSource CreateFrozen(int width, int height, byte[] pixels) {
            BitmapSource bmp = BitmapSource.Create(width, height, 96.0, 96.0, PixelFormats.Bgra32, null, pixels, width * 4);
            bmp.Freeze();
            return bmp;
        }

        static void BlitCell(byte[] cellPixels, byte[] sheetPixels, int index) {
            int col = index % SkinPack.SheetColumns;
            int row = index / SkinPack.SheetColumns;
            int cellStride = SkinPack.CellWidth * 4;
            int sheetStride = SkinPack.SheetWidth * 4;
            int dstXBytes = col * cellStride;
            int dstStartRow = row * SkinPack.CellHeight;
            for (int y = 0; y < SkinPack.CellHeight; y++)
                Buffer.BlockCopy(cellPixels, y * cellStride, sheetPixels, (dstStartRow + y) * sheetStride + dstXBytes, cellStride);
        }

        // 在 HSL 空间做分段线性明度映射与色相偏移，保留原始阴影和高光层次。
        static void MapColor(byte r, byte g, byte b,
            double fH, double fS, double fL, double tH, double tS, double tL,
            out byte nr, out byte ng, out byte nb) {
            double pH, pS, pL;
            RgbToHsl(r, g, b, out pH, out pS, out pL);

            double newH;
            if (fS < 0.05 || pS < 0.05) {
                newH = tH;
            } else {
                double dH = pH - fH;
                if (dH > 0.5) dH -= 1.0;
                else if (dH < -0.5) dH += 1.0;
                newH = tH + dH;
                if (newH < 0.0) newH += 1.0;
                else if (newH >= 1.0) newH -= 1.0;
            }

            double newS;
            if (tS <= 1e-6) {
                newS = 0.0;
            } else if (fS <= 1e-6) {
                newS = tS;
            } else {
                newS = tS * (pS / fS);
                if (newS > 1.0) newS = 1.0;
            }

            double newL;
            if (pL <= fL) {
                newL = fL > 1e-6 ? tL * (pL / fL) : tL;
            } else {
                newL = (1.0 - fL) > 1e-6 ? tL + (1.0 - tL) * ((pL - fL) / (1.0 - fL)) : tL;
            }
            if (newL < 0.0) newL = 0.0;
            else if (newL > 1.0) newL = 1.0;

            HslToRgb(newH, newS, newL, out nr, out ng, out nb);
        }

        static void RgbToHsl(byte r, byte g, byte b, out double h, out double s, out double l) {
            double rf = r / 255.0, gf = g / 255.0, bf = b / 255.0;
            double max = Math.Max(rf, Math.Max(gf, bf));
            double min = Math.Min(rf, Math.Min(gf, bf));
            l = (max + min) * 0.5;
            double d = max - min;
            if (d < 1e-12) {
                h = 0.0; s = 0.0;
                return;
            }
            s = l > 0.5 ? d / (2.0 - max - min) : d / (max + min);
            if (max == rf) h = (gf - bf) / d + (gf < bf ? 6.0 : 0.0);
            else if (max == gf) h = (bf - rf) / d + 2.0;
            else h = (rf - gf) / d + 4.0;
            h /= 6.0;
        }

        static void HslToRgb(double h, double s, double l, out byte r, out byte g, out byte b) {
            if (s <= 1e-12) {
                byte v = ToByte(l);
                r = v; g = v; b = v;
                return;
            }
            double q = l < 0.5 ? l * (1.0 + s) : l + s - l * s;
            double p = 2.0 * l - q;
            r = ToByte(HueToRgb(p, q, h + 1.0 / 3.0));
            g = ToByte(HueToRgb(p, q, h));
            b = ToByte(HueToRgb(p, q, h - 1.0 / 3.0));
        }

        static double HueToRgb(double p, double q, double t) {
            if (t < 0.0) t += 1.0;
            if (t > 1.0) t -= 1.0;
            if (t < 1.0 / 6.0) return p + (q - p) * 6.0 * t;
            if (t < 0.5) return q;
            if (t < 2.0 / 3.0) return p + (q - p) * (2.0 / 3.0 - t) * 6.0;
            return p;
        }

        static byte ToByte(double unit) {
            if (unit <= 0.0) return 0;
            if (unit >= 1.0) return 255;
            return (byte)Math.Round(unit * 255.0);
        }
    }
}
