using System.IO;
using System.Text.Json;
using Aion2Meter.Core;

namespace Aion2Meter.App;

/// <summary>User choices, saved as JSON next to the database.</summary>
public sealed class AppSettings
{
    public ResetMode ResetMode { get; set; } = ResetMode.RankingReset;
    public int PinThreshold { get; set; } = 3;
    public bool AutoStart { get; set; } = true;
    /// <summary>Start with Windows (a value under HKCU...Run for this user; off by default).</summary>
    public bool RunAtLogin { get; set; }
    /// <summary>Field boss alerts (10 and 5 minutes before): master switch, each boss, sound; and the next 정령왕 아그로 spawn we know (epoch ms).</summary>
    /// <summary>Not used any more (there is no master switch: an alert is on when its content is ticked); read once to carry an old "off" over to the contents (<see cref="ContentsMigrated"/>).</summary>
    public bool BossAlerts { get; set; } = true;
    public bool ContentsMigrated { get; set; }
    public bool BossKaira { get; set; } = true;
    public bool BossAgro { get; set; } = true;
    public bool BossSound { get; set; } = true;
    /// <summary>A short tone when I aim at a player of one of these classes (codes 11..19, see <see cref="PlayerClass"/>); the class is known from the moment they came into view. Off by default.</summary>
    public bool TargetAlert { get; set; }
    public int[] TargetClasses { get; set; } = [];
    public int TargetVolume { get; set; } = 60;
    /// <summary>The sound of each alert (an index of <see cref="AlertTone.ToneNames"/>; the defaults are the sounds the alerts had before the choice).</summary>
    public int BossTone { get; set; } = 0;
    public int TargetTone { get; set; } = 1;
    public int DebuffTone { get; set; } = 2;
    public int TargetDebuffTone { get; set; } = 3;
    public int TargetBuffTone { get; set; } = 4;
    public int SelfBuffTone { get; set; } = 8;
    /// <summary>A short tone when I aim at a player I killed at least <see cref="PinThreshold"/> times this hour (the ones pinned in the kill list).</summary>
    public bool KillRepeatAlert { get; set; }
    /// <summary>The names of the players pinned in the kill list who are in my view, in orange in the middle of the screen.</summary>
    public bool NearbyVictimBoard { get; set; }
    public double NearbyVictimFontSize { get; set; } = 26;

