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
                if (HighContrast) {
                    Paper.Color = ParseColor("#100F0E");
                    Sidebar.Color = ParseColor("#181615");
                    Surface.Color = ParseColor("#1E1C1A");
                    CodeBg.Color = ParseColor("#171514");
                    Border.Color = ParseColor("#786E67");
                    BorderStrong.Color = ParseColor("#9E938B");
                    Ink.Color = ParseColor("#FFFFFF");
                    Muted.Color = ParseColor("#E6DDD3");
                    Hover.Color = ParseColor("#332E2B");
                    Danger.Color = ParseColor("#FF8A7A");
                    DangerSoft.Color = ParseColor("#422320");
                    DangerPressed.Color = ParseColor("#572F2B");
                    Menu.Color = ParseColor("#1E1B1A");
                    MenuBorder.Color = ParseColor("#8A7F78");
                } else {
                    Paper.Color = ParseColor("#1B1918");
                    Sidebar.Color = ParseColor("#23201E");
                    Surface.Color = ParseColor("#2B2725");
                    CodeBg.Color = ParseColor("#24201F");
                    Border.Color = ParseColor("#423B36");
                    BorderStrong.Color = ParseColor("#564D47");
                    Ink.Color = ParseColor("#F5F1EB");
                    Muted.Color = ParseColor("#BFB5AB");
                    Hover.Color = ParseColor("#38322E");
                    Danger.Color = ParseColor("#E27567");
                    DangerSoft.Color = ParseColor("#3A2422");
                    DangerPressed.Color = ParseColor("#4B2E2B");
                    Menu.Color = ParseColor("#282422");
                    MenuBorder.Color = ParseColor("#504741");
                }
            } else {
                if (HighContrast) {
                    Paper.Color = ParseColor("#FFFFFF");
                    Sidebar.Color = ParseColor("#EFECE6");
                    Surface.Color = ParseColor("#FFFFFF");
                    CodeBg.Color = ParseColor("#EAE5DC");
                    Border.Color = ParseColor("#8C7F70");
                    BorderStrong.Color = ParseColor("#5E5348");
                    Ink.Color = ParseColor("#0D0B0A");
                    Muted.Color = ParseColor("#2E2622");
                    Hover.Color = ParseColor("#DFD7CA");
                    Danger.Color = ParseColor("#AD2A20");
                    DangerSoft.Color = ParseColor("#FDE9E6");
                    DangerPressed.Color = ParseColor("#F9D0CA");
                    Menu.Color = ParseColor("#FFFFFF");
                    MenuBorder.Color = ParseColor("#6B5F53");
                } else {
                    Paper.Color = ParseColor("#FBF8F3");
                    Sidebar.Color = ParseColor("#F2EDE4");
                    Surface.Color = ParseColor("#FFFFFF");
                    CodeBg.Color = ParseColor("#F5F0E8");
                    Border.Color = ParseColor("#DDD4C6");
                    BorderStrong.Color = ParseColor("#C7BAAA");
                    Ink.Color = ParseColor("#1E1815");
                    Muted.Color = ParseColor("#574B44");
                    Hover.Color = ParseColor("#EAE2D6");
                    Danger.Color = ParseColor("#C03B2F");
                    DangerSoft.Color = ParseColor("#FCEEEB");
                    DangerPressed.Color = ParseColor("#F6DBD4");
                    Menu.Color = ParseColor("#FFFDF9");
                    MenuBorder.Color = ParseColor("#D5CBB9");
                }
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
                        AccentSoftBorder.Color = ParseColor(HighContrast ? "#5C8F6E" : "#355244");
                        AccentInk.Color = ParseColor(HighContrast ? "#C9F0DA" : "#A9D6BC");
                        break;
                    case "navy":
                        Accent.Color = ParseColor("#4A72AD");
                        AccentHover.Color = ParseColor("#3F6399");
                        AccentPressed.Color = ParseColor("#355584");
                        AccentSoft.Color = ParseColor("#1F2B3B");
                        AccentSoftBorder.Color = ParseColor(HighContrast ? "#5A82BC" : "#34495F");
                        AccentInk.Color = ParseColor(HighContrast ? "#CBE0FA" : "#A9C6EC");
                        break;
                    case "star":
                        Accent.Color = ParseColor("#7D5BB5");
                        AccentHover.Color = ParseColor("#6E4EA3");
                        AccentPressed.Color = ParseColor("#5F4390");
                        AccentSoft.Color = ParseColor("#2A2440");
                        AccentSoftBorder.Color = ParseColor(HighContrast ? "#8D6BC7" : "#463B63");
                        AccentInk.Color = ParseColor(HighContrast ? "#DFD0FA" : "#C6B2EE");
                        break;
                    default:
                        Accent.Color = ParseColor("#D0623F");
                        AccentHover.Color = ParseColor("#C25534");
                        AccentPressed.Color = ParseColor("#B04A2C");
                        AccentSoft.Color = ParseColor("#3A2620");
                        AccentSoftBorder.Color = ParseColor(HighContrast ? "#A45E4A" : "#5E3B30");
                        AccentInk.Color = ParseColor(HighContrast ? "#FFD1C2" : "#F3B4A2");
                        break;
                }
                return;
            }

            switch (outfit) {
                case "white":
                    Accent.Color = ParseColor("#416E51");
                    AccentHover.Color = ParseColor("#365D44");
                    AccentPressed.Color = ParseColor("#2C4C38");
                    AccentSoft.Color = ParseColor("#E7F1EA");
                    AccentSoftBorder.Color = ParseColor(HighContrast ? "#7AA88A" : "#C3DEC9");
                    AccentInk.Color = ParseColor(HighContrast ? "#1B3B26" : "#2D523A");
                    break;
                case "navy":
                    Accent.Color = ParseColor("#2F5385");
                    AccentHover.Color = ParseColor("#264570");
                    AccentPressed.Color = ParseColor("#1E385C");
                    AccentSoft.Color = ParseColor("#E6EDF7");
                    AccentSoftBorder.Color = ParseColor(HighContrast ? "#7E9EC9" : "#C1D2EB");
                    AccentInk.Color = ParseColor(HighContrast ? "#142B4F" : "#213D66");
                    break;
                case "star":
                    Accent.Color = ParseColor("#62468F");
                    AccentHover.Color = ParseColor("#533A7A");
                    AccentPressed.Color = ParseColor("#452F66");
                    AccentSoft.Color = ParseColor("#EFE9F8");
                    AccentSoftBorder.Color = ParseColor(HighContrast ? "#9D85C4" : "#D2C4EA");
                    AccentInk.Color = ParseColor(HighContrast ? "#341F57" : "#493270");
                    break;
                default:
                    Accent.Color = ParseColor("#C4553B");
                    AccentHover.Color = ParseColor("#B04830");
                    AccentPressed.Color = ParseColor("#983D28");
                    AccentSoft.Color = ParseColor("#FBEBE5");
                    AccentSoftBorder.Color = ParseColor(HighContrast ? "#C98C78" : "#F0CCC0");
                    AccentInk.Color = ParseColor(HighContrast ? "#7A2715" : "#983D28");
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
