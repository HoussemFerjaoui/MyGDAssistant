using System;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace GrimDawnCompanion.App;

// One Windows.Graphics.Capture session on a worker MTA, bound to the caller's
// verified game HWND. No monitor capture, hooks, game device or cached frames.
internal static class McpGraphicsCapture
{
    private const int Bgra8 = 87; // DXGI_FORMAT_B8G8R8A8_UNORM

    public static BitmapSource Capture(nint window, int width, int height, Int32Rect client, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (window == 0 || width < 400 || height < 300 || (long)width * height > 34_000_000 ||
            client.X < 0 || client.Y < 0 || client.Width < 400 || client.Height < 300 ||
            client.X > width - client.Width || client.Y > height - client.Height)
            throw new ArgumentException("Invalid game window dimensions.");
        Check(RoInitialize(1));
        try
        {
            using var interop = Factory("Windows.Graphics.Capture.GraphicsCaptureItem",
                "3628e81b-3cac-4c60-b7f4-23ce0e0c3356");
            var itemId = new Guid("79c3f95b-31f7-4ec2-a464-632ef5d30760");
            Check(interop.Method<CreateForWindow>(3)(interop.P, window, in itemId, out var itemPtr));
            using var item = new Com(itemPtr);
            RequireSize(item, 7, width, height);

            // D3D_DRIVER_TYPE_HARDWARE, BGRA support, D3D11_SDK_VERSION.
            Check(D3D11CreateDevice(0, 1, 0, 0x20, 0, 0, 7, out var dev, 0, out var ctx));
            using var device = new Com(dev);
            using var context = new Com(ctx);
            using var threading = context.Query("9b7e4e00-342c-4106-a19f-4f2704f689f0");
            threading.Method<ProtectThreads>(5)(threading.P, 1);
            using var dxgi = device.Query("54ec77fa-1377-44e6-8c32-88fd5f44c84c");
            Check(CreateDirect3D11DeviceFromDXGIDevice(dxgi.P, out var inspectablePtr));
            using var inspectable = new Com(inspectablePtr);
            using var graphics = inspectable.Query("a37624ab-8d5f-4650-9d3e-9eae3d9bc670", close: true);
            using var factory = Factory("Windows.Graphics.Capture.Direct3D11CaptureFramePool",
                "589b103f-6bbc-5df5-a991-02e28b3b66d5");
            Check(factory.Method<CreateFreeThreaded>(6)(factory.P, graphics.P, Bgra8, 2,
                new Size { Width = width, Height = height }, out var poolPtr));
            using var pool = new Com(poolPtr, close: true);
            Check(pool.Method<CreateSession>(10)(pool.P, item.P, out var sessionPtr));
            using var session = new Com(sessionPtr, close: true);
            // Keep the Windows pointer out of tooltip and before/after comparisons.
            var cursorId = new Guid("2c39ae40-7d2e-5044-804e-8b6799d4cf9e"); // IGraphicsCaptureSession2
            if (Marshal.QueryInterface(session.P, in cursorId, out var cursorPtr) >= 0)
            {
                using var cursor = new Com(cursorPtr);
                Check(cursor.Method<SetCursor>(7)(cursor.P, 0));
            }
            token.ThrowIfCancellationRequested();
            Check(session.Method<Call>(6)(session.P)); // StartCapture

            long deadline = Environment.TickCount64 + 1200;
            var next = pool.Method<GetObject>(7); // TryGetNextFrame
            while (Environment.TickCount64 < deadline)
            {
                token.ThrowIfCancellationRequested();
                Check(next(pool.P, out var framePtr));
                if (framePtr == 0) { Thread.Sleep(8); continue; }
                using var frame = new Com(framePtr, close: true);
                RequireSize(frame, 8, width, height); // ContentSize
                Check(frame.Method<GetObject>(6)(frame.P, out var surfacePtr));
                using var surface = new Com(surfacePtr);
                using var access = surface.Query("a9b3d012-3df2-4ee3-b8d1-8695f457d3c1");
                var textureId = new Guid("6f15aaf2-d208-4e89-9ab4-489535d34f9c");
                Check(access.Method<GetInterface>(3)(access.P, in textureId, out var texturePtr));
                using var texture = new Com(texturePtr);
                var result = ReadTexture(device, context, texture, width, height, client, deadline, token);
                if (result != null) return result;
                // The first queued frame can be uniform during a presentation transition.
            }
            throw new TimeoutException("Windows returned no usable Grim Dawn frame.");
        }
        finally { RoUninitialize(); }
    }

