using System.Collections.Concurrent;
using System.IO;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;
using Aion2Meter.Capture;
using Aion2Meter.Core;
using Aion2Meter.Protocol;
using Forms = System.Windows.Forms;

namespace Aion2Meter.App;

/// <summary>
/// Owns everything: capture threads only enqueue events; the session and the windows live on the UI thread.
/// </summary>
public sealed class Controller : IDisposable
{
    private const int HotkeyBase = 700;

    private readonly ConcurrentQueue<CaptureEvent> _queue = new();
    private readonly TargetWatcher _targets = new();
    private readonly DebuffWatcher _debuffs = new();
    private readonly BuffWatcher _buffs = new();
    private readonly CaptureService _capture = new();
    private readonly DispatcherTimer _pump = new() { Interval = TimeSpan.FromMilliseconds(100) };
    private readonly DispatcherTimer _clock = new() { Interval = TimeSpan.FromSeconds(1) };
    private readonly OverlayWindow _overlay;
    private readonly KillListWindow _killList;
    private readonly LiveCombatWindow _live;
    private readonly BuffBoardWindow _buffBoard = new();
    private readonly MarkBoardWindow _markBoard = new();
    private readonly MarkBoard _marks = new();
    private readonly CooldownBoardWindow _cooldownBoard = new();
    private readonly PartyCooldownBoard _aimedCooldowns = new();   // by entity number: the casts of every player in view, shown for the one I aim at
    private readonly CooldownBoard _cooldowns = new();
    private readonly PartyCooldownBoard _remoteCooldowns = new();
    private readonly RelayClient _relay = new();

    /// <summary>The developer mode (only the packet recording and upload are left in it): for those who gave the developer code the server accepts.</summary>
    public bool DevMode => HasDevToken && !Settings.DevDisabled;
    public bool HasDevToken => !string.IsNullOrEmpty(Settings.DevToken);
    /// <summary>The packets are recorded and sent to the developer server.</summary>
    private bool UploadingPackets => DevMode && Settings.UploadPackets;
    private bool Sharing => Settings.ShareCooldowns;
    private readonly Dictionary<ulong, long> _recastAt = [];
    private readonly HashSet<ulong> _recastBusy = [];
    private readonly HashSet<ulong> _recastFailed = [];
    private readonly System.Collections.Concurrent.ConcurrentQueue<(ulong Member, double? Percent)> _recastIn = new();
    private const long RecastEveryMs = 300_000;

    /// <summary>Forgets what is known of the party members' casts (and what was read of them: it is read again).</summary>
    private void ClearRemote()
    {
        _remoteCooldowns.Clear();
        _recastAt.Clear();
        _recastFailed.Clear();
    }

    /// <summary>
    /// Members of my party who do not use the app: their 재시전 시간 감소 is read from their page of the official character search as soon as I know who they are (name and server come from their identity message),
    /// then every five minutes (one small request each) to notice a change of title or equipment. The name and the server go to aion2.plaync.com, as when I click a name. A member whose own app sent a cast is not asked.
    /// </summary>
    private void RefreshRecasts()
    {
        long now = Environment.TickCount64;
        foreach (var id in Session.Party.Members.Keys)
        {
            if (id == 0 || id > uint.MaxValue || _recastBusy.Contains(id) || _remoteCooldowns.UsesApp(id)) continue;
            if (_recastAt.TryGetValue(id, out long at) && now - at < RecastEveryMs) continue;
            if (Session.Matcher.SeenCharacter((uint)id) is not { } who || who.Name == Session.Matcher.SelfName) continue;
            _recastAt[id] = now;
            _recastBusy.Add(id);
            _ = Task.Run(async () =>
            {
                double? percent = await NcClient.RecastAsync(who.Name, who.Server, CancellationToken.None);
                if (percent is not null) Log.Write($"recast: {who.Name} reads {percent:0.0}% on the official page");
                _recastIn.Enqueue((id, percent));
            });
        }
    }

    /// <summary>
    /// The line under the title of the party cooldown window: "인식 완료" when the 재시전 감소 of every other member is known (read from the official page, or sent by his own app), else the names of those the page could not give
    /// ("이름 인식 실패") and how many are still being looked up (not in view yet, or the answer is on its way).
    /// </summary>
    private string RecognitionText()
    {
        if (Session.Party.Size < 2) return "파티 없음";
        ulong? self = Session.Party.SelfId(Session.Matcher.SelfName);
        var failed = new List<string>();
        int waiting = 0;
        foreach (var (id, name) in Session.Party.Members)
        {
            if (id == 0 || id == self || (name.Length > 0 && name == Session.Matcher.SelfName)) continue;
            if (_remoteCooldowns.UsesApp(id) || _remoteCooldowns.KnowsReduction(id)) continue;
            if (_recastFailed.Contains(id)) failed.Add(name.Length > 0 ? name : (Session.Matcher.SeenCharacter((uint)id)?.Name ?? "알 수 없음"));
            else waiting++;
        }
        var parts = new List<string>();
        if (failed.Count > 0) parts.Add(string.Join(", ", failed) + " 인식 실패");
        if (waiting > 0) parts.Add($"인식 중 {waiting}명");
        return parts.Count == 0 ? "인식 완료" : string.Join(" · ", parts);
    }

    /// <summary>Casts of party members seen in the game only need the window to be on: nothing is sent for that.</summary>
    private bool Watching => Settings.ShowCooldownBoard;
    private bool AimedWatching => Settings.ShowAimedCooldownBoard;

    /// <summary>Switches the developer mode on or off (the token is kept).</summary>
    public void SetDevEnabled(bool enabled, bool uploadPackets)
    {
        Settings.DevDisabled = !enabled;
        Settings.UploadPackets = uploadPackets;
        SaveSettings();
    }

    /// <summary>Asks the server whether the code is right; keeps the token it answers with.</summary>
    /// <returns>An empty text when it worked, else what to tell the user.</returns>
    public async Task<string> UnlockDeveloper(string code)
    {
        var (token, error) = await RelayClient.Unlock(code.Trim());
        if (token is null) return error switch { "code" => "코드가 맞지 않습니다.", "slow" => "너무 많이 틀렸습니다. 잠시 뒤에 다시 해 주세요.", _ => "서버에 연결하지 못했습니다 (" + error + ")." };
        var agree = MessageBox.Show(
            "개발자 모드에서는 녹화한 패킷(근처 플레이어의 이름과 캐릭터 정보가 들어 있습니다)이 10분마다 개발자 서버로 올라가고, 서버에 일정 용량까지만 보관됩니다.\n설정 > 정보의 개발자 코드 칸에서 언제든 개발자 모드나 패킷 올리기를 끌 수 있습니다.\n\n개발자 모드를 켜시겠습니까?",
            "개발자 모드", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No);
        if (agree != MessageBoxResult.Yes) return "취소했습니다.";
        Settings.DevToken = token;
        Settings.DevDisabled = false;
        SaveSettings();
        return "";
    }
    private readonly System.Collections.Concurrent.ConcurrentQueue<(string From, RelayCast Cast)> _relayIn = new();
    private long _relaySyncedAt;
    private readonly Queue<(uint Entity, uint Group, bool Started, DateTimeOffset Time, bool Canceled, int Level)> _sightings = new();
    /// <summary>My cast with a cast time waits here until it is clear it was not cut off (the cancel comes ~0.65 s after the start).</summary>
    private (RelayCast Cast, long At)? _pendingRelay;
    private const long PendingMs = 1500;
    private readonly ReductionTracker _reduction = new();
    private double CooldownReductionNow => _reduction.Percent is double detected ? detected : Settings.CooldownReduction;
    private readonly ReleaseWindow _release;
    private SettingsWindow? _settingsWindow;
    private Forms.NotifyIcon? _tray;
    public Updater Updater { get; } = new();
    private Forms.ToolStripMenuItem? _updateItem;
    private readonly DispatcherTimer _updateTimer = new() { Interval = TimeSpan.FromHours(6) };
    private readonly DispatcherTimer _windowTimer = new() { Interval = TimeSpan.FromMinutes(10) };
    private bool _sendingWindows;
    private DateTimeOffset? _windowsSentAt;
    private readonly List<int> _hotkeys = [];
    private bool _dirty = true, _passthrough, _overlayVisible = true, _disposed, _leaving;
    private readonly bool _firstRun;

    public Controller()
    {
        Directory.CreateDirectory(Paths.Root);
        _firstRun = !File.Exists(Paths.Settings);
        Settings = AppSettings.Load(Paths.Settings);
        if (Settings.UploadWindows) Settings.ResetMode = ResetMode.RankingReset;   // fixed while the window records are sent
        Aion2Meter.App.UiScale.Register();
        Aion2Meter.App.UiScale.Set(Settings.UiScale, Settings.FontScale);
        Store = OpenStore();
        Session = new MeterSession(Store, Settings.ResetMode, Settings.PinThreshold, DateTimeOffset.Now);
        if (!Settings.ContentsMigrated)
        {
            // before, one switch for all the content alerts: when it was off, the ticks below it did nothing; now each tick is the switch
            if (!Settings.BossAlerts) (Settings.BossKaira, Settings.BossAgro, Settings.BossNahma, Settings.ArtifactAlert, Settings.BossSigong, Settings.BossRift) = (false, false, false, false, false, false);
            Settings.ContentsMigrated = true;
            Settings.Save(Paths.Settings);
        }
        Session.LoadSchedule(DateTimeOffset.Now);
        Session.ScheduleNote += note => Log.Write("schedule: " + note);
        Session.DuelNote += note => Log.Write("duel: " + note);
        Session.HandoffNote += Log.Write;
        ReadHandoff();
        Session.ScheduleChanged += () => { var now = DateTimeOffset.Now; Log.Write($"schedule: artifact {Session.NextArtifact(now).At?.ToOffset(FieldBosses.GameOffset):MM-dd HH:mm} ({Session.NextArtifact(now).Source}), nahma {Session.NextNahma(now).At?.ToOffset(FieldBosses.GameOffset):MM-dd HH:mm} ({Session.NextNahma(now).Source})"); };
        Session.Changed += () => _dirty = true;
        _relay.CastReceived += (from, cast) => _relayIn.Enqueue((from, cast));
        _relay.DevRefused += () => Application.Current?.Dispatcher.BeginInvoke(() => { Settings.DevToken = ""; SaveSettings(); _relay.Stop(); ClearRemote(); Log.Write("relay: developer token refused, locked"); });
        Session.WindowClosed += OnWindowClosed;
        _capture.Events += events =>
        {
            Perf.CaptureThread();
            long began = System.Diagnostics.Stopwatch.GetTimestamp();
            foreach (var e in events)
            {
                _queue.Enqueue(e);
                if (e is MessageEvent { Message: var m } && _targets.Observe(m, e.Time) is { } who) OnTargeted(who);   // at once, not in the 100 ms timer
            }
            Perf.Note("capture callback", began, 20, events.Count);
        };
        Theme.Apply(Settings.Theme);
        _overlay = new OverlayWindow(this);
        // (a size as big as the screen is what a snap to full screen left in the settings of earlier versions: not used)
        var screen = SystemParameters.WorkArea;
        bool Whole(double w, double h) => w >= screen.Width - 60 || h >= screen.Height - 60;
        if (Whole(Settings.KillListWidth, Settings.KillListHeight)) (Settings.KillListWidth, Settings.KillListHeight) = (440, 260);
        if (Whole(Settings.LiveWidth, Settings.LiveHeight)) (Settings.LiveWidth, Settings.LiveHeight) = (330, 380);
        _killList = new KillListWindow { Width = Settings.KillListWidth, Height = Settings.KillListHeight };
        _live = new LiveCombatWindow { Width = Settings.LiveWidth, Height = Settings.LiveHeight };
        _release = new ReleaseWindow(() => SetPassthrough(false));
    }

    public AppSettings Settings { get; }
    public MeterStore Store { get; }
    public MeterSession Session { get; }
    public string? CaptureProblem { get; private set; }
    public string HotkeyNote { get; private set; } = "";

    /// <summary>
    /// Opens the database. A damaged one (after a power cut, say) must not keep the app from starting for good: it is set aside with the time in its name
    /// (the records in it are lost to the app, the files stay for a look) and a new one is made.
    /// </summary>
    private static MeterStore OpenStore()
    {
        try { return new MeterStore(Paths.Database); }
        catch (Microsoft.Data.Sqlite.SqliteException e)
        {
            string stamp = DateTime.Now.ToString("yyyyMMdd-HHmmss");
            Log.Write($"the database could not be opened ({e.Message}): set aside as *.broken-{stamp}, starting a new one");
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            foreach (var path in new[] { Paths.Database, Paths.Database + "-wal", Paths.Database + "-shm" })
                if (File.Exists(path)) File.Move(path, path + ".broken-" + stamp);
            return new MeterStore(Paths.Database);
        }
    }

    public void Run()
    {
        var area = SystemParameters.WorkArea;
        _overlay.Left = Settings.OverlayLeft ?? area.Right - _overlay.Width - 24;
        _overlay.Top = Settings.OverlayTop ?? area.Top + 80;
        _overlay.LocationChanged += (_, _) => PlaceKillList();
        _overlay.SizeChanged += (_, _) => PlaceKillList();
        // closed with its X: the place and the size it had are forgotten, it opens next to the main window again with the normal size
        _killList.CloseRequested += () =>
        {
            (Settings.KillListLeft, Settings.KillListTop, Settings.KillListDocked) = (null, null, true);
            (Settings.KillListWidth, Settings.KillListHeight) = (440, 260);
            (_killList.Width, _killList.Height) = (440, 260);
            if (Settings.ShowKillList) ToggleKillList(); else SaveSettings();
        };
        _live.CloseRequested += () =>
        {
            (Settings.LiveLeft, Settings.LiveTop) = (null, null);
            (Settings.LiveWidth, Settings.LiveHeight) = (330, 380);
            (_live.Width, _live.Height) = (330, 380);
            if (Settings.ShowLive) ToggleLive(); else SaveSettings();
        };
        _cooldownBoard.Dragged += () =>
        {
            (Settings.CooldownBoardLeft, Settings.CooldownBoardTop) = (_cooldownBoard.Left, _cooldownBoard.Top);
            SaveSettings();
        };
        _markBoard.Dragged += () =>
        {
            (Settings.MarkBoardLeft, Settings.MarkBoardTop) = (_markBoard.Left, _markBoard.Top);
            SaveSettings();
        };
        _buffBoard.Dragged += () =>
        {
            (Settings.BuffBoardLeft, Settings.BuffBoardTop) = (_buffBoard.Left, _buffBoard.Top);
            SaveSettings();
        };
        _killList.Dragged += () =>
        {
            Settings.KillListDocked = false;
            (Settings.KillListLeft, Settings.KillListTop) = (_killList.Left, _killList.Top);
            SaveSettings();
            if (_settingsWindow?.IsVisible == true) _settingsWindow.Refresh(DateTimeOffset.Now);
        };
        _killList.SizeChanged += (_, _) => { if (_killList.WindowState == WindowState.Normal) (Settings.KillListWidth, Settings.KillListHeight) = (_killList.Width, _killList.Height); };
        _live.Dragged += () =>
        {
            (Settings.LiveLeft, Settings.LiveTop) = (_live.Left, _live.Top);
            SaveSettings();
        };
        _live.SizeChanged += (_, _) => { if (_live.WindowState == WindowState.Normal) (Settings.LiveWidth, Settings.LiveHeight) = (_live.Width, _live.Height); };
        _live.SortChanged += sort =>
        {
            Settings.LiveSort = (int)sort;
            SaveSettings();
            Refresh(force: true);
        };
        _live.Reset += () =>
        {
            Session.Matcher.Damage.ClearLive();
            Refresh(force: true);
        };
        _live.ShowSort((LiveSort)Math.Clamp(Settings.LiveSort, 0, 2));
        WindowPrefs.AlwaysOnTop = Settings.AlwaysOnTop;
        WindowPrefs.AbyssInRecords = Settings.AbyssInRecords;
        WindowPrefs.KillsByAbyss = Settings.KillListByAbyss;
        ApplyPanelOpacity();
        Theme.Apply(Settings.Theme);
        ApplyPanelOpacity();
        HookCharacterInfoPlace();
        BossSound.CustomFile = id => Settings.CustomSounds.FirstOrDefault(x => x.Id == id) is { } sound ? Path.Combine(SoundsFolder, sound.File) : null;
        BossSound.Muted = () => Settings.MuteWhenInactive && !WindowsAllowed;
        _overlay.Show();
        ApplyTopmost();
        ApplyPerformance();
        if (Environment.GetEnvironmentVariable("A2RANK_DATA") is not { Length: > 0 }) Startup.Apply(Settings.RunAtLogin);   // after an update the entry points at the new exe
        UpdateKillListVisibility();
        UpdateLiveVisibility();
        if (Settings.Passthrough) SetPassthrough(true);

        _pump.Tick += (_, _) => Pump();
        _focusTimer.Tick += (_, _) => CheckGameFocus();
        _focusTimer.Start();
        _clock.Tick += (_, _) =>
        {
            if (PreviewNow is not null) { _dirty = true; return; }   // a replayed recording stays as it ended
            Session.Tick(DateTimeOffset.Now);
            _capture.Tick();
            Perf.Sample();
            ShowAlerts([.. CheckBossAlerts(DateTimeOffset.Now), .. CheckArtifactAlerts(DateTimeOffset.Now)]);
            ExportRecords();
            if (++_recordingTicks % 15 == 0) KeepRecordingsSmall();
            if (_recordingTicks % 3600 == 0) ForgetOldNames();
            _dirty = true;
        };
        _pump.Start();
        _clock.Start();
        CreateTray();
        RegisterHotkeys();
        _updateTimer.Tick += async (_, _) =>
        {
            if (Settings.AutoUpdate) await CheckForUpdate(manual: false);
        };
        _updateTimer.Start();
        ForgetOldNames();   // at start too: the app is not always open for an hour
        _windowTimer.Tick += async (_, _) => await SendWindowsAsync();
        _windowTimer.Start();
        _scheduleTimer.Tick += async (_, _) => await FetchDefaultsAsync();
        _scheduleTimer.Start();
        _ = FetchDefaultsAsync();
        _ = SendWindowsAsync();   // windows left over from the last run
        _ = FirstUpdateCheck();
        _ = ShowWhatsNew();
        if (Settings.AutoStart) StartMeasuring();
        Refresh();
    }

