// 图标绘制和矢量路径。
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using System.Windows.Shell;
using System.Windows.Threading;

namespace Xiaosiyou {
    static partial class Theme {
        public static Path Icon(string name, double size, Brush stroke) {
            bool filled = false;
            string data = IconGeometry(name, out filled);
            var path = new Path {
                Width = size,
                Height = size,
                Stretch = Stretch.Uniform,
                Data = Geometry.Parse(data),
                SnapsToDevicePixels = false,
                VerticalAlignment = VerticalAlignment.Center,
                HorizontalAlignment = HorizontalAlignment.Center
            };
            if (filled) {
                path.Fill = stroke;
            } else {
                path.Stroke = stroke;
                path.StrokeThickness = 1.6;
                path.StrokeStartLineCap = PenLineCap.Round;
                path.StrokeEndLineCap = PenLineCap.Round;
                path.StrokeLineJoin = PenLineJoin.Round;
            }
            return path;
        }

        static string IconGeometry(string name, out bool filled) {
            filled = false;
            switch (name) {
                case "sidebar":
                    return "M3,4 H17 A2,2 0 0 1 19,6 V16 A2,2 0 0 1 17,18 H3 A2,2 0 0 1 1,16 V6 A2,2 0 0 1 3,4 Z M7,4 V18";
                case "plus":
                    return "M10,3 V17 M3,10 H17";
                case "send":
                    return "M10,16 V4 M5,9 L10,4 L15,9";
                case "stop":
                    filled = true;
                    return "M5,5 H15 A1.5,1.5 0 0 1 16.5,6.5 V13.5 A1.5,1.5 0 0 1 15,15 H5 A1.5,1.5 0 0 1 3.5,13.5 V6.5 A1.5,1.5 0 0 1 5,5 Z";
                case "sparkle":
                    return "M10,2 L12,7.5 L17.5,9.5 L12,11.5 L10,17 L8,11.5 L2.5,9.5 L8,7.5 Z";
                case "window":
                    return "M2.5,4 H17.5 A1.5,1.5 0 0 1 19,5.5 V15.5 A1.5,1.5 0 0 1 17.5,17 H2.5 A1.5,1.5 0 0 1 1,15.5 V5.5 A1.5,1.5 0 0 1 2.5,4 Z M1,8 H19";
                case "camera":
                    return "M3,6.5 H6.5 L8,4.5 H12 L13.5,6.5 H17 A1.5,1.5 0 0 1 18.5,8 V15.5 A1.5,1.5 0 0 1 17,17 H3 A1.5,1.5 0 0 1 1.5,15.5 V8 A1.5,1.5 0 0 1 3,6.5 Z M10,14.5 A3,3 0 1 0 10,8.5 A3,3 0 1 0 10,14.5 Z";
                case "refresh":
                    return "M16.5,7.5 A6.5,6.5 0 1 0 15.5,14.5 M16.5,3.5 V7.5 H12.5";
                case "copy":
                    return "M7,7 H16 A1.5,1.5 0 0 1 17.5,8.5 V16.5 A1.5,1.5 0 0 1 16,18 H7 A1.5,1.5 0 0 1 5.5,16.5 V8.5 A1.5,1.5 0 0 1 7,7 Z M4,13.5 H3.5 A1.5,1.5 0 0 1 2,12 V4 A1.5,1.5 0 0 1 3.5,2.5 H11.5 A1.5,1.5 0 0 1 13,4 V4.5";
                case "check":
                    return "M4,10.5 L8.2,14.5 L16,6";
                case "edit":
                    return "M13.5,3.5 L16.5,6.5 L7,16 H4 V13 Z";
                case "trash":
                    return "M3.5,5.5 H16.5 M7.5,5.5 V3.5 H12.5 V5.5 M5.5,5.5 L6.2,16.5 A1,1 0 0 0 7.2,17.5 H12.8 A1,1 0 0 0 13.8,16.5 L14.5,5.5";
                case "settings":
                    return "M4,6 H16 M4,10 H16 M4,14 H16";
                case "minimize":
                    return "M4,10 H16";
                case "maximize":
                    return "M4.5,4.5 H15.5 V15.5 H4.5 Z";
                case "close":
                    return "M5,5 L15,15 M15,5 L5,15";
                case "eye":
                    return "M2,10 C4.5,5.5 7.5,4.5 10,4.5 C12.5,4.5 15.5,5.5 18,10 C15.5,14.5 12.5,15.5 10,15.5 C7.5,15.5 4.5,14.5 2,10 Z M10,12 A2,2 0 1 0 10,8 A2,2 0 1 0 10,12 Z";
                case "eye-off":
                    return "M3,3 L17,17 M6.5,5.5 C7.6,4.9 8.8,4.5 10,4.5 C12.5,4.5 15.5,5.5 18,10 C17,11.8 15.8,13.1 14.5,14 M11.5,15.2 C11,15.4 10.5,15.5 10,15.5 C7.5,15.5 4.5,14.5 2,10 C3.1,8.1 4.4,6.7 5.8,5.8";
                case "folder":
                    return "M2.5,5.5 A1.5,1.5 0 0 1 4,4 H8 L9.8,6 H16 A1.5,1.5 0 0 1 17.5,7.5 V15.5 A1.5,1.5 0 0 1 16,17 H4 A1.5,1.5 0 0 1 2.5,15.5 Z";
                case "external":
                    return "M11,3.5 H16.5 V9 M16.5,3.5 L9.5,10.5 M14.5,11.5 V15.5 A1.5,1.5 0 0 1 13,17 H4.5 A1.5,1.5 0 0 1 3,15.5 V7 A1.5,1.5 0 0 1 4.5,5.5 H8.5";
                case "chevron-down":
                    return "M5,7.5 L10,12.5 L15,7.5";
                case "sun":
                    return "M10,6.5 A3.5,3.5 0 1 0 10,13.5 A3.5,3.5 0 1 0 10,6.5 Z M10,1.6 V3.4 M10,16.6 V18.4 M1.6,10 H3.4 M16.6,10 H18.4 M4.2,4.2 L5.4,5.4 M14.6,14.6 L15.8,15.8 M15.8,4.2 L14.6,5.4 M5.4,14.6 L4.2,15.8";
                case "moon":
                    return "M17.5,12.9 A7.5,7.5 0 1 1 9.3,2.6 A5.9,5.9 0 0 0 17.5,12.9 Z";
                case "list":
                    return "M6.5,5 H17 M6.5,10 H17 M6.5,15 H17 M3,5 H3.4 M3,10 H3.4 M3,15 H3.4";
                case "chat":
                    return "M3.5,4 H16.5 A1.5,1.5 0 0 1 18,5.5 V12.5 A1.5,1.5 0 0 1 16.5,14 H9.5 L6,17 V14 H3.5 A1.5,1.5 0 0 1 2,12.5 V5.5 A1.5,1.5 0 0 1 3.5,4 Z";
                case "run":
                    return "M2.5,15.5 L7,11 L10.5,13.5 L17,6.5 M17,6.5 H13.2 M17,6.5 V10.3";
                case "jump":
                    return "M10,15 V5.5 M6,9.5 L10,5.5 L14,9.5 M4,17.5 H16";
                case "shirt":
                    return "M7,3 L10,5.2 L13,3 L17.5,5.8 L15.6,9 L14,8 V17 H6 V8 L4.4,9 L2.5,5.8 Z";
                case "exit":
                    return "M11.5,3.5 H16 A1.5,1.5 0 0 1 17.5,5 V15 A1.5,1.5 0 0 1 16,16.5 H11.5 M7.5,6.5 L3.5,10 L7.5,13.5 M3.5,10 H12";
                case "smile":
                    return "M10,2.5 A7.5,7.5 0 1 0 10,17.5 A7.5,7.5 0 1 0 10,2.5 Z M7.2,8.2 H7.5 M12.5,8.2 H12.8 M6.8,12 C7.8,13.4 9,14 10,14 C11,14 12.2,13.4 13.2,12";
                case "arrow-down":
                    return "M10,4 V15.5 M5.5,11.5 L10,16 L14.5,11.5";
                case "search":
                    return "M8.8,3.2 A5.6,5.6 0 1 0 8.8,14.4 A5.6,5.6 0 1 0 8.8,3.2 Z M13,13 L17,17";
                case "crop":
                    return "M6,2.5 V13.5 H17 M2.5,6 H13.5 V17";
                case "paperclip":
                    return "M13.5,6.5 L7.5,12.5 A2.2,2.2 0 0 0 10.6,15.6 L16.5,9.7 A3.6,3.6 0 0 0 11.4,4.6 L5.2,10.8 A5,5 0 0 0 12.3,17.8 L17.5,12.6";
                case "clock":
                    return "M10,2.5 A7.5,7.5 0 1 0 10,17.5 A7.5,7.5 0 1 0 10,2.5 Z M10,5.5 V10 L13,12";
                case "pin":
                    return "M12.5,3 L17,7.5 L15,9.5 L11.8,10.2 L9.2,12.8 L10.5,14.5 L8.8,16.2 L6,13.4 L2.8,17.2 L6.6,14 L3.8,11.2 L5.5,9.5 L7.2,10.8 L9.8,8.2 L10.5,5 Z";
                case "chevron-right":
                    return "M7.5,5 L12.5,10 L7.5,15";
                case "pause":
                    return "M7,4.5 V15.5 M13,4.5 V15.5";
                case "play":
                    return "M6.5,4.5 L15.5,10 L6.5,15.5 Z";
                case "chart":
                    return "M3.5,16.5 H16.5 M6,13.5 V9.5 M10,13.5 V5.5 M14,13.5 V11";
                case "alert":
                    return "M10,3 L17.5,16.2 H2.5 Z M10,8.2 V11.6 M10,14 V14.2";
                case "slash":
                    return "M12.8,3.2 L7.2,16.8";
                case "help":
                    return "M10,2.5 A7.5,7.5 0 1 0 10,17.5 A7.5,7.5 0 1 0 10,2.5 Z M7.8,7.8 A2.3,2.3 0 1 1 10.6,10.2 C10,10.6 10,11 10,11.6 M10,14.2 V14.4";
                case "terminal":
                    return "M3.5,5.5 L9.5,10 L3.5,14.5 M10.5,14.5 H17";
                case "chevron-up":
                    return "M5,12.5 L10,7.5 L15,12.5";
                default:
                    return "M10,10 m-4,0 a4,4 0 1,0 8,0 a4,4 0 1,0 -8,0";
            }
        }

        [DllImport("dwmapi.dll", PreserveSig = true)]
        static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);
    }
}