    private static void RequireSize(Com source, int slot, int width, int height)
    {
        Check(source.Method<GetSize>(slot)(source.P, out var size));
        if (size.Width != width || size.Height != height)
            throw new InvalidOperationException("Game window geometry changed or is unsupported. Retry in borderless mode.");
    }

    private static BitmapSource? ReadTexture(Com device, Com context, Com texture,
        int width, int height, Int32Rect client, long deadline, CancellationToken token)
    {
        texture.Method<GetDesc>(10)(texture.P, out var desc);
        if (desc.Width != width || desc.Height != height || desc.Format != Bgra8 ||
            desc.Samples != 1 || desc.MipLevels != 1 || desc.ArraySize != 1)
            throw new InvalidOperationException("Unexpected game surface format.");
        desc.Usage = 3; // D3D11_USAGE_STAGING
        desc.CpuAccess = 0x20000; // D3D11_CPU_ACCESS_READ
        desc.Bind = desc.Misc = 0;
        Check(device.Method<CreateTexture2D>(5)(device.P, in desc, 0, out var stagingPtr));
        using var staging = new Com(stagingPtr);
        context.Method<CopyResource>(47)(context.P, staging.P, texture.P);
        context.Method<Flush>(111)(context.P);
        var map = context.Method<Map>(14);
        while (Environment.TickCount64 < deadline)
        {
            token.ThrowIfCancellationRequested();
            // D3D11_MAP_READ with DO_NOT_WAIT. Let the caller cancel while the GPU works.
            int hr = map(context.P, staging.P, 0, 1, 0x100000, out var data);
            if (hr == unchecked((int)0x887A000A)) { Thread.Sleep(2); continue; }
            Check(hr);
            try
            {
                int bytes = checked(data.Pitch * height);
                if (data.Pixels == 0 || data.Pitch < width * 4)
                    throw new InvalidOperationException("Invalid game frame stride.");
                if (!HasContent(data.Pixels, data.Pitch, client)) return null;
                token.ThrowIfCancellationRequested();
                var bitmap = BitmapSource.Create(width, height, 96, 96, PixelFormats.Bgr32, null,
                    data.Pixels, bytes, data.Pitch);
                if (client.Width != width || client.Height != height)
                    bitmap = new CroppedBitmap(bitmap, client);
                bitmap.Freeze();
                return bitmap;
            }
            finally { context.Method<Unmap>(15)(context.P, staging.P, 0); }
        }
        throw new TimeoutException("GPU frame readback timed out.");
    }

    // A title bar or a few cursor pixels must not make a blank client look usable.
    private static bool HasContent(nint pixels, int pitch, Int32Rect client)
    {
        int low = 765, high = 0, lit = 0;
        for (int y = client.Y; y < client.Y + client.Height; y += client.Height / 64)
        for (int x = client.X; x < client.X + client.Width; x += client.Width / 64)
        {
            int pixel = Marshal.ReadInt32(pixels, y * pitch + x * 4);
            int sum = (pixel & 255) + ((pixel >> 8) & 255) + ((pixel >> 16) & 255);
            if (sum >= 48) lit++;
            low = Math.Min(low, sum);
            high = Math.Max(high, sum);
        }
        return lit >= 32 && high - low >= 48;
    }