    public void StartMeasuring()
    {
        var now = DateTimeOffset.Now;
        CaptureProblem = CaptureService.Problem();
        if (CaptureProblem is null)
        {
            try
            {
#if DEVBUILD
                _capture.RecordAll = RecordEverythingNow;
#endif
                if (_capture.Start(RecordingDirectory()) == 0)
                    CaptureProblem = "캡처할 수 있는 네트워크 장치가 없습니다.";
            }
            catch (Exception e)
            {
                Log.Write("capture start: " + e);
                CaptureProblem = "캡처를 시작하지 못했습니다: " + e.Message;
            }
        }
        if (CaptureProblem is null)
        {
            Session.Start(now);
            KeepRecordingsSmall();   // a folder that was already over the limit is brought back before more is written
        }
        else ShowSettings();
        Refresh();
    }

    public void StopMeasuring()
    {
        _capture.Stop();
        Pump();
        Session.Stop(DateTimeOffset.Now);
        Refresh();
    }

    public string StatusText(DateTimeOffset now)
    {
        if (CaptureProblem is not null) return CaptureProblem;
        if (!Session.Measuring) return "측정 중지";
        if (_capture.Paused) return "패킷 감시 일시정지 (미터 창 숨김)";
        string text = Session.LastMessage is { } last && now - last < TimeSpan.FromSeconds(30)
            ? "측정 중 · 게임 신호 수신"
            : "측정 중 · 게임 신호 대기";
        if (Session.Points.Total is null) text += " · 기준값 대기";
        if (_capture.RecordingPath is not null) text += " · 녹화 중";
        else if (_capture.RecordingArmed) text += " · 전투 녹화 대기";
        return text;
    }

    /// <summary>Color of the overlay status dot: problem, stopped, waiting for the game, receiving.</summary>
    public string StatusBrush(DateTimeOffset now) =>
        CaptureProblem is not null ? "LossBrush"
        : !Session.Measuring ? "FaintBrush"
        : Session.LastMessage is { } last && now - last < TimeSpan.FromSeconds(30) ? "AccentBrush"
        : "WaitBrush";

    /// <summary>The kill list and the live fight window let the mouse through too (click-through is on and not set to the main window only).</summary>
    private bool ThroughOthers => _passthrough && !Settings.PassthroughMainOnly;

    /// <summary>The buff list window lets the mouse through: as the other windows do, and also when click-through is set to the main window only if its own exception is ticked.</summary>
    private bool BoardThrough => _passthrough && (!Settings.PassthroughMainOnly || Settings.BuffBoardAlwaysThrough);
    private bool MarkThrough => _passthrough && (!Settings.PassthroughMainOnly || Settings.MarkBoardAlwaysThrough);
    private bool CooldownThrough => _passthrough && (!Settings.PassthroughMainOnly || Settings.CooldownBoardAlwaysThrough);

    public void SetPassthrough(bool on)
    {
        _passthrough = on;
        if (Settings.Passthrough != on) { Settings.Passthrough = on; SaveSettings(); }   // (kept: the app starts the same way next time)
        ApplyPanelOpacity();
        _overlay.SetPassthrough(on);
        Native.SetClickThrough(_killList, ThroughOthers);
        Native.SetClickThrough(_live, ThroughOthers);
        Native.SetClickThrough(_buffBoard, BoardThrough);
        Native.SetClickThrough(_markBoard, MarkThrough);
        Native.SetClickThrough(_cooldownBoard, CooldownThrough);
        if (on && _overlay.IsVisible)
        {
            _release.Place(_overlay.PassButtonBounds);
            _release.Show();
        }
        else _release.Hide();
    }

    public void ToggleOverlay()
    {
        _overlayVisible = !_overlayVisible;
        ApplyOverlayVisibility();
    }

    // ---- only with the game: the meter windows hide while another program is in front

    private readonly DispatcherTimer _focusTimer = new() { Interval = TimeSpan.FromMilliseconds(500) };
    private bool _focusHidden;
    private long _gamePidsAt;
    private HashSet<uint> _gamePids = [];

    /// <summary>The meter windows are shown: not switched off by the user (hotkey) and not hidden because another program is in front.</summary>
    private bool ShowOverlays => WindowsAllowed;

    /// <summary>The windows are not hidden by the hotkey nor by another program in front (an open game menu does not count: the sounds go on, the packets are watched).</summary>
    private bool WindowsAllowed => _overlayVisible && !_focusHidden;

    // ---- a game menu is open (inventory, ESC menu, map ...): the windows fade out (they stay open, clear and click-through) and fade back in when it closes
    private bool _menuHidden;
    private readonly Dictionary<Window, double> _fadeTarget = [];
    private static readonly Duration MenuFadeOut = new(TimeSpan.FromMilliseconds(250)), MenuFadeIn = new(TimeSpan.FromMilliseconds(200));
    private int _menuMisses;
    private long _menuCheckedAt;
    private const int MenuCheckMs = 250;

    /// <summary>
    /// Four times a second while the game is in front with its cursor shown (or the windows are hidden for a menu): looks for the close button of a game menu in the top right corner of the game window.
    /// Hides at the first sight, shows again after two checks without it (a half second), so that a moving picture does not make the windows blink.
    /// </summary>
    private void CheckGameMenu()
    {
        long now = Environment.TickCount64;
        if (now - _menuCheckedAt < MenuCheckMs) return;
        if (_menuLooking) return;   // (the last look is not done yet)
        _menuCheckedAt = now;
        if (Settings.HideOnGameMenu && WindowsAllowed && (_menuHidden || GameScreen.CursorShowing()))   // (while hidden, keep looking: over a game menu the game draws its own cursor and the system one counts as hidden)
        {
            RefreshGamePids();
            nint game = GameScreen.FrontWindowOf(_gamePids);
            if (game != 0)
            {
                // The screen is read and matched off the window thread: in play it took 20 to 350 ms there (2026-12-16) and the meter windows stalled meanwhile.
                _menuLooking = true;
                var dispatcher = _overlay.Dispatcher;
                Task.Run(() =>
                {
                    double score = double.NaN;
                    try
                    {
                        if (GameScreen.Picture(game, Core.CloseButtonMatch.Box) is { } picture)
                            score = Core.CloseButtonMatch.Score(picture.Gray, picture.Width, picture.Height, picture.WindowHeight);
                    }
                    catch (Exception e) { Log.Write("game menu: look failed, " + e.Message); }
                    dispatcher.BeginInvoke(() => { _menuLooking = false; ApplyGameMenu(score); });
                });
                return;
            }
        }
        ApplyGameMenu(double.NaN);
    }

    private bool _menuLooking;

    /// <summary>What the look at the game's corner found (<paramref name="score"/>; NaN when there was no look) decides whether the meter windows step aside.</summary>
    private void ApplyGameMenu(double score)
    {
        bool menu = score >= Core.CloseButtonMatch.Threshold;
        _menuMisses = menu ? 0 : _menuMisses + 1;
        bool hide = menu || (_menuHidden && _menuMisses < 2);
        if (hide == _menuHidden)
        {
            if (hide) FadeMenuWindows();   // a window that came up meanwhile (a buff, a name) fades out too
            return;
        }
        _menuHidden = hide;
        Log.Write($"game menu: {(hide ? "open, windows fading out" : "closed, windows back")} (close button score {score:0.00})");
        FadeMenuWindows();
        if (hide)
        {
            foreach (var w in MeterWindows()) Native.SetClickThrough(w, true);
            _release.Hide();
        }
        else
        {
            SetPassthrough(_passthrough);   // the click-through of each window as it was (and the release button)
            if (_nearbyWindow is not null) Native.SetClickThrough(_nearbyWindow, !NearbyMoveMode);
        }
    }

    /// <summary>The windows that step aside for a game menu.</summary>
    private IEnumerable<Window> MeterWindows()
    {
        yield return _overlay;
        yield return _killList;
        yield return _live;
        yield return _buffBoard;
        yield return _markBoard;
        yield return _cooldownBoard;
        if (_nearbyWindow is not null) yield return _nearbyWindow;
    }

    /// <summary>Starts each window's fade towards clear (a menu is open) or back to full; a window already there or on its way is left alone.</summary>
    private void FadeMenuWindows()
    {
        double target = _menuHidden ? 0 : 1;
        foreach (var w in MeterWindows())
        {
            if (w.Opacity == target && !w.HasAnimatedProperties) continue;
            if (w.HasAnimatedProperties && _fadeTarget.TryGetValue(w, out double going) && going == target) continue;
            _fadeTarget[w] = target;
            var fade = new System.Windows.Media.Animation.DoubleAnimation(target, _menuHidden ? MenuFadeOut : MenuFadeIn) { FillBehavior = System.Windows.Media.Animation.FillBehavior.HoldEnd };
            fade.Completed += (_, _) =>
            {
                if (_fadeTarget.GetValueOrDefault(w, -1) != target) return;   // a newer fade took over
                w.BeginAnimation(Window.OpacityProperty, null);   // the end value stays as the plain value
                w.Opacity = target;
            };
            w.BeginAnimation(Window.OpacityProperty, fade);
        }
    }

    /// <summary>Called twice a second and when the setting changes: with "게임 창이 맨 앞일 때만 표시" the windows hide whenever the game is not in front (also when it is not running); only the game or one of this app's own windows keeps them shown. The tray icon still opens the settings.</summary>
    private void CheckGameFocus()
    {
        bool hide = Settings.OnlyWithGame && OtherProgramInFront();
        _capture.Paused = Settings.PauseWhenHidden && (!_overlayVisible || hide);
        if (hide == _focusHidden) return;
        _focusHidden = hide;
        ApplyOverlayVisibility();
    }

    /// <summary>Another program (not the game, not this app) is in front now.</summary>
    private bool OtherProgramInFront()
    {
        RefreshGamePids();
        uint front = Native.ForegroundProcess();
        return front != 0 && !_gamePids.Contains(front) && front != (uint)Environment.ProcessId;
    }

    private void RefreshGamePids()
    {
        long now = Environment.TickCount64;
        if (now - _gamePidsAt <= 2000) return;
        _gamePidsAt = now;
        _gamePids = [.. System.Diagnostics.Process.GetProcessesByName("Aion2").Select(p => (uint)p.Id)];
    }

    private void ApplyOverlayVisibility()
    {
        if (ShowOverlays)
        {
            _overlay.Show();
            SetPassthrough(_passthrough);
        }
        else
        {
            _overlay.Hide();
            _release.Hide();
        }
        UpdateKillListVisibility();
        UpdateLiveVisibility();
    }

    /// <summary>The size of the meter windows and of their letters (settings window sliders).</summary>
    public void SetUiScale(double layout, double font)
    {
        (Settings.UiScale, Settings.FontScale) = (Math.Clamp(layout, Aion2Meter.App.UiScale.Min, Aion2Meter.App.UiScale.Max), Math.Clamp(font, Aion2Meter.App.UiScale.Min, Aion2Meter.App.UiScale.Max));
        Aion2Meter.App.UiScale.Set(Settings.UiScale, Settings.FontScale);
        SaveSettings();
    }

    /// <summary>Applies the panel background opacity live; saved with the settings.</summary>
    public void SetPanelOpacity(double opacity, bool passthrough)
    {
        if (passthrough) Settings.PassthroughOpacity = Math.Clamp(opacity, 0.2, 1);
        else Settings.PanelOpacity = Math.Clamp(opacity, 0.2, 1);
        ApplyPanelOpacity();
        SaveSettings();
    }

    /// <summary>The kill list's own opacity; a value of null in the settings means "same as the overlay".</summary>
    public void SetKillListOpacity(double opacity, bool passthrough)
    {
        opacity = Math.Clamp(opacity, 0.2, 1);
        if (passthrough) Settings.KillListPassthroughOpacity = opacity;
        else Settings.KillListOpacity = opacity;
        ApplyPanelOpacity();
        SaveSettings();
    }

    /// <summary>The live fight window's own opacity; a value of null in the settings means "same as the kill list".</summary>
    public void SetLiveOpacity(double opacity, bool passthrough)
    {
        opacity = Math.Clamp(opacity, 0.2, 1);
        if (passthrough) Settings.LivePassthroughOpacity = opacity;
        else Settings.LiveOpacity = opacity;
        ApplyPanelOpacity();
        SaveSettings();
    }

