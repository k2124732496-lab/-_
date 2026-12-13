// 用 Windows 图形捕获取得所选窗口的一帧，包括浏览器和 PDF 的硬件加速画面。
using System;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.WindowsRuntime;
using System.Threading.Tasks;
using Windows.Graphics.Capture;
using Windows.Graphics.DirectX;
using Windows.Graphics.DirectX.Direct3D11;
using Windows.Graphics.Imaging;
using Windows.Storage.Streams;

namespace Xiaosiyou {
    static class WindowCapture {
        [ComImport, Guid("3628e81b-3cac-4c60-b7f4-23ce0e0c3356"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface ICaptureInterop {
            IntPtr CreateForWindow(IntPtr window, ref Guid itemType);
        }
        [DllImport("d3d11.dll")] static extern int D3D11CreateDevice(IntPtr adapter, int driver, IntPtr software,
            uint flags, IntPtr levels, uint count, uint version, out IntPtr device, out int level, IntPtr context);
        [DllImport("d3d11.dll")] static extern int CreateDirect3D11DeviceFromDXGIDevice(IntPtr dxgi, out IntPtr device);
        static IDirect3DDevice Device() {
            IntPtr native, dxgi = IntPtr.Zero, projected = IntPtr.Zero; int level;
            // BGRA 支持用于窗口帧。没有硬件设备时使用 Windows 软件渲染设备。
            if (D3D11CreateDevice(IntPtr.Zero, 1, IntPtr.Zero, 32, IntPtr.Zero, 0, 7, out native, out level, IntPtr.Zero) < 0)
                Marshal.ThrowExceptionForHR(D3D11CreateDevice(IntPtr.Zero, 5, IntPtr.Zero, 32, IntPtr.Zero, 0, 7, out native, out level, IntPtr.Zero));
            try {
                var id = new Guid("54ec77fa-1377-44e6-8c32-88fd5f44c84c");
                Marshal.ThrowExceptionForHR(Marshal.QueryInterface(native, ref id, out dxgi));
                Marshal.ThrowExceptionForHR(CreateDirect3D11DeviceFromDXGIDevice(dxgi, out projected));
                return (IDirect3DDevice)Marshal.GetObjectForIUnknown(projected);
            } finally {
                if (projected != IntPtr.Zero) Marshal.Release(projected);
                if (dxgi != IntPtr.Zero) Marshal.Release(dxgi);
                Marshal.Release(native);
            }
        }
        public static async Task<byte[]> OneFrame(IntPtr window) {
            if (!GraphicsCaptureSession.IsSupported()) throw new InvalidOperationException("当前 Windows 会话不支持窗口截图。");
            var factory = (ICaptureInterop)WindowsRuntimeMarshal.GetActivationFactory(typeof(GraphicsCaptureItem));
            var id = new Guid("79c3f95b-31f7-4ec2-a464-632ef5d30760");
            IntPtr raw = factory.CreateForWindow(window, ref id);
            GraphicsCaptureItem item;
            try { item = (GraphicsCaptureItem)Marshal.GetObjectForIUnknown(raw); } finally { Marshal.Release(raw); }
            using (var device = Device())
            using (var pool = Direct3D11CaptureFramePool.CreateFreeThreaded(device, DirectXPixelFormat.B8G8R8A8UIntNormalized, 1, item.Size))
            using (var session = pool.CreateCaptureSession(item)) {
                var ready = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
                pool.FrameArrived += delegate { ready.TrySetResult(true); };
                session.StartCapture();
                if (await Task.WhenAny(ready.Task, Task.Delay(5000)) != ready.Task)
                    throw new InvalidOperationException("所选窗口暂时没有提供画面，请还原窗口后重试。");
                using (var frame = pool.TryGetNextFrame()) {
                    if (frame == null) throw new InvalidOperationException("没有取得窗口画面，请重试。");
                    using (var bitmap = await SoftwareBitmap.CreateCopyFromSurfaceAsync(frame.Surface))
                    using (var stream = new InMemoryRandomAccessStream()) {
                        var encoder = await BitmapEncoder.CreateAsync(BitmapEncoder.PngEncoderId, stream);
                        encoder.SetSoftwareBitmap(bitmap); await encoder.FlushAsync(); stream.Seek(0);
                        using (var reader = new DataReader(stream)) {
                            var bytes = new byte[(int)stream.Size];
                            await reader.LoadAsync((uint)bytes.Length); reader.ReadBytes(bytes); return bytes;
                        }
                    }
                }
            }
        }
    }
}
