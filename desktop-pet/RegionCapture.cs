// 提供屏幕框选截图、剪贴板图片提取以及本地图片/文本附件读取。
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;

namespace Xiaosiyou {
    static class RegionCapture {
        [DllImport("gdi32.dll")]
        static extern bool DeleteObject(IntPtr hObject);

        static readonly HashSet<string> ImageExts = new HashSet<string>(StringComparer.OrdinalIgnoreCase) {
            ".png", ".jpg", ".jpeg", ".bmp", ".gif"
        };

        static readonly HashSet<string> TextExts = new HashSet<string>(StringComparer.OrdinalIgnoreCase) {
            ".txt", ".md", ".cs", ".py", ".js", ".ts", ".tsx", ".jsx", ".json", ".xml",
            ".yaml", ".yml", ".html", ".htm", ".css", ".sql", ".log", ".ps1", ".sh",
            ".cpp", ".c", ".h", ".hpp", ".java", ".go", ".rs", ".ini", ".cfg", ".csv"
        };

        public static bool IsImageFile(string path) {
            return !String.IsNullOrEmpty(path) && ImageExts.Contains(System.IO.Path.GetExtension(path));
        }

        public static bool IsTextFile(string path) {
            return !String.IsNullOrEmpty(path) && TextExts.Contains(System.IO.Path.GetExtension(path));
        }