    private static Com Factory(string name, string iid)
    {
        Check(WindowsCreateString(name, name.Length, out var text));
        try
        {
            var id = Guid.Parse(iid);
            Check(RoGetActivationFactory(text, in id, out var ptr));
            return new Com(ptr);
        }
        finally { WindowsDeleteString(text); }
    }

    // Windows SDK ABI. IUnknown reserves slots 0..2 and IInspectable reserves 0..5.
    // Each wrapper owns exactly one COM reference. Capture resources implement IClosable.
    private sealed class Com(nint pointer, bool close = false) : IDisposable
    {
        public nint P { get; } = pointer != 0 ? pointer : throw new InvalidOperationException("Missing capture resource.");
        public T Method<T>(int slot) where T : Delegate =>
            Marshal.GetDelegateForFunctionPointer<T>(Marshal.ReadIntPtr(Marshal.ReadIntPtr(P), slot * IntPtr.Size));
        public Com Query(string iid, bool close = false)
        {
            var id = Guid.Parse(iid);
            Check(Marshal.QueryInterface(P, in id, out var value));
            return new Com(value, close);
        }
        public void Dispose()
        {
            try
            {
                if (!close) return;
                var id = new Guid("30d5a829-7fa4-4026-83bb-d75bae4ea99e");
                if (Marshal.QueryInterface(P, in id, out var ptr) < 0) return;
                using var closable = new Com(ptr);
                closable.Method<Call>(6)(ptr);
            }
            finally { Marshal.Release(P); }
        }
    }

    private static void Check(int hr) => Marshal.ThrowExceptionForHR(hr);
    [StructLayout(LayoutKind.Sequential)] private struct Size { public int Width, Height; }
    [StructLayout(LayoutKind.Sequential)] private struct TextureDesc
    {
        public int Width, Height, MipLevels, ArraySize, Format, Samples, Quality, Usage, Bind, CpuAccess, Misc;
    }
    [StructLayout(LayoutKind.Sequential)] private struct Mapped { public nint Pixels; public int Pitch, DepthPitch; }
    private delegate int CreateForWindow(nint self, nint window, in Guid iid, out nint item);
    private delegate int CreateFreeThreaded(nint self, nint device, int format, int count, Size size, out nint pool);
    private delegate int CreateSession(nint self, nint item, out nint session);
    private delegate int Call(nint self);
    private delegate int SetCursor(nint self, byte enabled);
    private delegate int GetObject(nint self, out nint value);
    private delegate int GetSize(nint self, out Size size);
    private delegate int GetInterface(nint self, in Guid iid, out nint value);
    private delegate int ProtectThreads(nint self, int enable);
    private delegate void GetDesc(nint self, out TextureDesc desc);
    private delegate int CreateTexture2D(nint self, in TextureDesc desc, nint initial, out nint value);
    private delegate void CopyResource(nint self, nint destination, nint source);
    private delegate void Flush(nint self);
    private delegate int Map(nint self, nint texture, int index, int type, int flags, out Mapped data);
    private delegate void Unmap(nint self, nint texture, int index);
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32), DllImport("d3d11.dll")] private static extern int D3D11CreateDevice(nint adapter, int driver,
        nint software, int flags, nint levels, int count, int sdk, out nint device, nint level, out nint context);
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32), DllImport("d3d11.dll")] private static extern int CreateDirect3D11DeviceFromDXGIDevice(nint dxgi, out nint value);
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32), DllImport("combase.dll")] private static extern int RoInitialize(int type);
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32), DllImport("combase.dll")] private static extern void RoUninitialize();
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32), DllImport("combase.dll")] private static extern int RoGetActivationFactory(nint name, in Guid iid, out nint value);
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32), DllImport("combase.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern int WindowsCreateString(string value, int length, out nint text);
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32), DllImport("combase.dll")] private static extern int WindowsDeleteString(nint text);
}
