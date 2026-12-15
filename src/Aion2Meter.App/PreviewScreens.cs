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
        if (Array.IndexOf(args, "--preview-buffboard") is >= 0 and var bb && bb + 1 < args.Length) PreviewBuffBoard(args[bb + 1]);
        if (Array.IndexOf(args, "--preview-window") is >= 0 and var pw && pw + 2 < args.Length) PreviewWindow(args[pw + 1], args[pw + 2]);
        if (Array.IndexOf(args, "--preview-overlay") is >= 0 and var po && po + 1 < args.Length) { PreviewMain(); Snapshot<OverlayWindow>(args[po + 1]); }
        if (Array.IndexOf(args, "--selftest-settings") is >= 0 and var st && st + 1 < args.Length) SelfTestSettings(args[st + 1]);
        if (Array.IndexOf(args, "--preview-card") is >= 0 and var at && at + 2 < args.Length) PreviewCard(args[at + 1], args[at + 2]);
        if (Array.IndexOf(args, "--preview-shot") is >= 0 and var ps && ps + 2 < args.Length) SnapshotNamed(args[ps + 1], args[ps + 2]);
        if (Array.IndexOf(args, "--preview-markboard") is >= 0 and var pm && pm + 1 < args.Length) PreviewMarkBoard(args[pm + 1]);
        if (Array.IndexOf(args, "--preview-cooldown") is >= 0 and var pc && pc + 1 < args.Length) PreviewCooldownBoard(args[pc + 1]);
        if (Array.IndexOf(args, "--preview-nearby") is >= 0 and var pn && pn + 1 < args.Length) PreviewNearby(args[pn + 1]);
    }

    /// <summary>Development: a window of the app found by the name of its class (e.g. KillListWindow), drawn to a PNG file after three seconds, and the app ends.</summary>
    private void SnapshotNamed(string typeName, string file)
    {
        var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(3) };
        timer.Tick += (_, _) =>
        {
            timer.Stop();
            try { Draw(Current.Windows.Cast<Window>().First(w => w.GetType().Name == typeName && w.IsVisible), file); }
            finally { Shutdown(); }
        };
        timer.Start();
    }

    /// <summary>Development: the "징표 목록" with made-up marks, drawn to a PNG file, and the app ends.</summary>
    private void PreviewMarkBoard(string file)
    {
        var board = new MarkBoardWindow { WindowStartupLocation = WindowStartupLocation.Manual, Left = 100, Top = 100 };
        board.Display([("1", "예시검성", 101u), ("2", "예시치유", 102u), ("3", "예시궁성", 103u), ("0", "예시마도", 104u)]);
        board.Show();
        PanelShot(board, file);
    }

    /// <summary>Development: the cooldown window, the party on the left and the aimed player on the right, with made-up skills; drawn to a PNG file, and the app ends.</summary>
    private void PreviewCooldownBoard(string file)
    {
        var board = new CooldownBoardWindow { WindowStartupLocation = WindowStartupLocation.Manual, Left = 100, Top = 100 };
        board.SetSides(true, true);
        board.Subtitle = "파티원 3명 모두 알아봄";
        board.AimedSubtitle = "예시검성";
        board.Display([("예시치유 · 구원", 42, 90), ("예시호법 · 유스티엘의 권능", 0, 120), ("예시수호 · 네자칸의 방패", 17.5, 60)]);
        board.DisplayAimed([("근성", 26, 45), ("동면", 0, 60), ("명령: 대역", 8.2, 60)]);
        board.Show();
        PanelShot(board, file);
    }

    /// <summary>Development: the names of the players killed often, as they show in the middle of the screen; drawn to a PNG file, and the app ends.</summary>
    private void PreviewNearby(string file)
    {
        var window = new NearbyVictimWindow { Left = 100, Top = 100 };
        window.Display([new("예시검성", "검성", 5), new("예시치유", "치유성", 4), new("예시궁성", "", 3)]);
        window.Show();
        PanelShot(window, file);
    }

    /// <summary>The content of a small window on the panel color with a margin, at twice the size (as the buff window of the README).</summary>
    private void PanelShot(Window window, string file)
    {
        var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
        timer.Tick += (_, _) =>
        {
            timer.Stop();
            try
            {
                window.UpdateLayout();
                var root = (FrameworkElement)window.Content;
                double width = root.ActualWidth, height = root.ActualHeight;
                const double scale = 2;
                var visual = new DrawingVisual();
                using (var dc = visual.RenderOpen())
                {
                    dc.DrawRectangle((Brush)window.FindResource("PanelBaseBrush"), null, new Rect(0, 0, width + 24, height + 24));
                    dc.PushTransform(new TranslateTransform(12, 12));
                    dc.DrawRectangle(new VisualBrush(root), null, new Rect(0, 0, width, height));
                    dc.Pop();
                }
                var bitmap = new RenderTargetBitmap((int)((width + 24) * scale), (int)((height + 24) * scale), 96 * scale, 96 * scale, PixelFormats.Pbgra32);
                bitmap.Render(visual);
                var encoder = new PngBitmapEncoder();
                encoder.Frames.Add(BitmapFrame.Create(bitmap));
                using var stream = File.Create(file);
                encoder.Save(stream);
            }
            finally { Shutdown(); }
        };
        timer.Start();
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
        s.TargetBuffBoard = true;
        s.BuffBoardDebuffs = true;
        s.BuffBoardDebuffNames = [.. groups[0].Names.Take(2), .. groups[2].Names.Take(1)];
        s.ArenaAutoInfo = true;
        s.KillRepeatAlert = true;
        s.NearbyVictimBoard = true;
        s.ShowMarkBoard = true;
        s.MarkAlert = true;
        s.ShowCooldownBoard = true;
        s.ShowAimedCooldownBoard = true;
        s.SelfBuffAlert = true;
        s.HideOnGameMenu = true;
        s.OpenCards = [.. s.OpenCards, title];   // (the blocks are folded at first)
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

    /// <summary>Development: the "조준한 상대 버프창" with made-up buffs and debuffs, drawn to a PNG file, and the app ends.</summary>
    private void PreviewBuffBoard(string file)
    {
        var groups = DebuffWatcher.Catalog.ToList();
        var board = new BuffBoardWindow { WindowStartupLocation = WindowStartupLocation.Manual, Left = 100, Top = 100 };
        board.Display(
        [
            (groups[0].Names[0], 7.4, 12, true),
            (groups[2].Names[0], 3.1, 6, true),
            ("근성", 4.8, 8, false),
            ("구원", 9.6, 10, false),
            ("동면", 11.2, 15, false),
        ]);
        board.Show();
        var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
        timer.Tick += (_, _) =>
        {
            timer.Stop();
            try
            {
                board.UpdateLayout();
                var root = (FrameworkElement)board.Content;
                double width = root.ActualWidth, height = root.ActualHeight;
                const double scale = 2;
                var visual = new DrawingVisual();
                using (var dc = visual.RenderOpen())
                {
                    dc.DrawRectangle((Brush)board.FindResource("PanelBaseBrush"), null, new Rect(0, 0, width + 24, height + 24));
                    dc.PushTransform(new TranslateTransform(12, 12));
                    dc.DrawRectangle(new VisualBrush(root), null, new Rect(0, 0, width, height));
                    dc.Pop();
                }
                var bitmap = new RenderTargetBitmap((int)((width + 24) * scale), (int)((height + 24) * scale), 96 * scale, 96 * scale, PixelFormats.Pbgra32);
                bitmap.Render(visual);
                var encoder = new PngBitmapEncoder();
                encoder.Frames.Add(BitmapFrame.Create(bitmap));
                using var stream = File.Create(file);
                encoder.Save(stream);
            }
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

    /// <summary>
    /// Development: every switch, option and slider of the settings window is changed once (as a click would), and what each one did to the settings is written to a file:
    /// an exception of a handler, or a control that changes nothing, shows up there. The consent questions are not asked (those controls are left out).
    /// </summary>
    private void SelfTestSettings(string file)
    {
        _controller!.ShowSettings();
        var window = Current.Windows.OfType<SettingsWindow>().First();
        var report = new List<string>();
        string Snap() => System.Text.Json.JsonSerializer.Serialize(_controller.Settings);
        var skip = new HashSet<string> { "ScheduleConsent", "UploadWindows", "ShowNextEvent", "BossNahma", "ArtifactAlert", "RunAtLogin", "AutoUpdate", "Record" };
        int tried = 0, same = 0, failed = 0;
        foreach (var control in Descendants(window).OfType<Control>().ToList())
        {
            string name = control is FrameworkElement { Name: { Length: > 0 } n } ? n : control.GetType().Name + "[" + (control as ContentControl)?.Content + "]";
            if (skip.Contains(name)) continue;
            string before = Snap();
            try
            {
                switch (control)
                {
                    case System.Windows.Controls.Primitives.ToggleButton { IsEnabled: true } t when t is CheckBox or RadioButton:
                        t.IsChecked = !(t.IsChecked == true);
                        t.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
                        break;
                    case Slider { IsEnabled: true } sl:
                        sl.Value = sl.Value + sl.TickFrequency * 2 <= sl.Maximum ? sl.Value + sl.TickFrequency * 2 : sl.Value - sl.TickFrequency * 2;
                        break;
                    default: continue;
                }
                tried++;
                if (Snap() == before) { same++; report.Add("NO CHANGE " + name); }
            }
            catch (Exception ex) { failed++; report.Add("EXCEPTION " + name + ": " + ex.GetType().Name + " " + ex.Message); }
        }
        report.Insert(0, $"controls tried: {tried}, changed the settings: {tried - same - failed}, no change: {same}, exceptions: {failed}");
        File.WriteAllLines(file, report);
        Shutdown();
    }

    /// <summary>Development: a whole window of the app drawn to a PNG file after three seconds, and the app ends.</summary>
    private void Snapshot<T>(string file) where T : Window
    {
        var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(3) };
        timer.Tick += (_, _) =>
        {
            timer.Stop();
            try { Draw(Current.Windows.OfType<T>().First(), file); }
            finally { Shutdown(); }
        };
        timer.Start();
    }

    /// <summary>Development: the settings window on one page (the Tag of its tab, e.g. PageScreen), drawn to a PNG file.</summary>
    private void PreviewWindow(string pageTag, string file)
    {
        _controller!.ShowSettings();
        var window = Current.Windows.OfType<SettingsWindow>().First();
        window.Height = 900;
        if (Descendants(window).OfType<RadioButton>().FirstOrDefault(r => (string?)r.Tag == pageTag) is { } tab) tab.IsChecked = true;
        Snapshot<SettingsWindow>(file);
    }

    private static void Draw(Window window, string file)
    {
        window.UpdateLayout();
        const double scale = 1.5;
        double width = window.ActualWidth, height = window.ActualHeight;
        if (window.SizeToContent == SizeToContent.Height && window.Content is FrameworkElement root)
        {
            root.Measure(new Size(width, double.PositiveInfinity));   // (a window that sizes to its content: the size it has when it is laid out again)
            height = root.DesiredSize.Height;
            root.Arrange(new Rect(0, 0, width, height));
        }
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            dc.DrawRectangle((Brush)window.FindResource("PanelBaseBrush"), null, new Rect(0, 0, width, height));
            dc.DrawRectangle(new VisualBrush(window), null, new Rect(0, 0, width, height));
        }
        var bitmap = new RenderTargetBitmap((int)(width * scale), (int)(height * scale), 96 * scale, 96 * scale, PixelFormats.Pbgra32);
        bitmap.Render(visual);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var stream = File.Create(file);
        encoder.Save(stream);
    }

    private static void Render(SettingsWindow window, string title, string file)
    {
        var heading = Descendants(window).OfType<TextBlock>().FirstOrDefault(t => t.Text == title || t.Text.TrimStart('▸', '▾', ' ').StartsWith(title))
            ?? throw new InvalidOperationException($"no heading \"{title}\" (texts: {string.Join(" | ", Descendants(window).OfType<TextBlock>().Select(t => t.Text).Where(x => x.Length is > 3 and < 16))})");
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
