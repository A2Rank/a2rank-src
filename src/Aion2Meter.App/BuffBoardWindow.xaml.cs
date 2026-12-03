using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;

namespace Aion2Meter.App;

/// <summary>
/// The aimed-target window: the buffs (and debuffs) on the one I aim at, one line each (name, seconds left, a bar that runs down), the shortest first. The time is the one the effect message tells
/// when the buff lands. Drag anywhere to move the window.
/// </summary>
public partial class BuffBoardWindow : Window
{
    private Point _pressAt;
    private bool _pressing;

    public BuffBoardWindow()
    {
        InitializeComponent();
        SourceInitialized += (_, _) => Native.MakeOverlay(this);
        EdgeSnap.Attach(this);
    }

    /// <summary>The user dragged the window to a place of its own.</summary>
    public event Action? Dragged;

    private double _size = 11.5;

    /// <summary>The size of the text: the whole window (text, bars, spaces, width) is scaled with it, 11.5 being the usual size.</summary>
    public double TextSize
    {
        get => _size;
        set
        {
            value = Math.Clamp(value, 8, 24);
            if (value == _size) return;
            _size = value;
            double scale = value / 11.5;
            Root.LayoutTransform = new ScaleTransform(scale, scale);
            Width = Math.Round(200 * scale);
        }
    }

    public void Display(IReadOnlyList<(string Name, double Left, double Total, bool Debuff)> buffs)
    {
        Empty.Visibility = buffs.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        while (Rows.Children.Count > buffs.Count) Rows.Children.RemoveAt(Rows.Children.Count - 1);
        while (Rows.Children.Count < buffs.Count) Rows.Children.Add(NewRow());
        var accent = (SolidColorBrush)FindResource("AccentBrush");
        var warn = (SolidColorBrush)FindResource("LossBrush");
        for (int i = 0; i < buffs.Count; i++)
        {
            var (name, left, total, debuff) = buffs[i];
            var row = (Border)Rows.Children[i];
            var panel = (StackPanel)row.Child;
            var top = (Grid)panel.Children[0];
            ((TextBlock)top.Children[0]).Text = name;
            var time = (TextBlock)top.Children[1];
            time.Text = left >= 10 ? $"{left:0}s" : $"{left:0.0}s";
            var brush = debuff ? warn : accent;   // buffs teal, debuffs red
            time.Foreground = brush;
            var bar = (Grid)panel.Children[1];
            double part = Math.Clamp(left / total, 0, 1);
            bar.ColumnDefinitions[0].Width = new GridLength(part, GridUnitType.Star);
            bar.ColumnDefinitions[1].Width = new GridLength(1 - part, GridUnitType.Star);
            ((Border)bar.Children[0]).Background = brush;
        }
    }

    private Border NewRow()
    {
        var top = new Grid();
        top.ColumnDefinitions.Add(new ColumnDefinition());
        top.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var name = new TextBlock { FontSize = 11.5, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis };
        var time = new TextBlock { FontSize = 12, FontWeight = FontWeights.SemiBold, HorizontalAlignment = HorizontalAlignment.Right };
        Grid.SetColumn(time, 1);
        top.Children.Add(name);
        top.Children.Add(time);
        var bar = new Grid { Margin = new Thickness(0, 3, 0, 0), Height = 3 };
        bar.ColumnDefinitions.Add(new ColumnDefinition());
        bar.ColumnDefinitions.Add(new ColumnDefinition());
        bar.Children.Add(new Border { CornerRadius = new CornerRadius(1.5) });
        var panel = new StackPanel();
        panel.Children.Add(top);
        panel.Children.Add(bar);
        return new Border { Background = new SolidColorBrush(Color.FromArgb(13, 255, 255, 255)), CornerRadius = new CornerRadius(6), Margin = new Thickness(0, 1.5, 0, 1.5), Padding = new Thickness(8, 4, 8, 5), Child = panel };
    }

    private static bool InButton(DependencyObject? element)
    {
        while (element is not null)
        {
            if (element is ButtonBase) return true;
            element = element is Visual ? VisualTreeHelper.GetParent(element) : LogicalTreeHelper.GetParent(element);
        }
        return false;
    }

    private void OnPress(object sender, MouseButtonEventArgs e)
    {
        if (InButton(e.OriginalSource as DependencyObject)) return;
        _pressing = true;
        _pressAt = e.GetPosition(this);
    }

    private void OnMove(object sender, MouseEventArgs e)
    {
        if (!_pressing || e.LeftButton != MouseButtonState.Pressed) return;
        var at = e.GetPosition(this);
        if (Math.Abs(at.X - _pressAt.X) < SystemParameters.MinimumHorizontalDragDistance
            && Math.Abs(at.Y - _pressAt.Y) < SystemParameters.MinimumVerticalDragDistance) return;
        _pressing = false;
        DragMove();
        Dragged?.Invoke();
    }

    private void OnRelease(object sender, MouseButtonEventArgs e) => _pressing = false;
}
