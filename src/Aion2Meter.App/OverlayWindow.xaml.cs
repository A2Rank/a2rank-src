using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Aion2Meter.Core;

namespace Aion2Meter.App;

/// <summary>The always-on-top panel over the game: this period's points and the buttons.</summary>
public partial class OverlayWindow : Window
{
    private readonly Controller _controller;

    public OverlayWindow(Controller controller)
    {
        _controller = controller;
        InitializeComponent();
        SourceInitialized += (_, _) => Native.MakeOverlay(this);
        EdgeSnap.Attach(this);
    }

    /// <summary>Where the pass button is, in the same units as <see cref="Window.Left"/>.</summary>
    public Rect PassButtonBounds
    {
        get
        {
            var p = PassButton.TranslatePoint(new Point(0, 0), this);
            return new Rect(Left + p.X, Top + p.Y, PassButton.ActualWidth * UiScale.Layout, PassButton.ActualHeight * UiScale.Layout);
        }
    }

    private readonly System.Windows.Threading.DispatcherTimer _bossBannerTimer = new() { Interval = TimeSpan.FromSeconds(5) };

    /// <summary>The alert line at the top of the panel (field bosses); it goes away after five seconds or on a click.</summary>
    public void ShowBossBanner(string text)
    {
        BossBannerText.Text = "⏰ " + text;
        BossBanner.Visibility = Visibility.Visible;
        _bossBannerTimer.Stop();
        _bossBannerTimer.Tick -= HideBossBanner;
        _bossBannerTimer.Tick += HideBossBanner;
        _bossBannerTimer.Start();
    }

    private void HideBossBanner(object? sender, EventArgs e)
    {
        _bossBannerTimer.Stop();
        BossBanner.Visibility = Visibility.Collapsed;
    }

    private void OnBossBannerClick(object sender, MouseButtonEventArgs e) => HideBossBanner(null, EventArgs.Empty);

    private string? _partyTip;

    /// <summary>
    /// The party chip's tooltip: the members known by name, and how many are not known yet (a party seen only through status messages has no names).
    /// Set only when it changes: this runs every second, and a tooltip whose text is set again closes and never gets to stay open.
    /// </summary>
    private void SetPartyTip(PartyTracker party)
    {
        string? tip = null;
        if (party.Size > 0)
        {
            var names = party.Names.ToList();
            int unknown = party.UnknownCount;
            tip = names.Count > 0 ? "파티원: " + string.Join(", ", names) : "파티원 이름을 아직 모릅니다";
            if (unknown > 0) tip += names.Count > 0 ? $"\n(이름을 모르는 파티원 {unknown}명)" : $" ({unknown}명).\n파티를 새로 만들거나 가입할 때 측정 중이면 이름이 보입니다.";
        }
        if (tip == _partyTip) return;
        _partyTip = tip;
        PartyChip.ToolTip = tip;
    }

    public void SetPassthrough(bool on)
    {
        Native.SetClickThrough(this, on);
        PassButton.Content = on ? "" : "";
        SettingsButton.IsEnabled = ExitButton.IsEnabled = KillListButton.IsEnabled = LiveButton.IsEnabled = !on;
    }

    /// <param name="statusBrush">Resource key of the status dot color.</param>

    /// <summary>The nearest of 카이라, 아그로, 나흐마 and 아티쟁 (when switched on): its name, the time left and when it is.</summary>
    private void ShowNextEvent(MeterSession s, DateTimeOffset now)
    {
        bool on = _controller.Settings.ShowNextEvent;
        NextEventPanel.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
        if (!on) return;
        var events = s.UpcomingEvents(now, _controller.Settings.BossSigong, _controller.Settings.BossRift);
        var at = events[0].At;
        string name = string.Join(" + ", events.Where(e => e.At == at).Select(e => e.Name));   // (카이라 and 아그로 at 09:00 and 21:00: one line for both)
        var left = at - now;
        string span = left.TotalDays >= 1 ? $"{(int)left.TotalDays}일 {left.Hours}시간 {left.Minutes}분" : left.TotalHours >= 1 ? $"{(int)left.TotalHours}시간 {left.Minutes}분" : $"{left.Minutes}분 {left.Seconds}초";
        var game = at.ToOffset(FieldBosses.GameOffset);
        string day = game.Date == now.ToOffset(FieldBosses.GameOffset).Date ? "오늘" : $"{game:MM-dd} ({"일월화수목금토"[(int)game.DayOfWeek]})";
        NextEventText.Text = $"{name} · {span} 후";
        NextEventText.Foreground = Brush("AccentBrush");
        NextEventWhen.Text = $"{day} {game:HH:mm}";
    }