    /// <summary>Makes a copy of the picture for the background of the main window (at most 1000 pixels on the long side, as a png in the data folder). Null when it worked, else the reason.</summary>
    public string? SetBackgroundImage(string source)
    {
        try
        {
            var decoder = System.Windows.Media.Imaging.BitmapDecoder.Create(new Uri(source), System.Windows.Media.Imaging.BitmapCreateOptions.None, System.Windows.Media.Imaging.BitmapCacheOption.None);
            int w = decoder.Frames[0].PixelWidth, h = decoder.Frames[0].PixelHeight;
            var image = new System.Windows.Media.Imaging.BitmapImage();
            image.BeginInit();
            image.UriSource = new Uri(source);
            image.CacheOption = System.Windows.Media.Imaging.BitmapCacheOption.OnLoad;
            if (Math.Max(w, h) > 1000) { if (w >= h) image.DecodePixelWidth = 1000; else image.DecodePixelHeight = 1000; }
            image.EndInit();
            image.Freeze();
            string file = "background-" + DateTime.Now.Ticks + ".png";
            Directory.CreateDirectory(Paths.Root);
            var encoder = new System.Windows.Media.Imaging.PngBitmapEncoder();
            encoder.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(image));
            using (var stream = File.Create(Path.Combine(Paths.Root, file))) encoder.Save(stream);
            ClearBackgroundFile();
            Settings.BackgroundImage = file;
            (Settings.BackgroundX, Settings.BackgroundY, Settings.BackgroundZoom) = (0.5, 0.5, 1);
            SaveSettings();
            ApplyPanelOpacity();
            return null;
        }
        catch (Exception ex)
        {
            Log.Write("background image: " + ex.Message);
            return "이미지를 읽지 못했습니다 (png, jpg, webp 파일인지 확인하세요).";
        }
    }

    public void ClearBackgroundImage()
    {
        ClearBackgroundFile();
        Settings.BackgroundImage = null;
        SaveSettings();
        ApplyPanelOpacity();
    }

    private void ClearBackgroundFile()
    {
        if (Settings.BackgroundImage is not { Length: > 0 } old) return;
        try { File.Delete(Path.Combine(Paths.Root, old)); }
        catch (Exception ex) { Log.Write("background image delete: " + ex.Message); }
    }

    public void SetBackgroundView(double x, double y, double zoom)
    {
        (Settings.BackgroundX, Settings.BackgroundY, Settings.BackgroundZoom) = (Math.Clamp(x, 0, 1), Math.Clamp(y, 0, 1), Math.Clamp(zoom, 0.3, 3));
        SaveSettings();
        ApplyPanelOpacity();
    }

    public void SetBackgroundDim(double dim)
    {
        Settings.BackgroundImageDim = Math.Clamp(dim, 0, 0.95);
        SaveSettings();
        ApplyPanelOpacity();
    }

    public void SetTheme(string name)
    {
        Settings.Theme = name;
        Theme.Apply(name);
        ApplyPanelOpacity();
        SaveSettings();
        Refresh(force: true);
    }

    private void ApplyPanelOpacity()
    {
        var color = ((System.Windows.Media.SolidColorBrush)Application.Current.FindResource("PanelBaseBrush")).Color;
        double overlay = _passthrough ? Settings.PassthroughOpacity : Settings.PanelOpacity;
        double killList = (ThroughOthers ? Settings.KillListPassthroughOpacity : Settings.KillListOpacity) ?? (Settings.PassthroughMainOnly ? Settings.PanelOpacity : overlay);
        Application.Current.Resources["PanelBrush"] = PanelBrush(color, overlay);
        Application.Current.Resources["KillListPanelBrush"] = PanelBrush(color, killList);
        // the buff board: like the live window, but while it lets the mouse through it takes the opacity of the main window (only the background: the writing stays clear)
        Application.Current.Resources["BuffBoardPanelBrush"] = PanelBrush(color, BoardThrough ? overlay : (ThroughOthers ? Settings.LivePassthroughOpacity : Settings.LiveOpacity) ?? killList);
        Application.Current.Resources["MarkBoardPanelBrush"] = PanelBrush(color, MarkThrough ? overlay : (ThroughOthers ? Settings.LivePassthroughOpacity : Settings.LiveOpacity) ?? killList);
        Application.Current.Resources["CooldownBoardPanelBrush"] = PanelBrush(color, CooldownThrough ? overlay : (ThroughOthers ? Settings.LivePassthroughOpacity : Settings.LiveOpacity) ?? killList);
        _overlay.SetBackground(Settings.BackgroundImage is { Length: > 0 } bg ? Path.Combine(Paths.Root, bg) : null, Settings.BackgroundImageDim, overlay, Settings.BackgroundX, Settings.BackgroundY, Settings.BackgroundZoom);
        Application.Current.Resources["LivePanelBrush"] = PanelBrush(color, (ThroughOthers ? Settings.LivePassthroughOpacity : Settings.LiveOpacity) ?? killList);
    }

    private static System.Windows.Media.SolidColorBrush PanelBrush(System.Windows.Media.Color color, double opacity)
    {
        color.A = (byte)Math.Round(Math.Clamp(opacity, 0.2, 1) * 255);
        var brush = new System.Windows.Media.SolidColorBrush(color);
        brush.Freeze();
        return brush;
    }

    /// <summary>Development: sample data shown in the kill list instead of the real one (--preview-kills).</summary>
    public HourlyKillList? PreviewKills { get; set; }
    /// <summary>Development: made-up opponents shown in the live fight window (--preview-live).</summary>
    public IReadOnlyList<DamageLedger.LiveOpponent>? PreviewLiveBoard { get; set; }
    public void RefreshNow() => Refresh(true);

    /// <summary>Development: the time a replayed recording ended; the windows show the state at that moment (--preview-replay).</summary>
    public DateTimeOffset? PreviewNow { get; private set; }

    /// <summary>Development (--preview-replay file.pcap): feeds a recording through the session, as if it had just been played; use with A2RANK_DATA (a separate data folder).</summary>
    public void ReplayRecording(string path, TimeSpan? untilKst = null)
    {
        var frames = Aion2Meter.Capture.PcapReader.Read(path).ToList();
        if (frames.Count == 0) return;
        var pipeline = new Pipeline();
        DateTimeOffset tick = default, last = frames[0].Time;
        Session.Start(frames[0].Time);
        foreach (var f in frames)
            foreach (var e in pipeline.Feed(f.Data, f.LinkType, f.Time))
            {
                if (untilKst is { } u && Kst.Of(e.Time).TimeOfDay > u) goto done;
                Session.Handle(e);
                if (Settings.NearbyVictimBoard && e is MessageEvent { Message: var nearbyMessage }) ObserveNearby(nearbyMessage, e.Time);
                last = e.Time;
                if (e.Time - tick >= TimeSpan.FromSeconds(1)) { Session.Tick(e.Time); tick = e.Time; }
            }
    done:
        PreviewNow = last;
        _dirty = true;
    }

    /// <summary>
    /// Development (--stress file.pcap [speed]): plays a recording into the capture path (the same one the network uses: reassembly, recording, events, the windows) at its own pace,
    /// to see what a crowd costs in processor time; use with A2RANK_DATA and no automatic measuring. The recording is played over and over until the app is closed.
    /// </summary>
    public void StressRecording(string path, double speed)
    {
        var frames = Aion2Meter.Capture.PcapReader.Read(path).ToList();
        if (frames.Count == 0) return;
        Session.Start(frames[0].Time);
        Task.Run(() =>
        {
            while (!_disposed)
            {
                var began = System.Diagnostics.Stopwatch.GetTimestamp();
                var first = frames[0].Time;
                foreach (var f in frames)
                {
                    if (_disposed) return;
                    var due = (f.Time - first) / speed;
                    var wait = due - System.Diagnostics.Stopwatch.GetElapsedTime(began);
                    if (wait > TimeSpan.FromMilliseconds(2)) Thread.Sleep(wait);
                    _capture.Handle(f.Data, f.LinkType, f.Time);
                }
            }
        });
    }

    public string? RecordError { get; private set; }

    // ---- Window records ("구간 기록"): finished hours of the game's ranking clock are queued and sent in batches. ----

    /// <summary>Why the last sending failed, null when it did not.</summary>
    public string? WindowsProblem { get; private set; }

    /// <summary>A counted period ended: kept to be sent (with the consent) and to be written to the record files (with a folder chosen).</summary>
    private void OnWindowClosed(WindowRecord w)
    {
        bool send = Settings.UploadWindows, export = Settings.RecordFolder is not null;
        Store.AddWindow(w.CharacterId, w.Start, w.End, w.ToJson(), send, export);
        if (send) _ = SendWindowsLaterAsync();
        if (export) ExportRecords();
    }

    /// <summary>Every app closes its window at the same moment (the ranking reset): sending at a random time within 3 minutes spreads the load on the server.</summary>
    private async Task SendWindowsLaterAsync()
    {
        await Task.Delay(TimeSpan.FromSeconds(Random.Shared.Next(0, 180)));
        await SendWindowsAsync();
    }

    public async Task SendWindowsAsync()
    {
        if (_sendingWindows || !Settings.UploadWindows || Settings.InstallId is not { } install) return;
        _sendingWindows = true;
        try
        {
            while (Settings.UploadWindows)
            {
                var pending = Store.PendingWindows(WindowUploader.BatchSize);
                if (pending.Count == 0) break;
                var problem = await WindowUploader.SendAsync(install, pending.Select(p => p.Json).ToList(), CancellationToken.None);
                if (problem is not null)
                {
                    WindowsProblem = problem;   // tried again with the next window or in 10 minutes
                    return;
                }
                Store.MarkWindowsSent(pending.Select(p => p.Id));
                _windowsSentAt = DateTimeOffset.Now;
                WindowsProblem = null;
            }
            if (Settings.NameKeepDays > 0) Store.PruneWindows(DateTimeOffset.Now.AddDays(-14));   // for good: the copies are the history shown in "내 기록"
        }
        finally
        {
            _sendingWindows = false;
            _dirty = true;
        }
    }

    /// <summary>The characters this PC knows (name and server; the one being played first): the server is asked for their periods.</summary>
    public IReadOnlyList<(string Name, int Server)> KnownCharacters()
    {
        var found = new List<(string, int)>();
        if (Session.Character is { Server: not 0 } now) found.Add((now.Name, now.Server));
        foreach (var id in Store.Characters())
            if (CharacterKey.Parse(id) is { Server: not 0 } key && !found.Contains((key.Name, key.Server))) found.Add((key.Name, key.Server));
        return found.Take(10).ToList();
    }

    private ManualWindow? _manual;

    /// <summary>Opens the user manual (docs/MANUAL.md, embedded), at the section whose title contains <paramref name="section"/> when given.</summary>
    public void ShowManual(string? section = null)
    {
        if (_manual is not { IsLoaded: true })
        {
            using var stream = typeof(Controller).Assembly.GetManifestResourceStream("manual");
            var sections = stream is null ? [] : Manual.Parse(new StreamReader(stream).ReadToEnd());
            _manual = new ManualWindow(sections);
            _manual.Closed += (_, _) => _manual = null;
            _manual.Show();
        }
        _manual.Activate();
        if (section is not null) _manual.GoToSection(section);
    }

    private RecordsWindow? _myRecords;

    /// <summary>Opens "내 기록": what the server holds for this installation (or the copies on this PC when it cannot be reached).</summary>
    public void ShowRecords()
    {
        if (_myRecords is { IsLoaded: true })
        {
            _myRecords.Activate();
            return;
        }
        var window = _myRecords = new RecordsWindow(this);
        if (Settings is { RecordsLeft: { } l, RecordsTop: { } t, RecordsWidth: { } w, RecordsHeight: { } h })
            WindowPlace.Fit(window, new Rect(l, t, w, h));
        void Remember(bool flush)
        {
            if (!window.IsLoaded || window.WindowState != WindowState.Normal) return;
            (Settings.RecordsLeft, Settings.RecordsTop, Settings.RecordsWidth, Settings.RecordsHeight) = (window.Left, window.Top, window.Width, window.Height);
            if (flush) SaveSettings();
        }
        window.LocationChanged += (_, _) => Remember(false);
        window.SizeChanged += (_, _) => Remember(false);
        window.Closing += (_, _) => Remember(true);
        window.Closed += (_, _) => { if (_myRecords == window) _myRecords = null; };
        window.Show();
        _myRecords.Activate();
    }

    public void SetUploadWindows(bool on)
    {
        Settings.UploadWindows = on;
        if (on)
        {
            Settings.InstallId ??= Guid.NewGuid().ToString("N");
            // The window records follow the game's own hours (the complete ones are what a ranking can check): fixed to the ranking reset.
            if (Settings.ResetMode != ResetMode.RankingReset) SetResetMode(ResetMode.RankingReset);
        }
        SaveSettings();
        Refresh();
        if (on) _ = SendWindowsAsync();
    }

    /// <summary>Consent withdrawn: stops sending, asks the server to delete everything of this installation, and forgets the queue.</summary>
    /// <returns>null when done, otherwise why the server could not be asked (then the id is kept to try again).</returns>
    public async Task<string?> ForgetWindowsAsync()
    {
        Settings.UploadWindows = false;
        SaveSettings();
        if (Settings.InstallId is { } install && await WindowUploader.ForgetAsync(install, CancellationToken.None) is { } problem)
            return problem + " 보낸 기록이 서버에 남아 있으니 나중에 다시 눌러 주세요.";
        Store.DeleteWindows();
        Settings.InstallId = null;
        SaveSettings();
        Refresh();
        return null;
    }

    public string WindowStatusText()
    {
        if (!Settings.UploadWindows) return "보내지 않습니다.";
        var parts = new List<string>();
        if (Session.RankingOffset is null) parts.Add("게임에서 랭킹 창을 한 번 열면 구간이 게임의 초기화 시각에 맞춰집니다.");
        parts.Add($"보낼 기록 {Store.PendingWindowCount()}개");
        if (_windowsSentAt is { } sent) parts.Add($"마지막 전송 {sent:HH:mm}");
        if (WindowsProblem is { } problem) parts.Add(problem);
        return string.Join(" · ", parts);
    }

    /// <summary>Finishes the recording file in progress and goes on in a new one (measuring continues); the closed file, or null.</summary>
    public string? CutRecording() => _capture.CutRecording();

    private int _recordingTicks;

    /// <summary>
    /// The other players' names stay on this PC as long as chosen (<see cref="AppSettings.NameKeepDays"/>: 7 or 30 days, or for good, the default):
    /// with a number of days, older kills and record copies are deleted; for good, only the oldest kills beyond <see cref="MeterStore.MaxKeptKills"/> go.
    /// </summary>
    public void ForgetOldNames()
    {
        try
        {
            if (Settings.NameKeepDays > 0)
            {
                var (kills, windows) = Store.PruneNames(DateTimeOffset.Now.AddDays(-Settings.NameKeepDays));
                if (kills + windows > 0) Log.Write($"names: deleted {kills} kills and {windows} window records older than {Settings.NameKeepDays} days");
            }
            else if (Store.TrimKills(MeterStore.MaxKeptKills) is > 0 and var trimmed) Log.Write($"names: {trimmed} oldest kills deleted (over {MeterStore.MaxKeptKills})");
        }
        catch (Microsoft.Data.Sqlite.SqliteException e)
        {
            Log.Write("names: " + e.Message);   // tried again in an hour
        }
    }

    /// <summary>
    /// While packets are recorded: a recording that has grown past <see cref="RecordingFolder.MaxFileBytes"/> is ended (a new file goes on), and the
    /// folder is kept within <see cref="RecordingFolder.LimitBytes"/> by deleting the oldest recordings. Never the one being written.
    /// </summary>
    private void KeepRecordingsSmall()
    {
        if (!Settings.RecordPackets && !RecordEverythingNow && !UploadingPackets) return;
        try
        {
#if DEVBUILD
            long limit = RecordEverythingNow ? RecordingFolder.DevLimitBytes : RecordingFolder.LimitBytes;
#else
            const long limit = RecordingFolder.LimitBytes;
#endif
            if (_capture.RecordingPath is { } current && File.Exists(current) && new FileInfo(current).Length > RecordingFolder.MaxFileBytes) CutRecording();
            // developer mode: a recording is ended every 10 minutes so that it can go to the server
            if (UploadingPackets && _capture.RecordingPath is { } running && File.Exists(running) && DateTime.UtcNow - File.GetCreationTimeUtc(running) >= PacketCut) CutRecording();
            UploadFinishedRecordings();
            var (deleted, freed) = RecordingFolder.Trim(EffectiveRecordingFolder, limit, _capture.RecordingPath);
            if (deleted > 0) Log.Write($"recordings: over {limit / 1048576} MB, deleted the {deleted} oldest ({freed / 1048576} MB)");
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Log.Write("recordings: " + e.Message);   // tried again a little later
        }
    }

    private static readonly TimeSpan PacketCut = TimeSpan.FromMinutes(10);
    private Task? _packetUpload;
    private DateTime _packetRetryAt;
    private HashSet<string>? _sentPackets;
    private static string SentPacketsFile => Path.Combine(Paths.Root, "packets-sent.txt");

    /// <summary>Sends the finished recordings of the last day that did not go yet, one at a time (a failure is tried again after a minute).</summary>
    private void UploadFinishedRecordings()
    {
        if (!UploadingPackets || _packetManual || (_packetUpload is not null && !_packetUpload.IsCompleted) || DateTime.UtcNow < _packetRetryAt) return;
        if (NextUnsentRecording() is { } next) _packetUpload = Task.Run(() => UploadPacketFile(next));
    }

    private bool _packetManual;

    /// <summary>The oldest finished recording of the last day that did not go yet.</summary>
    private string? NextUnsentRecording()
    {
        _sentPackets ??= File.Exists(SentPacketsFile) ? [.. File.ReadAllLines(SentPacketsFile)] : [];
        string? current = _capture.RecordingPath;
        return Directory.Exists(EffectiveRecordingFolder)
            ? Directory.EnumerateFiles(EffectiveRecordingFolder, "capture-*.pcap")
                .Where(f => f != current && !_sentPackets.Contains(Path.GetFileName(f)) && File.GetLastWriteTimeUtc(f) > DateTime.UtcNow.AddHours(-24))
                .OrderBy(File.GetLastWriteTimeUtc).FirstOrDefault()
            : null;
    }

    /// <summary>The button "send now": ends the recording in progress and sends everything that did not go yet.</summary>
    /// <returns>What to tell the user.</returns>
    public async Task<string> SendPacketsNow()
    {
        if (!UploadingPackets) return "개발자 모드와 패킷 올리기를 켜 주세요.";
        if (_packetManual) return "이미 보내는 중입니다.";
        _packetManual = true;
        try
        {
            CutRecording();
            if (_packetUpload is { } running) await running;
            _packetRetryAt = DateTime.MinValue;
            int sent = 0;
            while (sent < 50 && NextUnsentRecording() is { } next)
            {
                if (!await UploadPacketFile(next)) return (sent > 0 ? $"{sent}개를 보낸 뒤 " : "") + "실패했습니다 (로그 확인).";
                sent++;
            }
            return sent == 0 ? "보낼 파일이 없습니다 (녹화 중이 아니었거나 이미 모두 보냈습니다)." : $"파일 {sent}개를 보냈습니다.";
        }
        finally { _packetManual = false; }
    }

    private async Task<bool> UploadPacketFile(string path)
    {
        string name = Path.GetFileName(path);
        try
        {
            byte[] gz;
            using (var input = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
            using (var buffer = new MemoryStream())
            {
                using (var zip = new System.IO.Compression.GZipStream(buffer, System.IO.Compression.CompressionLevel.Optimal, leaveOpen: true)) await input.CopyToAsync(zip);
                gz = buffer.ToArray();
            }
            string error = gz.Length > 20 * 1024 * 1024 ? "toolarge" : await RelayClient.UploadPackets(name + ".gz", gz, "d" + Settings.DevToken[..Math.Min(12, Settings.DevToken.Length)], Settings.DevToken);
            if (error.Length == 0 || error == "toolarge")
            {
                _sentPackets!.Add(name);
                File.AppendAllText(SentPacketsFile, name + "\n");
                Log.Write(error.Length == 0 ? $"packets: sent {name} ({gz.Length / 1024} KB)" : $"packets: {name} skipped (too large)");
                return true;
            }
            else
            {
                _packetRetryAt = DateTime.UtcNow.AddMinutes(error == "full" ? 30 : 1);
                Log.Write($"packets: {name} not sent ({error})");
                return false;
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            _packetRetryAt = DateTime.UtcNow.AddMinutes(1);
            Log.Write("packets: " + e.Message);
            return false;
        }
    }

    /// <summary>Where raw packet recordings go: the chosen folder, or the default one in the app data folder.</summary>
    public string EffectiveRecordingFolder => Settings.RecordingFolder ?? Paths.Recordings;

#if DEVBUILD
    private bool RecordEverythingNow => Settings.RecordAll;
#else
    private static bool RecordEverythingNow => false;   // (not compiled in: only a build for development can record everything)
#endif

    /// <summary>Set when the chosen recording folder could not be used at the last start and the default was used instead.</summary>
    public string? RecordingNote { get; private set; }

    /// <summary>The folder to record into for this measurement, or null when recording is off. A folder that cannot be used (a missing drive) never stops measuring.</summary>
    private string? RecordingDirectory()
    {
        RecordingNote = null;
        if (!Settings.RecordPackets && !RecordEverythingNow && !UploadingPackets) return null;
        var folder = EffectiveRecordingFolder;
        if (RecordingFolder.Check(folder) is null) return folder;
        Log.Write($"recording folder {folder}: not usable, using the default");
        RecordingNote = $"녹화 폴더({folder})를 쓸 수 없어 기본 위치에 저장했습니다.";
        return Paths.Recordings;
    }

    /// <summary>Records go to <paramref name="folder"/> (null = default) from the next measurement on.</summary>
    /// <returns>null when saved, otherwise why the folder cannot be used (nothing is changed then).</returns>
    public string? SetRecordingFolder(string? folder)
    {
        if (folder is not null && RecordingFolder.Check(folder) is { } problem) return problem;
        Settings.RecordingFolder = folder;
        RecordingNote = null;
        SettingsChanged();
        return null;
    }

    /// <summary>Start writing per-period records to <paramref name="folder"/> from now on, or stop (null).</summary>
    public void SetRecordFolder(string? folder)
    {
        Settings.RecordFolder = folder;
        RecordError = null;
        if (folder is null) Store.DiscardExports();   // turned off: what waited is not written later
        SettingsChanged();
    }

    /// <summary>Writes the periods that wait for the record files (also those left from before a restart). A folder that cannot be written is tried again on the next tick.</summary>
    private void ExportRecords()
    {
        if (Settings.RecordFolder is not { } folder) return;
        var pending = Store.PendingExports(200);
        if (pending.Count == 0) return;
        foreach (var (id, json) in pending)
        {
            try
            {
                WindowFiles.Append(folder, WindowRecord.FromJson(json));
                Store.MarkExported([id]);
                RecordError = null;
            }
            catch (System.Text.Json.JsonException e)
            {
                Log.Write("record file: unreadable record dropped: " + e.Message);
                Store.MarkExported([id]);   // nothing to be done with it
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                RecordError = "저장하지 못했습니다: " + e.Message;   // retried on the next tick
                return;
            }
        }
    }

    public void ToggleKillList()
    {
        Settings.ShowKillList = !Settings.ShowKillList;
        SettingsChanged();
    }

    private DateTimeOffset _lastAimedInfo;
    private string? _arenaInfoFor;

    /// <summary>The 고독의 투기장 opponent (his identity arrives right after the round starts): his character info opens once per match, without taking the keyboard from the game.</summary>
    private void AutoArenaInfo(GameMessage message)
    {
        if (!Session.Matcher.InArena) { _arenaInfoFor = null; return; }
        if (message is ArenaResultMessage) { _arenaInfoFor = null; return; }
        if (!Settings.ArenaAutoInfo || message is not IdentityMessage { Name.Length: > 0 } im) return;
        if (!Entities.IsPlayer(im.Entity) || im.Entity == Session.Matcher.SelfEntity || im.Name == Session.Matcher.SelfName || im.Name == _arenaInfoFor) return;
        _arenaInfoFor = im.Name;
        _lastAimedInfo = DateTimeOffset.UtcNow;
        CharacterInfoWindow.Show(im.Name, im.Server, null, activate: false);
    }

    /// <summary>
    /// The hotkey: the character info of the player I aim at (the official search, a few small requests; what was read lately is shown again at once), or closes it when it already shows that one.
    /// It does not take the keyboard from the game, and asks the site at most every 3 seconds.
    /// </summary>
    private void ToggleAimedInfo()
    {
        var aimed = _targets.AimedPlayer;
        if (CharacterInfoWindow.IsOpen && (aimed is null || CharacterInfoWindow.IsShowing(aimed.Value.Name, aimed.Value.Server)))   // pressed again: closes it, also when I aim at nothing (or at a monster) by now
        {
            CharacterInfoWindow.CloseOpen();
            return;
        }
        if (aimed is not { } who)
        {
            _overlay.ShowBossBanner("플레이어를 조준한 뒤에 눌러 주세요 (몬스터이거나 상대의 이름을 아직 모릅니다)");
            return;
        }
        var now = DateTimeOffset.UtcNow;
        if (NcClient.Cached(who.Name, who.Server) is null)
        {
            if (now - _lastAimedInfo < TimeSpan.FromSeconds(3)) return;   // not more often than that: the site is asked only for a new one
            _lastAimedInfo = now;
        }
        CharacterInfoWindow.Show(who.Name, who.Server, null, activate: false);
    }

    /// <summary>Where the character info window opens: remembered, else to the left of the overlay (not over it, not over the middle of the screen).</summary>
    private void HookCharacterInfoPlace()
    {
        CharacterInfoWindow.LoadPlace = () => Settings is { CharInfoLeft: { } l, CharInfoTop: { } t, CharInfoWidth: { } w, CharInfoHeight: { } h } ? new Rect(l, t, w, h) : null;
        CharacterInfoWindow.DefaultPlace = () =>
        {
            var area = SystemParameters.WorkArea;
            double width = 700, height = Math.Min(640, area.Height - 40);
            return new Rect(Math.Max(area.Left, _overlay.Left - width - 8), Math.Max(area.Top, _overlay.Top), width, height);
        };
        CharacterInfoWindow.SavePlace = (rect, flush) =>
        {
            (Settings.CharInfoLeft, Settings.CharInfoTop, Settings.CharInfoWidth, Settings.CharInfoHeight) = (rect.Left, rect.Top, rect.Width, rect.Height);
            if (flush) SaveSettings();
        };
    }

    public void ToggleLive()
    {
        Settings.ShowLive = !Settings.ShowLive;
        SettingsChanged();
    }

    public void ShowSettings()
    {
        _settingsWindow ??= new SettingsWindow(this);
        _settingsWindow.Refresh(DateTimeOffset.Now);
        _settingsWindow.Show();
        if (_settingsWindow.WindowState == WindowState.Minimized) _settingsWindow.WindowState = WindowState.Normal;
        _settingsWindow.Activate();
    }

    public void SetResetMode(ResetMode mode)
    {
        Settings.ResetMode = mode;
        Session.SetMode(mode, DateTimeOffset.Now);
        SettingsChanged();
    }


    public void SettingsChanged()
    {
#if DEVBUILD
        _capture.RecordAll = RecordEverythingNow;
#endif
        ApplyTopmost();
        Native.SetClickThrough(_killList, ThroughOthers);
        Native.SetClickThrough(_live, ThroughOthers);
        Native.SetClickThrough(_buffBoard, BoardThrough);
        Native.SetClickThrough(_markBoard, MarkThrough);
        Native.SetClickThrough(_cooldownBoard, CooldownThrough);
        ApplyPanelOpacity();
        CheckGameFocus();
        ApplyPerformance();
        if (Environment.GetEnvironmentVariable("A2RANK_DATA") is not { Length: > 0 }) Startup.Apply(Settings.RunAtLogin);   // (a development copy with its own data folder leaves the entry alone)
        Session.Kills.Threshold = Settings.PinThreshold;
        UpdateKillListVisibility();
        UpdateLiveVisibility();
        RegisterHotkeys();
        SaveSettings();
        Refresh();
    }

    public void Exit()
    {
        Dispose();
        Application.Current.Shutdown();
    }

    /// <summary>Who I am, for the next start on the same game connection (after an update or a restart).</summary>
    private void WriteHandoff()
    {
        try
        {
            if (Session.Handoff(DateTimeOffset.Now) is { } handoff) File.WriteAllText(Paths.Handoff, handoff.ToJson());
            else File.Delete(Paths.Handoff);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Log.Write("handoff: not written, " + e.Message); }
    }

    /// <summary>Reads (and removes) what the last run wrote; the session takes it over only on the same connection.</summary>
    private void ReadHandoff()
    {
        try
        {
            if (!File.Exists(Paths.Handoff)) return;
            var handoff = SessionHandoff.FromJson(File.ReadAllText(Paths.Handoff));
            File.Delete(Paths.Handoff);
            if (handoff is null) return;
            Session.OfferHandoff(handoff);
            Log.Write($"handoff: {handoff.Name}/{handoff.Server} from {handoff.SavedAt:HH:mm:ss}, waiting for its connection");
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Log.Write("handoff: not read, " + e.Message); }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _relay.Dispose();
        _updateTimer.Stop();
        _windowTimer.Stop();
        _scheduleTimer.Stop();
        _pump.Stop();
        _focusTimer.Stop();
        _clock.Stop();
        _capture.Dispose();
        Pump();
        WriteHandoff();
        Session.Shutdown(DateTimeOffset.Now);   // the period in progress becomes a record before the database closes
        SaveSettings();
        UnregisterHotkeys();
        if (_tray is not null)
        {
            _tray.Visible = false;
            _tray.Dispose();
        }
        Store.Dispose();
        // A downloaded update is installed after a normal exit (not when restarting for it or uninstalling).
        if (!_leaving) Updater.ApplyOnExit();
    }

    /// <summary>The players pinned in the kill list (killed at least the pin count this hour): set by the 100 ms timer, read by the capture thread when I aim.</summary>
    private volatile HashSet<(string, int)> _repeatVictims = [];
    private (HourlyKillList List, int Revision, int Threshold) _repeatKey;
    private Dictionary<(string, int), KillTally> _repeatTallies = [];   // (the same players with their count and class, for the names on the screen; UI thread)

    private readonly NearbyTracker _nearby = new();
    private NearbyVictimWindow? _nearbyWindow;
    private static readonly TimeSpan NearbyWindow = TimeSpan.FromSeconds(20);

    /// <summary>Who is in my view: named when they come into view, kept here by what they do.</summary>
    private void ObserveNearby(GameMessage message, DateTimeOffset time)
    {
        switch (message)
        {
            case IdentityMessage id: _nearby.Identity(id.Entity, id.Name, id.Server, time); break;
            case DamageMessage damage: _nearby.Touch(damage.Source, time); break;
            case PeriodicMessage periodic: _nearby.Touch(periodic.Source, time); break;
            case OtherCastMessage cast: _nearby.Touch(cast.Entity, time); break;
            case EntityGoneMessage gone: _nearby.Gone(gone.Entity, time); break;
        }
    }

    /// <summary>The names of the players pinned in the kill list who are in my view, in the middle of the screen (hidden when there are none).</summary>
    private DateTimeOffset _nearbyPreviewUntil;
    private bool _nearbyMoveApplied;

    /// <summary>The mode where the names stay on the screen and can be dragged (not kept: the app starts with it off).</summary>
    public bool NearbyMoveMode { get; private set; }

    public void SetNearbyMoveMode(bool on)
    {
        NearbyMoveMode = on;
        UpdateNearbyVictims(DateTimeOffset.Now);
    }

    private void OnNearbyMoved(double x, double y)
    {
        (Settings.NearbyVictimX, Settings.NearbyVictimY) = (x, y);
        SaveSettings();
    }

    /// <summary>Shows two sample names for a few seconds (the settings button), also while the setting is off.</summary>
    public void PreviewNearbyVictims() => _nearbyPreviewUntil = DateTimeOffset.Now.AddSeconds(6);

    private void UpdateNearbyVictims(DateTimeOffset now)
    {
        bool preview = now < _nearbyPreviewUntil || NearbyMoveMode;
        if (!preview && (!Settings.NearbyVictimBoard || !ShowOverlays)) { if (_nearbyWindow?.IsVisible == true) _nearbyWindow.Hide(); return; }
        var victims = _repeatVictims;
        List<NearbyVictim> names = preview
            ? [new("예시이름", "검성", 5), new("홍길동", "마도성", 3)]
            : _nearby.Present(now, NearbyWindow, (name, server) => victims.Contains((name, server))).Take(Math.Clamp(Settings.NearbyVictimMax, 1, 20))   // (the most recently seen, when there are more)
                .Select(x => _repeatTallies.TryGetValue((x.Name, x.Server), out var t)
                    ? new NearbyVictim(x.Name, t.Class != 0 ? PlayerClass.Name(t.Class) : "", t.Count)
                    : new NearbyVictim(x.Name, "", Session.Kills.Threshold))
                .OrderByDescending(x => x.Count).ThenBy(x => x.Name, StringComparer.Ordinal).ToList();   // (a steady order: by recency the cards would swap places all through a fight)
        if (names.Count == 0 && _nearbyWindow?.IsVisible != true) return;
        if (_nearbyWindow is null) { _nearbyWindow = new NearbyVictimWindow(); _nearbyWindow.Moved += OnNearbyMoved; }
        _nearbyWindow.TextSize = Settings.NearbyVictimFontSize;
        _nearbyWindow.SetPosition(Settings.NearbyVictimX, Settings.NearbyVictimY);
        bool any = _nearbyWindow.Display(names);
        if (any && !_nearbyWindow.IsVisible)
        {
            _nearbyWindow.Show();
            Native.SetClickThrough(_nearbyWindow, !NearbyMoveMode);
            _nearbyMoveApplied = NearbyMoveMode;
            _nearbyWindow.SetMoveMode(NearbyMoveMode);
        }
        if (any && _nearbyMoveApplied != NearbyMoveMode)
        {
            _nearbyMoveApplied = NearbyMoveMode;
            _nearbyWindow.SetMoveMode(NearbyMoveMode);
            Native.SetClickThrough(_nearbyWindow, !NearbyMoveMode);
        }
        else if (!any && _nearbyWindow.IsVisible) _nearbyWindow.Hide();
    }

    public void SetNearbyVictimBoard(bool on)
    {
        Settings.NearbyVictimBoard = on;
        if (!on) _nearbyWindow?.Hide();
        SaveSettings();
    }

    public void SetNearbyVictimFontSize(double size)
    {
        Settings.NearbyVictimFontSize = Math.Clamp(Math.Round(size), 12, 80);
        SaveSettings();
        PreviewNearbyVictims();   // (the names show while the slider moves)
    }

    public void SetNearbyVictimMax(int count)
    {
        Settings.NearbyVictimMax = Math.Clamp(count, 1, 20);
        SaveSettings();
    }

    public void ResetNearbyVictimPosition()
    {
        (Settings.NearbyVictimX, Settings.NearbyVictimY) = (50, 30);
        SaveSettings();
        PreviewNearbyVictims();
    }

    private void PublishRepeatVictims()
    {
        var kills = Session.Kills;
        if (!Settings.KillRepeatAlert && !Settings.NearbyVictimBoard) { if (_repeatVictims.Count > 0) _repeatVictims = []; _repeatKey = default; return; }
        var key = (kills, kills.Revision, kills.Threshold);
        if (key == _repeatKey) return;
        _repeatKey = key;
        var pinned = kills.Sorted().Where(kills.IsPinned).ToList();
        _repeatVictims = [.. pinned.Select(x => (x.Name, x.Server))];
        _repeatTallies = pinned.GroupBy(x => (x.Name, x.Server)).ToDictionary(g => g.Key, g => g.First());
    }

    private void Pump()
    {
        long began = System.Diagnostics.Stopwatch.GetTimestamp();
        int handled = 0;
        while (_queue.TryDequeue(out var e))
        {
            handled++;
            try
            {
                Session.Handle(e);
                if (Settings.NearbyVictimBoard && e is MessageEvent { Message: var nearbyMessage }) ObserveNearby(nearbyMessage, e.Time);   // (who is in my view, for the names of the players I killed often)
                if (e is MessageEvent { Message: var arenaMessage }) AutoArenaInfo(arenaMessage);
                if (e is MessageEvent { Message: PartyEndedMessage ended }) Log.Write($"party ended: reason {ended.Reason}");
                if (e is MessageEvent { Message: StatsMessage or StatChangeMessage } statEvent && _reduction.Observe(statEvent.Message, Session.Matcher.SelfEntity ?? 0)) {
                    Log.Write($"cooldown reduction: {_reduction.Percent:0.0}% ({(statEvent.Message is StatsMessage ? "stat sheet" : "stat change")})");
                    if (_reduction.Percent is double seen && Math.Abs(Settings.CooldownReduction - seen) > 0.05) { Settings.CooldownReduction = Math.Round(seen, 1); SaveSettings(); }   // kept for the next start: the sheet only comes when I zone
                }
                if (e is MessageEvent { Message: OtherCastMessage ownStart } && ownStart.Entity == (Session.Matcher.SelfEntity ?? 0)) _cooldowns.NoteLevel(ownStart.SkillId / 10000, ownStart.Level);   // the start of my own 소환 부활 tells its real level
                if (Settings.ShowCooldownBoard && e is MessageEvent { Message: SkillCastMessage or SkillLevelsMessage } castEvent && _cooldowns.Observe(castEvent.Message, e.Time, CooldownReductionNow) && Settings.ShareCooldowns && castEvent.Message is SkillCastMessage cast && CooldownBoard.Find(cast.SkillId / 10000) is { } shared)
                {
                    var relayCast = new RelayCast(shared.Group, _cooldowns.LevelOf(shared), CooldownReductionNow);
                    if (shared.Group == 1739) _pendingRelay = (relayCast, Environment.TickCount64);   // a charged skill: wait for a cut off
                    else _relay.SendCast(relayCast);
                }
                if (AimedWatching && e is MessageEvent { Message: OtherCastMessage or EffectAppliedMessage } aimedEvent && OtherCasts.Of(aimedEvent.Message, Session.Matcher.SelfEntity ?? 0) is { } aimedSight && Session.Matcher.Who(aimedSight.Entity) is not null)
                    _aimedCooldowns.Observe(aimedSight.Entity, aimedSight.Group, e.Time, aimedSight.Started, aimedSight.Level);
                if (Watching && e is MessageEvent { Message: OtherCastMessage or EffectAppliedMessage } sightEvent && OtherCasts.Of(sightEvent.Message, Session.Matcher.SelfEntity ?? 0) is { } sight) _sightings.Enqueue((sight.Entity, sight.Group, sight.Started, e.Time, false, sight.Level));
                if (e is MessageEvent { Message: CastCanceledMessage } cancelEvent && OtherCasts.CanceledOf(cancelEvent.Message) is { } cut)
                {
                    if (cut.Entity == (Session.Matcher.SelfEntity ?? 0)) { _cooldowns.Cancel(cut.Group, e.Time); if (_pendingRelay?.Cast.Group == cut.Group) _pendingRelay = null; }
                    else
                    {
                        if (AimedWatching) _aimedCooldowns.Cancel(cut.Entity, cut.Group, e.Time);
                        if (Watching) _sightings.Enqueue((cut.Entity, cut.Group, false, e.Time, true, 0));
                    }
                }
                if (e is MessageEvent { Message: MarkMessage or PartyEndedMessage or PartyDisbandedMessage or PartyFormedMessage } && _marks.Observe(((MessageEvent)e).Message)) _marksChanged = true;
                if (_marks.PartyState(Session.Party.Size > 0, Session.Party.SelfLeft)) _marksChanged = true;
                if (Settings.MarkAlert && e is MessageEvent { Message: var nearMessage } && _marks.Appeared(nearMessage, Session.Matcher.SelfEntity ?? 0, e.Time) is { } near) OnMarkedNear(near.Label, near.Name);
                if (Settings.SelfBuffAlert && e is MessageEvent { Message: var selfBuffMessage } && _buffs.ObserveSelf(selfBuffMessage, Session.Matcher.SelfEntity, e.Time) is { } ownBuff) OnSelfBuff(ownBuff);
                if ((Settings.TargetBuffAlert || Settings.TargetBuffBoard) && e is MessageEvent { Message: var buffMessage } && _buffs.Observe(buffMessage, _targets.Aimed, e.Time, Session.Matcher.IsEnemy) is { } buff) OnTargetBuff(buff);
                if (e is MessageEvent { Message: var message } && _debuffs.Observe(message, Session.Matcher.SelfEntity, e.Time, Session.Matcher.IsEnemy, Settings.TargetDebuffAlert ? _targets.Aimed : (uint?)null, n => Settings.TargetDebuffNames.Contains(n)) is { } debuff) OnDebuff(debuff, _debuffs.LastOnMe);
            }
            catch (Exception ex)
            {
                Log.Write("event: " + ex);
            }
        }
        long step = System.Diagnostics.Stopwatch.GetTimestamp();
        Perf.Note("handling events", began, 30, handled);
        // (each window and the relay on its own line: a slow pump said only "handling events" and the cause could not be told)
        void Step(string what) { Perf.Note(what, step, 20, 0); step = System.Diagnostics.Stopwatch.GetTimestamp(); }
        UpdateBuffBoard(); Step("pump: buff board");
        PublishRepeatVictims(); UpdateNearbyVictims(now: DateTimeOffset.Now); Step("pump: repeat victims");
        UpdateMarkBoard(); Step("pump: mark board");
        SyncRelay(); Step("pump: relay");
        UpdateCooldownBoard(); Step("pump: cooldown board");
        CheckGameMenu(); Step("pump: game menu");
        long handledAt = System.Diagnostics.Stopwatch.GetTimestamp();
        if (_dirty && Environment.TickCount64 - _refreshedAt >= RefreshGapMs) { _refreshedAt = Environment.TickCount64; Refresh(); }   // a crowd keeps it dirty all the time: at most one redraw per gap
        Perf.Note("refresh", handledAt, 30, 0);
    }

    private string? _trayText;
    private long _refreshedAt;
    /// <summary>How often the windows are redrawn at most: 10 times a second normally, 2 in light mode.</summary>
    private int RefreshGapMs => Settings.LightMode ? 500 : 100;
    private static readonly System.Diagnostics.Process Me = System.Diagnostics.Process.GetCurrentProcess();

    /// <summary>Light mode: the game comes first, so this app runs below normal priority; otherwise normal.</summary>
    private void ApplyPerformance()
    {
        Session.Matcher.Damage.LiveIdle = TimeSpan.FromSeconds(Math.Clamp(Settings.LiveHoldSeconds, 5, 300));
        try { Me.PriorityClass = Settings.LightMode ? System.Diagnostics.ProcessPriorityClass.BelowNormal : System.Diagnostics.ProcessPriorityClass.Normal; }
        catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception) { }
        _live.Gap = Settings.LightMode ? 1000 : 500;
    }

    private void Refresh(bool force = false)
    {
        _dirty = false;
        var now = PreviewNow ?? DateTimeOffset.Now;
        long t = System.Diagnostics.Stopwatch.GetTimestamp();
        _overlay.Display(Session, now, StatusText(now), StatusBrush(now));
        Perf.Note("refresh: main window", t, 15, 0); t = System.Diagnostics.Stopwatch.GetTimestamp();
        _killList.Display(PreviewKills ?? Session.Kills);
        Perf.Note("refresh: kill list", t, 15, 0); t = System.Diagnostics.Stopwatch.GetTimestamp();
        if (Settings.ShowLive && ShowOverlays && (force || _live.Due)) _live.Display(PreviewLiveBoard ?? Session.Matcher.Live(now), (LiveSort)Math.Clamp(Settings.LiveSort, 0, 2), Settings.LightMode ? Math.Min(5, Math.Clamp(Settings.LiveRows, 3, 40)) : Math.Clamp(Settings.LiveRows, 3, 40), force, Settings.LiveView);
        Perf.Note("refresh: live window", t, 15, 0); t = System.Diagnostics.Stopwatch.GetTimestamp();
        if (_settingsWindow?.IsVisible == true) _settingsWindow.Refresh(now);
        Perf.Note("refresh: settings", t, 15, 0); t = System.Diagnostics.Stopwatch.GetTimestamp();
        // (the tray text only when it changed: each assignment is a call to the shell)
        if (_tray is not null && $"A2Rank · 이번 구간 {Fmt.Signed(Session.Buckets.Current?.Net ?? 0)}" is var text && text != _trayText) _tray.Text = _trayText = text;
        Perf.Note("refresh: tray", t, 15, 0);
    }

    /// <summary>Under the overlay while docked, otherwise where the user left it.</summary>
    private void PlaceKillList()
    {
        if (Settings.KillListDocked || Settings.KillListLeft is null || Settings.KillListTop is null) _killList.DockUnder(_overlay);
        else (_killList.Left, _killList.Top) = (Settings.KillListLeft.Value, Settings.KillListTop.Value);
    }

    /// <summary>The windows of the meter above everything else, or not (settings, "항상 맨 위에 표시"); the "해제" button of the click-through mode always stays on top.</summary>
    private void ApplyTopmost()
    {
        WindowPrefs.AlwaysOnTop = Settings.AlwaysOnTop;
        WindowPrefs.SnapToEdges = Settings.SnapToEdges;
        WindowPrefs.AbyssInRecords = Settings.AbyssInRecords;
        WindowPrefs.KillsByAbyss = Settings.KillListByAbyss;
        foreach (Window w in Application.Current.Windows)
            if (w is OverlayWindow or KillListWindow or LiveCombatWindow or KillDetailWindow or CharacterInfoWindow) w.Topmost = Settings.AlwaysOnTop;
    }

    private void UpdateKillListVisibility()
    {
        _overlay.SetKillListShown(Settings.ShowKillList);
        if (Settings.ShowKillList && ShowOverlays)
        {
            _killList.Show();
            PlaceKillList();
            Native.SetClickThrough(_killList, ThroughOthers);
        }
        else _killList.Hide();
    }

    private void UpdateLiveVisibility()
    {
        _overlay.SetLiveShown(Settings.ShowLive);
        if (Settings.ShowLive && ShowOverlays)
        {
            if (!_live.IsVisible)
            {
                var area = SystemParameters.WorkArea;
                _live.Left = Settings.LiveLeft ?? Math.Max(area.Left, _overlay.Left - _live.Width - 6);   // by default next to the main window, on its left
                _live.Top = Settings.LiveTop ?? Math.Max(area.Top, _overlay.Top);
                _live.Show();
            }
            Native.SetClickThrough(_live, ThroughOthers);
            Native.SetClickThrough(_buffBoard, BoardThrough);
            Native.SetClickThrough(_markBoard, MarkThrough);
            Native.SetClickThrough(_cooldownBoard, CooldownThrough);
            Refresh(force: true);
        }
        else _live.Hide();
    }

    // ---- field boss alerts: 감시자 카이라 and 정령왕 아그로, both at fixed game hours (FieldBosses)

    private readonly BossAlerts _bossAlerts = new();

    public DateTimeOffset NextKaira(DateTimeOffset now) => FieldBosses.NextKaira(now);

    public DateTimeOffset NextAgro(DateTimeOffset now) => FieldBosses.NextAgro(now);

    private DateTimeOffset? _nahmaNow, _nahmaLast;

    /// <summary>The next 나흐마 and the one that has just spawned (the game's list gives the time; the latter keeps the alert at the spawn time possible).</summary>
    private IEnumerable<(string, DateTimeOffset?)> NahmaSpawns()
    {
        var nahma = Session.NextNahma(DateTimeOffset.Now).At;
        if (nahma != _nahmaNow) (_nahmaLast, _nahmaNow) = (_nahmaNow, nahma);
        yield return (BossAlert.NahmaName, Settings.BossNahma ? _nahmaNow : null);
        yield return (BossAlert.NahmaName, Settings.BossNahma ? _nahmaLast : null);
    }

    private List<BossAlert> CheckBossAlerts(DateTimeOffset now)
    {
        var due = _bossAlerts.Poll(new (string, DateTimeOffset?)[]
        {
            ("감시자 카이라", Settings.BossKaira ? NextKaira(now) : null),
            ("감시자 카이라", Settings.BossKaira ? FieldBosses.PreviousKaira(now) : null),   // (the one that has just spawned: for the alert at the spawn time)
            ("정령왕 아그로", Settings.BossAgro ? NextAgro(now) : null),
            ("정령왕 아그로", Settings.BossAgro ? FieldBosses.PreviousAgro(now) : null),
            (BossAlert.SigongName, Settings.BossSigong ? FieldBosses.NextSigong(now) : null),
            (BossAlert.SigongName, Settings.BossSigong ? FieldBosses.PreviousSigong(now) : null),
            (BossAlert.RiftName, Settings.BossRift ? FieldBosses.NextRift(now) : null),
            (BossAlert.RiftName, Settings.BossRift ? FieldBosses.PreviousRift(now) : null),
        }.Concat(NahmaSpawns()), now, Settings.BossMinutes);
        return due;
    }

    // ---- the next 아티쟁 (07 E3): shown in the main window and alerted like a boss, each on its own switch

    private readonly BossAlerts _artifactAlerts = new();
    private DateTimeOffset? _artifactNow, _artifactLast;

    private List<BossAlert> CheckArtifactAlerts(DateTimeOffset now)
    {
        var artifact = Session.NextArtifact(now).At;
        if (artifact != _artifactNow) (_artifactLast, _artifactNow) = (_artifactNow, artifact);   // (the one that just started stays known for the alert at its start)
        if (!Settings.ArtifactAlert) return [];
        var due = _artifactAlerts.Poll([(BossAlert.ArtifactName, _artifactNow), (BossAlert.ArtifactName, _artifactLast)], now, Settings.BossMinutes);
        return due;
    }

    public void SetOverlayCompact(bool compact)
    {
        Settings.OverlayCompact = compact;
        SaveSettings();
        Refresh();
    }

    public void SetShowNextEvent(bool show)
    {
        Settings.ShowNextEvent = show;
        SaveSettings();
        Refresh();
    }

    // ---- the default times (아티쟁, 나흐마) from the server: it reads the update notes every morning 05:00-10:00. The app asks again after each morning's start (every 10 minutes
    // in those five hours until the file says it was read since 05:00, else once that day), and at the start.

    private readonly DispatcherTimer _scheduleTimer = new() { Interval = TimeSpan.FromMinutes(10) };
    private DateTimeOffset _scheduleTried;

    private async Task FetchDefaultsAsync()
    {
        if (!Settings.ScheduleConsent) return;
        var now = DateTimeOffset.Now;
        var read = Weekly.LastRead(now);
        // nothing to ask: the table is young (the 2 weeks before a rematch can bring a new one are not over), or this week is confirmed and the server looked at the notes since 05:00 today
        if (Session.Defaults is { } d)
        {
            var thisWeek = Weekly.WeekOf(now);
            int age = thisWeek.DayNumber - (d.TableWeek ?? d.Week).DayNumber;
            if (d.TableWeek is not null && age >= 0 && age < Weekly.RematchMinDays) return;
            if (d.Week == thisWeek && d.Checked is { } seen && seen >= read) return;
        }
        bool window = now - read < TimeSpan.FromHours(5);
        if (!window && _scheduleTried == read) return;
        if (!window) _scheduleTried = read;
        if (await ScheduleClient.FetchAsync() is { } json && Session.SetDefaults(json)) Log.Write($"schedule: defaults of the week {Session.Defaults?.Week:yyyy-MM-dd}, {Session.Defaults?.Servers.Count} servers, checked {Session.Defaults?.Checked:MM-dd HH:mm}");
    }

    /// <summary>The user agrees (or not) to get the week's default times from the server; withdrawing forgets what came from it.</summary>
    public void SetScheduleConsent(bool on)
    {
        Settings.ScheduleConsent = on;
        if (!on) Session.ClearDefaults();
        SaveSettings();
        if (on) { _scheduleTried = default; _ = FetchDefaultsAsync(); }
        Refresh();
    }

    /// <summary>Alerts of the same start and the same minutes (카이라 and 아그로 at 09:00 and 21:00, or 나흐마 and 아티쟁 at the same time) become one banner and one sound.</summary>
    private void ShowAlerts(List<BossAlert> alerts)
    {
        foreach (var group in alerts.GroupBy(a => (a.Spawn, a.MinutesBefore)))
        {
            var names = group.Select(a => a.Boss).Distinct().ToList();
            ShowBossAlert(names.Count == 1 ? group.First() : new BossAlert(string.Join(" + ", names), group.Key.Spawn, group.Key.MinutesBefore));
        }
    }

    /// <summary>Banner on the main panel, a sound, and (panel hidden) a tray balloon.</summary>
    private void ShowBossAlert(BossAlert alert)
    {
        Log.Write("boss alert: " + alert.Text);
        _overlay.ShowBossBanner(alert.Text);
        if (!WindowsAllowed) _tray?.ShowBalloonTip(8000, "필드보스", alert.Text, Forms.ToolTipIcon.Info);
        if (!Settings.BossSound) return;
        BossSound.PlayTone(Settings.BossTone, Settings.BossVolume);   // every alert rings once
    }


    private readonly Dictionary<(string, int), DateTimeOffset> _killRepeatRang = [];   // (packet thread only)
    private static readonly TimeSpan KillRepeatQuiet = TimeSpan.FromMinutes(1);

    /// <summary>One alert a minute for the same player: switching targets in a fight would ring again at every aim.</summary>
    private bool KillRepeatDue(string name, int server)
    {
        var now = DateTimeOffset.Now;
        if (_killRepeatRang.TryGetValue((name, server), out var last) && now - last < KillRepeatQuiet) return false;
        if (_killRepeatRang.Count > 500) _killRepeatRang.Clear();
        _killRepeatRang[(name, server)] = now;
        return true;
    }

    /// <summary>I aimed at a player: a short tone when the class is one the user chose (settings, "조준 알림"). Called on the packet thread as soon as the message arrives: only a sound is played.</summary>
    private void OnTargeted(TargetedPlayer who)
    {
        if (Settings.KillRepeatAlert && who.ClassCode != 0 && _repeatVictims.Contains((who.Name, who.Server)) && KillRepeatDue(who.Name, who.Server))
        {
            Log.Write($"kill repeat alert: {who.Name} ({who.Server})");
            BossSound.PlayTone(Settings.KillRepeatTone, Settings.KillRepeatVolume);
        }
        if (Settings.TargetAlert && who.ClassCode == 0 && who.Id <= ushort.MaxValue)   // (monsters have bigger numbers: not worth a line)
            Log.Write($"target alert: class unknown for {who.Id} (identity messages seen {_targets.Identities}, biggest number {_targets.MaxSeen}, targets {_targets.Targets})");
        if (!Settings.TargetAlert || who.ClassCode == 0 || !Settings.TargetClasses.Contains(who.ClassCode)) return;
        var matcher = Session.Matcher;
        if (!matcher.InArena && who.Server != 0 && who.Server == matcher.SelfServer)
        {
            Log.Write($"target alert skipped: {PlayerClass.Name(who.ClassCode)} ({who.Id}) is of my server");
            return;
        }
        Log.Write($"target alert: {PlayerClass.Name(who.ClassCode)} ({who.Id})");
        BossSound.PlayTone(Settings.TargetTone, Settings.TargetVolume);
    }

    /// <summary>A damaging effect of another player landed on me: a short tone when it is one the user chose (settings, "디버프 알림").</summary>
    private void OnDebuff(string name, bool onMe)
    {
        if (onMe)
        {
            if (!Settings.DebuffAlert || !Settings.DebuffNames.Contains(name)) return;
            Log.Write($"debuff alert (on me): {name}");
            BossSound.PlayTone(Settings.DebuffTone, Settings.DebuffVolume);
        }
        else
        {
            if (!Settings.TargetDebuffAlert || !Settings.TargetDebuffNames.Contains(name)) return;
            Log.Write($"debuff alert (on the target): {name}");
            BossSound.PlayTone(Settings.TargetDebuffTone, Settings.TargetDebuffVolume);
        }
    }

    /// <summary>A buff landed on the enemy I aim at: a short tone when it is one the user chose (settings, "조준한 상대의 버프 알림").</summary>
    private void OnTargetBuff(string name)
    {
        if (!Settings.TargetBuffAlert || !Settings.TargetBuffNames.Contains(name)) return;
        Log.Write($"buff alert (on the target): {name}");
        BossSound.PlayTone(Settings.TargetBuffTone, Settings.TargetBuffVolume);
    }

    /// <summary>A buff of another player landed on me: a short tone when it is one the user chose (settings, "나에게 걸린 버프 알림").</summary>
    private void OnSelfBuff(string name)
    {
        if (!Settings.SelfBuffAlert || !Settings.SelfBuffNames.Contains(name)) return;
        Log.Write($"buff alert (on me): {name}");
        BossSound.PlayTone(Settings.SelfBuffTone, Settings.SelfBuffVolume);
    }

    public void SetSelfBuffAlert(bool enabled, string[] names)
    {
        (Settings.SelfBuffAlert, Settings.SelfBuffNames) = (enabled, names);
        SaveSettings();
    }

    public void SetSelfBuffVolume(int volume)
    {
        Settings.SelfBuffVolume = Math.Clamp(volume, 0, 100);
        SaveSettings();
    }

    public void SetKillRepeatAlert(bool enabled)
    {
        Settings.KillRepeatAlert = enabled;
        SaveSettings();
    }

    public void SetKillRepeatVolume(int volume)
    {
        Settings.KillRepeatVolume = Math.Clamp(volume, 0, 100);
        SaveSettings();
    }

    public void PlayKillRepeatPreview() => BossSound.PlayTone(Settings.KillRepeatTone, Settings.KillRepeatVolume);

    public void PlaySelfBuffPreview() => BossSound.PlayTone(Settings.SelfBuffTone, Settings.SelfBuffVolume);

    /// <summary>The blocks of the "부가기능" tab that are open.</summary>
    public void SetOpenCards(string[] titles)
    {
        Settings.OpenCards = titles;
        SaveSettings();
    }

    public void SetTargetBuffAlert(bool enabled, string[] names)
    {
        (Settings.TargetBuffAlert, Settings.TargetBuffNames) = (enabled, names);
        SaveSettings();
    }

    public void SetArenaAutoInfo(bool enabled)
    {
        Settings.ArenaAutoInfo = enabled;
        SaveSettings();
    }

    private bool _marksChanged = true;

    private readonly List<(string Label, string Name)> _markedNear = [];
    private readonly System.Windows.Threading.DispatcherTimer _markedNearTimer = new() { Interval = TimeSpan.FromMilliseconds(500) };

    /// <summary>A marked player came into view: the numbers that come within half a second are said together ("1번, 2번") with the recorded voice (MarkVoice); without the recordings a tone plays instead.</summary>
    private void OnMarkedNear(string label, string name)
    {
        Log.Write($"mark alert: {label} {name}");
        _markedNear.Add((label, name));
        if (_markedNearTimer.IsEnabled) return;
        _markedNearTimer.Tick -= SayMarkedNear;
        _markedNearTimer.Tick += SayMarkedNear;
        _markedNearTimer.Start();
    }

    private void SayMarkedNear(object? sender, EventArgs e)
    {
        _markedNearTimer.Stop();
        var list = _markedNear.ToList();
        _markedNear.Clear();
        if (list.Count == 0) return;
        if (!MarkVoice.Play([.. list.Select(x => x.Label == "0" ? 10 : int.Parse(x.Label))], Settings.MarkAlertVolume)) BossSound.PlayTone(Settings.MarkAlertTone, Settings.MarkAlertVolume);
        _overlay.ShowBossBanner("징표 " + string.Join(", ", list.Select(x => $"{x.Label}번 {x.Name}")) + " 근처");
    }

    public void SetMarkAlert(bool enabled, int volume)
    {
        (Settings.MarkAlert, Settings.MarkAlertVolume) = (enabled, Math.Clamp(volume, 0, 100));
        SaveSettings();
    }

    public void PlayMarkAlertPreview() { if (!MarkVoice.Play([1], Settings.MarkAlertVolume)) BossSound.PlayTone(Settings.MarkAlertTone, Settings.MarkAlertVolume); }

    public void SetMarkBoardFontSize(double size)
    {
        Settings.MarkBoardFontSize = Math.Clamp(size, 8, 24);
        SaveSettings();
    }

    public void SetMarkBoard(bool enabled, bool alwaysThrough)
    {
        (Settings.ShowMarkBoard, Settings.MarkBoardAlwaysThrough) = (enabled, alwaysThrough);
        Native.SetClickThrough(_markBoard, MarkThrough);
        Native.SetClickThrough(_cooldownBoard, CooldownThrough);
        ApplyPanelOpacity();
        SaveSettings();
        _marksChanged = true;
        UpdateMarkBoard();
        UpdateCooldownBoard();
    }

    /// <summary>The window of the party marks: shown while the setting is on, redrawn when a mark message changed something.</summary>
    private void UpdateMarkBoard()
    {
        if (!Settings.ShowMarkBoard || !ShowOverlays) { if (_markBoard.IsVisible) _markBoard.Hide(); return; }
        if (!_markBoard.IsVisible)
        {
            var area = SystemParameters.WorkArea;
            _markBoard.Left = Settings.MarkBoardLeft ?? Math.Min(area.Right - _markBoard.Width, _overlay.Left + _overlay.Width + 6);
            _markBoard.Top = Settings.MarkBoardTop ?? Math.Min(area.Bottom - 200, _overlay.Top + 220);
            _markBoard.Show();
            Native.SetClickThrough(_markBoard, MarkThrough);
            Native.SetClickThrough(_cooldownBoard, CooldownThrough);
            _marksChanged = true;
        }
        _markBoard.TextSize = Settings.MarkBoardFontSize;   // (also while no mark changed: the slider moves it)
        if (!_marksChanged) return;
        _marksChanged = false;
        _markBoard.Display(_marks.Snapshot());
    }


    public void SetCooldownBoardFontSize(double size)
    {
        Settings.CooldownBoardFontSize = Math.Clamp(size, 8, 24);
        SaveSettings();
    }

    public void SetCooldownSkillShown(uint group, bool shown)
    {
        Settings.CooldownHiddenSkills.Remove(group);
        if (!shown) Settings.CooldownHiddenSkills.Add(group);
        SaveSettings();
    }

    public void SetAimedSkillShown(uint group, bool shown)
    {
        Settings.AimedHiddenSkills.Remove(group);
        if (!shown) Settings.AimedHiddenSkills.Add(group);
        SaveSettings();
    }

    public void SetCooldownReduction(double percent)
    {
        Settings.CooldownReduction = Math.Clamp(Math.Round(percent, 1), 0, 90);
        SaveSettings();
    }

    public void SetCooldownBoard(bool enabled, bool alwaysThrough)
    {
        (Settings.ShowCooldownBoard, Settings.CooldownBoardAlwaysThrough) = (enabled, alwaysThrough);
        Native.SetClickThrough(_cooldownBoard, CooldownThrough);
        ApplyPanelOpacity();
        SaveSettings();
        UpdateCooldownBoard();
    }

    public void SetAimedCooldownBoard(bool enabled)
    {
        Settings.ShowAimedCooldownBoard = enabled;
        if (!enabled) _aimedCooldowns.Clear();
        ApplyPanelOpacity();
        SaveSettings();
        UpdateCooldownBoard();
    }

    /// <summary>The one cooldown window, split in two: the party members on the left (same-party casts, counted with each one's reduction) and the player I aim at on the right (his casts seen in the game, a fixed 25% reduction, the default levels; the level of a 소환 부활 comes with its start). Redrawn at every pump (the seconds run down).</summary>
    private void UpdateCooldownBoard()
    {
        bool party = Settings.ShowCooldownBoard, aimedSide = AimedWatching;
        if ((!party && !aimedSide) || !ShowOverlays) { if (_cooldownBoard.IsVisible) _cooldownBoard.Hide(); return; }
        _cooldownBoard.SetSides(party, aimedSide);
        if (!_cooldownBoard.IsVisible)
        {
            var area = SystemParameters.WorkArea;
            _cooldownBoard.Left = Settings.CooldownBoardLeft ?? Math.Min(area.Right - _cooldownBoard.Width, _overlay.Left + _overlay.Width + 6);
            _cooldownBoard.Top = Settings.CooldownBoardTop ?? Math.Min(area.Bottom - 200, _overlay.Top + 320);
            _cooldownBoard.Show();
            Native.SetClickThrough(_cooldownBoard, CooldownThrough);
        }
        _cooldownBoard.TextSize = Settings.CooldownBoardFontSize;
        var now = DateTimeOffset.Now;
        if (party)
        {
            _cooldownBoard.Subtitle = RecognitionText();
            // only the party members' skills: my own are in the game (they are still followed, to send them)
            var list = Watching ? _remoteCooldowns.Snapshot(now, Session.Party.Members, Settings.CooldownHiddenSkills.Concat(CooldownBoard.AimedOnly).ToList()) : new List<(string Name, double Left, double Total)>();
            _cooldownBoard.Display(list);
        }
        if (aimedSide)
        {
            _aimedCooldowns.Forget(now.AddMinutes(-5));
            uint aimed = _targets.Aimed;
            string? name = aimed != 0 ? Session.Matcher.Who(aimed)?.Name : null;
            _cooldownBoard.AimedSubtitle = name is null ? "조준한 플레이어 없음" : name + " (재시전 감소 25%로 계산)";
            _cooldownBoard.DisplayAimed(name is null ? [] : _aimedCooldowns.Snapshot(now, new Dictionary<ulong, string> { [aimed] = name }, Settings.AimedHiddenSkills, plain: true));
        }
    }

    /// <summary>Keeps the relay connection for the time I am in a party and sharing: connects with my character id and the ids of the others, takes what came in.</summary>
    private void SyncRelay()
    {
        if (_pendingRelay is { } pending && Environment.TickCount64 - pending.At >= PendingMs) { _pendingRelay = null; _relay.SendCast(pending.Cast); }
        if (Watching && Session.Party.Size >= 2) ObserveOthers();
        if (Watching && Session.Party.Size >= 2) RefreshRecasts();
        while (_recastIn.TryDequeue(out var read))
        {
            _recastBusy.Remove(read.Member);
            if (read.Percent is double value) { _remoteCooldowns.SetReduction(read.Member, value); _recastFailed.Remove(read.Member); }
            else _recastFailed.Add(read.Member);
        }
        while (_relayIn.TryDequeue(out var received))
            if (ulong.TryParse(received.From, out ulong member) && Session.Party.Members.ContainsKey(member)) _remoteCooldowns.Observe(member, received.Cast, DateTimeOffset.Now);
        if (Environment.TickCount64 - _relaySyncedAt < 500) return;
        _relaySyncedAt = Environment.TickCount64;
        ulong? self = Sharing && Settings.ShowCooldownBoard && Session.Party.Size >= 2 ? Session.Party.SelfId(Session.Matcher.SelfName) ?? (Session.Matcher.SelfEntity is uint me && Session.Matcher.CharacterIdOf(me) is var mine and not 0 ? mine : null) : null;
        if (self is null)
        {
            if (_relay.Running) { _relay.Stop(); ClearRemote(); Log.Write("relay: stopped"); }
            return;
        }
        _relay.Start(self.Value.ToString(), Session.Party.Members.Keys.Where(id => id != 0 && id != self.Value).Select(id => id.ToString()), Settings.DevToken);
    }

    private int _sightingLogs; private long _sightingLogWindow;
    /// <summary>What happens to the casts seen of others, at most 30 lines a minute (to find out why a cast does not show).</summary>
    private void NoteSighting(string text)
    {
        long now = Environment.TickCount64;
        if (now - _sightingLogWindow > 60_000) { _sightingLogWindow = now; _sightingLogs = 0; }
        if (++_sightingLogs <= 30) Log.Write("sighting: " + text);
    }

    /// <summary>Casts of party members seen in the game (they may not use the app): the entity is named by the identity message and the name found in my party.</summary>
    private void ObserveOthers()
    {
        while (_sightings.TryDequeue(out var sight))
        {
            string? name = Session.Matcher.Who(sight.Entity)?.Name;
            if (string.IsNullOrEmpty(name) || name == Session.Matcher.SelfName) { NoteSighting($"skipped, entity {sight.Entity} has no name yet (group {sight.Group})"); continue; }
            // by the character id of his identity (works while the party is known only by ids), else by the name
            ulong characterId = Session.Matcher.CharacterIdOf(sight.Entity);
            var member = characterId != 0 && Session.Party.Members.ContainsKey(characterId) ? characterId : Session.Party.Members.Where(m => m.Key != 0 && m.Value == name).Select(m => (ulong?)m.Key).FirstOrDefault();
            if (member is not ulong id) { NoteSighting($"skipped, {name} (group {sight.Group}) is not in my party list [{string.Join(",", Session.Party.Members.Values)}]"); continue; }
            NoteSighting($"{name} group {sight.Group}{(sight.Canceled ? " cut off" : sight.Started ? " started" : " effect")}");
            if (sight.Canceled) _remoteCooldowns.Cancel(id, sight.Group, sight.Time);
            else
            {
                _remoteCooldowns.Observe(id, sight.Group, sight.Time, sight.Started, sight.Level);
            }
        }
    }

    /// <summary>The user turns the sharing on or off; turning it on asks first (what goes to the server, see the privacy policy).</summary>
    /// <returns>The value now in force.</returns>
    public bool SetShareCooldowns(bool enabled)
    {
        if (enabled && !Settings.ShareCooldowns)
        {
            var answer = MessageBox.Show(
                "같은 파티에서 이 앱을 쓰는 사람끼리 스킬 쿨타임을 서로 보여 줍니다.\n\n" +
                "파티원이 맵 밖이나 먼 곳에 있어도 쿨타임이 공유됩니다.\n\n" +
                "켜면, 파티에 있는 동안 내가 스킬을 쓸 때마다 (스킬 종류, 그때의 스킬 레벨과 재시전 감소율)과 내 캐릭터 번호, 같은 파티원들의 캐릭터 번호를 서버로 보냅니다.\n" +
                "서버는 이 내용을 저장하지 않고 같은 파티원에게 전달만 하며, 접속 주소도 기록하지 않습니다. 캐릭터 이름은 보내지 않습니다.\n" +
                "파티가 없을 때는 서버에 연결하지 않습니다. 언제든 끌 수 있습니다.\n\n" +
                "개인정보 처리방침: https://github.com/A2Rank/releases/blob/main/PRIVACY.md\n\n켜시겠습니까?",
                "파티 쿨타임 공유", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No);
            if (answer != MessageBoxResult.Yes) return false;
        }
        Settings.ShareCooldowns = enabled;
        if (!enabled) { _relay.Stop(); ClearRemote(); }
        SaveSettings();
        return enabled;
    }
    public void SetBuffBoardFontSize(double size)
    {
        Settings.BuffBoardFontSize = Math.Clamp(size, 8, 24);
        SaveSettings();
    }

    public void SetTargetBuffBoard(bool enabled, string[] names, bool alwaysThrough, bool debuffs, string[] debuffNames, int order)
    {
        (Settings.TargetBuffBoard, Settings.TargetBuffBoardNames, Settings.BuffBoardAlwaysThrough, Settings.BuffBoardDebuffs, Settings.BuffBoardDebuffNames, Settings.BuffBoardOrder) = (enabled, names, alwaysThrough, debuffs, debuffNames, order);
        Native.SetClickThrough(_buffBoard, BoardThrough);
        ApplyPanelOpacity();
        SaveSettings();
        UpdateBuffBoard();
    }

    /// <summary>The list window of the aimed enemy's buffs (ver2): shown while the setting is on, redrawn every 100 ms.</summary>
#if DEVBUILD
    private uint _loggedAim;
    private DateTimeOffset _loggedAimAt;
    private bool _loggedAimDone;
#endif

    /// <summary>Whose buffs the list window shows: an enemy, a monster, and every player of another server (the same race too); only the players of my own server are left out. An unknown server counts as another one.</summary>
    private bool BoardTarget(uint entity)
    {
        if (Session.Matcher.IsEnemy(entity)) return true;
        return Session.Matcher.Who(entity) is { Server: var server } && !(server != 0 && server == Session.Matcher.SelfServer);
    }

    private void UpdateBuffBoard()
    {
        if (!Settings.TargetBuffBoard || !ShowOverlays) { if (_buffBoard.IsVisible) _buffBoard.Hide(); return; }
        if (!_buffBoard.IsVisible)
        {
            var area = SystemParameters.WorkArea;
            _buffBoard.Left = Settings.BuffBoardLeft ?? Math.Min(area.Right - _buffBoard.Width, _overlay.Left + _overlay.Width + 6);   // by default next to the main window, on its right
            _buffBoard.Top = Settings.BuffBoardTop ?? Math.Max(area.Top, _overlay.Top);
            _buffBoard.Show();
            Native.SetClickThrough(_buffBoard, BoardThrough);
        }
        var now = DateTimeOffset.Now;
        var lines = _buffs.Snapshot(_targets.Aimed, now, BoardTarget, Settings.TargetBuffBoardNames).Select(x => (x.Name, x.Left, x.Total, false)).ToList();
        if (Settings.BuffBoardDebuffs) lines.AddRange(_debuffs.Snapshot(_targets.Aimed, now).Where(x => Settings.BuffBoardDebuffNames.Contains(x.Name)).Select(x => (x.Name, x.Left, x.Total, true)));
#if DEVBUILD
        // development: why a buff is missing on the board is read from this (who was aimed, was he an enemy, which buffs were known at the moment of the aim and 1.5 s later)
        if (_targets.Aimed != _loggedAim)
        {
            _loggedAim = _targets.Aimed;
            _loggedAimAt = now;
            _loggedAimDone = false;
            if (_loggedAim != 0) Log.Write($"buff board: aimed {_loggedAim} {(_targets.AimedPlayer is { } ap ? ap.Name : "?")} enemy={Session.Matcher.IsEnemy(_loggedAim)} buffs=[{string.Join(", ", lines.Select(x => $"{x.Name} {x.Left:0.0}s"))}]");
        }
        else if (!_loggedAimDone && _loggedAim != 0 && now - _loggedAimAt > TimeSpan.FromSeconds(1.5))
        {
            _loggedAimDone = true;
            Log.Write($"buff board: aimed {_loggedAim} after 1.5 s: buffs=[{string.Join(", ", lines.Select(x => $"{x.Name} {x.Left:0.0}s"))}]");
        }
#endif
        bool landed = Settings.BuffBoardOrder == 1;   // debuffs on top, buffs below; in each the shortest first, or the oldest first (it does not move while others come and go)
        lines = [.. lines.OrderBy(x => x.Item4 ? 0 : 1).ThenBy(x => landed ? x.Left - x.Total : x.Left).ThenBy(x => x.Name, StringComparer.Ordinal)];
        _buffBoard.TextSize = Settings.BuffBoardFontSize;
        _buffBoard.Display(lines);
    }

    public void SetTargetBuffVolume(int volume)
    {
        Settings.TargetBuffVolume = Math.Clamp(volume, 0, 100);
        SaveSettings();
    }

    /// <summary>A sound was chosen for an alert (<paramref name="alert"/>: boss, target, debuff, targetDebuff, targetBuff): kept, and played once at its volume.</summary>
    public void SetTone(string alert, int tone)
    {
        tone = tone >= AlertTone.CustomBase
            ? (Settings.CustomSounds.Any(x => x.Id == tone - AlertTone.CustomBase) ? tone : 0)
            : Math.Clamp(tone, 0, AlertTone.ToneNames.Length - 1);
        switch (alert)
        {
            case "boss": Settings.BossTone = tone; BossSound.PlayTone(tone, Settings.BossVolume); break;
            case "target": Settings.TargetTone = tone; BossSound.PlayTone(tone, Settings.TargetVolume); break;
            case "debuff": Settings.DebuffTone = tone; BossSound.PlayTone(tone, Settings.DebuffVolume); break;
            case "targetDebuff": Settings.TargetDebuffTone = tone; BossSound.PlayTone(tone, Settings.TargetDebuffVolume); break;
            case "targetBuff": Settings.TargetBuffTone = tone; BossSound.PlayTone(tone, Settings.TargetBuffVolume); break;
            case "selfBuff": Settings.SelfBuffTone = tone; BossSound.PlayTone(tone, Settings.SelfBuffVolume); break;
            case "killRepeat": Settings.KillRepeatTone = tone; BossSound.PlayTone(tone, Settings.KillRepeatVolume); break;
            default: return;
        }
        SaveSettings();
    }

    // ---- alert sounds the user adds (settings, 알림 > 내 알림음)

    public const int MaxCustomSounds = 10;
    private const long MaxSoundBytes = 1 << 20;

    private static string SoundsFolder => Path.Combine(Paths.Root, "sounds");

    /// <summary>Copies a WAV or MP3 file into the data folder and adds it to the sounds every alert can choose.</summary>
    /// <returns>null when added, otherwise why not.</returns>
    public string? AddCustomSound(string path)
    {
        try
        {
            string ext = Path.GetExtension(path).ToLowerInvariant();
            if (ext is not (".wav" or ".mp3")) return "WAV나 MP3 파일만 넣을 수 있습니다.";
            if (Settings.CustomSounds.Count >= MaxCustomSounds) return $"알림음은 {MaxCustomSounds}개까지 넣을 수 있습니다. 하나를 지우고 다시 넣어 주세요.";
            var info = new FileInfo(path);
            if (!info.Exists) return "파일을 찾을 수 없습니다.";
            if (info.Length > MaxSoundBytes) return "파일이 너무 큽니다 (1MB까지). 짧은 소리로 줄여서 넣어 주세요.";
            int id = Settings.CustomSounds.Count == 0 ? 1 : Settings.CustomSounds.Max(x => x.Id) + 1;
            Directory.CreateDirectory(SoundsFolder);
            string file = id + ext;
            File.Copy(path, Path.Combine(SoundsFolder, file), overwrite: true);
            Settings.CustomSounds.Add(new CustomSound { Id = id, Name = UniqueSoundName(Path.GetFileNameWithoutExtension(path), id), File = file });
            SaveSettings();
            return null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Log.Write("sound add: " + e.Message);
            return "파일을 복사하지 못했습니다: " + e.Message;
        }
    }

    /// <summary>The name for the list: not empty, cut when long, and not the same as another sound's (" (2)" ...).</summary>
    private string UniqueSoundName(string wanted, int forId)
    {
        string name = wanted.Trim();
        if (name.Length == 0) name = "내 알림음";
        if (name.Length > 30) name = name[..30];
        string candidate = name;
        for (int n = 2; Settings.CustomSounds.Any(x => x.Id != forId && x.Name == candidate); n++) candidate = $"{name} ({n})";
        return candidate;
    }

    /// <returns>The name as kept.</returns>
    public string RenameCustomSound(int id, string name)
    {
        var sound = Settings.CustomSounds.FirstOrDefault(x => x.Id == id);
        if (sound is null) return name;
        sound.Name = UniqueSoundName(name.Length == 0 ? sound.Name : name, id);
        SaveSettings();
        return sound.Name;
    }

    /// <summary>Removes a sound; the alerts that had it get their first sound back.</summary>
    public void RemoveCustomSound(int id)
    {
        var sound = Settings.CustomSounds.FirstOrDefault(x => x.Id == id);
        if (sound is null) return;
        Settings.CustomSounds.Remove(sound);
        try { File.Delete(Path.Combine(SoundsFolder, sound.File)); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Log.Write("sound remove: " + e.Message); }
        int tone = AlertTone.CustomBase + id;
        if (Settings.BossTone == tone) Settings.BossTone = 0;
        if (Settings.TargetTone == tone) Settings.TargetTone = 1;
        if (Settings.DebuffTone == tone) Settings.DebuffTone = 2;
        if (Settings.TargetDebuffTone == tone) Settings.TargetDebuffTone = 3;
        if (Settings.TargetBuffTone == tone) Settings.TargetBuffTone = 4;
        if (Settings.SelfBuffTone == tone) Settings.SelfBuffTone = 8;
        if (Settings.KillRepeatTone == tone) Settings.KillRepeatTone = 5;
        SaveSettings();
    }

    public void PlayCustomPreview(int id) => BossSound.PlayTone(AlertTone.CustomBase + id, 60);

    public void PlayTargetBuffPreview() => BossSound.PlayTone(Settings.TargetBuffTone, Settings.TargetBuffVolume);

    /// <summary>The debuffs (by name) that landed on me since the app started, for the list in the settings.</summary>
    public IEnumerable<string> DebuffsSeen => _debuffs.Seen.Keys;

    public void SetDebuffAlert(bool enabled, string[] names)
    {
        (Settings.DebuffAlert, Settings.DebuffNames) = (enabled, names);
        SaveSettings();
    }

    public void SetDebuffVolume(int volume)
    {
        Settings.DebuffVolume = Math.Clamp(volume, 0, 100);
        SaveSettings();
    }

    public void PlayDebuffPreview() => BossSound.PlayTone(Settings.DebuffTone, Settings.DebuffVolume);

    public void SetTargetDebuffAlert(bool enabled, string[] names)
    {
        (Settings.TargetDebuffAlert, Settings.TargetDebuffNames) = (enabled, names);
        SaveSettings();
    }

    public void SetTargetDebuffVolume(int volume)
    {
        Settings.TargetDebuffVolume = Math.Clamp(volume, 0, 100);
        SaveSettings();
    }

    public void PlayTargetDebuffPreview() => BossSound.PlayTone(Settings.TargetDebuffTone, Settings.TargetDebuffVolume);

    public void SetTargetAlert(bool enabled, int[] classes)
    {
        (Settings.TargetAlert, Settings.TargetClasses) = (enabled, classes);
        SaveSettings();
    }

    public void SetTargetVolume(int volume)
    {
        Settings.TargetVolume = Math.Clamp(volume, 0, 100);
        SaveSettings();
    }

    /// <summary>The short tone at the volume now set (a test, and the slider lets go of the knob).</summary>
    public void PlayTargetPreview() => BossSound.PlayTone(Settings.TargetTone, Settings.TargetVolume);

    /// <summary>A test alert (settings): banner and sound as they would be.</summary>
    public void TestBossAlert()
    {
        var alert = new BossAlert("감시자 카이라 (시험)", DateTimeOffset.Now.AddMinutes(5), 5);
        _overlay.ShowBossBanner(alert.Text);
        BossSound.PlayTone(Settings.BossTone, Settings.BossVolume);   // the test always rings, whatever the sound switch says
    }
    public void SetBossVolume(int volume)
    {
        Settings.BossVolume = Math.Clamp(volume, 0, 100);
        SaveSettings();
    }

    /// <summary>The chime at the volume now set (the settings slider lets go of the knob).</summary>
    public void PlayBossPreview() => BossSound.PlayTone(Settings.BossTone, Settings.BossVolume);


    public void SetBossSettings(bool kaira, bool agro, bool nahma, bool artifact, bool sigong, bool rift, bool sound, int[] minutes)
    {
        (Settings.BossKaira, Settings.BossAgro, Settings.BossNahma, Settings.ArtifactAlert, Settings.BossSigong, Settings.BossRift, Settings.BossSound) = (kaira, agro, nahma, artifact, sigong, rift, sound);
        Settings.BossMinutes = minutes;
        SaveSettings();
    }

    private DispatcherTimer? _saveTimer;

    /// <summary>
    /// Writes the settings 0.4 s after the last change: a slider being dragged changed them dozens of times a second, and each change wrote the file on the window thread
    /// (and the cooldown reduction read from the game can flip back and forth). On exit they are written at once.
    /// </summary>
    private void SaveSettings()
    {
        if (_disposed) { SaveSettingsNow(); return; }
        _saveTimer ??= new DispatcherTimer(TimeSpan.FromMilliseconds(400), DispatcherPriority.Background, (_, _) => SaveSettingsNow(), Dispatcher.CurrentDispatcher);
        _saveTimer.Stop();
        _saveTimer.Start();
    }

    private void SaveSettingsNow()
    {
        _saveTimer?.Stop();
        if (_overlay.IsLoaded) (Settings.OverlayLeft, Settings.OverlayTop) = (_overlay.Left, _overlay.Top);
        try
        {
            Settings.Save(Paths.Settings);
        }
        catch (IOException e)
        {
            Log.Write("settings save: " + e.Message);
        }
    }

    private void CreateTray()
    {
        var menu = new Forms.ContextMenuStrip();
        menu.Items.Add("설정 열기", null, (_, _) => ShowSettings());
        menu.Items.Add("내 기록", null, (_, _) => ShowRecords());
        menu.Items.Add("사용 설명서", null, (_, _) => ShowManual());
        menu.Items.Add("표시창 보이기/숨기기", null, (_, _) => ToggleOverlay());
        menu.Items.Add("마우스 통과 켜기/끄기", null, (_, _) => SetPassthrough(!_passthrough));
        var mainOnly = new Forms.ToolStripMenuItem("마우스 통과: 표시창만 (킬로그·전투 창은 클릭 가능)") { CheckOnClick = true, Checked = Settings.PassthroughMainOnly };
        mainOnly.Click += (_, _) => { Settings.PassthroughMainOnly = mainOnly.Checked; SettingsChanged(); };
        menu.Items.Add(mainOnly);
        menu.Items.Add("측정 시작/중지", null, (_, _) =>
        {
            if (Session.Measuring) StopMeasuring();
            else StartMeasuring();
        });
        menu.Items.Add(new Forms.ToolStripSeparator());
        _updateItem = new Forms.ToolStripMenuItem("업데이트 확인", null, async (_, _) =>
        {
            if (Updater.ReadyVersion is not null) RestartForUpdate();
            else await CheckForUpdate(manual: true);
        });
        menu.Items.Add(_updateItem);
        if (Uninstaller.UpdateExe() is not null) menu.Items.Add("프로그램 제거…", null, (_, _) => RemoveProgram());
        menu.Items.Add("종료", null, (_, _) => Exit());
        _tray = new Forms.NotifyIcon { Icon = TrayIcon.Create(), Text = "A2Rank", ContextMenuStrip = menu, Visible = true };
        _tray.MouseClick += (_, e) =>
        {
            if (e.Button == Forms.MouseButtons.Left) ShowSettings();
        };
    }

    private ChangelogWindow? _changelog;
    private static IReadOnlyList<ChangelogEntry>? _allChanges;

    /// <summary>The change history (docs/CHANGELOG.md, embedded in the exe), newest first.</summary>
    public static IReadOnlyList<ChangelogEntry> AllChanges => _allChanges ??= LoadChanges();

    private static IReadOnlyList<ChangelogEntry> LoadChanges()
    {
        using var stream = typeof(Controller).Assembly.GetManifestResourceStream("changelog");
        return stream is null ? [] : Changelog.Parse(new StreamReader(stream).ReadToEnd());
    }

    public void ShowChangelog(string title, string? subtitle, IReadOnlyList<ChangelogEntry> entries, bool activate)
    {
        _changelog?.Close();
        var window = _changelog = new ChangelogWindow(title, subtitle, entries, activate);
        window.Closed += (_, _) =>
        {
            if (_changelog == window) _changelog = null;
        };
        window.Show();
        if (activate) window.Activate();
    }

    public void ShowAllChanges() => ShowChangelog("변경 내역", $"현재 버전 {Updater.Version}", AllChanges, activate: true);

    /// <summary>What the downloaded (not yet applied) version changes, from the notes in the signed update list.</summary>
    public void ShowNewVersionNotes()
    {
        if (Updater.ReadyVersion is not { } version || string.IsNullOrWhiteSpace(Updater.ReadyNotes)) return;
        ShowChangelog($"새 버전 {version}의 변경 내용", $"현재 {Updater.Version} → {version}. 다시 시작하면 적용됩니다.",
            Changelog.Parse($"## {version}\n{Updater.ReadyNotes}"), activate: true);
    }

    /// <summary>After an update (the version differs from the one last seen): a window with what changed. Not on a fresh install.</summary>
    private async Task ShowWhatsNew()
    {
        if (!Updater.Installed) return;
        await Task.Delay(TimeSpan.FromSeconds(4));   // let start-up finish first
        if (_disposed) return;
        var current = Updater.Version;
        var last = Settings.LastSeenVersion;
        if (last == current) return;
        Settings.LastSeenVersion = current;
        SaveSettings();
        if (last is null && _firstRun) return;       // installed just now: nothing to compare with
        var entries = Changelog.Since(AllChanges, last, current);
        if (entries.Count == 0) return;
        ShowChangelog($"{current}(으)로 업데이트되었습니다", last is null ? null : $"{last} 이후 바뀐 점", entries, activate: false);
    }

    /// <summary>--update-now: check, download and restart into the new version right away (also used to test updating).</summary>
    public async Task UpdateNow()
    {
        await CheckForUpdate(manual: true);
        if (Updater.ReadyVersion is not null) RestartForUpdate();
    }

    /// <summary>The first check shortly after start, so it does not compete with start-up work.</summary>
    private async Task FirstUpdateCheck()
    {
        await Task.Delay(TimeSpan.FromSeconds(15));
        if (Settings.AutoUpdate) await CheckForUpdate(manual: false);
    }

    /// <summary>The scheduled check (every 6 hours) and the tray menu's check; the result is shown as a tray notification.</summary>
    private async Task CheckForUpdate(bool manual)
    {
        var message = await CheckUpdateAsync(manual);
        if (message is not null) _tray?.ShowBalloonTip(5000, "A2Rank", message, Forms.ToolTipIcon.Info);
    }

    /// <summary>Looks for and downloads a new version; returns what to tell the user (null: nothing to say).</summary>
    public async Task<string?> CheckUpdateAsync(bool manual = true)
    {
        var message = await Updater.CheckAsync(manual);
        if (Updater.ReadyVersion is { } version && _updateItem is not null) _updateItem.Text = $"새 버전 {version} 적용하고 다시 시작";
        return message;
    }

    public void RestartForUpdate()
    {
        _leaving = true;
        Dispose();
        Updater.ApplyAndRestart();
    }

    private void RemoveProgram()
    {
        var answer = MessageBox.Show(
            "A2Rank를 제거합니다.\n\n" +
            "[예]  프로그램과 함께 기록·설정·녹화 데이터도 모두 삭제\n" +
            "[아니요]  프로그램만 제거 (데이터는 남김, 나중에 다시 설치하면 이어서 사용)\n" +
            "[취소]  제거하지 않음\n\n" +
            $"데이터 폴더: {Paths.Root}",
            "A2Rank 제거", MessageBoxButton.YesNoCancel, MessageBoxImage.Warning, MessageBoxResult.No);
        if (answer == MessageBoxResult.Cancel) return;
        _leaving = true;
        Dispose();
        if (!Uninstaller.Start(deleteData: answer == MessageBoxResult.Yes)) _leaving = false;
        Application.Current.Shutdown();
    }

    private void RegisterHotkeys()
    {
        UnregisterHotkeys();
        if (!Settings.Hotkeys)
        {
            HotkeyNote = "꺼져 있음";
            return;
        }
        var failed = new List<string>();
        foreach (var action in HotkeyActions.All)
        {
            if (!Gesture.TryParse(Settings.Binding(action), out var g)) continue;
            int id = HotkeyBase + (int)action;
            if (Native.RegisterHotKey(0, id, (uint)g.Modifiers | Native.MOD_NOREPEAT, g.VirtualKey)) _hotkeys.Add(id);
            else failed.Add(g.ToString());
        }
        if (_hotkeys.Count > 0) ComponentDispatcher.ThreadFilterMessage += OnThreadMessage;
        HotkeyNote = failed.Count > 0 ? $"다른 프로그램이 이미 쓰는 단축키라 등록하지 못했습니다: {string.Join(", ", failed)}" : "";
    }

    /// <summary>While a shortcut is being typed in the settings, the current ones must not fire.</summary>
    public void SuspendHotkeys() => UnregisterHotkeys();

    public void ResumeHotkeys() => RegisterHotkeys();

    /// <returns>Why it was not accepted, or null.</returns>
    public string? SetHotkey(HotkeyAction action, string gesture)
    {
        if (gesture.Length > 0)
        {
            var other = HotkeyActions.All.FirstOrDefault(a => a != action && Settings.Binding(a) == gesture, action);
            if (other != action) return $"{gesture}는 이미 '{HotkeyActions.Label(other)}'에 쓰고 있습니다.";
        }
        Settings.HotkeyBindings[action.ToString()] = gesture;
        SaveSettings();
        RegisterHotkeys();
        return null;
    }

    private void UnregisterHotkeys()
    {
        foreach (int id in _hotkeys) Native.UnregisterHotKey(0, id);
        _hotkeys.Clear();
        ComponentDispatcher.ThreadFilterMessage -= OnThreadMessage;
    }

    private void OnThreadMessage(ref MSG msg, ref bool handled)
    {
        if (msg.message != Native.WM_HOTKEY) return;
        if (!_hotkeys.Contains((int)msg.wParam)) return;
        handled = true;
        RunHotkey((HotkeyAction)((int)msg.wParam - HotkeyBase));
    }

    private void RunHotkey(HotkeyAction action)
    {
        switch (action)
        {
            case HotkeyAction.Overlay:
                ToggleOverlay();
                break;
            case HotkeyAction.Passthrough:
                SetPassthrough(!_passthrough);
                break;
            case HotkeyAction.KillList:
                ToggleKillList();
                break;
            case HotkeyAction.Live:
                ToggleLive();
                break;
            case HotkeyAction.AimedInfo:
                ToggleAimedInfo();
                break;
            case HotkeyAction.Compact:
                SetOverlayCompact(!Settings.OverlayCompact);
                break;
        }
    }
}