    /// <summary>How many of them are shown at most (the most recently seen first).</summary>
    public int NearbyVictimMax { get; set; } = 5;
    /// <summary>Where the names are, in percent of the screen: the middle of the names across (0 = left edge, 100 = right edge) and their top down.</summary>
    public double NearbyVictimX { get; set; } = 50;
    public double NearbyVictimY { get; set; } = 30;
    public int KillRepeatTone { get; set; } = 5;
    public int KillRepeatVolume { get; set; } = 60;
    /// <summary>Debuff alert: a short tone when a debuff of one of the chosen names (skill names) lands on me.</summary>
    public bool DebuffAlert { get; set; }
    public string[] DebuffNames { get; set; } = [];
    public int DebuffVolume { get; set; } = 60;
    /// <summary>The debuff alert of the one I aim at, apart from the one for me (its own names, volume and tone): a chosen debuff lands on it (mine, a friend's on an enemy; an enemy's on a friend I aim at).</summary>
    public bool TargetDebuffAlert { get; set; }
    public string[] TargetDebuffNames { get; set; } = [];
    public int TargetDebuffVolume { get; set; } = 60;
    /// <summary>Buff alert: a short tone when one of the chosen buffs (<see cref="BuffWatcher.Names"/>) lands on the enemy I aim at.</summary>
    public bool TargetBuffAlert { get; set; }
    public string[] TargetBuffNames { get; set; } = ["구원", "근성", "결계의 주문"];
    public int TargetBuffVolume { get; set; } = 60;
    /// <summary>ver2 of the aimed-target buff alert: a small window with the buffs of the aimed enemy and the time each has left.</summary>
    public bool TargetBuffBoard { get; set; }
    /// <summary>With "main window only" click-through on, the buff list window lets the mouse through all the same.</summary>
    public bool BuffBoardAlwaysThrough { get; set; }
    /// <summary>In the 고독의 투기장 the opponent's character info (official search) opens by itself when the opponent shows up.</summary>
    public bool ArenaAutoInfo { get; set; }
    /// <summary>The main window shows only the rank point meter (this period's points and its time), nothing else.</summary>
    public bool OverlayCompact { get; set; }
    /// <summary>The color theme of the windows (a name of <see cref="Theme.All"/>).</summary>
    /// <summary>The picture behind the main window: the name of the file in the data folder (a copy made by the settings), none when empty.</summary>
    public string? BackgroundImage { get; set; }
    /// <summary>How strongly the panel color covers the picture (0 to 0.95), so the writing stays readable.</summary>
    public double BackgroundImageDim { get; set; } = 0.7;
    /// <summary>Which part of the picture is shown: 0 to 1 across and down (0.5 is the middle), and the zoom (1 to 3).</summary>
    public double BackgroundX { get; set; } = 0.5;
    public double BackgroundY { get; set; } = 0.5;
    public double BackgroundZoom { get; set; } = 1;
    public string Theme { get; set; } = Aion2Meter.App.Theme.Default;
    /// <summary>The aimed-target window shows the debuffs on the aimed one too.</summary>
    public bool BuffBoardDebuffs { get; set; }
    /// <summary>The order of the lines of the window (debuffs above buffs either way): 0 = the shortest time left first, 1 = the order they landed (the oldest first).</summary>
    public int BuffBoardOrder { get; set; }
    /// <summary>The size of the names in the window (the window is as wide as the text needs: 11.5 is the usual).</summary>
    public double BuffBoardFontSize { get; set; } = 11.5;
    /// <summary>Which of the debuffs known by name (<see cref="DebuffWatcher.Catalog"/>) the window shows; only the chosen ones are shown.</summary>
    public string[] BuffBoardDebuffNames { get; set; } = [];
    /// <summary>The buffs the list window shows (its own choice, apart from the sound alert's).</summary>
    public string[] TargetBuffBoardNames { get; set; } = [.. BuffWatcher.Names];
    public double? BuffBoardLeft { get; set; }
    public double? BuffBoardTop { get; set; }
    /// <summary>A small window with the party marks (징표) on the field: the number and who carries it.</summary>
    public bool ShowMarkBoard { get; set; }
    public double MarkBoardFontSize { get; set; } = 11.5;
    /// <summary>With "main window only" click-through on, the mark list window lets the mouse through all the same.</summary>
    public bool MarkBoardAlwaysThrough { get; set; }
    public double? MarkBoardLeft { get; set; }
    public double? MarkBoardTop { get; set; }
    /// <summary>A small window with the cooldowns of my own skills (the base time of each, shortened by <see cref="CooldownReduction"/>).</summary>
    public bool ShowCooldownBoard { get; set; }
    public double CooldownBoardFontSize { get; set; } = 11.5;
    /// <summary>A second window with the cooldowns of the player I aim at (seen casts, counted with a fixed 25% reduction: nothing is asked of the official page).</summary>
    public bool ShowAimedCooldownBoard { get; set; }
    /// <summary>The groups of the skills the user does not want on the window of the aimed player (its own list: the party window has another).</summary>
    public List<uint> AimedHiddenSkills { get; set; } = [];
    public bool CooldownBoardAlwaysThrough { get; set; }
    public double? CooldownBoardLeft { get; set; }
    public double? CooldownBoardTop { get; set; }
    /// <summary>My 재시전 시간 감소 in percent (typed by the user: the game does not send it).</summary>
    /// <summary>The groups of the skills the user does not want on the cooldown window (a new skill shows by default).</summary>
    public List<uint> CooldownHiddenSkills { get; set; } = [];
    /// <summary>Share my casts with the members of my party who use the app, and show theirs (docs/PARTY_COOLDOWN.md). Off until the user agrees.</summary>
    public bool ShareCooldowns { get; set; }
    /// <summary>What the relay server gave when the developer code was right (never the code itself): the party cooldown feature is hidden and off without it.</summary>
    public string DevToken { get; set; } = "";
    /// <summary>The user switched the developer mode off (the token stays, so it can be switched on again without the code).</summary>
    public bool DevDisabled { get; set; }
    /// <summary>In developer mode: the packet recordings (cut every 10 minutes) go to the developer server.</summary>
    public bool UploadPackets { get; set; } = true;
    public double CooldownReduction { get; set; }
    /// <summary>A short tone (and a note on the main window) when someone with a party mark on him comes into my view.</summary>
    public bool MarkAlert { get; set; }
    public int MarkAlertVolume { get; set; } = 60;
    public int MarkAlertTone { get; set; } = 8;
    /// <summary>Buff alert on me: a tone when one of the chosen buffs (구원, 결계의 주문) of another player lands on me.</summary>
    public bool SelfBuffAlert { get; set; }
    public string[] SelfBuffNames { get; set; } = ["구원", "결계의 주문"];
    public int SelfBuffVolume { get; set; } = 60;
    /// <summary>The blocks of the "부가기능" tab that are open (by their titles); the others are folded.</summary>
    public string[] OpenCards { get; set; } = [];
    /// <summary>Volume of the alert sound, 0..100 (the app's own, not the system's).</summary>
    public int BossVolume { get; set; } = 70;
    /// <summary>Minutes before a spawn to alert at (any of 10, 5, 1).</summary>
    public int[] BossMinutes { get; set; } = [10, 5];
    /// <summary>The nearest of 카이라, 아그로, 나흐마 and 아티쟁 shown in the main window (off by default); the 아티쟁 alert (the minutes and the sound are those of the boss alerts).</summary>
    /// <summary>Consent: ask the A2Rank server for the default times of the week (아티쟁, 나흐마 per game server, from the update note). Nothing about the user is sent; off by default, the times then come from the game's packets only.</summary>
    public bool ScheduleConsent { get; set; }
    public bool ShowNextEvent { get; set; }
    /// <summary>The Abyss points gained (this period, the one before, today) in the main window (off by default).</summary>
    public bool ShowAbyss { get; set; }
    /// <summary>"내 기록": the Abyss points gained in a period (a "랭포 기준 / 어포 기준" button); off by default.</summary>
    public bool AbyssInRecords { get; set; }
    /// <summary>The kill list and its detail window show the Abyss points of every kill instead of the rank points (my own deaths keep theirs).</summary>
    public bool KillListByAbyss { get; set; }
    public bool ArtifactAlert { get; set; }
    /// <summary>수호신장 나흐마 joins the field boss alerts (same minutes, sound and volume; its time comes from the game's boss list).</summary>
    public bool BossNahma { get; set; } = true;
    /// <summary>More contents for the same alerts (same minutes, sound and volume), off until ticked: 시공 (every 3 hours, 02 to 23) and 균열 지대 (Tuesday and Thursday 22:00).</summary>
    public bool BossSigong { get; set; }
    public bool BossRift { get; set; }
    /// <summary>Look for a new version at start and every 6 hours and download it in the background.</summary>
    public bool AutoUpdate { get; set; } = true;
    /// <summary>The version whose changes were last shown; a different running version means the app was just updated.</summary>
    public string? LastSeenVersion { get; set; }
    public bool ShowKillList { get; set; } = true;
    /// <summary>The overlay, the kill list, the live fight window and the detail windows stay above all other windows (off: they are ordinary windows that other windows, also the game, can cover).</summary>
    public bool AlwaysOnTop { get; set; } = true;
    /// <summary>A window that is dragged close to a screen edge sticks to it.</summary>
    public bool SnapToEdges { get; set; }
    /// <summary>The meter windows show only while the game window (or one of the app's own) is the one in front; they hide while another program is.</summary>
    public bool OnlyWithGame { get; set; }