    /// <summary>The Abyss points gained (settings, "어비스 포인트"): this period, the one before and today.</summary>
    private void ShowAbyss(MeterSession s, DateTimeOffset now)
    {
        bool on = _controller.Settings.ShowAbyss;
        AbyssPanel.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
        if (!on) return;
        AbyssNow.Text = Fmt.Signed(s.AbyssBuckets.Current?.Gain ?? 0);
        AbyssPrev.Text = s.AbyssBuckets.Previous is { } p ? Fmt.Signed(p.Gain) : "-";
        AbyssToday.Text = Fmt.Signed(s.AbyssBuckets.DayTotal(Kst.Day(now)).Gain);
    }

    /// <summary>The goal rank lines (settings, "목표 등수"): points left to the goal in ALL and in my class, with the time of the list they are worked out from.</summary>
    private void ShowGoals(MeterSession s)
    {
        var settings = _controller.Settings;
        int allGoal = settings.ShowAllGoal ? settings.GoalAllRank : 0, classGoal = settings.ShowClassGoal ? settings.GoalClassRank : 0;
        bool on = allGoal > 0 || classGoal > 0;
        GoalPanel.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
        if (!on) return;
        DateTimeOffset? oldest = null;
        (string Text, string Brush)? Line(string label, RankGoal? goal)
        {
            if (goal is null) return null;
            if (goal.AsOf is DateTimeOffset at && (oldest is null || at < oldest)) oldest = at;
            // my rank by my live total in the list: "예상 112위", or "예상 500위 밖" when I am not above the last of the list
            string estimate = goal.OutsideList ? $" · 예상 {goal.ListLastRank:N0}위 밖" : goal.EstimatedRank is int est ? $" · 예상 {est:N0}위" : "";
            return goal.State switch
            {
                GoalState.Needed => ($"{label} {goal.Target:N0}위까지 {goal.Needed:N0}점{estimate}", "AccentBrush"),
                GoalState.Reached => ($"{label} {goal.Target:N0}위 달성 · {goal.Needed:N0}점 앞섬{estimate}", "GainBrush"),
                GoalState.Beyond => ($"{label} {goal.Target:N0}위: 목록은 {goal.ListLastRank:N0}위까지 ({goal.ListLastRank:N0}위까지 {goal.Needed:N0}점){estimate}", "FaintBrush"),
                GoalState.NoClass => ($"{label} {goal.Target:N0}위: 게임 랭킹 창에서 직업 탭을 한 번 열어 주세요", "FaintBrush"),
                GoalState.NoPoints => ($"{label} {goal.Target:N0}위: 총 포인트 수신 대기", "FaintBrush"),
                _ => ($"{label} {goal.Target:N0}위: 게임에서 랭킹 창을 열면 표시됩니다", "FaintBrush"),
            };
        }
        void Set(TextBlock block, (string Text, string Brush)? line)
        {
            block.Visibility = line is null ? Visibility.Collapsed : Visibility.Visible;
            if (line is not { } l) return;
            block.Text = l.Text;
            block.Foreground = Brush(l.Brush);
        }
        Set(GoalAll, Line("ALL", s.Goal(true, allGoal)));
        Set(GoalClass, Line("직업", s.Goal(false, classGoal)));
        GoalNote.Text = oldest is DateTimeOffset when ? $"{Kst.Of(when):HH:mm} 랭킹 목록 기준" : "";
        GoalNote.Visibility = GoalNote.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        GoalPanel.ToolTip = "게임의 랭킹 창에서 받은 상위 500위 목록의 점수와 내 현재 포인트를 비교한 값입니다.\n목록의 점수는 그 시각(매시 랭킹 갱신)의 총 포인트라서, 다른 사람들이 그 뒤에 올린 점수만큼 실제 차이는 더 커질 수 있습니다.";
    }

