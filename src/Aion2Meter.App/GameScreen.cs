using System.Runtime.InteropServices;

namespace Aion2Meter.App;

/// <summary>
/// Reads a few pixels of the game window from the screen (no access to the game process: what is drawn on the screen, as a screenshot would).
/// Used to tell an open game menu by its close button (<see cref="Core.CloseButtonMatch"/>).
/// </summary>
internal static partial class GameScreen
{
    private static readonly nint PerMonitorAware = -4;   // DPI_AWARENESS_CONTEXT_PER_MONITOR_AWARE_V2: real pixels, whatever the scaling
    private const int CURSOR_SHOWING = 1, SRCCOPY = 0x00CC0020, BI_RGB = 0, DIB_RGB_COLORS = 0;

    [StructLayout(LayoutKind.Sequential)]
    private struct CursorInfo { public int Size, Flags; public nint Cursor; public int X, Y; }

    [StructLayout(LayoutKind.Sequential)]
    private struct Rect { public int Left, Top, Right, Bottom; }

    [StructLayout(LayoutKind.Sequential)]
    private struct Point { public int X, Y; }

    [StructLayout(LayoutKind.Sequential)]
    private struct BitmapInfoHeader { public int Size, Width, Height; public short Planes, BitCount; public int Compression, SizeImage, XPelsPerMeter, YPelsPerMeter, ClrUsed, ClrImportant; }

    [LibraryImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool GetCursorInfo(ref CursorInfo info);
    [LibraryImport("user32.dll")] private static partial nint GetForegroundWindow();
    [LibraryImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool GetClientRect(nint hwnd, out Rect rect);
    [LibraryImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool ClientToScreen(nint hwnd, ref Point point);
    [LibraryImport("user32.dll")] private static partial uint GetWindowThreadProcessId(nint hwnd, out uint processId);
    [LibraryImport("user32.dll")] private static partial nint SetThreadDpiAwarenessContext(nint context);
    [LibraryImport("user32.dll")] private static partial nint GetDC(nint hwnd);
    [LibraryImport("user32.dll")] private static partial int ReleaseDC(nint hwnd, nint dc);
    [LibraryImport("gdi32.dll")] private static partial nint CreateCompatibleDC(nint dc);
    [LibraryImport("gdi32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool DeleteDC(nint dc);
    [LibraryImport("gdi32.dll")] private static partial nint CreateDIBSection(nint dc, ref BitmapInfoHeader info, uint usage, out nint bits, nint section, uint offset);
    [LibraryImport("gdi32.dll")] private static partial nint SelectObject(nint dc, nint obj);
    [LibraryImport("gdi32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool DeleteObject(nint obj);
    [LibraryImport("gdi32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool BitBlt(nint dest, int x, int y, int width, int height, nint source, int sourceX, int sourceY, int rop);

    /// <summary>The mouse cursor is shown (the game hides it while the mouse turns the camera).</summary>
    public static bool CursorShowing()
    {
        var info = new CursorInfo { Size = Marshal.SizeOf<CursorInfo>() };
        return GetCursorInfo(ref info) && (info.Flags & CURSOR_SHOWING) != 0;
    }

    /// <summary>The window in front, when it belongs to one of these processes.</summary>
    public static nint FrontWindowOf(IReadOnlySet<uint> processes)
    {
        nint hwnd = GetForegroundWindow();
        if (hwnd == 0) return 0;
        GetWindowThreadProcessId(hwnd, out uint pid);
        return processes.Contains(pid) ? hwnd : 0;
    }

    /// <summary>
    /// The brightness (0-255) of a part of a window's client area, as it is on the screen now; null when the window cannot be measured.
    /// <paramref name="box"/> gets the part from the size of the client area (in real pixels).
    /// </summary>
    public static (byte[] Gray, int Width, int Height, int WindowHeight)? Picture(nint hwnd, Func<int, int, (int X, int Y, int Width, int Height)> box)
    {
        nint previous = SetThreadDpiAwarenessContext(PerMonitorAware);
        try
        {
            if (!GetClientRect(hwnd, out var client) || client.Right < 200 || client.Bottom < 200) return null;   // minimised or tiny
            var origin = new Point();
            if (!ClientToScreen(hwnd, ref origin)) return null;
            var (x, y, width, height) = box(client.Right, client.Bottom);
            if (width <= 0 || height <= 0) return null;
            var gray = Grab(origin.X + x, origin.Y + y, width, height);
            return gray is null ? null : (gray, width, height, client.Bottom);
        }
        finally
        {
            if (previous != 0) SetThreadDpiAwarenessContext(previous);
        }
    }

    private static unsafe byte[]? Grab(int x, int y, int width, int height)
    {
        nint screen = GetDC(0);
        if (screen == 0) return null;
        nint memory = CreateCompatibleDC(screen);
        var header = new BitmapInfoHeader { Size = Marshal.SizeOf<BitmapInfoHeader>(), Width = width, Height = -height, Planes = 1, BitCount = 32, Compression = BI_RGB };
        nint bitmap = CreateDIBSection(screen, ref header, DIB_RGB_COLORS, out nint bits, 0, 0);
        try
        {
            if (memory == 0 || bitmap == 0) return null;
            nint old = SelectObject(memory, bitmap);
            bool copied = BitBlt(memory, 0, 0, width, height, screen, x, y, SRCCOPY);
            SelectObject(memory, old);
            if (!copied) return null;
            var gray = new byte[width * height];
            byte* p = (byte*)bits;
            for (int i = 0; i < gray.Length; i++, p += 4) gray[i] = (byte)((p[0] * 29 + p[1] * 150 + p[2] * 77) >> 8);   // BGRA
            return gray;
        }
        finally
        {
            if (bitmap != 0) DeleteObject(bitmap);
            if (memory != 0) DeleteDC(memory);
            ReleaseDC(0, screen);
        }
    }
}
