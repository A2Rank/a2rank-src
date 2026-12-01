using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using Aion2Meter.Core;
using Aion2Meter.Protocol;

namespace Aion2Meter.App;

/// <summary>
/// "내 기록": the counted periods ("구간 기록") the server holds for this installation, with the other players' names of the kills:
/// a summary, a chart of what was gained and lost in each period, the course of my total, the list of periods and the details of the picked one.
/// Only this installation can read them (its secret id); nothing here is public. Falls back to the copies kept on this PC when the
/// server cannot be reached.
/// </summary>
public partial class RecordsWindow : Window
{
    private readonly Func<IReadOnlyList<(string Name, int Server)>> _characters;
    private readonly Func<IEnumerable<string>> _local;
    private readonly Action _openSettings;
    private readonly Func<string, int, CancellationToken, Task<(string? Body, string? Problem)>> _fetch;
    private readonly Func<string, long, long, IReadOnlyList<KillRecord>> _names;
    private readonly Func<string, long, long, (long Abyss, long Sigong, long Unknown)> _abyss;
    private readonly Func<bool> _consented;
    private readonly Func<string?> _current;
    private readonly Func<string, IReadOnlyList<(long At, int? All, int? Class)>> _ranks;

    private readonly GainLossChart _bars = new();
    private readonly TotalChart _total = new();
    private readonly RankChart _rank = new();
    private List<Period> _all = [];
    private List<Period> _view = [];     // the picked character in the picked time range, oldest first
    private string? _character;
    private List<string> _knownNames = [];   // the characters this PC knows, the one being played first
    private string? _baseStatus;
    private int _hours = 168;            // 0 = everything, else the last N hours (a week to begin with: the PC keeps much more now)
    private int _picked = -1;            // index into _view
    private bool _daily;                 // one slot per day (the periods of a Korean-time day added up) instead of one per period
    private bool _byAbyss;               // the Abyss points gained instead of the rank points (only when the setting for them is on)
    private readonly Dictionary<(string Id, long Start, long End), (long Abyss, long Sigong, long Unknown)> _abyssOf = [];

    private bool AbyssView => _byAbyss && WindowPrefs.AbyssInRecords;

    public RecordsWindow(Controller controller)
        : this(controller.KnownCharacters, () => controller.Store.RecentWindows(5000), controller.ShowSettings,
               // Only this installation (its secret id) can read what it sent; without one nothing was ever sent.
               (name, server, cancel) => controller.Settings.InstallId is { } install
                   ? WindowUploader.FetchCharacterAsync(name, server, install, cancel)
                   : Task.FromResult<(string? Body, string? Problem)>((null, "서버에는 보낸 기록이 없습니다.")),
               (character, start, end) => controller.Store.KillsBetween(character, DateTimeOffset.FromUnixTimeSeconds(start), DateTimeOffset.FromUnixTimeSeconds(end)),
               () => controller.Settings.UploadWindows, () => controller.Session.Character?.Name,
               ranks: id => controller.Store.PeriodRanks(id),
               abyss: (id, start, end) => controller.Store.AbyssGainSums(id, DateTimeOffset.FromUnixTimeSeconds(start), DateTimeOffset.FromUnixTimeSeconds(end)))
    {
    }

    /// <param name="characters">The characters this PC knows (name and server): their periods are asked from the server.</param>
    /// <param name="local">The copies kept on this PC (JSON of <see cref="WindowRecord"/>, with the names), newest first: shown when the server cannot be reached.</param>
    /// <param name="fetch">Asks the server for what it holds of a character ("windows" JSON, numbers only, or why not).</param>
    /// <param name="names">This PC's kills of a character ("server:name") between two moments (unix seconds): where the other players' names come from, as the server has none.</param>
    /// <param name="consented">The consent to send periods is on.</param>
    /// <param name="current">The name of the character being played: its records are shown first (otherwise the one with the newest record).</param>
    public RecordsWindow(Func<IReadOnlyList<(string Name, int Server)>> characters, Func<IEnumerable<string>> local, Action openSettings,
        Func<string, int, CancellationToken, Task<(string? Body, string? Problem)>> fetch,
        Func<string, long, long, IReadOnlyList<KillRecord>> names, Func<bool> consented, Func<string?>? current = null,
        Func<string, IReadOnlyList<(long At, int? All, int? Class)>>? ranks = null,
        Func<string, long, long, (long Abyss, long Sigong, long Unknown)>? abyss = null)
    {
        _abyss = abyss ?? ((_, _, _) => (0, 0, 0));
        (_characters, _local, _openSettings, _fetch, _names, _consented) = (characters, local, openSettings, fetch, names, consented);
        _ranks = ranks ?? (_ => []);
        _current = current ?? (() => null);
        InitializeComponent();
        BarsHost.Children.Add(_bars);
        TotalHost.Children.Add(_total);
        RankHost.Children.Add(_rank);
        _bars.SlotClicked += Pick;
        _total.SlotClicked += Pick;
        _rank.SlotClicked += Pick;
        Loaded += async (_, _) => await Reload();
    }

    private void OnTitleDrag(object sender, MouseButtonEventArgs e)
    {
        if (e.LeftButton == MouseButtonState.Pressed) DragMove();
    }

    private void OnClose(object sender, RoutedEventArgs e) => Close();

    private async void OnRefresh(object sender, RoutedEventArgs e) => await Reload();