    public void Display(MeterSession s, DateTimeOffset now, string status, string statusBrush)
    {
        CharacterText.Text = s.Character is { } c
            ? c.Label + (s.CharacterConfirmed ? "" : " · 지난 접속")
            : "랭킹 포인트";
        StatusDot.Fill = Brush(statusBrush);
        PartyChip.Visibility = s.Party.Size > 0 ? Visibility.Visible : Visibility.Collapsed;
        PartyText.Text = $"파티 {s.Party.Size}인";
        SetPartyTip(s.Party);

        var current = s.Buckets.Current;
        long net = current?.Net ?? 0;
        Net.Text = Fmt.Signed(net);
        Net.Foreground = Brush(net > 0 ? "GainBrush" : net < 0 ? "LossBrush" : "TextBrush");
        if (current is null)
        {
            Period.Text = "이번 구간 · 대기";
            Remaining.Text = "";
            ProgressFill.Width = 0;
        }
        else
        {
            Period.Text = $"이번 구간 · {Kst.Of(current.Start):HH:mm}부터" + (current.Partial ? " · 일부" : "");
            Remaining.Text = $"다음 집계 {Fmt.Remaining(current.End - now)}";
            double done = (now - current.Start) / (current.End - current.Start);
            ProgressFill.Width = Math.Clamp(done, 0, 1) * ProgressTrack.ActualWidth;
        }
        Gain.Text = Fmt.Signed(current?.Gain ?? 0);
        Loss.Text = Fmt.Signed(-(current?.Loss ?? 0));
        var previous = s.Buckets.Previous;
        PreviousCaption.Text = previous?.Partial == true ? "직전 구간 · 일부" : "직전 구간";
        Previous.Text = previous is null ? "-" : Fmt.Signed(previous.Net);
        Today.Text = Fmt.Signed(s.Today(now).Net);
        AllRank.Text = s.Rank?.AllRank is int all ? $"{all:N0}위" : "-";
        ClassRank.Text = s.Rank?.ClassRank is int cls ? $"{cls:N0}위" : "-";
        string asOf = s.Rank is { } r ? $"{Kst.Of(r.AsOf):HH:mm} 랭킹 갱신 기준" : "게임에서 랭킹 창을 열면 표시됩니다";
        AllRank.ToolTip = ClassRank.ToolTip = asOf;
        Total.Text = s.Points.Total is ulong total
            ? $"총 {total:N0}점" + (s.Points.TotalIsLive ? "" : " · 마지막 확인값")
            : "총 포인트 수신 대기";
        Status.Text = status;
        ShowGoals(s);
        ShowAbyss(s, now);
        ShowNextEvent(s, now);
        ApplyCompact();
    }

    /// <summary>Compact (settings, or a double click on the panel): only this period's points and its time and the three buttons at the top right stay; the name, tiles, extra panels and the footer go.</summary>
    private void ApplyCompact()
    {
        var shown = _controller.Settings.OverlayCompact ? Visibility.Collapsed : Visibility.Visible;
        TilesGrid.Visibility = FooterRow.Visibility = shown;
        StatusDot.Visibility = CharacterText.Visibility = shown;   // (the three buttons at the top right stay)
        if (shown == Visibility.Collapsed) PartyChip.Visibility = shown;
        if (shown == Visibility.Collapsed) GoalPanel.Visibility = AbyssPanel.Visibility = NextEventPanel.Visibility = shown;
    }

    private double _posX = 0.5, _posY = 0.5, _zoom = 1;
    private (int W, int H) _pixels;

    private void OnImageLayerSize(object sender, SizeChangedEventArgs e) => UpdateViewbox();

    /// <summary>The part of the picture that shows: it covers the panel (zoom 1) or more, and the position moves the window over it.</summary>
    private void UpdateViewbox()
    {
        double w = ImageLayer.ActualWidth, h = ImageLayer.ActualHeight;
        if (_backgroundBrush is null || w <= 0 || h <= 0 || _pixels.W <= 0) return;
        double scale = Math.Max(w / _pixels.W, h / _pixels.H) * _zoom;
        double vw = w / (_pixels.W * scale), vh = h / (_pixels.H * scale);   // (above 1 when the picture is smaller than the panel: the rest shows the color behind)
        _backgroundBrush.Viewbox = new Rect((1 - vw) * _posX, (1 - vh) * _posY, vw, vh);
    }

    private string? _backgroundKey;
    private ImageBrush? _backgroundBrush;