    /// <summary>No alert sounds while the meter windows are hidden (hotkey, or "only with the game" and another program in front).</summary>
    public bool MuteWhenInactive { get; set; }

    /// <summary>No packet watching while the meter windows are hidden (less load); what the game sends meanwhile is not counted.</summary>
    public bool PauseWhenHidden { get; set; }

    /// <summary>All meter windows hide while a game menu is open (inventory, ESC menu, map ...), told by the close button the game draws in the top right corner (<see cref="Aion2Meter.Core.CloseButtonMatch"/>).</summary>
    public bool HideOnGameMenu { get; set; }
    /// <summary>Light mode (the default; off = "성능 모드" in the settings): the app yields to the game (lower priority), redraws its windows less often, lists at most 5 in the live fight window (packet recording is its own setting). Off: as it was.</summary>
    public bool LightMode { get; set; } = true;
    /// <summary>The main window also shows how many points are left to a goal rank, in ALL and/or in my class (each on its own; both off: the main window is as it was).</summary>
    public bool ShowAllGoal { get; set; }
    public int GoalAllRank { get; set; } = 100;
    public bool ShowClassGoal { get; set; }
    public int GoalClassRank { get; set; } = 10;
    /// <summary>The alert sounds the user added (copied into the data folder, \sounds): they follow the built-in ones in the choice of every alert, tone number = <see cref="AlertTone.CustomBase"/> + <see cref="CustomSound.Id"/>.</summary>
    public List<CustomSound> CustomSounds { get; set; } = [];
    /// <summary>Where the character info window was last (it opens there again; null: not yet).</summary>
    public double? CharInfoLeft { get; set; }
    public double? CharInfoTop { get; set; }
    public double? CharInfoWidth { get; set; }
    public double? CharInfoHeight { get; set; }
    /// <summary>Where "내 기록" was left (null = centred, default size).</summary>
    public double? RecordsLeft { get; set; }
    public double? RecordsTop { get; set; }
    public double? RecordsWidth { get; set; }
    public double? RecordsHeight { get; set; }
    /// <summary>The click-through mode of the windows (마우스 통과) stays as it was when the app is started again.</summary>
    public bool Passthrough { get; set; }
    /// <summary>The click-through mode applies to the main window only: the kill list and the live fight window stay clickable (and scrollable).</summary>
    public bool PassthroughMainOnly { get; set; }
    public bool Hotkeys { get; set; } = true;
    /// <summary>Shortcut per action name ("Ctrl+Alt+P"); "" turns one off. Missing actions use their default.</summary>
    public Dictionary<string, string> HotkeyBindings { get; set; } = [];

