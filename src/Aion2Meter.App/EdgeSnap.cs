using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace Aion2Meter.App;

/// <summary>
/// A window that is being dragged sticks to the edges of the screen (the work area of the monitor it is on, so not under the taskbar) when it comes close: the move of the window is
/// adjusted while the mouse is still down (WM_MOVING), in device pixels, so it works on every monitor and at every scaling.
/// </summary>
internal static class EdgeSnap
{
    private const int WM_MOVING = 0x0216, Reach = 24;   // 24 device pixels at 96 dpi, scaled with the monitor

    [StructLayout(LayoutKind.Sequential)] private struct Rect { public int L, T, R, B; }
    [StructLayout(LayoutKind.Sequential)] private struct MonitorInfo { public int Size; public Rect Monitor, Work; public int Flags; }

    [DllImport("user32.dll")] private static extern nint MonitorFromRect(ref Rect rect, uint flags);
    [DllImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool GetMonitorInfo(nint monitor, ref MonitorInfo info);
    [DllImport("user32.dll")] private static extern uint GetDpiForWindow(nint hwnd);

    /// <summary>Makes the window follow the "화면 가장자리에 붙이기" setting while it is dragged.</summary>
    public static void Attach(Window w) =>
        w.SourceInitialized += (_, _) => HwndSource.FromHwnd(new WindowInteropHelper(w).Handle)?.AddHook(Hook);

    private static nint Hook(nint hwnd, int msg, nint wParam, nint lParam, ref bool handled)
    {
        if (msg != WM_MOVING || !WindowPrefs.SnapToEdges) return 0;
        var rect = Marshal.PtrToStructure<Rect>(lParam);
        var monitor = MonitorFromRect(ref rect, 2 /* nearest */);
        var info = new MonitorInfo { Size = Marshal.SizeOf<MonitorInfo>() };
        if (!GetMonitorInfo(monitor, ref info)) return 0;
        var work = info.Work;
        int reach = (int)Math.Round(Reach * Math.Max(96, GetDpiForWindow(hwnd)) / 96.0);
        int width = rect.R - rect.L, height = rect.B - rect.T;
        var old = rect;
        if (Math.Abs(rect.L - work.L) <= reach) { rect.L = work.L; rect.R = rect.L + width; }
        else if (Math.Abs(rect.R - work.R) <= reach) { rect.R = work.R; rect.L = rect.R - width; }
        if (Math.Abs(rect.T - work.T) <= reach) { rect.T = work.T; rect.B = rect.T + height; }
        else if (Math.Abs(rect.B - work.B) <= reach) { rect.B = work.B; rect.T = rect.B - height; }
        if (rect.L == old.L && rect.T == old.T) return 0;
        Marshal.StructureToPtr(rect, lParam, false);
        handled = true;
        return 1;   // TRUE: the rectangle was changed
    }
}