    /// <summary>The picture behind the panel (settings): the panel color covers it by <paramref name="dim"/>, and the picture itself follows the opacity of the panel (in the pass-through state too). No file: the plain panel.</summary>
    public void SetBackground(string? path, double dim, double opacity, double x = 0.5, double y = 0.5, double zoom = 1)
    {
        (_posX, _posY, _zoom) = (Math.Clamp(x, 0, 1), Math.Clamp(y, 0, 1), Math.Clamp(zoom, 0.3, 3));
        if (path is null || !System.IO.File.Exists(path))
        {
            ImageBase.Visibility = ImageLayer.Visibility = ImageDim.Visibility = Visibility.Collapsed;
            MainPanel.SetResourceReference(Border.BackgroundProperty, "PanelBrush");
            return;
        }
        string key = path + System.IO.File.GetLastWriteTimeUtc(path).Ticks;
        if (key != _backgroundKey || _backgroundBrush is null)
        {
            try
            {
                var image = new System.Windows.Media.Imaging.BitmapImage();
                image.BeginInit();
                image.UriSource = new Uri(path);
                image.CacheOption = System.Windows.Media.Imaging.BitmapCacheOption.OnLoad;
                image.EndInit();
                image.Freeze();
                _backgroundBrush = new ImageBrush(image) { Stretch = Stretch.Fill, ViewboxUnits = BrushMappingMode.RelativeToBoundingBox };
                _pixels = (image.PixelWidth, image.PixelHeight);
                ImageLayer.SizeChanged -= OnImageLayerSize;
                ImageLayer.SizeChanged += OnImageLayerSize;
                _backgroundKey = key;
            }
            catch (Exception ex)
            {
                Log.Write("background image: " + ex.Message);
                ImageBase.Visibility = ImageLayer.Visibility = ImageDim.Visibility = Visibility.Collapsed;
                MainPanel.SetResourceReference(Border.BackgroundProperty, "PanelBrush");
                return;
            }
        }
        var color = ((SolidColorBrush)FindResource("PanelBaseBrush")).Color;
        color.A = (byte)Math.Round(Math.Clamp(dim, 0, 0.95) * 255);
        UpdateViewbox();
        ImageLayer.Background = _backgroundBrush;
        ImageLayer.Opacity = Math.Clamp(opacity, 0.2, 1);
        ImageBase.Opacity = Math.Clamp(opacity, 0.2, 1);
        ImageDim.Background = new SolidColorBrush(color);
        ImageDim.Opacity = Math.Clamp(opacity, 0.2, 1);
        ImageBase.Visibility = ImageLayer.Visibility = ImageDim.Visibility = Visibility.Visible;
        MainPanel.Background = Brushes.Transparent;
    }

    private Brush Brush(string key) => (Brush)FindResource(key);

    private void OnDrag(object sender, MouseButtonEventArgs e)
    {
        if (e.ClickCount == 2) { _controller.SetOverlayCompact(!_controller.Settings.OverlayCompact); return; }
        if (e.ButtonState == MouseButtonState.Pressed) DragMove();
    }

    private void OnPass(object sender, RoutedEventArgs e) => _controller.SetPassthrough(true);
    private void OnSettings(object sender, RoutedEventArgs e) => _controller.ShowSettings();
    private void OnExit(object sender, RoutedEventArgs e) => _controller.Exit();
    private void OnKillList(object sender, RoutedEventArgs e) => _controller.ToggleKillList();
    private void OnLive(object sender, RoutedEventArgs e) => _controller.ToggleLive();
    private void OnRecords(object sender, RoutedEventArgs e) => _controller.ShowRecords();

    /// <summary>The list icon is lit while the kill list window is shown.</summary>
    public void SetKillListShown(bool shown)
    {
        KillListButton.Foreground = Brush(shown ? "AccentBrush" : "FaintBrush");
    }

    /// <summary>The chart icon is lit while the live fight window is shown.</summary>
    public void SetLiveShown(bool shown)
    {
        LiveButton.Foreground = Brush(shown ? "AccentBrush" : "FaintBrush");
    }
}

/// <summary>Shown while clicks pass through: covers the pass button so only "해제" can be clicked.</summary>
public sealed class ReleaseWindow : Window
{
    public ReleaseWindow(Action release)
    {
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ResizeMode = ResizeMode.NoResize;
        Topmost = true;
        ShowInTaskbar = false;
        ShowActivated = false;
        FontFamily = new FontFamily("Malgun Gothic");
        var button = new Button
        {
            Content = "해제",
            Style = (Style)Application.Current.FindResource("ReleaseButton"),
            ToolTip = "마우스 통과 해제",
        };
        button.Click += (_, _) => release();
        Content = button;
        SourceInitialized += (_, _) => Native.MakeOverlay(this);
    }

    /// <summary>Over the lock button, wide enough for the label (the buttons next to it are disabled meanwhile).</summary>
    public void Place(Rect bounds)
    {
        Left = bounds.Left;
        Top = bounds.Top;
        Width = Math.Max(bounds.Width, 44);
        Height = bounds.Height;
    }
}

public static class Fmt
{
    public static string Signed(long v) => v > 0 ? $"+{v:N0}" : v.ToString("N0");

    /// <summary>Damage amounts in Korean units: 1,234 / 12.3만 / 6,966만 / 1.23억 (the numbers get long fast against bosses).</summary>
    public static string Damage(long v) =>
        v >= 100_000_000 ? $"{v / 1e8:0.##}억"
        : v >= 1_000_000 ? $"{v / 1e4:N0}만"
        : v >= 10_000 ? $"{v / 1e4:0.#}만"
        : v.ToString("N0");

    public static string Remaining(TimeSpan t)
    {
        if (t < TimeSpan.Zero) t = TimeSpan.Zero;
        return t.TotalHours >= 1 ? $"{(int)t.TotalHours}:{t:mm\\:ss}" : t.ToString("mm\\:ss");
    }
}