    // ---- loading

    private async Task Reload()
    {
        RefreshButton.IsEnabled = false;
        try
        {
            StatusText.Text = "서버에서 불러오는 중…";
            // The server knows a character by name and server: ask for each character this PC knows. The other players' names are not there:
            // they are put on from this PC's own kills (matched by time, kind and points).
            var all = new List<Period>();
            string? problem = null;
            int asked = 0, answered = 0;
            _knownNames = _characters().Select(c => c.Name).Distinct().ToList();
            foreach (var (name, server) in _characters())
            {
                asked++;
                var (body, why) = await _fetch(name, server, CancellationToken.None);
                if (body is null) { problem ??= why; continue; }
                answered++;
                all.AddRange(ParseServer(body).Select(p => p with { Id = $"{server}:{name}" }));
            }
            // The copies kept on this PC (they carry the names; kept as long as chosen in the settings) are the history; the server has the last 7 days
            // and fills in what this PC missed (another PC, a reinstall). The same period (character, start, end) counts once.
            var have = all.Select(p => (p.Character, p.Start, p.End)).ToHashSet();
            foreach (var (p, id) in ParseLocal(_local()))
                if (have.Add((p.Character, p.Start, p.End))) all.Add(p with { Id = id });
            _all = AttachRanks(all);
            _named.Clear();
            StatusText.Text = asked > 0 && answered == 0
                ? (problem ?? "서버에서 불러오지 못했습니다.") + $" 이 PC에 있는 기록 {_all.Count}개를 보여 드립니다."
                : $"기록 {_all.Count}개 (이 PC의 기록 + 서버에만 있는 기록). 서버에는 최근 7일치가 있고 이 PC의 기록은 설정의 보관 기간 동안 남습니다. 상대 이름은 이 PC에서만 보입니다.";
            if (_all.Count == 0)
            {
                ShowMessage(asked == 0
                    ? "아직 이 PC에서 알아본 캐릭터가 없습니다. 게임에 접속해서 측정을 켜면 그 캐릭터의 기록이 여기에 나옵니다."
                    : "아직 기록이 없습니다. 측정 중에 랭킹 포인트가 오르내린 구간이 끝나면(한 시간이 지나거나, 측정을 멈추거나, 앱을 끄면) 서버에 올라가고 이곳에 나옵니다. 포인트 변화가 없던 구간은 올라가지 않습니다."
                    + (_consented() ? "" : "\n\n지금은 설정의 \"구간 기록 보내기\"에 동의하지 않아서 새 구간이 서버로 올라가지 않습니다."), openSettings: !_consented());
                return;
            }
            Message.Visibility = Visibility.Collapsed;
            Dashboard.Visibility = Visibility.Visible;
            _baseStatus = StatusText.Text;
            // the character being played first (also when it has no record yet: the note says so and the buttons switch), else the one whose newest record is the latest
            _character ??= _current() is { } now && _knownNames.Contains(now)
                ? now
                : _all.OrderByDescending(p => p.Start).ThenByDescending(p => p.End).First().Character;
            ApplyView();
        }
        catch (JsonException e)
        {
            Log.Write("records: " + e.Message);
            StatusText.Text = "받은 내용을 읽지 못했습니다.";
        }
        finally
        {
            RefreshButton.IsEnabled = true;
        }
    }

