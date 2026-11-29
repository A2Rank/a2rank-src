using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace Aion2Meter.App;

/// <summary>
/// The size of the meter's own windows: the whole window (layout scale) and the letters on their own (font scale).
/// The settings window and the help windows keep their size; the overlay, the kill list, the live combat, the detail and the record windows follow.
/// </summary>
public static class UiScale
{
    public const double Min = 0.7, Max = 2.0;

    /// <summary>The size of the whole window (1 = as designed).</summary>
    public static double Layout { get; private set; } = 1;
    /// <summary>The size of the letters, on top of <see cref="Layout"/>.</summary>
    public static double Font { get; private set; } = 1;

    private sealed class Base { public double Font, MinWidth, MinHeight, Width; }
    private static readonly ConditionalWeakTable<DependencyObject, Base> Bases = new();
    private static bool _registered;

    private static bool Scaled(Window w) => w is OverlayWindow or KillListWindow or LiveCombatWindow or KillDetailWindow or RecordsWindow or CharacterInfoWindow;

    /// <summary>Hooks the windows and text of the app so that those created later are sized too.</summary>
    public static void Register()
    {
        if (_registered) return;
        _registered = true;
        EventManager.RegisterClassHandler(typeof(Window), FrameworkElement.LoadedEvent, new RoutedEventHandler((s, _) => Apply((Window)s)));
        EventManager.RegisterClassHandler(typeof(TextBlock), FrameworkElement.LoadedEvent, new RoutedEventHandler((s, _e) =>
        {
            if (Font == 1 && s is TextBlock plain && !Bases.TryGetValue(plain, out Base? seen)) return;   // (100%: nothing to scale, nothing to look up)
            if (s is TextBlock tb && Window.GetWindow(tb) is { } w && Scaled(w)) ScaleText(tb);
        }));
    }

    public static void Set(double layout, double font)
    {
        Layout = Math.Clamp(layout, Min, Max);
        Font = Math.Clamp(font, Min, Max);
        foreach (Window w in Application.Current.Windows) Apply(w);
    }

    private static void Apply(Window w)
    {
        if (!Scaled(w) || w.Content is not FrameworkElement root) return;
        var b = Bases.GetValue(w, _ => new Base { MinWidth = w.MinWidth, MinHeight = w.MinHeight, Width = w is OverlayWindow ? w.Width : double.NaN });
        root.LayoutTransform = Layout == 1 ? Transform.Identity : new ScaleTransform(Layout, Layout);
        w.MinWidth = b.MinWidth * Layout;
        w.MinHeight = b.MinHeight * Layout;
        if (!double.IsNaN(b.Width)) { w.Width = b.Width * Layout; w.Dispatcher.BeginInvoke(() => { if (w.Width != b.Width * Layout) w.Width = b.Width * Layout; }, System.Windows.Threading.DispatcherPriority.ApplicationIdle); }   // (the overlay has a fixed width; the others are sized by the user)
        ScaleTree(root);
    }

    private static void ScaleTree(DependencyObject parent)
    {
        if (parent is TextBlock tb) ScaleText(tb);
        for (int i = 0, n = VisualTreeHelper.GetChildrenCount(parent); i < n; i++) ScaleTree(VisualTreeHelper.GetChild(parent, i));
    }

    private static void ScaleText(TextBlock tb)
    {
        // at 100% a text that was never scaled has nothing to do (the rows of the lists are made again with every refresh: this keeps their cost at nothing)
        if (Font == 1 && !Bases.TryGetValue(tb, out Base? seen)) return;
        if (tb.FontFamily.Source.Contains("MDL2", StringComparison.OrdinalIgnoreCase)) return;   // the icon glyphs keep their size
        var b = Bases.GetValue(tb, t => new Base { Font = ((TextBlock)t).FontSize });
        double size = b.Font * Font;
        if (Math.Abs(tb.FontSize - size) > 0.001) tb.FontSize = size;
    }
}
