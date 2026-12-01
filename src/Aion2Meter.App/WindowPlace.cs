using System.Windows;

namespace Aion2Meter.App;

/// <summary>Where a window was left: put back as it was, kept inside the screens (a monitor may be gone since).</summary>
internal static class WindowPlace
{
    /// <summary>Sets the size and the place of <paramref name="window"/> to <paramref name="place"/> (before it is shown), never smaller than its minimum nor off the screens.</summary>
    public static void Fit(Window window, Rect place)
    {
        double vl = SystemParameters.VirtualScreenLeft, vt = SystemParameters.VirtualScreenTop, vw = SystemParameters.VirtualScreenWidth, vh = SystemParameters.VirtualScreenHeight;
        double width = Math.Clamp(place.Width, window.MinWidth, Math.Max(window.MinWidth, vw)), height = Math.Clamp(place.Height, window.MinHeight, Math.Max(window.MinHeight, vh));
        window.WindowStartupLocation = WindowStartupLocation.Manual;
        window.Width = width;
        window.Height = height;
        window.Left = Math.Clamp(place.Left, vl, Math.Max(vl, vl + vw - width));
        window.Top = Math.Clamp(place.Top, vt, Math.Max(vt, vt + vh - Math.Min(height, 80)));   // (the title bar stays on a screen)
    }
}
