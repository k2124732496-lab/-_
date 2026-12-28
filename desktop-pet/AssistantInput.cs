// 独立线程处理物理输入、急停与独立关闭 ADMIN 快捷键；仅检查事件类型与快捷键码，不记录按键内容。
using System;
using System.Threading;
using System.Runtime.InteropServices;
using Forms = System.Windows.Forms;

namespace Xiaosiyou {
    internal enum RawKeyAction {
        Ignore = 0,
        UserTakeover = 1
    }

    sealed class AssistantInput : Forms.NativeWindow {
        const uint RidInput = 0x10000003u;
        const uint RimTypeMouse = 0u;
        const uint RimTypeKeyboard = 1u;
        const ushort RiKeyBreak = 0x0001;
        const int WmInput = 0x00FF;
        const int WmHotKey = 0x0312;
        const int WmExit = 0x8001;

        const int HotKeyEmergency = 1;
        const int HotKeyAdminOff = 2;

        const ushort VkControl = 0x11;
        const ushort VkLControl = 0xA2;
        const ushort VkRControl = 0xA3;
        const ushort VkMenu = 0x12;
        const ushort VkLMenu = 0xA4;
        const ushort VkRMenu = 0xA5;

        const ushort VkEscape = 0x1B;
        const ushort VkF11 = 0x7A;
        const ushort VkD = 0x44;
        const ushort VkF10 = 0x79;

        [StructLayout(LayoutKind.Sequential)]
        struct Device {
            public ushort Page;
            public ushort Usage;
            public uint Flags;
            public IntPtr Target;
        }

        // 64 位 Windows 下 RAWINPUTHEADER 为 24 字节，与原生结构体保持逐字段对齐。
        [StructLayout(LayoutKind.Sequential)]
        struct RawInputHeader {
            public uint dwType;
            public uint dwSize;
            public IntPtr hDevice;
            public IntPtr wParam;
        }

        // 显式补齐 usFlags 后的 2 字节填充，与 Win32 RAWMOUSE（24 字节）偏移完全一致。
        [StructLayout(LayoutKind.Sequential)]
        struct RawMouse {
            public ushort usFlags;
            public ushort pad;
            public ushort usButtonFlags;
            public ushort usButtonData;
            public uint ulRawButtons;
            public int lLastX;
            public int lLastY;
            public uint ulExtraInformation;
        }

        [StructLayout(LayoutKind.Sequential)]
        struct RawKeyboard {
            public ushort MakeCode;
            public ushort Flags;
            public ushort Reserved;
            public ushort VKey;
            public uint Message;
            public uint ExtraInformation;
        }

        [DllImport("user32.dll")] static extern bool RegisterRawInputDevices(Device[] devices, uint count, uint size);
        [DllImport("user32.dll")] static extern uint GetRawInputData(IntPtr hRawInput, uint uiCommand, IntPtr pData, ref uint pcbSize, uint cbSizeHeader);
        [DllImport("user32.dll")] static extern short GetAsyncKeyState(int vKey);
        [DllImport("user32.dll")] static extern bool RegisterHotKey(IntPtr hwnd, int id, uint modifiers, uint key);
        [DllImport("user32.dll")] static extern bool UnregisterHotKey(IntPtr hwnd, int id);
        [DllImport("user32.dll")] static extern bool PostMessage(IntPtr hwnd, int msg, IntPtr a, IntPtr b);

        readonly ManualResetEventSlim ready = new ManualResetEventSlim();
        ushort emergencyVk;
        ushort adminOffVk;
        public string Shortcut;
        public string AdminOffShortcut;
        public bool Available;

        public AssistantInput() {
            var thread = new Thread(Run) { IsBackground = true };
            thread.SetApartmentState(ApartmentState.STA);
            thread.Start();
            ready.Wait(2000);
        }

        // 纯静态键盘事件判定：过滤抬键、修饰键本身与已注册快捷键，避免按下关闭 ADMIN 或急停键时误触发普通接管。
        internal static RawKeyAction ClassifyRawKey(ushort vkey, bool isKeyUp, bool ctrlDown, bool altDown, ushort emergencyVk, ushort adminOffVk) {
            if (isKeyUp) return RawKeyAction.Ignore;
            if (vkey == VkControl || vkey == VkLControl || vkey == VkRControl ||
                vkey == VkMenu || vkey == VkLMenu || vkey == VkRMenu) {
                return RawKeyAction.Ignore;
            }
            if (ctrlDown && altDown &&
                ((emergencyVk != 0 && vkey == emergencyVk) || (adminOffVk != 0 && vkey == adminOffVk))) {
                return RawKeyAction.Ignore;
            }
            return RawKeyAction.UserTakeover;
        }

