// 独立线程处理物理输入和急停，只检查消息类型，不读取键值。
using System;
using System.Threading;
using System.Runtime.InteropServices;
using Forms = System.Windows.Forms;
namespace Xiaosiyou {
    sealed class AssistantInput : Forms.NativeWindow {
        [StructLayout(LayoutKind.Sequential)]
        struct Device { public ushort Page, Usage; public uint Flags; public IntPtr Target; }
        [DllImport("user32.dll")] static extern bool RegisterRawInputDevices(Device[] devices,uint count,uint size);
        [DllImport("user32.dll")] static extern bool RegisterHotKey(IntPtr hwnd,int id,uint modifiers,uint key);
        [DllImport("user32.dll")] static extern bool UnregisterHotKey(IntPtr hwnd,int id);
        [DllImport("user32.dll")] static extern bool PostMessage(IntPtr hwnd,int msg,IntPtr a,IntPtr b);
        readonly ManualResetEventSlim ready=new ManualResetEventSlim();
        public string Shortcut;
        public bool Available;
        public AssistantInput() {
            var thread=new Thread(Run){IsBackground=true};
            thread.SetApartmentState(ApartmentState.STA);
            thread.Start();
            ready.Wait(2000);
        }
        bool Listen(bool on) {
            var target=on?Handle:IntPtr.Zero;
            uint flags=on?256u:1u;
            return RegisterRawInputDevices(new[]{
                new Device{Page=1,Usage=2,Flags=flags,Target=target},
                new Device{Page=1,Usage=6,Flags=flags,Target=target}
            },2,(uint)Marshal.SizeOf(typeof(Device)));
        }
        void Run() {
            try {
                CreateHandle(new Forms.CreateParams{Parent=new IntPtr(-3)});
                Available=Listen(true);
                if(RegisterHotKey(Handle,1,3,27)) Shortcut="Ctrl + Alt + Esc";
                else if(RegisterHotKey(Handle,1,3,122)) Shortcut="Ctrl + Alt + F11";
                ready.Set();
                Forms.Application.Run();
            } catch(Exception) { Available=false; ready.Set(); }
            finally {
                if(Handle!=IntPtr.Zero) { UnregisterHotKey(Handle,1); Listen(false); DestroyHandle(); }
            }
        }
        protected override void WndProc(ref Forms.Message m) {
            if(m.Msg==0x312) AssistantDesk.Emergency();
            if(m.Msg==255) AssistantDesk.UserInput();
            if(m.Msg==0x8001) Forms.Application.ExitThread();
            base.WndProc(ref m);
        }
        public void Close() { PostMessage(Handle,0x8001,IntPtr.Zero,IntPtr.Zero); }
    }
}
