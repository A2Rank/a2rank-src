using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace Aion2Meter.App;

/// <summary>The party marks (징표) that are on the field: the number of each and the name of the one (a player or an NPC) it is on. Drag anywhere to move the window.</summary>
public partial class MarkBoardWindow : Window
{
    private Point _pressAt;
    private bool _pressing;

    public MarkBoardWindow()
    {
        InitializeComponent();
        SourceInitialized += (_, _) => Native.MakeOverlay(this);
        EdgeSnap.Attach(this);
    }

    /// <summary>The user dragged the window to a place of its own.</summary>
    public event Action? Dragged;

    private double _size = 11.5;

    /// <summary>The size of the text: the whole window is scaled with it, 11.5 being the usual size.</summary>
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

    public void Display(IReadOnlyList<(string Label, string Name, uint Entity)> marks)
    {
        Empty.Visibility = marks.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        while (Rows.Children.Count > marks.Count) Rows.Children.RemoveAt(Rows.Children.Count - 1);
        while (Rows.Children.Count < marks.Count) Rows.Children.Add(NewRow());
        for (int i = 0; i < marks.Count; i++)
        {
            var grid = (Grid)((Border)Rows.Children[i]).Child;
            ((TextBlock)grid.Children[0]).Text = marks[i].Label;
            ((TextBlock)grid.Children[1]).Text = marks[i].Name;
        }
    }

    private Border NewRow()
    {
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(18) });
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        var number = new TextBlock { FontSize = 12, FontWeight = FontWeights.Bold, Foreground = (Brush)FindResource("AccentBrush") };
        var name = new TextBlock { FontSize = 11.5, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis };
        Grid.SetColumn(name, 1);
        grid.Children.Add(number);
        grid.Children.Add(name);
        return new Border { Background = new SolidColorBrush(Theme.Tint(13)), CornerRadius = new CornerRadius(6), Margin = new Thickness(0, 1.5, 0, 1.5), Padding = new Thickness(8, 4, 8, 4), Child = grid };
    }

    private static bool InButton(DependencyObject? element)
    {
        while (element is not null)
        {
            if (element is System.Windows.Controls.Primitives.ButtonBase) return true;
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
