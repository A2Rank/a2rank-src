using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Aion2Meter.Core;
using Aion2Meter.Protocol;

namespace Aion2Meter.App;

/// <summary>
/// Development only (--preview-main, --preview-detail, --preview-records): the windows with made-up data (no real names), to take the screenshots of the README.
/// Use with A2RANK_DATA (a separate data folder).
/// </summary>
public partial class App
{
    private void PreviewScreens(string[] args)
    {
        if (args.Contains("--preview-main")) PreviewMain();
        if (args.Contains("--preview-live")) PreviewLive();
        if (args.Contains("--preview-detail")) PreviewDetail();
        if (args.Contains("--preview-records")) PreviewRecords();
        if (Array.IndexOf(args, "--preview-card") is >= 0 and var at && at + 2 < args.Length) PreviewCard(args[at + 1], args[at + 2]);
    }

    /// <summary>
    /// One card of the settings (found by its title, e.g. "조준 알림") with some choices made, drawn to a PNG file, and the app ends. The choices are made up.
    /// </summary>
    private void PreviewCard(string title, string file)
    {
        var s = _controller!.Settings;
        var groups = DebuffWatcher.Catalog.ToList();
        s.TargetAlert = true;
        s.TargetClasses = [13, 17, 18];
        s.TargetVolume = 60;
        s.DebuffAlert = true;
        s.DebuffNames = [.. groups[0].Names.Take(2), .. groups[2].Names.Take(1), "기절"];
        s.TargetDebuffAlert = true;
        s.TargetDebuffNames = [.. groups[1].Names.Take(2), .. groups[4].Names.Take(1)];
        _controller.ShowSettings();
        var window = Current.Windows.OfType<SettingsWindow>().First();
        window.Height = 900;
        var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(3) };
        timer.Tick += (_, _) =>
        {
            timer.Stop();
            try { Render(window, title, file); }
            finally { Shutdown(); }
        };
        timer.Start();
    }

    private static IEnumerable<DependencyObject> Descendants(DependencyObject root)
    {
        foreach (var child in LogicalTreeHelper.GetChildren(root).OfType<DependencyObject>())
        {
            yield return child;
            foreach (var deeper in Descendants(child)) yield return deeper;
        }
    }

    private static void Render(SettingsWindow window, string title, string file)
    {
        var heading = Descendants(window).OfType<TextBlock>().First(t => t.Text == title);
        // the tab of the page the card is on
        DependencyObject? up = heading;
        while (up is not null && !(up is StackPanel { Name: { Length: > 0 } n } && n.StartsWith("Page"))) up = LogicalTreeHelper.GetParent(up);
        if (up is StackPanel page)
        {
            var tab = Descendants(window).OfType<RadioButton>().First(r => (string?)r.Tag == page.Name);
            tab.IsChecked = true;
        }
        window.UpdateLayout();
        // the card: the border around the heading
        var card = heading;
        FrameworkElement node = heading;
        while (node is not Border { Style: not null } || node.Style != (Style)window.FindResource("Card")) node = (FrameworkElement)LogicalTreeHelper.GetParent(node);
        card = null;
        var border = node;
        double width = border.ActualWidth, height = border.ActualHeight;
        const double scale = 2;
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            dc.DrawRectangle((Brush)window.FindResource("PanelBaseBrush"), null, new Rect(0, 0, width + 24, height + 24));
            dc.PushTransform(new TranslateTransform(12, 12));
            dc.DrawRectangle(new VisualBrush(border), null, new Rect(0, 0, width, height));
            dc.Pop();
        }
        var bitmap = new RenderTargetBitmap((int)((width + 24) * scale), (int)((height + 24) * scale), 96 * scale, 96 * scale, PixelFormats.Pbgra32);
        bitmap.Render(visual);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var stream = File.Create(file);
        encoder.Save(stream);
    }

    /// <summary>The main window of a player with points, a rank, goal ranks and the next events.</summary>
    /// <summary>Development: the live fight window with made-up opponents (hit rates included).</summary>
    private void PreviewLive()
    {
        _controller!.Settings.ShowLive = true;
        var t = DateTimeOffset.Now;
        HitStats Mine(int hits, int crit, int back, int smash) => new(Hits: hits, Critical: crit, Back: back, Front: hits - back, Smash: smash, Casts: hits / 2, Max: 9000);
        HitStats Taken(int hits, int crit, int block, int dodge) => new(Hits: hits, Critical: crit, Block: block, Front: hits / 2, Back: hits - hits / 2, Dodge: dodge);
        DamageLedger.LiveOpponent Opp(uint id, string name, int server, long dealt, long received, HitStats mine, HitStats taken) =>
            new(id, name, server, 0, dealt, received, mine.Hits, taken.Hits, [], [], mine, taken, t.AddSeconds(-40), t);
        _controller.PreviewLiveBoard =
        [
            Opp(3001, "예시검성", 1019, 4_820_000, 3_150_000, Mine(42, 31, 27, 18), Taken(36, 9, 6, 5)),
            Opp(3002, "예시궁성", 1019, 2_100_000, 1_040_000, Mine(21, 11, 8, 5), Taken(14, 3, 1, 4)),
            Opp(3003, "예시치유", 1008, 0, 880_000, HitStats.Empty, Taken(9, 2, 0, 0)),
            Opp(3004, "예시마도", 1019, 1_300_000, 0, Mine(12, 9, 3, 2), HitStats.Empty),
        ];
        _controller.SettingsChanged();
        _controller.RefreshNow();
    }

    private void PreviewMain()
    {
        var s = _controller!.Session;
        var now = DateTimeOffset.Now;
        var token = new StreamToken(new FlowKey("10.0.0.1", 13328, "192.168.0.2", 50001), 0);
        void Feed(GameMessage m, double seconds) => s.Handle(new MessageEvent(token, now.AddSeconds(seconds), m));
        RankingEntry Row(uint rank, ulong id, string name, ulong score) => new(rank, 1006, id, name, "", 1, 55, 8, score);
        var deadline = now.AddMinutes(40);
        s.Start(now.AddSeconds(-12));
        Feed(new EnterWorldMessage(13313, "예시캐릭터", 1019, 41_516_648), -10);
        Feed(new PointMessage(41_516_648), -9);
        Feed(new PointMessage(41_517_159), -8);
        // the lists of the ranking window: ALL (score of rank n = 45,000,000 - 60,000 n) and my class (44,500,000 - 200,000 n), my own row in it
        Feed(new RankingMessage(false, 0, [Row(166, 14417, "예시캐릭터", 41_517_159)], deadline, 12_000), -50);
        Feed(new RankingMessage(true, 0, [.. Enumerable.Range(1, 500).Select(n => Row((uint)n, (ulong)(1000 + n), $"상대{n}", 45_000_000UL - 60_000UL * (ulong)n))], deadline, 12_000), -45);
        Feed(new RankingMessage(true, 8, [.. Enumerable.Range(1, 500).Select(n => n == 15 ? Row(15, 14417, "예시캐릭터", 41_517_159) : Row((uint)n, (ulong)(2000 + n), $"직업{n}", 44_500_000UL - 200_000UL * (ulong)n))], deadline, 1_300), -40);
        Feed(new RankingMessage(false, 8, [Row(23, 14417, "예시캐릭터", 41_517_159)], deadline, 1_300), -35);
        // the next 나흐마 and 아티쟁 as the game announces them
        long Ms(DateTimeOffset at) => at.ToUnixTimeMilliseconds();
        var kst = FieldBosses.GameOffset;
        var evening = new DateTimeOffset(now.ToOffset(kst).Year, now.ToOffset(kst).Month, now.ToOffset(kst).Day, 22, 30, 0, kst);
        if (evening <= now) evening = evening.AddDays(1);
        Feed(new FieldBossMessage([(0x0FD4, Ms(evening)), (0x0FD5, Ms(evening))]), -30);
        var wednesday = new WeeklyRule([3, 6], new TimeSpan(22, 30, 0)).Next(now.AddDays(1));
        Feed(new EventScheduleMessage([(1001, Ms(now.AddDays(-3)), Ms(wednesday)), (2001, Ms(now.AddDays(-3)), Ms(wednesday))]), -20);
    }

    /// <summary>The detail window of a kill (damage by skill), from the sample kills.</summary>
    private void PreviewDetail()
    {
        var tally = SampleKills().Sorted().First(t => t.Dealt > 0 && t.Received > 0);
        var window = new KillDetailWindow { WindowStartupLocation = WindowStartupLocation.Manual, Left = 100, Top = 60, Height = 780 };
        window.Display(tally, death: false);
        window.Show();
    }

    /// <summary>The records window with three days of hourly periods of a made-up character.</summary>
    private void PreviewRecords()
    {
        var random = new Random(11);
        var kst = FieldBosses.GameOffset;
        var end = new DateTimeOffset(DateTimeOffset.Now.ToOffset(kst).Date.AddHours(DateTimeOffset.Now.ToOffset(kst).Hour), kst);
        string[] names = ["예시가", "예시나", "예시다", "예시라", "예시마"];
        int[] servers = [2004, 2007, 2012, 2001, 2005];
        var windows = new List<string>();
        ulong total = 38_000_000;
        var ranks = new List<(long At, int? All, int? Class)>();
        int allRank = 180, classRank = 14;
        for (int i = 70; i >= 1; i--)
        {
            var stop = end.AddHours(-i + 1);
            var start = stop.AddHours(-1);
            int hour = start.ToOffset(kst).Hour;
            if (hour is >= 3 and < 9) continue;   // asleep
            long gain = hour is >= 19 and <= 23 ? random.Next(150, 900) : random.Next(0, 260);
            if (gain == 0) continue;
            long loss = random.Next(0, 4) == 0 ? random.Next(20, 160) : 0;
            var kills = new List<WindowKill>();
            for (int k = 0; k < Math.Max(1, (int)(gain / 220)); k++)
            {
                int who = random.Next(names.Length);
                kills.Add(new WindowKill(start.AddMinutes(random.Next(2, 58)).ToUnixTimeSeconds(), KillKind.Kill, random.Next(190, 700), servers[who], 2, names[who]));
            }
            if (loss > 0) kills.Add(new WindowKill(start.AddMinutes(random.Next(2, 58)).ToUnixTimeSeconds(), KillKind.Death, -loss, servers[random.Next(servers.Length)], 2, names[random.Next(names.Length)]));
            ulong before = total;
            total = (ulong)((long)total + gain - loss);
            ranks.Add((start.ToUnixTimeSeconds(), allRank, classRank));
            allRank = Math.Max(1, allRank - (int)((gain - loss) / 60) + random.Next(-2, 4));
            classRank = Math.Max(1, classRank - (int)((gain - loss) / 400) + random.Next(-1, 2));
            ranks.Add((stop.ToUnixTimeSeconds(), allRank, classRank));
            windows.Add(new WindowRecord("1019:예시캐릭터", "예시캐릭터", 1019, null, start, stop, 0, start.AddMinutes(3), stop.AddMinutes(-2), before, total, gain, loss, kills.Count,
                true, true, [new WindowParty(1, gain * 2 / 3, loss, kills.Count), new WindowParty(3, gain / 3, 0, 1)], kills, 0).ToJson());
        }
        windows.Reverse();   // newest first
        var window = new RecordsWindow(() => [("예시캐릭터", 1019)], () => windows, () => { },
            (_, _, _) => Task.FromResult<(string? Body, string? Problem)>((null, "서버에는 보낸 기록이 없습니다.")), (_, _, _) => [], () => true, () => "예시캐릭터", _ => ranks) { Height = 1030 };
        window.Show();
    }
}
