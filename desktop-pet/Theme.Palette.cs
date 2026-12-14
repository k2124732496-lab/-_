// 日夜配色和换装强调色。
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
        static void ApplyPalette(bool night) {
            IsNight = night;
            if (night) {
                Paper.Color = ParseColor("#1F1C1B");
                Sidebar.Color = ParseColor("#262221");
                Surface.Color = ParseColor("#2E2927");
                CodeBg.Color = ParseColor("#282422");
                Border.Color = ParseColor("#3B3532");
                BorderStrong.Color = ParseColor("#4C443F");
                Ink.Color = ParseColor("#EFE8E0");
                Muted.Color = ParseColor("#A99E94");
                Hover.Color = ParseColor("#38322E");
                Danger.Color = ParseColor("#E07366");
                DangerSoft.Color = ParseColor("#3B2523");
                DangerPressed.Color = ParseColor("#4A2E2B");
                Menu.Color = ParseColor("#2B2624");
                MenuBorder.Color = ParseColor("#4A423D");
            } else {
                Paper.Color = ParseColor("#FAF6F0");
                Sidebar.Color = ParseColor("#F3ECE2");
                Surface.Color = ParseColor("#FFFFFF");
                CodeBg.Color = ParseColor("#F4EFE6");
                Border.Color = ParseColor("#E6DDD0");
                BorderStrong.Color = ParseColor("#D2C5B4");
                Ink.Color = ParseColor("#2E2623");
                Muted.Color = ParseColor("#6E615B");
                Hover.Color = ParseColor("#EAE0D3");
                Danger.Color = ParseColor("#C43E32");
                DangerSoft.Color = ParseColor("#FCEEEB");
                DangerPressed.Color = ParseColor("#F7DCD6");
                Menu.Color = ParseColor("#FFFCF7");
                MenuBorder.Color = ParseColor("#DCCFBD");
            }
        }

        // 强调色随换装联动；夜间改用更亮的一档，保证在深色纸面上仍然醒目。
        static void ApplyAccent(string outfit) {
            if (IsNight) {
                switch (outfit) {
                    case "white":
                        Accent.Color = ParseColor("#5C8F6E");
                        AccentHover.Color = ParseColor("#4E7E5F");
                        AccentPressed.Color = ParseColor("#426C51");
                        AccentSoft.Color = ParseColor("#20302A");
                        AccentSoftBorder.Color = ParseColor("#355244");
                        AccentInk.Color = ParseColor("#A9D6BC");
                        break;
                    case "navy":
                        Accent.Color = ParseColor("#4A72AD");
                        AccentHover.Color = ParseColor("#3F6399");
                        AccentPressed.Color = ParseColor("#355584");
                        AccentSoft.Color = ParseColor("#1F2B3B");
                        AccentSoftBorder.Color = ParseColor("#34495F");
                        AccentInk.Color = ParseColor("#A9C6EC");
                        break;
                    case "star":
                        Accent.Color = ParseColor("#7D5BB5");
                        AccentHover.Color = ParseColor("#6E4EA3");
                        AccentPressed.Color = ParseColor("#5F4390");
                        AccentSoft.Color = ParseColor("#2A2440");
                        AccentSoftBorder.Color = ParseColor("#463B63");
                        AccentInk.Color = ParseColor("#C6B2EE");
                        break;
                    default:
                        Accent.Color = ParseColor("#D0623F");
                        AccentHover.Color = ParseColor("#C25534");
                        AccentPressed.Color = ParseColor("#B04A2C");
                        AccentSoft.Color = ParseColor("#3A2620");
                        AccentSoftBorder.Color = ParseColor("#5E3B30");
                        AccentInk.Color = ParseColor("#F3B4A2");
                        break;
                }
                return;
            }

            switch (outfit) {
                case "white":
                    Accent.Color = ParseColor("#4A7859");
                    AccentHover.Color = ParseColor("#3E684C");
                    AccentPressed.Color = ParseColor("#33573F");
                    AccentSoft.Color = ParseColor("#E8F2EB");
                    AccentSoftBorder.Color = ParseColor("#C6DFCE");
                    AccentInk.Color = ParseColor("#355C42");
                    break;
                case "navy":
                    Accent.Color = ParseColor("#34588C");
                    AccentHover.Color = ParseColor("#2B4A78");
                    AccentPressed.Color = ParseColor("#223C63");
                    AccentSoft.Color = ParseColor("#E7EEF8");
                    AccentSoftBorder.Color = ParseColor("#C4D5EC");
                    AccentInk.Color = ParseColor("#26436E");
                    break;
                case "star":
                    Accent.Color = ParseColor("#684C96");
                    AccentHover.Color = ParseColor("#593F82");
                    AccentPressed.Color = ParseColor("#4A336E");
                    AccentSoft.Color = ParseColor("#EFEAF8");
                    AccentSoftBorder.Color = ParseColor("#D4C7EC");
                    AccentInk.Color = ParseColor("#4F3778");
                    break;
                default:
                    Accent.Color = ParseColor("#C85A40");
                    AccentHover.Color = ParseColor("#B54E35");
                    AccentPressed.Color = ParseColor("#9E422C");
                    AccentSoft.Color = ParseColor("#FCEBE5");
                    AccentSoftBorder.Color = ParseColor("#F2CEC2");
                    AccentInk.Color = ParseColor("#9E422C");
                    break;
            }
        }

        // XAML 里用 DynamicResource 取这些画刷，换装或换风格后需要重新克隆一份。
        static void RefreshResources(Application app) {
            var res = app.Resources;
            res["PaperBrush"] = Paper.Clone();
            res["SidebarBrush"] = Sidebar.Clone();
            res["SurfaceBrush"] = Surface.Clone();
            res["CodeBgBrush"] = CodeBg.Clone();
            res["BorderBrush"] = Border.Clone();
            res["BorderStrongBrush"] = BorderStrong.Clone();
            res["InkBrush"] = Ink.Clone();
            res["MutedBrush"] = Muted.Clone();
            res["HoverBrush"] = Hover.Clone();
            res["DangerBrush"] = Danger.Clone();
            res["DangerSoftBrush"] = DangerSoft.Clone();
            res["DangerPressedBrush"] = DangerPressed.Clone();
            res["MenuBrush"] = Menu.Clone();
            res["MenuBorderBrush"] = MenuBorder.Clone();

            res["AccentBrush"] = Accent.Clone();
            res["AccentHoverBrush"] = AccentHover.Clone();
            res["AccentPressedBrush"] = AccentPressed.Clone();
            res["AccentSoftBrush"] = AccentSoft.Clone();
            res["AccentSoftBorderBrush"] = AccentSoftBorder.Clone();
            res["AccentInkBrush"] = AccentInk.Clone();
        }

    }
}