        bool Listen(bool on) {
            var target = on ? Handle : IntPtr.Zero;
            uint flags = on ? 256u : 1u;
            return RegisterRawInputDevices(new[] {
                new Device { Page = 1, Usage = 2, Flags = flags, Target = target },
                new Device { Page = 1, Usage = 6, Flags = flags, Target = target }
            }, 2, (uint)Marshal.SizeOf(typeof(Device)));
        }

        void Run() {
            try {
                CreateHandle(new Forms.CreateParams { Parent = new IntPtr(-3) });
                Available = Listen(true);
                if (RegisterHotKey(Handle, HotKeyEmergency, 3, VkEscape)) {
                    Shortcut = "Ctrl + Alt + Esc";
                    emergencyVk = VkEscape;
                } else if (RegisterHotKey(Handle, HotKeyEmergency, 3, VkF11)) {
                    Shortcut = "Ctrl + Alt + F11";
                    emergencyVk = VkF11;
                }
                if (RegisterHotKey(Handle, HotKeyAdminOff, 3, VkD)) {
                    AdminOffShortcut = "Ctrl + Alt + D";
                    adminOffVk = VkD;
                } else if (RegisterHotKey(Handle, HotKeyAdminOff, 3, VkF10)) {
                    AdminOffShortcut = "Ctrl + Alt + F10";
                    adminOffVk = VkF10;
                }
                ready.Set();
                Forms.Application.Run();
            } catch (Exception) {
                Available = false;
                ready.Set();
            } finally {
                if (Handle != IntPtr.Zero) {
                    UnregisterHotKey(Handle, HotKeyAdminOff);
                    UnregisterHotKey(Handle, HotKeyEmergency);
                    Listen(false);
                    DestroyHandle();
                }
            }
        }

        void HandleRawInput(IntPtr hRawInput) {
            uint headerSize = (uint)Marshal.SizeOf(typeof(RawInputHeader));
            uint size = 0;
            if (GetRawInputData(hRawInput, RidInput, IntPtr.Zero, ref size, headerSize) != 0 || size < headerSize) return;

            IntPtr buffer = Marshal.AllocHGlobal((int)size);
            try {
                if (GetRawInputData(hRawInput, RidInput, buffer, ref size, headerSize) != size) return;
                var header = (RawInputHeader)Marshal.PtrToStructure(buffer, typeof(RawInputHeader));
                IntPtr payload = new IntPtr(buffer.ToInt64() + headerSize);

                if (header.dwType == RimTypeMouse) {
                    int mouseSize = Marshal.SizeOf(typeof(RawMouse));
                    if (size < headerSize + (uint)mouseSize) return;
                    var mouse = (RawMouse)Marshal.PtrToStructure(payload, typeof(RawMouse));
                    if (mouse.lLastX != 0 || mouse.lLastY != 0 || mouse.usButtonFlags != 0) {
                        AssistantDesk.UserInput();
                    }
                } else if (header.dwType == RimTypeKeyboard) {
                    int keySize = Marshal.SizeOf(typeof(RawKeyboard));
                    if (size < headerSize + (uint)keySize) return;
                    var keyboard = (RawKeyboard)Marshal.PtrToStructure(payload, typeof(RawKeyboard));
                    bool isKeyUp = (keyboard.Flags & RiKeyBreak) != 0;
                    bool ctrlDown = (GetAsyncKeyState(VkControl) & 0x8000) != 0;
                    bool altDown = (GetAsyncKeyState(VkMenu) & 0x8000) != 0;
                    if (ClassifyRawKey(keyboard.VKey, isKeyUp, ctrlDown, altDown, emergencyVk, adminOffVk) == RawKeyAction.UserTakeover) {
                        AssistantDesk.UserInput();
                    }
                }
            } finally {
                Marshal.FreeHGlobal(buffer);
            }
        }

        protected override void WndProc(ref Forms.Message m) {
            if (m.Msg == WmHotKey) {
                if (m.WParam == (IntPtr)HotKeyEmergency) AssistantDesk.Emergency();
                else if (m.WParam == (IntPtr)HotKeyAdminOff) AssistantDesk.CloseCurrentAdminByHotkey();
            } else if (m.Msg == WmInput) {
                HandleRawInput(m.LParam);
            } else if (m.Msg == WmExit) {
                Forms.Application.ExitThread();
            }
            base.WndProc(ref m);
        }

        public void Close() {
            PostMessage(Handle, WmExit, IntPtr.Zero, IntPtr.Zero);
        }
    }
}
