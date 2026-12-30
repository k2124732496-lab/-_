// 根据本机时间与最近输入间隔安排问候和休息提醒，不读取输入内容。
using System;
using System.Runtime.InteropServices;

namespace Xiaosiyou {
    sealed class CompanionCare {
        [StructLayout(LayoutKind.Sequential)]
        struct LastInput {
            public uint Size, Tick;
        }
        [DllImport("user32.dll")]
        static extern bool GetLastInputInfo(ref LastInput info);

        int activeMinutes;
        bool stretch;
        DateTime lastTick = DateTime.Now;

        public static bool Night(DateTime now) {
            return now.Hour >= 22 || now.Hour < 6;
        }

        // 返回本机最近一次键鼠输入至今的空闲毫秒数，不读取任何输入内容。
        public static uint IdleMilliseconds() {
            var info = new LastInput { Size = (uint)Marshal.SizeOf(typeof(LastInput)) };
            if (!GetLastInputInfo(ref info)) return 0;
            return unchecked((uint)Environment.TickCount - info.Tick);
        }

        public static string Greeting(DateTime now) {
            if (Night(now)) return "这么晚还在呀，我轻一点陪你。";
            if (now.Hour < 11) return "早呀！今天想从哪件小事开始？";
            if (now.Hour < 14) return "中午好，吃过饭了吗？";
            if (now.Hour < 18) return "下午好呀，今天也一起加油。";
            return "晚上好，今天过得怎么样？";
        }

        public string Tick(bool enabled, bool available) {
            var info = new LastInput { Size = (uint)Marshal.SizeOf(typeof(LastInput)) };
            var now = DateTime.Now;
            bool resumed = (now-lastTick).TotalMinutes > 3;
            lastTick = now;
            if (!enabled || resumed || !GetLastInputInfo(ref info)) {
                activeMinutes = 0;
                return null;
            }
            uint idle = unchecked((uint)Environment.TickCount - info.Tick);
            if (idle >= 300000) activeMinutes = 0;
            if (idle >= 60000 || ++activeMinutes < 60 || !available) return null;
            activeMinutes = 0;
            stretch = !stretch;
            if (Night(now)) return "夜深啦，手头这段收个尾，早点休息吧。";
            return stretch ? "陪你坐了好久啦，起来伸个懒腰吧。" : "要不要喝口水，顺便看看窗外？";
        }
    }
}