    private void ShowMessage(string text, bool openSettings)
    {
        Dashboard.Visibility = Visibility.Collapsed;
        Chips.Children.Clear();
        Message.Children.Clear();
        Message.Visibility = Visibility.Visible;
        Message.Children.Add(Card(new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap }, new Thickness(0, 0, 0, 8)));
        if (!openSettings) return;
        var open = new Button { Content = "설정 열기", HorizontalAlignment = HorizontalAlignment.Left };
        open.Click += (_, _) => _openSettings();
        Message.Children.Add(open);
    }

    /// <summary>Puts my rank at the end (and at the start) of each period, from the ranks this PC kept at the game's resets (within 90 s of the period's own time).</summary>
    private List<Period> AttachRanks(List<Period> periods)
    {
        var byId = new Dictionary<string, List<(long At, int? All, int? Class)>>();
        (int? All, int? Class)? Near(string id, long at)
        {
            if (id.Length == 0) return null;
            if (!byId.TryGetValue(id, out var list)) byId[id] = list = [.. _ranks(id)];
            int i = list.FindIndex(r => Math.Abs(r.At - at) <= 90);
            return i < 0 ? null : (list[i].All, list[i].Class);
        }
        return periods.Select(p =>
        {
            var end = Near(p.Id, p.End);
            var start = Near(p.Id, p.Start);
            return end is null && start is null ? p : p with { AllRank = end?.All, ClassRank = end?.Class, StartAll = start?.All, StartClass = start?.Class };
        }).ToList();
    }

    private readonly Dictionary<(string Id, long Start, long End), Period> _named = [];

    /// <summary>The period with the other players' names, looked up when it is shown (one query for the picked period, not one per period when the window opens: that took long with many records).</summary>
    private Period Named(Period p)
    {
        if (p.Id.Length == 0) return p;
        var key = (p.Id, p.Start, p.End);
        if (!_named.TryGetValue(key, out var named)) _named[key] = named = WithNames(p, p.Id);
        return named;
    }

    /// <summary>Puts the other players' names on a period of the server from this PC's kills of that moment (same second, kind and points).</summary>
    private Period WithNames(Period p, string characterId)
    {
        var mine = _names(characterId, p.Start, p.End);
        if (mine.Count == 0) return p;
        foreach (var k in mine) _localKills[(k.Time.ToUnixTimeSeconds(), (int)k.Kind, k.Delta)] = k;
        var byKey = new Dictionary<(long, int, long), string>();
        foreach (var k in mine)
            if (k.Name.Length > 0) byKey[(k.Time.ToUnixTimeSeconds(), (int)k.Kind, k.Delta)] = k.Name;
        return p with { Kills = p.Kills.Select(k => k.Name.Length == 0 && byKey.TryGetValue((k.Time, k.Kind, k.Delta), out var name) ? k with { Name = name } : k).ToList() };
    }

    private static List<Period> ParseServer(string body)
    {
        using var doc = JsonDocument.Parse(body);
        return doc.RootElement.GetProperty("windows").EnumerateArray().Select(Read).ToList();
    }

    /// <summary>The copies kept on this PC, each with the id ("server:name") its kills are stored under.</summary>
    private static List<(Period P, string Id)> ParseLocal(IEnumerable<string> json) => json.Select(j =>
    {
        using var doc = JsonDocument.Parse(j);
        var p = Read(doc.RootElement);
        return (p, $"{doc.RootElement.GetProperty("c").GetProperty("s").GetInt32()}:{p.Character}");
    }).ToList();

    private static Period Read(JsonElement w)
    {
        var c = w.GetProperty("c");
        var parties = w.GetProperty("p").EnumerateArray().Select(p => (p[0].GetInt32(), p[1].GetInt64(), p[2].GetInt64(), p[3].GetInt32())).ToList();
        var kills = w.GetProperty("k").EnumerateArray().Select(k =>
            new PeriodKill(k[0].GetInt64(), k[1].GetInt32(), k[2].GetInt64(), k[3].GetInt32(), k.GetArrayLength() > 5 ? k[5].GetString() ?? "" : "")).ToList();
        return new Period(c.GetProperty("n").GetString() ?? "", w.GetProperty("start").GetInt64(), w.GetProperty("end").GetInt64(),
            w.GetProperty("t0").GetUInt64(), w.GetProperty("t1").GetUInt64(), w.GetProperty("gain").GetInt64(), w.GetProperty("loss").GetInt64(),
            w.GetProperty("ev").GetInt32(), w.GetProperty("un").GetInt64(),
            w.TryGetProperty("flags", out var f) ? f.GetString() ?? "" : "", parties, kills,
            !w.TryGetProperty("cp", out var cp) || cp.GetInt32() != 0,
            w.TryGetProperty("f", out var first) ? first.GetInt64() : w.GetProperty("start").GetInt64(),
            w.TryGetProperty("l", out var last) ? last.GetInt64() : w.GetProperty("end").GetInt64());
    }

    // ---- what is shown

    private void ApplyView()
    {
        long cutoff = _hours == 0 ? 0 : DateTimeOffset.UtcNow.AddHours(-_hours).ToUnixTimeSeconds();
        _view = _all.Where(p => p.Character == _character && p.End >= cutoff).OrderBy(p => p.Start).ThenBy(p => p.End).ToList();
        if (_daily) _view = ToDays(_view);
        if (AbyssView) _view = AbyssPeriods(_view);
        _picked = _view.Count - 1;
        if (AbyssView && _view.Count == 0 && _character is not null)
            StatusText.Text = $"{_character}: 이 기간에 이 PC에서 센 어비스 포인트가 없습니다.";
        else if (_view.Count == 0 && _character is not null)
            StatusText.Text = _hours == 0 ? $"{_character}: 구간 기록이 아직 없습니다. 측정 중에 포인트가 오르내린 구간이 끝나면 생깁니다. 위의 이름 버튼으로 다른 캐릭터를 볼 수 있습니다."
                : $"{_character}: 이 기간에는 기록이 없습니다.";
        else if (_baseStatus is not null) StatusText.Text = _baseStatus;
        BuildChips();
        BuildSummary();
        _bars.Set(_view, _picked);
        _total.Set(_view, _picked);
        _rank.Set(_view, _picked);
        // (the total of rank points and the ranks say nothing of the Abyss points: only the bars stay)
        bool anyRank = !AbyssView && _view.Any(p => p.AllRank is not null || p.ClassRank is not null);
        RankCaption.Visibility = RankHost.Visibility = anyRank ? Visibility.Visible : Visibility.Collapsed;
        TotalCaption.Visibility = TotalHost.Visibility = AbyssView ? Visibility.Collapsed : Visibility.Visible;
        BarsCaption.Text = AbyssView ? "구간별 얻은 어비스 포인트   (막대를 누르면 그 구간이 선택됩니다)" : "구간별 획득 · 손실   (막대를 누르면 그 구간이 선택됩니다. 옅은 막대는 일부 집계)";
        BuildList();
        BuildDetail();
    }

    /// <summary>The periods as the Abyss points gained in them (the gain; no loss), those with none left out; what each zone gave is kept in <see cref="_abyssOf"/>.</summary>
    private List<Period> AbyssPeriods(List<Period> periods)
    {
        var result = new List<Period>();
        foreach (var p in periods)
        {
            var sums = p.Id.Length > 0 ? _abyss(p.Id, p.Start, p.End) : (0L, 0L, 0L);
            long total = sums.Item1 + sums.Item2 + sums.Item3;
            if (total <= 0) continue;
            _abyssOf[(p.Id, p.Start, p.End)] = sums;
            result.Add(p with { Gain = total, Loss = 0, Events = 0 });
        }
        return result;
    }

    private (long Abyss, long Sigong, long Unknown) ZonesOf(Period p) => _abyssOf.TryGetValue((p.Id, p.Start, p.End), out var z) ? z : (0, 0, 0);

    /// <summary>One period per Korean-time day: gains, losses, events, parties and kills added up; the points go from the first start to the last end.</summary>
    private static List<Period> ToDays(List<Period> periods) => periods
        .GroupBy(p => Kst.Of(DateTimeOffset.FromUnixTimeSeconds(p.Start)).Date)
        .OrderBy(g => g.Key)
        .Select(g =>
        {
            var list = g.OrderBy(p => p.Start).ThenBy(p => p.End).ToList();
            long start = new DateTimeOffset(g.Key, Kst.Offset).ToUnixTimeSeconds();
            var parties = list.SelectMany(p => p.Parties).GroupBy(x => x.Size)
                .Select(x => (x.Key, x.Sum(y => y.Gain), x.Sum(y => y.Loss), x.Sum(y => y.Events))).OrderBy(x => x.Key).ToList();
            return new Period(list[0].Character, start, start + 86400, list[0].T0, list[^1].T1, list.Sum(p => p.Gain), list.Sum(p => p.Loss),
                list.Sum(p => p.Events), list.Sum(p => p.Unmatched), "", parties, list.SelectMany(p => p.Kills).DistinctBy(k => (k.Time, k.Kind, k.Delta, k.Server, k.Name)).OrderBy(k => k.Time).ToList(), true,   // records saved before 0.2.13 list a hour's kills in both of its pieces
                list.Min(p => p.First), list.Max(p => p.Last), IsDay: true, Count: list.Count, Id: list[0].Id,
                AllRank: list.LastOrDefault(p => p.AllRank is not null)?.AllRank, ClassRank: list.LastOrDefault(p => p.ClassRank is not null)?.ClassRank,
                StartAll: list.FirstOrDefault(p => p.StartAll is not null)?.StartAll, StartClass: list.FirstOrDefault(p => p.StartClass is not null)?.StartClass);
        }).ToList();

    private void Pick(int index)
    {
        if (index < 0 || index >= _view.Count) return;
        _picked = index;
        _bars.Pick(index);
        _total.Pick(index);
        _rank.Pick(index);
        BuildList();
        BuildDetail();
    }

    private Brush Res(string key) => (Brush)FindResource(key);

    private static Border Card(UIElement content, Thickness margin) => new()
    {
        Background = (Brush)Application.Current.FindResource("TileBrush"), CornerRadius = new CornerRadius(8),
        Padding = new Thickness(12, 9, 12, 9), Margin = margin, Child = content,
    };

    private TextBlock Note(string text, Brush? color = null, double top = 3) => new()
    {
        Text = text, FontSize = 11, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, top, 0, 0), Foreground = color ?? Res("FaintBrush"),
    };

    private Button Chip(string text, bool on, Action click)
    {
        var button = new Button
        {
            Content = text, FontSize = 11, Padding = new Thickness(10, 3, 10, 3), Margin = new Thickness(0, 0, 6, 4),
            Background = on ? Res("AccentBrush") : new SolidColorBrush(Color.FromArgb(0x26, 0xFF, 0xFF, 0xFF)),
            Foreground = on ? new SolidColorBrush(Color.FromRgb(0x0F, 0x14, 0x1A)) : Res("TextBrush"),
            FontWeight = on ? FontWeights.SemiBold : FontWeights.Normal,
        };
        button.Click += (_, _) => click();
        return button;
    }

    private void BuildChips()
    {
        Chips.Children.Clear();
        var characters = _knownNames.Concat(_all.Select(p => p.Character)).Distinct().ToList();   // also a character without a record yet
        if (characters.Count > 1)
            foreach (var name in characters)
                Chips.Children.Add(Chip(name, name == _character, () => { _character = name; ApplyView(); }));
        if (characters.Count > 1) Chips.Children.Add(new Border { Width = 14 });
        Chips.Children.Add(Chip("구간별", !_daily, () => { _daily = false; ApplyView(); }));
        Chips.Children.Add(Chip("일별", _daily, () => { _daily = true; ApplyView(); }));
        Chips.Children.Add(new Border { Width = 14 });
        if (WindowPrefs.AbyssInRecords)
        {
            Chips.Children.Add(Chip("랭포 기준", !_byAbyss, () => { _byAbyss = false; ApplyView(); }));
            Chips.Children.Add(Chip("어포 기준", _byAbyss, () => { _byAbyss = true; ApplyView(); }));
            Chips.Children.Add(new Border { Width = 14 });
        }
        foreach (var (label, hours) in new[] { ("전체", 0), ("최근 24시간", 24), ("최근 3일", 72), ("최근 7일", 168), ("최근 30일", 720) })
            Chips.Children.Add(Chip(label, hours == _hours, () => { _hours = hours; ApplyView(); }));
    }

    private Border Tile(string caption, string value, Brush? color = null, double size = 15) => new()
    {
        Background = Res("TileBrush"), CornerRadius = new CornerRadius(6), Padding = new Thickness(10, 6, 10, 6), Margin = new Thickness(3),
        Child = new StackPanel
        {
            Children =
            {
                new TextBlock { Text = caption, FontSize = 11, Foreground = Res("FaintBrush") },
                new TextBlock { Text = value, FontSize = size, FontWeight = FontWeights.Bold, Foreground = color ?? Res("TextBrush"), TextTrimming = TextTrimming.CharacterEllipsis },
            },
        },
    };

    private static Brush Sign(Period p, Brush gain, Brush loss) => p.Net >= 0 ? gain : loss;

    private void BuildSummary()
    {
        Summary.Children.Clear();
        if (AbyssView)
        {
            long a = 0, s = 0, u = 0;
            foreach (var p in _view) { var z = ZonesOf(p); (a, s, u) = (a + z.Abyss, s + z.Sigong, u + z.Unknown); }
            long all = a + s + u;
            Summary.Children.Add(Tile(_daily ? "일" : "구간", _daily ? $"{_view.Count}일 ({_view.Sum(p => p.Count)}구간)" : $"{_view.Count}개", size: 15));
            Summary.Children.Add(Tile("얻은 어비스 포인트", Fmt.Signed(all), Res("GainBrush")));
            Summary.Children.Add(Tile("어비스", Fmt.Signed(a), Res("AccentBrush")));
            Summary.Children.Add(Tile("시공", Fmt.Signed(s), Res("AccentBrush")));
            Summary.Children.Add(Tile("구분 못 함", Fmt.Signed(u)));
            Summary.Children.Add(Tile(_daily ? "하루 평균" : "구간당 평균", _view.Count == 0 ? "-" : Fmt.Signed(all / _view.Count), size: 15));
            return;
        }
        long gain = _view.Sum(p => p.Gain), loss = _view.Sum(p => p.Loss), net = gain - loss;
        // like the lists below: a duel won counts as a kill, a duel lost as a death
        int kills = _view.Sum(p => p.Kills.Count(k => k.Kind == 0 || k.Kind == 3 && k.Delta > 0));
        int deaths = _view.Sum(p => p.Kills.Count(k => k.Kind == 1 || k.Kind == 3 && k.Delta <= 0));
        int complete = _view.Count(p => p.Complete);
        Summary.Children.Add(Tile(_daily ? "일" : "구간", _daily ? $"{_view.Count}일 ({_view.Sum(p => p.Count)}구간)" : $"{_view.Count}개", size: 15));
        Summary.Children.Add(Tile("순증", Fmt.Signed(net), net >= 0 ? Res("GainBrush") : Res("LossBrush")));
        Summary.Children.Add(Tile("획득", Fmt.Signed(gain), Res("GainBrush")));
        Summary.Children.Add(Tile("손실", loss == 0 ? "0" : "-" + loss.ToString("N0"), Res("LossBrush")));
        Summary.Children.Add(Tile("처치 · 사망", $"{kills} · {deaths}", size: 15));
        Summary.Children.Add(Tile(_daily ? "하루 평균" : "구간당 평균", _view.Count == 0 ? "-" : Fmt.Signed(net / _view.Count), size: 15));
        if (!_daily && complete > 0 && complete < _view.Count) StatusText.Text = StatusText.Text.Split('\n')[0] + $"\n구간 {_view.Count}개 중 {complete}개가 한 시간을 처음부터 끝까지 측정한 완전한 구간입니다.";
    }

    private void BuildList()
    {
        PeriodList.Children.Clear();
        for (int i = _view.Count - 1; i >= 0; i--)
        {
            int index = i;
            var p = _view[i];
            bool picked = i == _picked;
            var title = new TextBlock { Text = p.Label, FontSize = 12, FontWeight = picked ? FontWeights.SemiBold : FontWeights.Normal };
            var net = new TextBlock { Text = Fmt.Signed(p.Net), FontWeight = FontWeights.SemiBold, Foreground = Sign(p, Res("GainBrush"), Res("LossBrush")) };
            // every period says which kind it is (the time range alone cannot: a hour that was only measured from its middle looks whole)
            var zones = AbyssView ? ZonesOf(p) : (0L, 0L, 0L);
            var sub = Note(AbyssView
                    ? $"어비스 {Fmt.Signed(zones.Item1)} · 시공 {Fmt.Signed(zones.Item2)}" + (zones.Item3 > 0 ? $" · 구분 못 함 {Fmt.Signed(zones.Item3)}" : "") + (p.IsDay ? $" · 구간 {p.Count}개" : "")
                    : $"획득 {Fmt.Signed(p.Gain)} · 손실 {(p.Loss == 0 ? "0" : "-" + p.Loss.ToString("N0"))} · " + (p.IsDay ? $"구간 {p.Count}개" : p.Complete ? "완전한 구간" : "일부 집계"),
                p.Complete && !p.IsDay && !AbyssView ? Res("AccentBrush") : null, top: 1);
            DockPanel.SetDock(net, Dock.Right);
            var row = new DockPanel { Children = { net, title } };
            var cardBody = new StackPanel { Children = { row, sub } };
            if (p.RankLine.Length > 0 && !AbyssView) cardBody.Children.Add(Note("순위 " + p.RankLine, Res("AccentBrush"), top: 1));
            var card = new Border
            {
                Background = picked ? new SolidColorBrush(Color.FromArgb(0x33, 0x2D, 0xD4, 0xBF)) : Res("TileBrush"), CornerRadius = new CornerRadius(6),
                BorderBrush = picked ? Res("AccentBrush") : Brushes.Transparent, BorderThickness = new Thickness(1),
                Padding = new Thickness(10, 6, 10, 6), Margin = new Thickness(0, 0, 0, 4), Cursor = Cursors.Hand,
                Child = cardBody,
            };
            card.MouseLeftButtonUp += (_, _) => Pick(index);
            PeriodList.Children.Add(card);
        }
    }

    private void BuildDetail()
    {
        Detail.Children.Clear();
        if (_picked < 0 || _picked >= _view.Count) return;
        var p = Named(_view[_picked]);

        var head = new StackPanel { Margin = new Thickness(0, 0, 0, 6) };
        head.Children.Add(new TextBlock { Text = p.Label, FontSize = 15, FontWeight = FontWeights.SemiBold });
        var from = Kst.Of(DateTimeOffset.FromUnixTimeSeconds(p.First));
        var to = Kst.Of(DateTimeOffset.FromUnixTimeSeconds(p.Last));
        if (p.IsDay) head.Children.Add(Note($"{p.Character} · 이 날(한국 시간 0시~24시)의 구간 {p.Count}개를 합친 기록 (변화를 본 시간 {from:HH:mm:ss} ~ {to:HH:mm:ss})"));
        else head.Children.Add(Note(p.Complete
            ? $"{p.Character} · 한 시간을 처음부터 끝까지 측정한 완전한 구간 (변화가 있던 시간 {from:HH:mm:ss} ~ {to:HH:mm:ss})"
            : $"{p.Character} · 일부 집계: 이 시간 전체를 처음부터 끝까지 측정하지 못한 구간입니다 (측정을 켜거나 끄거나 끊긴 시간이 있었습니다). 변화를 본 시간 {from:HH:mm:ss} ~ {to:HH:mm:ss}"));
        if (p.Flags.Length > 0) head.Children.Add(Note("표시: " + string.Join(", ", p.Flags.Split(',').Select(Explain)), Res("WaitBrush")));
        Detail.Children.Add(head);
        if (AbyssView)
        {
            var z = ZonesOf(p);
            var abyssTiles = new UniformGrid { Columns = 4, Margin = new Thickness(-3, 0, -3, 6) };
            abyssTiles.Children.Add(Tile("얻은 어비스 포인트", Fmt.Signed(p.Gain), Res("GainBrush")));
            abyssTiles.Children.Add(Tile("어비스", Fmt.Signed(z.Abyss), Res("AccentBrush")));
            abyssTiles.Children.Add(Tile("시공", Fmt.Signed(z.Sigong), Res("AccentBrush")));
            abyssTiles.Children.Add(Tile("구분 못 함", Fmt.Signed(z.Unknown)));
            Detail.Children.Add(abyssTiles);
            Detail.Children.Add(AbyssCard(z.Abyss, z.Sigong, z.Unknown));
            DetailScroll.ScrollToTop();
            return;
        }

        var tiles = new UniformGrid { Columns = 4, Margin = new Thickness(-3, 0, -3, 6) };
        tiles.Children.Add(Tile("순증", Fmt.Signed(p.Net), p.Net >= 0 ? Res("GainBrush") : Res("LossBrush")));
        tiles.Children.Add(Tile("획득", Fmt.Signed(p.Gain), Res("GainBrush")));
        tiles.Children.Add(Tile("손실", p.Loss == 0 ? "0" : "-" + p.Loss.ToString("N0"), Res("LossBrush")));
        tiles.Children.Add(Tile("변화 횟수", $"{p.Events}회"));
        Detail.Children.Add(tiles);

        var totals = new UniformGrid { Columns = 2, Margin = new Thickness(-3, 0, -3, 6) };
        totals.Children.Add(Tile("총 포인트 (시작 → 끝)", $"{p.T0:N0} → {p.T1:N0}", size: 13));
        int kills = p.Kills.Count(k => k.Kind == 0), deaths = p.Kills.Count(k => k.Kind == 1), duels = p.Kills.Count(k => k.Kind == 3), monsters = p.Kills.Count(k => k.Kind == 2);
        totals.Children.Add(Tile("처치 · 사망 · 결투", $"{kills} · {deaths} · {duels}" + (monsters > 0 ? $"   (몬스터 {monsters})" : ""), size: 13));
        Detail.Children.Add(totals);
        if (p.RankLine.Length > 0)
        {
            var ranks = new UniformGrid { Columns = 2, Margin = new Thickness(-3, 0, -3, 6) };
            if (p.AllRank is { } all) ranks.Children.Add(Tile("순위 (ALL)", p.StartAll is { } a0 ? $"{a0:N0}위 → {Period.RankText(all, a0)}" : Period.RankText(all, null), size: 13));
            if (p.ClassRank is { } cls) ranks.Children.Add(Tile("순위 (직업)", p.StartClass is { } c0 ? $"{c0:N0}위 → {Period.RankText(cls, c0)}" : Period.RankText(cls, null), size: 13));
            Detail.Children.Add(ranks);
        }

        // party sizes: how the gain of this period splits (a bar per size)
        if (p.Parties.Count > 0)
        {
            var parties = new StackPanel();
            parties.Children.Add(Note("파티 인원별 순증", top: 0));
            long max = Math.Max(1, p.Parties.Max(x => Math.Abs(x.Gain - x.Loss)));
            foreach (var party in p.Parties.OrderBy(x => x.Size))
            {
                long net = party.Gain - party.Loss;
                var bar = new Border { Height = 8, CornerRadius = new CornerRadius(4), Background = net >= 0 ? Res("GainBrush") : Res("LossBrush"), HorizontalAlignment = HorizontalAlignment.Left };
                var grid = new Grid { Margin = new Thickness(0, 4, 0, 0) };
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(46) });
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(110) });
                grid.Children.Add(new TextBlock { Text = party.Size == 1 ? "솔로" : $"{party.Size}인", FontSize = 11.5 });
                var track = new Grid { VerticalAlignment = VerticalAlignment.Center };
                track.SizeChanged += (_, e) => bar.Width = Math.Max(2, e.NewSize.Width * Math.Abs(net) / max);
                track.Children.Add(bar);
                Grid.SetColumn(track, 1);
                grid.Children.Add(track);
                var value = new TextBlock { Text = $"{Fmt.Signed(net)} ({party.Events}회)", FontSize = 11.5, HorizontalAlignment = HorizontalAlignment.Right };
                Grid.SetColumn(value, 2);
                grid.Children.Add(value);
                parties.Children.Add(grid);
            }
            Detail.Children.Add(Card(parties, new Thickness(0, 0, 0, 8)));
        }

        // the Abyss points gained in this period (counted on this PC), by where they were earned
        if (WindowPrefs.AbyssInRecords && p.Id.Length > 0 && _abyss(p.Id, p.Start, p.End) is var (abyssPoints, sigongPoints, unknownPoints) && abyssPoints + sigongPoints + unknownPoints > 0)
            Detail.Children.Add(AbyssCard(abyssPoints, sigongPoints, unknownPoints));

        // kills on the left, deaths on the right, each in the order they happened. Like the kill list: a duel won is a kill, a duel lost a death.
        var wins = p.Kills.Where(k => k.Kind == 0 || k.Kind == 3 && k.Delta > 0).OrderBy(k => k.Time).ToList();
        var losses = p.Kills.Where(k => k.Kind == 1 || k.Kind == 3 && k.Delta <= 0).OrderBy(k => k.Time).ToList();
        var columns = new Grid();
        columns.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        columns.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1) });
        columns.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        var killsColumn = KillColumn("처치", Res("GainBrush"), wins, "처치 기록이 없습니다.");
        var deathsColumn = KillColumn("사망", Res("LossBrush"), losses, "사망 기록이 없습니다.");
        killsColumn.Margin = new Thickness(0, 0, 10, 0);
        deathsColumn.Margin = new Thickness(10, 0, 0, 0);
        var divider = new Border { Background = new SolidColorBrush(Color.FromArgb(0x30, 0xFF, 0xFF, 0xFF)), Margin = new Thickness(0, 2, 0, 2) };
        Grid.SetColumn(divider, 1);
        Grid.SetColumn(deathsColumn, 2);
        columns.Children.Add(killsColumn);
        columns.Children.Add(divider);
        columns.Children.Add(deathsColumn);
        var box = new StackPanel();
        box.Children.Add(columns);
        if (monsters > 0) box.Children.Add(Note($"몬스터 처치 {monsters}건은 목록에 넣지 않았습니다.", top: 8));
        if (p.Unmatched != 0) box.Children.Add(Note($"처치와 연결하지 못한 획득 {Fmt.Signed(p.Unmatched)}", top: monsters > 0 ? 2 : 8));
        Detail.Children.Add(Card(box, new Thickness(0)));
        DetailScroll.ScrollToTop();
    }

    /// <summary>One of the two lists (kills or deaths): a heading with the count and the points, then a line for each.</summary>
    private StackPanel KillColumn(string title, Brush color, List<PeriodKill> items, string empty)
    {
        long points = items.Where(k => k.Kind != 3).Sum(k => k.Delta);
        var panel = new StackPanel();
        panel.Children.Add(new TextBlock
        {
            Text = $"{title} {items.Count}건" + (points != 0 ? $" · {Fmt.Signed(points)}" : ""), FontSize = 12.5, FontWeight = FontWeights.SemiBold,
            Foreground = color, Margin = new Thickness(0, 0, 0, 4),
        });
        if (items.Count == 0) panel.Children.Add(Note(empty, top: 0));
        // Thousands of lines at once froze the window (each line is a control that WPF lays out): the newest page is shown, older ones are added on request.
        const int Page = 150;
        int start = Math.Max(0, items.Count - Page);
        var lines = new StackPanel();
        for (int i = start; i < items.Count; i++) lines.Children.Add(KillLine(items[i], color));
        if (start > 0)
        {
            var more = new Button { HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 0, 0, 4) };
            void Label() => more.Content = $"이전 {start}건 더 보기";
            Label();
            more.Click += (_, _) =>
            {
                int from = Math.Max(0, start - Page);
                for (int i = from; i < start; i++) lines.Children.Insert(i - from, KillLine(items[i], color));
                start = from;
                if (start == 0) more.Visibility = Visibility.Collapsed; else Label();
            };
            panel.Children.Add(more);
        }
        panel.Children.Add(lines);
        return panel;
    }

    /// <summary>The Abyss points gained in a period: the total and a bar for each place they were earned (the ones that could not be told apart last).</summary>
    private Border AbyssCard(long abyssPoints, long sigongPoints, long unknownPoints)
    {
        var zones = new StackPanel();
        zones.Children.Add(Note($"얻은 어비스 포인트 {Fmt.Signed(abyssPoints + sigongPoints + unknownPoints)}", top: 0));
        long most = Math.Max(1, Math.Max(abyssPoints, Math.Max(sigongPoints, unknownPoints)));
        void Zone(string name, long points)
        {
            if (points <= 0) return;
            var bar = new Border { Height = 8, CornerRadius = new CornerRadius(4), Background = Res("AccentBrush"), HorizontalAlignment = HorizontalAlignment.Left };
            var grid = new Grid { Margin = new Thickness(0, 4, 0, 0) };
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(78) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(90) });
            grid.Children.Add(new TextBlock { Text = name, FontSize = 11.5 });
            var track = new Grid { VerticalAlignment = VerticalAlignment.Center };
            track.SizeChanged += (_, e) => bar.Width = Math.Max(2, e.NewSize.Width * points / most);
            track.Children.Add(bar);
            Grid.SetColumn(track, 1);
            grid.Children.Add(track);
            var value = new TextBlock { Text = Fmt.Signed(points), FontSize = 11.5, HorizontalAlignment = HorizontalAlignment.Right };
            Grid.SetColumn(value, 2);
            grid.Children.Add(value);
            zones.Children.Add(grid);
        }
        Zone("어비스", abyssPoints);
        Zone("시공", sigongPoints);
        Zone("구분 못 함", unknownPoints);
        if (unknownPoints > 0) zones.Children.Add(Note("구분 못 함: 비율로 가를 수 없는 것 (작은 포인트 등).", top: 6));
        return Card(zones, new Thickness(0, 0, 0, 8));
    }

    private FrameworkElement KillLine(PeriodKill k, Brush color)
    {
        // kinds: 0 kill, 1 death, 3 duel (points +1 / -1 = won / lost); the column says which side, so only a duel needs a word
        string duel = k.Kind == 3 ? (k.Delta > 0 ? "결투 승" : "결투 패") + "  " : "";
        string points = k.Kind == 3 ? "" : Fmt.Signed(k.Delta) + "  ";
        string who = k.Name.Length == 0 ? "" : k.Name + (k.Server > 0 ? $" ({Servers.Label(k.Server)})" : "");
        var line = new TextBlock
        {
            Text = $"{Kst.Of(DateTimeOffset.FromUnixTimeSeconds(k.Time)):HH:mm:ss}  {duel}{points}{who}", FontSize = 11.5, Foreground = color,
            TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(0, 2, 0, 2),
        };
        // the damage of this fight is kept on this PC (with the names): a click opens the same detail window as the kill list; an arrow shows that it can be opened
        if (!_localKills.TryGetValue((k.Time, k.Kind, k.Delta), out var local) || local.Damage is null && local.Attackers is not { Count: > 0 }) return line;
        var arrow = new TextBlock { Text = "›", FontSize = 15, Foreground = color, Margin = new Thickness(8, -2, 2, 0), VerticalAlignment = VerticalAlignment.Center };
        var row = new DockPanel { Cursor = Cursors.Hand, Background = Brushes.Transparent, ToolTip = "클릭하면 준 피해·받은 피해를 자세히 봅니다" };
        DockPanel.SetDock(arrow, Dock.Right);
        row.Children.Add(arrow);
        row.Children.Add(line);
        row.MouseLeftButtonUp += (_, _) => OpenDamage(local);
        return row;
    }

    private readonly Dictionary<(long, int, long), KillRecord> _localKills = [];
    private KillDetailWindow? _detail;

    private void OpenDamage(KillRecord r)
    {
        bool death = r.Kind == KillKind.Death || r.Kind == KillKind.Duel && r.Delta <= 0;
        var d = r.Damage;
        var tally = new KillTally(r.Name, r.Server, r.Race, 1, r.Delta, r.Time, d?.Dealt ?? 0, d?.Received ?? 0,
            SkillDamage.Merge(null, d?.DealtBySkill), SkillDamage.Merge(null, d?.ReceivedBySkill),
            AttackerDamage.Merge(null, r.Attackers), [r with { Duel = r.Kind == KillKind.Duel || r.Duel }], d?.DealtHow, d?.ReceivedHow, SkillDamage.Merge(null, d?.HealBySkill));
        if (_detail is null || !_detail.IsLoaded)
            _detail = new KillDetailWindow { Owner = this, WindowStartupLocation = WindowStartupLocation.CenterOwner };
        _detail.Display(tally, death);
        _detail.Show();
        _detail.Activate();
    }

    private static string Explain(string flag) => flag switch
    {
        "net" => "합계가 맞지 않음",
        "gap-before" or "gap-after" => "이웃 구간과 총 포인트가 이어지지 않음",
        "gain-high" => "획득이 매우 큼",
        "offset" => "초기화 시각이 다른 사용자와 다름",
        "future" => "시각이 미래",
        _ => flag,
    };
}