        public static byte[] CaptureRegion() {
            var vs = System.Windows.Forms.SystemInformation.VirtualScreen;
            if (vs.Width <= 0 || vs.Height <= 0) return null;

            using (var fullBmp = new Bitmap(vs.Width, vs.Height, System.Drawing.Imaging.PixelFormat.Format32bppArgb)) {
                using (var g = Graphics.FromImage(fullBmp)) {
                    g.CopyFromScreen(vs.Left, vs.Top, 0, 0, new System.Drawing.Size(vs.Width, vs.Height), CopyPixelOperation.SourceCopy);
                }

                IntPtr hBmp = fullBmp.GetHbitmap();
                BitmapSource bgSource;
                try {
                    bgSource = Imaging.CreateBitmapSourceFromHBitmap(
                        hBmp, IntPtr.Zero, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
                    bgSource.Freeze();
                } finally {
                    DeleteObject(hBmp);
                }

                Rect chosenDip = Rect.Empty;
                var overlay = new Window {
                    WindowStyle = WindowStyle.None,
                    ResizeMode = ResizeMode.NoResize,
                    Topmost = true,
                    ShowInTaskbar = false,
                    Cursor = Cursors.Cross,
                    Left = SystemParameters.VirtualScreenLeft,
                    Top = SystemParameters.VirtualScreenTop,
                    Width = SystemParameters.VirtualScreenWidth,
                    Height = SystemParameters.VirtualScreenHeight,
                    Background = new ImageBrush(bgSource) { Stretch = Stretch.Fill }
                };

                var canvas = new Canvas();
                var maskPath = new System.Windows.Shapes.Path {
                    Fill = new SolidColorBrush(System.Windows.Media.Color.FromArgb(118, 18, 16, 15)),
                    IsHitTestVisible = false
                };
                var box = new System.Windows.Shapes.Rectangle {
                    Stroke = Theme.Accent,
                    StrokeThickness = 2,
                    Visibility = Visibility.Collapsed,
                    IsHitTestVisible = false
                };
                var sizeBadge = new Border {
                    Background = Theme.Menu,
                    BorderBrush = Theme.MenuBorder,
                    BorderThickness = new Thickness(1),
                    CornerRadius = new CornerRadius(6),
                    Padding = new Thickness(7, 3, 7, 3),
                    Visibility = Visibility.Collapsed,
                    IsHitTestVisible = false
                };
                var sizeText = new TextBlock {
                    Foreground = Theme.Ink,
                    FontFamily = Theme.UiFont,
                    FontSize = 11.5
                };
                sizeBadge.Child = sizeText;

                var hintPill = new Border {
                    Background = Theme.Menu,
                    BorderBrush = Theme.MenuBorder,
                    BorderThickness = new Thickness(1),
                    CornerRadius = new CornerRadius(14),
                    Padding = new Thickness(14, 6, 14, 6),
                    IsHitTestVisible = false,
                    Child = new TextBlock {
                        Text = "拖动框选要给小丝侑看的区域 · Esc 或右键取消",
                        Foreground = Theme.Ink,
                        FontFamily = Theme.UiFont,
                        FontSize = 12.5
                    }
                };

                canvas.Children.Add(maskPath);
                canvas.Children.Add(box);
                canvas.Children.Add(sizeBadge);
                canvas.Children.Add(hintPill);
                overlay.Content = canvas;

                Action<Rect> updateMask = delegate(Rect sel) {
                    var fullRect = new RectangleGeometry(new Rect(0, 0, Math.Max(1, canvas.ActualWidth), Math.Max(1, canvas.ActualHeight)));
                    if (sel.IsEmpty || sel.Width < 2 || sel.Height < 2) {
                        maskPath.Data = fullRect;
                        box.Visibility = Visibility.Collapsed;
                        sizeBadge.Visibility = Visibility.Collapsed;
                    } else {
                        maskPath.Data = new CombinedGeometry(GeometryCombineMode.Exclude, fullRect, new RectangleGeometry(sel));
                        box.Visibility = Visibility.Visible;
                        box.Width = sel.Width;
                        box.Height = sel.Height;
                        Canvas.SetLeft(box, sel.Left);
                        Canvas.SetTop(box, sel.Top);

                        double sx = canvas.ActualWidth > 1 ? fullBmp.Width / canvas.ActualWidth : 1;
                        double sy = canvas.ActualHeight > 1 ? fullBmp.Height / canvas.ActualHeight : 1;
                        sizeText.Text = Math.Round(sel.Width * sx) + " × " + Math.Round(sel.Height * sy);
                        sizeBadge.Visibility = Visibility.Visible;
                        Canvas.SetLeft(sizeBadge, sel.Left);
                        Canvas.SetTop(sizeBadge, sel.Top >= 28 ? sel.Top - 26 : sel.Bottom + 4);
                    }
                };

                overlay.Loaded += delegate {
                    Canvas.SetLeft(hintPill, Math.Max(12, (canvas.ActualWidth - 290) / 2.0));
                    Canvas.SetTop(hintPill, 20);
                    updateMask(Rect.Empty);
                    overlay.Activate();
                };

                bool dragging = false;
                System.Windows.Point startPt = new System.Windows.Point();

                overlay.KeyDown += delegate(object s, KeyEventArgs e) {
                    if (e.Key == Key.Escape) {
                        chosenDip = Rect.Empty;
                        overlay.DialogResult = false;
                    }
                };
                overlay.MouseRightButtonDown += delegate {
                    chosenDip = Rect.Empty;
                    overlay.DialogResult = false;
                };
                overlay.MouseLeftButtonDown += delegate(object s, MouseButtonEventArgs e) {
                    startPt = e.GetPosition(canvas);
                    dragging = true;
                    canvas.CaptureMouse();
                    updateMask(new Rect(startPt, startPt));
                };
                overlay.MouseMove += delegate(object s, MouseEventArgs e) {
                    if (!dragging) return;
                    var cur = e.GetPosition(canvas);
                    var r = new Rect(
                        Math.Min(startPt.X, cur.X),
                        Math.Min(startPt.Y, cur.Y),
                        Math.Abs(cur.X - startPt.X),
                        Math.Abs(cur.Y - startPt.Y));
                    updateMask(r);
                };
                overlay.MouseLeftButtonUp += delegate(object s, MouseButtonEventArgs e) {
                    if (!dragging) return;
                    dragging = false;
                    canvas.ReleaseMouseCapture();
                    var cur = e.GetPosition(canvas);
                    var r = new Rect(
                        Math.Min(startPt.X, cur.X),
                        Math.Min(startPt.Y, cur.Y),
                        Math.Abs(cur.X - startPt.X),
                        Math.Abs(cur.Y - startPt.Y));
                    if (r.Width >= 8 && r.Height >= 8) {
                        chosenDip = r;
                        overlay.DialogResult = true;
                    } else {
                        updateMask(Rect.Empty);
                    }
                };

                if (overlay.ShowDialog() != true || chosenDip.IsEmpty) return null;

                double scaleX = overlay.ActualWidth > 1 ? fullBmp.Width / overlay.ActualWidth : 1;
                double scaleY = overlay.ActualHeight > 1 ? fullBmp.Height / overlay.ActualHeight : 1;
                int px = Math.Max(0, (int)Math.Round(chosenDip.Left * scaleX));
                int py = Math.Max(0, (int)Math.Round(chosenDip.Top * scaleY));
                int pw = Math.Min(fullBmp.Width - px, Math.Max(1, (int)Math.Round(chosenDip.Width * scaleX)));
                int ph = Math.Min(fullBmp.Height - py, Math.Max(1, (int)Math.Round(chosenDip.Height * scaleY)));
                if (pw < 4 || ph < 4) return null;

                using (var cropped = fullBmp.Clone(new System.Drawing.Rectangle(px, py, pw, ph), fullBmp.PixelFormat)) {
                    return EncodePng(cropped, 1920);
                }
            }
        }

        public static byte[] ClipboardImagePng() {
            try {
                if (System.Windows.Forms.Clipboard.ContainsImage()) {
                    using (var img = System.Windows.Forms.Clipboard.GetImage()) {
                        if (img != null) return EncodePng(img, 1920);
                    }
                }
            } catch (Exception) { }

            try {
                if (Clipboard.ContainsImage()) {
                    var src = Clipboard.GetImage();
                    if (src != null) return EncodeBitmapSourcePng(src, 1920);
                }
            } catch (Exception) { }
            return null;
        }

        public static byte[] FileImagePng(string path) {
            byte[] raw = File.ReadAllBytes(path);
            using (var ms = new MemoryStream(raw))
            using (var img = System.Drawing.Image.FromStream(ms)) {
                return EncodePng(img, 1920);
            }
        }

        static byte[] EncodePng(System.Drawing.Image image, int maxSide) {
            int w = image.Width;
            int h = image.Height;
            if (w <= maxSide && h <= maxSide) {
                using (var ms = new MemoryStream()) {
                    image.Save(ms, ImageFormat.Png);
                    return ms.ToArray();
                }
            }
            double ratio = (double)maxSide / Math.Max(w, h);
            int nw = Math.Max(1, (int)Math.Round(w * ratio));
            int nh = Math.Max(1, (int)Math.Round(h * ratio));
            using (var scaled = new Bitmap(nw, nh, System.Drawing.Imaging.PixelFormat.Format32bppArgb)) {
                using (var g = Graphics.FromImage(scaled)) {
                    g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                    g.DrawImage(image, 0, 0, nw, nh);
                }
                using (var ms = new MemoryStream()) {
                    scaled.Save(ms, ImageFormat.Png);
                    return ms.ToArray();
                }
            }
        }

        static byte[] EncodeBitmapSourcePng(BitmapSource source, int maxSide) {
            BitmapSource target = source;
            if (source.PixelWidth > maxSide || source.PixelHeight > maxSide) {
                double ratio = (double)maxSide / Math.Max(source.PixelWidth, source.PixelHeight);
                target = new TransformedBitmap(source, new ScaleTransform(ratio, ratio));
            }
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(target));
            using (var ms = new MemoryStream()) {
                encoder.Save(ms);
                return ms.ToArray();
            }
        }
    }
}
