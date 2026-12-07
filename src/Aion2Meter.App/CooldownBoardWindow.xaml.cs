using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;

namespace Aion2Meter.App;

/// <summary>The cooldowns of my own skills: name, seconds left (or "준비") and a bar that runs down. Drag anywhere to move the window.</summary>
public partial class CooldownBoardWindow : Window
{
    private Point _pressAt;
    private bool _pressing;

    public CooldownBoardWindow()
    {
        InitializeComponent();
        SourceInitialized += (_, _) => Native.MakeOverlay(this);
        EdgeSnap.Attach(this);
    }

    /// <summary>The user dragged the window to a place of its own.</summary>
    public event Action? Dragged;

    private double _size = 11.5;

    private bool _party = true, _aimed;

    /// <summary>The line under the title of the party side (the recognition of the members).</summary>
    public string Subtitle { set => SubtitleText.Text = value; }

    /// <summary>The line under the title of the aimed side (who is aimed at).</summary>
    public string AimedSubtitle { set => AimedSubtitleText.Text = value; }

    /// <summary>Which sides are shown: the party on the left, the aimed player on the right (one window, split in two).</summary>
    public void SetSides(bool party, bool aimed)
    {
        if (party == _party && aimed == _aimed) return;
        (_party, _aimed) = (party, aimed);
        PartySection.Visibility = party ? Visibility.Visible : Visibility.Collapsed;
        AimedSection.Visibility = aimed ? Visibility.Visible : Visibility.Collapsed;
        GapColumn.Width = new GridLength(party && aimed ? 12 : 0);
        PartyColumn.Width = new GridLength(party ? 1 : 0, GridUnitType.Star);
        AimedColumn.Width = new GridLength(aimed ? 1 : 0, GridUnitType.Star);
        Divider.Visibility = party && aimed ? Visibility.Visible : Visibility.Collapsed;
        Width = Math.Round(WidthFor(_size));
    }

    private double WidthFor(double size) => (_party && _aimed ? 400 : 200) * size / 11.5;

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
            Width = Math.Round(WidthFor(value));
        }
    }

    /// <summary>The party side.</summary>
    public void Display(IReadOnlyList<(string Name, double Left, double Total)> skills) => Fill(Rows, Empty, skills);

    /// <summary>The side of the aimed player.</summary>
    public void DisplayAimed(IReadOnlyList<(string Name, double Left, double Total)> skills) => Fill(AimedRows, AimedEmpty, skills);

    private void Fill(StackPanel rows, TextBlock empty, IReadOnlyList<(string Name, double Left, double Total)> skills)
    {
        empty.Visibility = skills.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        while (rows.Children.Count > skills.Count) rows.Children.RemoveAt(rows.Children.Count - 1);
        while (rows.Children.Count < skills.Count) rows.Children.Add(NewRow());
        var accent = (SolidColorBrush)FindResource("AccentBrush");
        var muted = (SolidColorBrush)FindResource("FaintBrush");
        for (int i = 0; i < skills.Count; i++)
        {
            var (name, left, total) = skills[i];
            var panel = (StackPanel)((Border)rows.Children[i]).Child;
            var top = (Grid)panel.Children[0];
            ((TextBlock)top.Children[0]).Text = name;
            var time = (TextBlock)top.Children[1];
            bool ready = left <= 0;
            time.Text = ready ? "준비" : left >= 10 ? $"{Math.Ceiling(left):0}s" : $"{left:0.0}s";
            time.Foreground = ready ? accent : muted;
            var bar = (Grid)panel.Children[1];
            double part = ready ? 1 : Math.Clamp(1 - left / Math.Max(total, 0.1), 0, 1);   // fills up while it rests
            bar.ColumnDefinitions[0].Width = new GridLength(part, GridUnitType.Star);
            bar.ColumnDefinitions[1].Width = new GridLength(1 - part, GridUnitType.Star);
            ((Border)bar.Children[0]).Background = ready ? accent : muted;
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
        return new Border { Background = new SolidColorBrush(Theme.Tint(13)), CornerRadius = new CornerRadius(6), Margin = new Thickness(0, 1.5, 0, 1.5), Padding = new Thickness(8, 4, 8, 5), Child = panel };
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