    public string Binding(HotkeyAction a) =>
        HotkeyBindings.TryGetValue(a.ToString(), out var g) ? g : HotkeyActions.Default(a);
    public bool RecordPackets { get; set; }
    /// <summary>The version of the first-start notice (<see cref="NoticeWindow.Version"/>) the user ticked; 0 = not yet.</summary>
    public int NoticeAccepted { get; set; }
    /// <summary>How long the other players' names (kills, copies of the period records) stay on this PC: 7, 30 or 0 = for good (default).</summary>
    public int NameKeepDays { get; set; }
    /// <summary>Consent: send each finished hour of the ranking clock ("구간 기록") to the collection server. Off by default.</summary>
    public bool UploadWindows { get; set; }
    /// <summary>Random id of this installation, made when the consent is given; sent with the windows so the server can drop them on request.</summary>
    public string? InstallId { get; set; }
    /// <summary>Folder for the raw packet recordings (.pcap); null = the default inside the app data folder.</summary>
    public string? RecordingFolder { get; set; }
#if DEVBUILD
    /// <summary>Development builds only (compiled in with DEVBUILD): record every packet, not only the fights.</summary>
    public bool RecordAll { get; set; }
#endif
    /// <summary>Folder for per-period record files; null = records are not written (default).</summary>
    public string? RecordFolder { get; set; }
    public double? OverlayLeft { get; set; }
    public double? OverlayTop { get; set; }
    /// <summary>The kill list follows the overlay; false once the user moved it on its own.</summary>
    /// <summary>Background opacity of the overlay and the kill list, 0.2-1: normally / while clicks pass through.</summary>
    /// <summary>The size of the meter windows (0.7 to 2) and of their letters on top of it (0.7 to 2); 1 = as designed.</summary>
    public double UiScale { get; set; } = 1;
    public double FontScale { get; set; } = 1;
    public double PanelOpacity { get; set; } = 0.97;
    public double PassthroughOpacity { get; set; } = 0.7;
    /// <summary>The kill list's own background opacity (normally / while clicks pass through); null = same as the overlay's.</summary>
    public double? KillListOpacity { get; set; }
    public double? KillListPassthroughOpacity { get; set; }
    /// <summary>The live fight window's own background opacity (normally / while clicks pass through); null = the kill list's (it used the same one before).</summary>
    public double? LiveOpacity { get; set; }
    public double? LivePassthroughOpacity { get; set; }
    public bool KillListDocked { get; set; } = true;
    public double? KillListLeft { get; set; }
    public double? KillListTop { get; set; }
    public double KillListWidth { get; set; } = 440;
    public double KillListHeight { get; set; } = 260;
    /// <summary>The live fight window (실시간 전투): shown, order (0 total, 1 dealt, 2 received), lines listed, place and size.</summary>
    public bool ShowLive { get; set; }
    public int LiveSort { get; set; }
    public int LiveRows { get; set; } = 5;
    /// <summary>How long an opponent stays on the live fight window after the last hit between us (seconds, 5 to 300).</summary>
    public int LiveHoldSeconds { get; set; } = 30;
    /// <summary>What the live fight window shows (all on by default): the totals tiles, server and class, my damage, the damage I took, the bars, and the hit rates.</summary>
    public bool LiveTotals { get; set; } = true;
    public bool LiveWho { get; set; } = true;
    public bool LiveDealt { get; set; } = true;
    public bool LiveReceived { get; set; } = true;
    public bool LiveBars { get; set; } = true;
    public bool LiveCrit { get; set; } = true;
    public bool LiveBack { get; set; } = true;
    public bool LiveSmash { get; set; } = true;
    public bool LiveBlock { get; set; } = true;
    public bool LiveDodge { get; set; } = true;
    public bool LiveFront { get; set; }
    public bool LivePerfect { get; set; }
    public bool LiveMulti { get; set; }
    public bool LivePerfectBlock { get; set; }
    public bool LiveImmune { get; set; }
    public bool LiveRegen { get; set; }
    /// <summary>The Live* rates above are the ones of the line of what I did; the line of what I took has its own (<see cref="LiveReceivedRates"/>) unless <see cref="LiveRatesSame"/>.</summary>
    public bool LiveRatesSame { get; set; } = true;
    public List<string> LiveReceivedRates { get; set; } = ["Crit", "Back", "Smash", "Block", "Dodge"];
    [System.Text.Json.Serialization.JsonIgnore]
    public RateOptions LiveDealtRates => new(LiveCrit, LiveBack, LiveSmash, LiveBlock, LiveDodge, LiveFront, LivePerfect, LiveMulti, LivePerfectBlock, LiveImmune, LiveRegen);
    [System.Text.Json.Serialization.JsonIgnore]
    public LiveOptions LiveView => new(LiveTotals, LiveWho, LiveDealt, LiveReceived, LiveBars, LiveDealtRates, LiveRatesSame ? LiveDealtRates : RateOptions.Of(LiveReceivedRates));
    public double? LiveLeft { get; set; }
    public double? LiveTop { get; set; }
    public double LiveWidth { get; set; } = 330;
    public double LiveHeight { get; set; } = 380;

    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    public static AppSettings Load(string path)
    {
        try
        {
            if (File.Exists(path)) return JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(path)) ?? new();
        }
        catch (Exception e) when (e is IOException or JsonException)
        {
            Log.Write("settings: " + e.Message);
        }
        return new();
    }

    public void Save(string path)
    {
        var tmp = path + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(this, Json));
        File.Move(tmp, path, overwrite: true);
    }
}

