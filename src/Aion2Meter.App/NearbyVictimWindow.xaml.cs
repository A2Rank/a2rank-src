using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Effects;

namespace Aion2Meter.App;

/// <summary>One player I killed often who is in my view: the name, his class and my kills of him this hour.</summary>
public sealed record NearbyVictim(string Name, string Class, int Count);

/// <summary>
/// The players I killed often (the ones pinned in the kill list) who are in my view, in the middle of the screen: a small card each in the colors of the theme.
/// With nobody to show the window is hidden, and it never takes a click.
/// </summary>
public partial class NearbyVictimWindow : Window
{
    private double _size = 26, _x = 50, _y = 30;
    private string _shown = "";

    /// <summary>A color of the current theme (<see cref="Theme"/>): the cards take the panel, the accent and the faint text of the theme.</summary>
    private static Color ThemeColor(string key, Color fallback) => Application.Current?.Resources[key] is SolidColorBrush b ? b.Color : fallback;

    private static SolidColorBrush Frozen(Color c) { var b = new SolidColorBrush(c); b.Freeze(); return b; }

    /// <summary>The user dropped the names somewhere else: the new place in percent of the screen (see <see cref="AppSettings.NearbyVictimX"/>).</summary>
    public event Action<double, double>? Moved;

    /// <summary>Move mode: the names get a frame, take the mouse and follow it; otherwise the window never takes a click.</summary>
    public void SetMoveMode(bool on)
    {
        IsHitTestVisible = on;
        Frame.Background = on ? new SolidColorBrush(Color.FromArgb(0x55, 0, 0, 0)) : Brushes.Transparent;
        Frame.BorderBrush = on ? Frozen(ThemeColor("AccentBrush", Colors.Orange)) : Brushes.Transparent;
        Cursor = on ? Cursors.SizeAll : null;
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonDown(e);
        if (!IsHitTestVisible) return;
        DragMove();   // (returns when the button is let go)
        var area = SystemParameters.WorkArea;
        double x = (Left + ActualWidth / 2 - area.Left) / area.Width * 100, y = (Top - area.Top) / area.Height * 100;
        (x, y) = (Math.Round(Math.Clamp(x, 0, 100), 1), Math.Round(Math.Clamp(y, 0, 100), 1));
        (_x, _y) = (x, y);
        Moved?.Invoke(x, y);
    }

    public NearbyVictimWindow()
    {
        InitializeComponent();
        SourceInitialized += (_, _) => Native.MakeOverlay(this);
        SizeChanged += (_, _) => Place();
    }

    public double TextSize
    {
        get => _size;
        set
        {
            value = Math.Clamp(value, 12, 80);
            if (value == _size) return;
            _size = value;
            _shown = "";   // drawn again with the new size at the next Display
        }
    }

    /// <summary>Where the names are, in percent of the screen (see <see cref="AppSettings.NearbyVictimX"/>).</summary>
    public void SetPosition(double x, double y)
    {
        (x, y) = (Math.Clamp(x, 0, 100), Math.Clamp(y, 0, 100));
        if (x == _x && y == _y) return;
        (_x, _y) = (x, y);
        Place();
    }

    /// <summary>Never outside the screen, whatever the percent and the size of the names.</summary>
    private void Place()
    {
        var area = SystemParameters.WorkArea;
        Left = Math.Clamp(area.Left + area.Width * _x / 100 - ActualWidth / 2, area.Left, Math.Max(area.Left, area.Right - ActualWidth));
        Top = Math.Clamp(area.Top + area.Height * _y / 100, area.Top, Math.Max(area.Top, area.Bottom - ActualHeight));
    }

    /// <returns>Whether there is something to show.</returns>
    public bool Display(IReadOnlyList<NearbyVictim> victims)
    {
        var accent = ThemeColor("AccentBrush", Colors.Orange);
        var panel = ThemeColor("PanelBaseBrush", Colors.Black);
        string key = string.Join("\n", victims) + accent + panel;   // (drawn again when the theme changes)
        if (key == _shown) return victims.Count > 0;
        _shown = key;
        Names.Children.Clear();
        foreach (var v in victims) Names.Children.Add(Card(v));
        return victims.Count > 0;
    }

    /// <summary>[직업] 이름 [N킬]: an orange bar on the left, the name large, the rest small.</summary>
    private Border Card(NearbyVictim v)
    {
        var accent = ThemeColor("AccentBrush", Colors.Orange);
        var panel = ThemeColor("PanelBaseBrush", Colors.Black);
        var name = Frozen(accent);
        var faint = Frozen(ThemeColor("FaintBrush", Colors.Gray));
        var onAccent = Frozen(ThemeColor("OnAccentBrush", Colors.Black));
        var fill = Frozen(Color.FromArgb(0xD8, panel.R, panel.G, panel.B));
        var edge = Frozen(Color.FromArgb(0x80, accent.R, accent.G, accent.B));
        double small = Math.Max(11, _size * 0.5);
        var row = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        if (v.Class.Length > 0) row.Children.Add(Small(v.Class, small, faint, new Thickness(0, 0, _size * 0.35, 0)));
        row.Children.Add(new TextBlock
        {
            Text = v.Name, FontSize = _size, FontWeight = FontWeights.Bold, Foreground = name, VerticalAlignment = VerticalAlignment.Center,
            Effect = new DropShadowEffect { Color = accent, BlurRadius = _size * 0.45, ShadowDepth = 0, Opacity = 0.45 },
        });
        row.Children.Add(new Border
        {
            Background = name, CornerRadius = new CornerRadius(small), Padding = new Thickness(small * 0.55, 0, small * 0.55, small * 0.05),
            Margin = new Thickness(_size * 0.4, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center,
            Child = new TextBlock { Text = $"{v.Count}킬", FontSize = small, FontWeight = FontWeights.Bold, Foreground = onAccent },
        });
        return new Border
        {
            Background = fill, BorderBrush = edge, BorderThickness = new Thickness(_size * 0.14, 1, 1, 1), CornerRadius = new CornerRadius(_size * 0.3),
            Padding = new Thickness(_size * 0.5, _size * 0.18, _size * 0.45, _size * 0.2), Margin = new Thickness(0, 0, 0, _size * 0.18),
            HorizontalAlignment = HorizontalAlignment.Center, Child = row,
            Effect = new DropShadowEffect { Color = Colors.Black, BlurRadius = _size * 0.5, ShadowDepth = 1, Opacity = 0.6 },
        };
    }

    private static TextBlock Small(string text, double size, Brush color, Thickness margin) =>
        new() { Text = text, FontSize = size, Foreground = color, VerticalAlignment = VerticalAlignment.Center, Margin = margin };
}
