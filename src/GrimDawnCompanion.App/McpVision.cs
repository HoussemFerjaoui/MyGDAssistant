using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media.Imaging;

namespace GrimDawnCompanion.App;

internal sealed record McpFrame(nint Handle, int ProcessId, BitmapSource Image);

// Capture exactly one game window per request. WGC can read an obscured window without
// copying the obscuring application. Capturing a frame does not authorize game input.
internal static class McpVision
{
    public static McpFrame Capture(CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        return Thread.CurrentThread.GetApartmentState() == ApartmentState.MTA
            ? CaptureOnWorker(token)
            : Task.Run(() => CaptureOnWorker(token), token).GetAwaiter().GetResult();
    }

    private static McpFrame CaptureOnWorker(CancellationToken token)
    {
        var games = Process.GetProcessesByName("Grim Dawn");
        try
        {
            if (games.Length != 1)
                throw new InvalidOperationException("Open exactly one instance of Grim Dawn.");
            var game = games[0];
            var target = Locate(game);
            var image = McpGraphicsCapture.Capture(target.Handle, target.Width, target.Height, target.Client, token);
            token.ThrowIfCancellationRequested();
            if (Locate(game) != target || image.PixelWidth != target.Client.Width ||
                image.PixelHeight != target.Client.Height)
                throw new InvalidOperationException("The game window changed during capture. Retry.");
            return new McpFrame(target.Handle, game.Id, image);
        }
        catch (Exception ex) when (ex is Win32Exception or COMException or ArgumentException)
        {
            throw new InvalidOperationException("Windows could not capture Grim Dawn. Check the game window and try borderless mode.", ex);
        }
        finally { foreach (var game in games) game.Dispose(); }
    }

    private readonly record struct Target(nint Handle, int Left, int Top, int Width, int Height, Int32Rect Client);

    // The application manifest opts into PerMonitorV2. DWM bounds exclude invisible
    // resize borders. Use the client origin in the same physical space on any monitor.
    private static Target Locate(Process game)
    {
        const uint extendedFrameBounds = 9, cloaked = 14;
        game.Refresh();
        nint window = game.MainWindowHandle;
        var origin = new NativePoint();
        if (window == 0 || game.HasExited || !IsWindowVisible(window) || IsIconic(window) ||
            GetWindowThreadProcessId(window, out int pid) == 0 || pid != game.Id ||
            DwmGetWindowAttribute(window, cloaked, out int hidden, sizeof(int)) != 0 || hidden != 0 ||
            DwmGetWindowAttribute(window, extendedFrameBounds, out NativeRect frame, Marshal.SizeOf<NativeRect>()) != 0 ||
            !GetClientRect(window, out var client) || !ClientToScreen(window, ref origin))
            throw new InvalidOperationException("Restore the Grim Dawn window and retry.");

        return new Target(window, frame.Left, frame.Top, checked(frame.Right - frame.Left), checked(frame.Bottom - frame.Top),
            new Int32Rect(checked(origin.X - frame.Left), checked(origin.Y - frame.Top), client.Right, client.Bottom));
    }

    // Leave coordinates 1:1. Reduce JPEG quality if necessary, never resize the target.
    public static string Encode(McpFrame frame)
    {
        const int maxJpegBytes = 2 * 1024 * 1024;
        using var stream = new MemoryStream();
        foreach (int quality in new[] { 90, 76, 54, 36 })
        {
            stream.SetLength(0);
            var encoder = new JpegBitmapEncoder { QualityLevel = quality };
            encoder.Frames.Add(BitmapFrame.Create(frame.Image));
            encoder.Save(stream);
            if (stream.Length is > 0 and <= maxJpegBytes)
                return Convert.ToBase64String(stream.GetBuffer(), 0, (int)stream.Length);
        }
        throw new InvalidOperationException("The game image is too large. Lower the game resolution and retry.");
    }

    [StructLayout(LayoutKind.Sequential)] private struct NativePoint { public int X, Y; }
    [StructLayout(LayoutKind.Sequential)] private struct NativeRect { public int Left, Top, Right, Bottom; }
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(nint window);
    [DllImport("user32.dll")] private static extern bool IsIconic(nint window);
    [DllImport("user32.dll")] private static extern int GetWindowThreadProcessId(nint window, out int pid);
    [DllImport("user32.dll")] private static extern bool GetClientRect(nint window, out NativeRect rect);
    [DllImport("user32.dll")] private static extern bool ClientToScreen(nint window, ref NativePoint point);
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32), DllImport("dwmapi.dll")]
    private static extern int DwmGetWindowAttribute(nint window, uint id, out int value, int size);
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32), DllImport("dwmapi.dll")]
    private static extern int DwmGetWindowAttribute(nint window, uint id, out NativeRect value, int size);
}
