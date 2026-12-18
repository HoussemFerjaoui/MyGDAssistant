using System.Runtime.InteropServices;
using GrimDawnCompanion.Core;

namespace GrimDawnCompanion.App;

// Grim Dawn reads mouse events through DirectInput. Require the foreground game at
// the exact preview point and send one contiguous pair. Never steal focus or retry.
internal sealed class McpInput : IMcpSurface
{
    public McpScreen Grab(CancellationToken token)
    {
        var frame = McpVision.Capture(token);
        int width = frame.Image.PixelWidth, height = frame.Image.PixelHeight;
        var data = new byte[checked(width * height * 4)];
        frame.Image.CopyPixels(data,width * 4,0);
        return new McpScreen(frame.Handle,frame.ProcessId,width,height,data,() => McpVision.Encode(frame));
    }

    public void Settle(CancellationToken token)
    {
        if (token.WaitHandle.WaitOne(450)) token.ThrowIfCancellationRequested();
    }

    public bool Point(McpScreen frame, int x, int y)
        => Ready(frame,x,y,out var pixel) && SetCursorPos(pixel.X,pixel.Y);

    public bool Click(McpScreen frame, int x, int y, bool right)
    {
        var pair = new[] { Button(right ? 8u : 2u), Button(right ? 16u : 4u) };
        int size = Marshal.SizeOf<Input>();
        if (!Ready(frame,x,y,out var pixel) || !GetCursorPos(out var current)
            || pixel.X != current.X || pixel.Y != current.Y
            || WindowFromPoint(current) != frame.Window || GetForegroundWindow() != frame.Window) return false;
        uint sent = SendInput(2,pair,size);
        if (sent == 1)
        {
            // The down event got through. Only attempt to release it. Never repeat down.
            SendInput(1,[pair[1]],size);
            throw new InvalidOperationException("Incomplete mouse input.");
        }
        return sent == 2;
    }

    private static Input Button(uint flags) => new() { Type = 0, Mouse = new Mouse { Flags = flags } };
    [StructLayout(LayoutKind.Sequential)]
    private struct Mouse
    {
        public int X, Y;
        public uint Data, Flags, Time;
        public nuint Extra;
    }
    [StructLayout(LayoutKind.Sequential)]
    private struct Input { public uint Type; public Mouse Mouse; }

    private static bool Ready(McpScreen frame,int x,int y,out Pixel pixel)
    {
        pixel = new Pixel { X = x, Y = y };
        nint window = frame.Window;
        if (window == 0 || x < 0 || y < 0 || x >= frame.Width || y >= frame.Height
            || window != GetForegroundWindow() || !IsWindowEnabled(window) || IsIconic(window)
            || GetWindowThreadProcessId(window,out int pid) == 0 || pid != frame.ProcessId
            || !GetClientRect(window,out var rect) || rect.Right != frame.Width || rect.Bottom != frame.Height
            || !ClientToScreen(window,ref pixel) || WindowFromPoint(pixel) != window) return false;
        foreach (int key in new[] { 1,2,4,5,6,16,17,18,27,91,92 })
            if ((GetAsyncKeyState(key) & 0x8000) != 0) return false;
        // Last of all: while MyGDAssistant's in-game panel or one of its questions can be pressed, the
        // pointer is not moved and nothing is clicked. A click there would press the panel.
        return GetForegroundWindow() == window && !OverlayGate.Read(frame.ProcessId).Blocked;
    }

    [StructLayout(LayoutKind.Sequential)] private struct Pixel { public int X, Y; }
    [StructLayout(LayoutKind.Sequential)] private struct Rect { public int Left, Top, Right, Bottom; }
    private const string User = "user32.dll";
    [DllImport(User)] private static extern nint GetForegroundWindow();
    [DllImport(User)] private static extern uint GetWindowThreadProcessId(nint window,out int processId);
    [DllImport(User)] private static extern bool GetClientRect(nint window,out Rect bounds);
    [DllImport(User)] private static extern bool ClientToScreen(nint window,ref Pixel point);
    [DllImport(User)] private static extern bool IsWindowEnabled(nint window);
    [DllImport(User)] private static extern bool IsIconic(nint window);
    [DllImport(User)] private static extern nint WindowFromPoint(Pixel point);
    [DllImport(User)] private static extern short GetAsyncKeyState(int key);
    [DllImport(User)] private static extern bool GetCursorPos(out Pixel point);
    [DllImport(User)] private static extern bool SetCursorPos(int x,int y);
    [DllImport(User)] private static extern uint SendInput(uint count, [In] Input[] inputs, int size);
}