/// <summary>An alert sound the user added: its number (it never changes), the name shown in the lists and the file name in the data folder's sounds folder.</summary>
public sealed class CustomSound
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
    public string File { get; set; } = "";
}

/// <summary>
/// Where the app keeps its files: %LocalAppData%\A2RankData. Not %LocalAppData%\A2Rank, which is the
/// installer's folder: installing over it fails when it exists, and uninstalling deletes everything in it.
/// The program was called Aion2Meter before: its folder %LocalAppData%\Aion2MeterData is left alone, and its settings and database are copied
/// once into the new folder (<see cref="MigrateFromOldName"/>).
/// </summary>
public static class Paths
{
    public static readonly string Root = Environment.GetEnvironmentVariable("A2RANK_DATA") is { Length: > 0 } dev   // development: another data folder (screenshots from a replayed recording)
        ? dev : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "A2RankData");
    public static string Settings => Path.Combine(Root, "settings.json");
    public static string Database => Path.Combine(Root, "meter.db");
    public static string Recordings => Path.Combine(Root, "recordings");
    public static string LogFile => Path.Combine(Root, "app.log");
    /// <summary>Who I am on the game connection, written when the app closes and read once when it starts (<see cref="SessionHandoff"/>).</summary>
    public static string Handoff => Path.Combine(Root, "handoff.json");

    /// <summary>
    /// First start under the new name: copies the settings and the records of the old folder (the packet recordings stay there: they are 300 MB at most and
    /// can be made again). The old folder is not touched, so an old installation that is still there keeps working. Only when the new folder is empty.
    /// </summary>
    public static void MigrateFromOldName()
    {
        try
        {
            var old = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Aion2MeterData");
            if (!Directory.Exists(old) || File.Exists(Database) || File.Exists(Settings)) return;
            Directory.CreateDirectory(Root);
            bool records = File.Exists(Path.Combine(old, "meter.db")) && MeterStore.CopyDatabase(Path.Combine(old, "meter.db"), Database);
            if (File.Exists(Path.Combine(old, "settings.json"))) File.Copy(Path.Combine(old, "settings.json"), Settings);
            Log.Write($"migrated from {old}: settings and {(records ? "records copied" : "records NOT copied (the database could not be read)")}");
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or Microsoft.Data.Sqlite.SqliteException) { Log.Write("migration from the old folder failed: " + e.Message); }
    }
}

public static class Log
{
    public static void Write(string message)
    {
        try
        {
            Directory.CreateDirectory(Paths.Root);
            File.AppendAllText(Paths.LogFile, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} {message}{Environment.NewLine}");
        }
        catch (IOException) { }
    }
}

/// <summary>Window options that windows read when they are made (set from the settings by the controller).</summary>
public static class WindowPrefs
{
    public static bool AlwaysOnTop { get; set; } = true;
    public static bool SnapToEdges { get; set; }
    /// <summary>The setting "내 기록에 어비스 포인트 표시" (read where the detail is made).</summary>
    public static bool AbyssInRecords { get; set; }
    /// <summary>The setting "처치 명단 기준: 어포".</summary>
    public static bool KillsByAbyss { get; set; }
}
