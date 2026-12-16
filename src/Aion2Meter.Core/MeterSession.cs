using System.Globalization;
using System.Text.Json;
using Aion2Meter.Protocol;

namespace Aion2Meter.Core;

/// <summary>
/// Everything the meter knows, fed with capture events in arrival order and a periodic <see cref="Tick"/>.
/// Periods and kill lists belong to the character being played (BEHAVIOR.md §1.8).
/// Not thread-safe: the app calls it from one thread.
/// </summary>
public sealed class MeterSession
{
    private const string RankingOffsetKey = "ranking_offset", CharacterKeyName = "character", TotalKeyPrefix = "total:", RankKeyPrefix = "rank:";
    /// <summary>Ranking deadlines this close to the saved one are jitter, not a new reset time.</summary>
    private const int OffsetJitterSeconds = 2;

    private readonly MeterStore _store;
    private readonly int _pinThreshold;

    public MeterSession(MeterStore store, ResetMode mode, int pinThreshold, DateTimeOffset now)
    {
        _store = store;
        _pinThreshold = pinThreshold;
        Mode = mode;
        // Until the game says who I am, assume the character played last.
        Character = CharacterKey.Parse(store.Get(CharacterKeyName));
        RankingOffset = LoadOffset();
        if (Character is not null) Matcher.SetSelf(Character.Name, Servers.RaceOf(Character.Server), Character.Server);
        (Buckets, Kills) = Load(now);
        Rank = LoadRank();
        _windows = new BucketBook(RankingOffset ?? 0, [], now);
        AbyssBuckets = LoadAbyss(now);
    }

    // ---- Window records ("구간 기록"): whole hours of the game's ranking clock, whatever the display mode is. ----

    /// <summary>The map's boss list was sent (01 91): the slots with their next spawn (epoch ms) and when we saw it.</summary>

    /// <summary>A hour that was measured from reset to reset is told here (once). Names of other players are not part of it.</summary>
    public event Action<WindowRecord>? WindowClosed;

    /// <summary>Records of the previous period are made this long after it ended, so the last kills and unmatched gains are in.</summary>
    private static readonly TimeSpan WindowSettle = TimeSpan.FromSeconds(10);
    private BucketBook _windows;
    /// <summary>My total before the first and after the last change of a period, and when they happened.</summary>
    private sealed record PeriodSpan(ulong StartTotal, ulong EndTotal, DateTimeOffset First, DateTimeOffset Last);
    private readonly Dictionary<Bucket, PeriodSpan> _windowTotals = [];
    private int _windowsDone;

    public KillMatcher Matcher { get; } = new();
    public PointTracker Points { get; } = new();
    /// <summary>How many Abyss points I hold (1B 56 and 11 56): only what was gained is counted (the points only go down when something is bought), and only when rank points came with it.</summary>
    public PointTracker Abyss { get; } = new();
    public PartyTracker Party { get; } = new();

    /// <summary>The key a record is kept under: my party's size (1 = alone).</summary>
    private int RecordSize() => Math.Max(1, Party.Size);

    public BucketBook Buckets { get; private set; }
    /// <summary>The Abyss points gained, in the same periods as <see cref="Buckets"/> (saved like them).</summary>
    public BucketBook AbyssBuckets { get; private set; }
    public HourlyKillList Kills { get; private set; }
    /// <summary>The character being measured; null before any was ever seen.</summary>
    public CharacterKey? Character { get; private set; }
    /// <summary>The game confirmed <see cref="Character"/> since the app started (otherwise it is the last one played).</summary>
    public bool CharacterConfirmed { get; private set; }
    public ResetMode Mode { get; private set; }
    /// <summary>Seconds after the hour of the game's ranking reset, once a ranking message was seen.</summary>
    public int? RankingOffset { get; private set; }
    public DateTimeOffset? RankingDeadline { get; private set; }
    public DateTimeOffset? LastMessage { get; private set; }
    public bool Measuring => Points.Measuring;

    /// <summary>Something shown on screen may have changed.</summary>
    public event Action? Changed;

    private string CharacterId => Character?.Id ?? "";
    private static string OffsetKeyOf(int server) => RankingOffsetKey + ":" + server;

    /// <summary>The reset second of the hour learned on the server of the character being played; else the last one learned anywhere (the servers reset a few seconds apart: 12:56, 13:04, 13:05).</summary>
    private int? LoadOffset()
    {
        foreach (var key in Character is { Server: not 0 } c ? new[] { OffsetKeyOf(c.Server), RankingOffsetKey } : [RankingOffsetKey])
            if (int.TryParse(_store.Get(key), NumberStyles.Integer, CultureInfo.InvariantCulture, out int saved)) return saved;
        return null;
    }

    private int CurrentOffset => Mode == ResetMode.RankingReset ? RankingOffset ?? 0 : 0;

    public void Start(DateTimeOffset now)
    {
        Points.Start(RememberedTotal(Character));
        Abyss.Start();
        Buckets.Resume(now);
        AbyssBuckets.Resume(now);
        _windows.Resume(now);
        Changed?.Invoke();
    }

    public void Stop(DateTimeOffset now)
    {
        SaveGains(_pairer.Flush());
        FlushHeld(now, force: true);
        Points.Stop();
        Abyss.Stop();
        Buckets.Pause(now);
        AbyssBuckets.Pause(now);
        _windows.Pause(now);
        _windows.CloseCurrent(now);   // what was counted so far is a record of its own; measuring on opens another one
        FlushWindows(now, force: true);
        Changed?.Invoke();
    }

    /// <summary>The app is closing: the period in progress is made a record too (it would be lost otherwise).</summary>
    public void Shutdown(DateTimeOffset now)
    {
        SaveGains(_pairer.Flush());
        FlushHeld(now, force: true);
        _windows.Pause(now);
        _windows.CloseCurrent(now);
        FlushWindows(now, force: true);
    }

    public void SetMode(ResetMode mode, DateTimeOffset now)
    {
        Mode = mode;
        Buckets.SetOffset(CurrentOffset, now);
        AbyssBuckets.SetOffset(CurrentOffset, now);
        Changed?.Invoke();
    }

    public Totals Today(DateTimeOffset now) => Buckets.DayTotal(Kst.Day(now));

    public void Handle(CaptureEvent e)
    {
        Points.Seen(e.Token, e.Time);
        Abyss.Seen(e.Token, e.Time);
        switch (e)
        {
            case MessageEvent { Message: var message }:
                LastMessage = e.Time;
                TakeHandoff(e.Token, e.Time);
                if (message is EnterWorldMessage) _selfFlow = e.Token.Flow;
                Handle(message, e.Token, e.Time);
                if (_selfFlow is null && Matcher.SelfEntity is not null) _selfFlow = e.Token.Flow;
                break;
            case GapEvent:
                Points.Lost(e.Token.Flow);
                Abyss.Lost(e.Token.Flow);
                break;
            case ClosedEvent:
                // (right after a hand-off the points have no connection yet: then the connection I was taken over on is the one that counts)
                bool mine = Points.ActiveFlow == e.Token.Flow || (Points.ActiveFlow is null && _selfFlow == e.Token.Flow);
                if (_selfFlow == e.Token.Flow) _selfFlow = null;   // a hand-off is only for a connection still open
                if (mine)
                {
                    Matcher.Expire(e.Time);
                    Drain();
                    Matcher.ClearConnection(); // entity numbers belong to the closed connection
                    Party.Clear();
                }
                Points.Lost(e.Token.Flow);
                Abyss.Lost(e.Token.Flow);
                break;
        }
        SaveGains(_pairer.Expire(e.Time));
        FlushHeld(e.Time);
    }

    public void Tick(DateTimeOffset now)
    {
        SaveGains(_pairer.Expire(now));
        FlushHeld(now);
        Buckets.Roll(now);
        AbyssBuckets.Roll(now);
        _windows.Roll(now);
        FlushWindows(now);
        bool newHour = Kills.Roll(now);
        Matcher.Expire(now);
        bool party = Party.Expire(now);
        if (Drain() || newHour || party) Changed?.Invoke();
    }

    private void Handle(GameMessage message, StreamToken token, DateTimeOffset time)
    {
        if (message is SpawnMessage { Template: not 0 } spawned) Matcher.Damage.NoteSpawn(spawned.Entity, spawned.Template);
        if (message is SpawnMessage spawn) Matcher.NoteSpawn(spawn);
        switch (message)
        {
            case EnterWorldMessage m:
                Matcher.EnterWorld(m.Entity, m.Name, Servers.RaceOf(m.Server), m.Server);
                Drain();
                SwitchCharacter(new CharacterKey(m.Server, m.Name), time);
                // The enter message tells the current total: the first change after logging in is then counted, not only a baseline.
                if (m.Points is ulong total) OnPoint(token, total, time, exact: true);
                break;
            case IdentityMessage m:
                // a member of my party known only by id (the party was there before the meter started) gets its name from its identity message
                if (m.CharacterId != 0 && Party.Name(m.CharacterId, m.Name)) Changed?.Invoke();
                foreach (var k in Matcher.OnIdentity(m)) Record(k);
                Changed?.Invoke();
                break;
            case DeathMessage m:
                Matcher.OnDeath(m, time);
                break;
            case SpawnMessage m when !Entities.IsPlayer(m.Entity) && ((m.Owner.Length > 0 && m.Owner == Matcher.SelfName) || (m.OwnerEntity != 0 && m.OwnerEntity == Matcher.SelfEntity)):
                Matcher.Damage.AddSummon(m.Entity);
                break;
            case DodgeMessage m:
                Matcher.Damage.Add(m, Matcher.SelfEntity, time);
                break;
            case PeriodicMessage m:
                Matcher.Damage.Add(m, Matcher.SelfEntity, time);
                break;
            case DuelStatusMessage m:
                Matcher.OnDuelStatus(m);
                break;
            case ArenaPresenceMessage:
                Matcher.NoteArena();
                break;
            case ArenaRoundMessage m:
                if (Matcher.OnArenaRound(m, time) is { } roundRecord)
                {
                    Record(roundRecord);
                    Changed?.Invoke();
                }
                break;
            case ArenaResultMessage m:
                var rounds = Matcher.OnArena(m, time);
                foreach (var round in rounds) Record(round);
                if (rounds.Count > 0) Changed?.Invoke();
                break;
            case DuelMessage m:
                if (Matcher.OnDuel(m, time) is { } duel)
                {
                    Record(duel);
                    Changed?.Invoke();
                    DuelNote?.Invoke($"{(duel.Delta > 0 ? "won" : "lost")} against {duel.Server}: dealt {duel.Damage?.Dealt ?? 0} in {duel.Damage?.DealtHits ?? 0} hits, received {duel.Damage?.Received ?? 0} in {duel.Damage?.ReceivedHits ?? 0} hits (damage {(duel.Damage is null ? "missing" : "kept")})");
                }
                else DuelNote?.Invoke($"a duel result that is not mine or not known: winner {m.WinnerEntity}/{m.WinnerName}, loser {m.LoserEntity}/{m.LoserName}, me {Matcher.SelfEntity}/{Matcher.SelfName}");
                break;
            case DamageMessage m:
                Matcher.Damage.Add(m, Matcher.SelfEntity, time);
                break;
            case PartyMessage m:
                if ((m is PartyStatusMessage st ? Party.Observe(st, time) : Party.Handle(m, Matcher.SelfName))) Changed?.Invoke();
                // a member heard only by id who came into view before the party was noticed: his identity is already known
                if (m is PartyStatusMessage known && known.CharacterId != 0 && Matcher.NameOfCharacter((uint)known.CharacterId) is { } seenName && Party.Name(known.CharacterId, seenName)) Changed?.Invoke();
                break;
            case PartyEndedMessage { Reason: 3 }:   // the party was dissolved (1F 92 03)
                if (Party.Clear()) Changed?.Invoke();
                break;
            case FieldBossMessage m:
                OnFieldBoss(m, time);
                break;
            case EventScheduleMessage m:
                OnSchedule(m, time);
                break;
            case RankingMessage m:
                OnRanking(m, time);
                break;
            case PointMessage m:
                OnPoint(token, m.Total, time);
                break;
            case ItemCountMessage { Item: ItemCountMessage.AbyssPoints } m:
                OnAbyss(token, m.Count, time, exact: m.Listed);
                break;
            case RewardMessage { Abyss: > 0 } m:
                _reward = (m.Abyss, time);
                break;
        }
    }

    // ---- the 아티쟁 and 나흐마: times from the game's packets (07 E3, 01 91) first, then what a packet of this week teaches, then the week's defaults from the update note;
    // everything is new each Wednesday 05:00 (the game's update can change the times then)

    private const string ArtifactKey = "artifact-packet", NahmaKey = "nahma-packet", DefaultsKey = "schedule-defaults", SuspectKey = "schedule-suspect";

    /// <summary>The weekdays of the events, the same on every server (the notes: 수/토 and 금/일); only the time of day differs per server group.</summary>
    private static readonly int[] ArtifactDays = [3, 6], NahmaDays = [5, 0];

    private sealed record Announced(DateTimeOffset At, DateTimeOffset Received);
    private Announced? _artifact, _nahma;
    /// <summary>The server the two slots above belong to: the servers have their own times (one is 22:30 where another is not), so what a packet told is kept per server.</summary>
    private string? _slotServer;
    private string SlotKey(string key) => key + ":" + (ServerName ?? "");

    /// <summary>The week's default times from the update note (null: none came this week); set with <see cref="SetDefaults"/>.</summary>
    public ScheduleDefaults? Defaults { get; private set; }

    /// <summary>The game week in which a time from the game did not match the defaults: the defaults are not used any more in it (null: none).</summary>
    private DateOnly? _suspectWeek;

    /// <summary>Raised when a time or the defaults changed.</summary>
    public event Action? ScheduleChanged;

    /// <summary>Something worth a line in the log (a time of the game that does not match the defaults).</summary>
    public event Action<string>? ScheduleNote;
    /// <summary>A line for the log about what the app saw of a duel (to find out why a detail is empty on some PC).</summary>
    public event Action<string>? DuelNote;

    /// <summary>A line for the log when who I am was taken over from before a restart (or not).</summary>
    public event Action<string>? HandoffNote;

    private (uint Amount, DateTimeOffset Time)? _reward;   // what the last box gave (RewardMessage), until its new total comes
    private static readonly TimeSpan RewardWindow = TimeSpan.FromSeconds(2);

    private SessionHandoff? _handoff;
    private FlowKey? _selfFlow;   // the connection on which I became known (my entity number belongs to it)

    /// <summary>Who I am, to write when the app closes: my character on the game connection in use (null when not known).</summary>
    public SessionHandoff? Handoff(DateTimeOffset now) =>
        _selfFlow is { } flow && Matcher.SelfState() is { } me
            ? new SessionHandoff(flow.Source, flow.SourcePort, flow.Destination, flow.DestinationPort, now, me.Entity, me.Name, me.Server, me.Race, me.Class, me.CharacterId,
                Points.ActiveFlow == flow ? Points.Total : null, Abyss.ActiveFlow == flow ? Abyss.Total : _abyssListed?.Total)
            : null;

    /// <summary>Who I was before the app restarted: taken over at the first message of the same connection, while it is recent and I am not known yet.</summary>
    public void OfferHandoff(SessionHandoff handoff) => _handoff = handoff;

    private void TakeHandoff(StreamToken token, DateTimeOffset time)
    {
        if (_handoff is not { } h) return;
        if (time - h.SavedAt > SessionHandoff.MaxAge) { _handoff = null; HandoffNote?.Invoke("handoff: too old, not used"); return; }
        if (!h.Fits(token.Flow, time)) return;   // another connection (the game may have several): wait for that one
        _handoff = null;
        if (Matcher.SelfEntity is not null) return;   // the game told it already (I entered the world meanwhile)
        Matcher.RestoreSelf(h.Entity, h.Name, h.Server, h.Race, h.Class, h.CharacterId);
        _selfFlow = token.Flow;
        SwitchCharacter(new CharacterKey(h.Server, h.Name), time);
        if (h.PointTotal is ulong points) Points.Resume(token, points, time);
        if (h.AbyssTotal is ulong abyss) { Abyss.Resume(token, abyss, time); _abyssListed = (abyss, time); }
        HandoffNote?.Invoke($"handoff: {h.Name}/{h.Server} entity {h.Entity} taken over from before the restart ({(time - h.SavedAt).TotalSeconds:0} s), rank points {h.PointTotal?.ToString() ?? "-"}, Abyss {h.AbyssTotal?.ToString() ?? "-"}");
        Changed?.Invoke();
    }

    /// <summary>Where the times in use come from: the game's own packet, the time of day a packet of this week showed (the weekdays are fixed), or the defaults of the update note.</summary>
    public enum TimeSource { None, Packet, Learned, Default }

    private string? ServerName => Character is { } c && Servers.IsValid(c.Server) ? Servers.Label(c.Server) : null;

    private (DateTimeOffset? At, TimeSource Source) Resolve(Func<Announced?> getTold, int[] days, Func<ServerRules, WeeklyRule> rule, DateTimeOffset now)
    {
        if (_slotServer != ServerName) ReloadSlots();   // another server (the character changed): its own packet times, not the ones of the server before
        var told = getTold();
        var week = Weekly.WeekOf(now);
        var nextWeek = week.AddDays(7);
        if (told is not null && told.Received >= Weekly.Start(now))
        {
            // what the game told this week, as long as it is still ahead (the game's own time is the truth; a week old one is not used any more)
            if (told.At > now) return (told.At, TimeSource.Packet);
            // it has passed: the same time of day on the weekdays of the event, but only up to the next Wednesday 05:00 (the update after it can change the times)
            var game = told.At.ToOffset(FieldBosses.GameOffset);
            if (days.Contains((int)game.DayOfWeek))
            {
                var next = new WeeklyRule(days, game.TimeOfDay).Next(now);
                if (Weekly.WeekOf(next) == week) return (next, TimeSource.Learned);
            }
        }
        // else the week's default for my server (not in a week where the game did not agree with it): the next start by its weekdays and time
        if (Defaults is { } d && _suspectWeek != week && d.UsableIn(week) && d.Of(ServerName) is { } rules)
        {
            var next = rule(rules).Next(now);
            // an occurrence in the next game week counts only when the table is still certain to be in force then
            if (Weekly.WeekOf(next) == week || (_suspectWeek != nextWeek && d.UsableIn(nextWeek))) return (next, TimeSource.Default);
        }
        return (null, TimeSource.None);
    }

    /// <summary>The next start of the 아티팩트 점령전 / of 수호신장 나흐마 and where the time comes from; null when neither the game nor the note told it this week.</summary>
    public (DateTimeOffset? At, TimeSource Source) NextArtifact(DateTimeOffset now) => Resolve(() => _artifact, ArtifactDays, r => r.Artifact, now);

    public (DateTimeOffset? At, TimeSource Source) NextNahma(DateTimeOffset now) => Resolve(() => _nahma, NahmaDays, r => r.Nahma, now);

    /// <summary>The events that come next with their times, nearest first: 감시자 카이라, 정령왕 아그로 (fixed hours), 수호신장 나흐마 and 아티쟁 (when known).</summary>
    public List<(string Name, DateTimeOffset At)> UpcomingEvents(DateTimeOffset now, bool sigong = false, bool rift = false)
    {
        var list = new List<(string, DateTimeOffset)> { ("감시자 카이라", FieldBosses.NextKaira(now)), ("정령왕 아그로", FieldBosses.NextAgro(now)) };
        if (sigong) list.Add((BossAlert.SigongName, FieldBosses.NextSigong(now)));   // (only the ones the user ticked: 시공 comes every 3 hours and would be the nearest all the time)
        if (rift) list.Add((BossAlert.RiftName, FieldBosses.NextRift(now)));
        if (NextNahma(now).At is { } nahma) list.Add((BossAlert.NahmaName, nahma));
        if (NextArtifact(now).At is { } artifact) list.Add((BossAlert.ArtifactName, artifact));
        return [.. list.OrderBy(x => x.Item2)];
    }

    private void OnSchedule(EventScheduleMessage m, DateTimeOffset time)
    {
        // two entries: the 아티팩트 점령전 of the two maps, at the same time
        long next = m.Entries.Where(e => e.NextMillis > 0).Select(e => e.NextMillis).DefaultIfEmpty().Min();
        if (next > 0) Remember(ref _artifact, ArtifactKey, DateTimeOffset.FromUnixTimeMilliseconds(next), time, r => r.Artifact, "아티쟁");
    }

    private void OnFieldBoss(FieldBossMessage m, DateTimeOffset now)
    {
        // slots 0FD3..0FD8 (0FD1 is 정령왕 아그로 and 0FD2 감시자 카이라, fixed hours; 집행자 is gone from the game): 나흐마 stands on two maps, five of them in all, one slot each, with the same time
        var times = m.Entries.Where(e => e.Id is >= 0x0FD3 and <= 0x0FD8 && e.Millis > 0).Select(e => DateTimeOffset.FromUnixTimeMilliseconds(e.Millis)).Where(t => t > now).ToList();
        if (times.Count > 0) Remember(ref _nahma, NahmaKey, times.Min(), now, r => r.Nahma, "나흐마");
    }

    private void Remember(ref Announced? slot, string key, DateTimeOffset at, DateTimeOffset received, Func<ServerRules, WeeklyRule> rule, string name)
    {
        if (_slotServer != ServerName) ReloadSlots();
        CheckAgainstDefaults(at, received, rule, name);
        if (slot is { } old && old.At == at && old.Received >= Weekly.Start(received)) return;   // (the same time again: it was told this week already)
        slot = new Announced(at, received);
        _store.Set(SlotKey(key), $"{at.ToUnixTimeMilliseconds()}|{received.ToUnixTimeMilliseconds()}");
        ScheduleChanged?.Invoke();
        Changed?.Invoke();
    }

    /// <summary>A time of the game that is not what the defaults say for my server (another weekday or time of day): the defaults, or the rhythm they rest on, do not hold this week, so they are not used in this game week.</summary>
    private void CheckAgainstDefaults(DateTimeOffset at, DateTimeOffset received, Func<ServerRules, WeeklyRule> rule, string name)
    {
        var week = Weekly.WeekOf(received);
        if (_suspectWeek == week || Defaults is not { } d || !d.UsableIn(week) || d.Of(ServerName) is not { } rules) return;
        var expected = rule(rules);
        var game = at.ToOffset(FieldBosses.GameOffset);
        if (expected.Days.Contains((int)game.DayOfWeek) && game.TimeOfDay == expected.Time) return;
        _suspectWeek = week;
        _store.Set(SlotKey(SuspectKey), week.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
        ScheduleNote?.Invoke($"{name}: the game says {game:MM-dd HH:mm}, the table for {ServerName} says {string.Join("/", expected.Days)} {expected.Time:hh\\:mm}: the table is not used in the week of {week:yyyy-MM-dd}");
        ScheduleChanged?.Invoke();
    }

    /// <summary>The defaults of the week from the server (the JSON of <see cref="ScheduleDefaults"/>); false when it is not usable. Kept in the database.</summary>
    public bool SetDefaults(string? json)
    {
        if (ScheduleDefaults.Parse(json) is not { } parsed) return false;
        Defaults = parsed;
        _store.Set(DefaultsKey, json!);
        ScheduleChanged?.Invoke();
        Changed?.Invoke();
        return true;
    }

    /// <summary>Consent withdrawn: the defaults that came from the server are forgotten (the times the game told stay).</summary>
    public void ClearDefaults()
    {
        Defaults = null;
        _store.Set(DefaultsKey, "");
        ScheduleChanged?.Invoke();
        Changed?.Invoke();
    }

    private static Announced? ReadAnnounced(string? text)
    {
        var parts = text?.Split('|');
        return parts is { Length: 2 } && long.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out long at) && long.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out long rec)
            ? new Announced(DateTimeOffset.FromUnixTimeMilliseconds(at), DateTimeOffset.FromUnixTimeMilliseconds(rec)) : null;
    }

    /// <summary>The packet times of the server the character is on now (a time of another server is not used).</summary>
    private void ReloadSlots()
    {
        _slotServer = ServerName;
        _artifact = ReadAnnounced(_store.Get(SlotKey(ArtifactKey)));
        _nahma = ReadAnnounced(_store.Get(SlotKey(NahmaKey)));
        _suspectWeek = DateOnly.TryParseExact(_store.Get(SlotKey(SuspectKey)), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var suspect) ? suspect : null;
    }

    /// <summary>The times the packets told and the defaults, from the database (after a restart).</summary>
    public void LoadSchedule(DateTimeOffset now)
    {
        ReloadSlots();
        Defaults = ScheduleDefaults.Parse(_store.Get(DefaultsKey));
    }

    /// <summary>Login, character change or zone move told us who is playing.</summary>
    /// <param name="inGameServer">The key's server is the in-game one (enter-world), not the ranking's code.</param>
    /// <param name="key">Server 0 when it came from the ranking message (its code is not the in-game server).</param>
    private void SwitchCharacter(CharacterKey key, DateTimeOffset now)
    {
        CharacterConfirmed = true;
        if (key.Server != 0) _store.RenameCharacter(new CharacterKey(0, key.Name).Id, key.Id);
        if (key.Matches(Character))
        {
            // Same character (resurrection, zone move, ranking row): only learn the in-game server.
            if (key.Server != 0 && key.Server != Character!.Server)
            {
                Character = key;
                _store.Set(CharacterKeyName, key.Id);
            }
            Changed?.Invoke();
            return;
        }
        _store.Set(CharacterKeyName, key.Id);
        if (Character is null)
        {
            // Records so far were made before any character was known: they are this one's.
            _store.ClaimUnassigned(key.Id);
            Character = key;
            RememberTotal();
            Changed?.Invoke();
            return;
        }
        SaveGains(_pairer.Flush());   // (the old character's)
        FlushHeld(now, force: true);
        _pairs.Clear();
        Party.Clear(); // the party belonged to the other character
        Buckets.Pause(now);
        _windows.Pause(now);
        _windows.CloseCurrent(now);
        FlushWindows(now, force: true); // what the old character counted so far is the old character's
        Character = key;
        RankingOffset = LoadOffset();   // the reset second of this character's server (the servers differ by a few seconds)
        Points.Reset(RememberedTotal(key)); // never diff one character's total against another's
        Abyss.Reset(_abyssListed is { } listed && LastMessage - listed.Time < TimeSpan.FromSeconds(60) ? listed.Total : null);
        (Buckets, Kills) = Load(now);
        Rank = LoadRank();
        _windows = new BucketBook(RankingOffset ?? 0, [], now);
        AbyssBuckets = LoadAbyss(now);
        _windowTotals.Clear();
        _windowsDone = 0;
        if (Measuring)
        {
            Buckets.Resume(now);
            AbyssBuckets.Resume(now);
            _windows.Resume(now);
        }
        Changed?.Invoke();
    }

    /// <summary>The Abyss point periods of today and yesterday (as the others, they continue after the app was closed).</summary>
    private BucketBook LoadAbyss(DateTimeOffset now)
    {
        var today = Kst.DayStart(Kst.Day(now));
        var book = new BucketBook(CurrentOffset, _store.AbyssBuckets(CharacterId, today.AddDays(-1), now.AddHours(1)), now);
        book.Changed += b => _store.SaveAbyssBucket(CharacterId, b);
        return book;
    }

    private (BucketBook, HourlyKillList) Load(DateTimeOffset now)
    {
        var today = Kst.DayStart(Kst.Day(now));
        var buckets = new BucketBook(CurrentOffset, _store.Buckets(CharacterId, today.AddDays(-1), now.AddHours(1)), now);
        buckets.Changed += SaveBucket;
        var kills = new HourlyKillList(Kills?.Threshold ?? _pinThreshold);
        kills.Roll(now);
        foreach (var k in _store.KillsSince(CharacterId, kills.Hour)) kills.Add(k);
        foreach (var g in _store.UnmatchedSince(CharacterId, kills.Hour)) kills.AddUnknown(g);
        return (buckets, kills);
    }

    /// <summary>Last total seen for a character, to count the first change after entering it again (BEHAVIOR.md §1.2).</summary>
    private ulong? RememberedTotal(CharacterKey? key) =>
        key is not null && ulong.TryParse(_store.Get(TotalKeyPrefix + key.Id), NumberStyles.None, CultureInfo.InvariantCulture, out ulong total) ? total : null;

    private void RememberTotal()
    {
        if (Character is not null && Points.Total is ulong total)
            _store.Set(TotalKeyPrefix + Character.Id, total.ToString(CultureInfo.InvariantCulture));
    }

    private void SaveBucket(Bucket b) => _store.SaveBucket(CharacterId, b);

    /// <summary>My place in the game's ranking as of the last ranking reset (ALL and my class), when seen.</summary>
    public RankStanding? Rank { get; private set; }

    private void UpdateRank(RankingMessage m)
    {
        if (Character is null || m.Entries.Count == 0) return;
        var saved = Rank;
        RankingEntry? me;
        if (!m.IsList)
        {
            me = m.Entries[0];
            if (me.Name != Character.Name) return;
        }
        else
        {
            // Lists carry everyone; find me by the ranking id learned from my own row (names repeat across servers).
            me = saved?.RankingId is ulong id ? m.Entries.FirstOrDefault(e => RankingId(e) == id) : null;
            if (me is null) return;
        }
        var asOf = m.Deadline - BucketBook.Length;
        // kept per reset for "내 기록" (the rank at the end of the period that ended then); the game sends it on its own each hour, not only when the ranking window is opened
        _store.SetPeriodRank(Character.Id, asOf.ToUnixTimeSeconds(), m.Filter == 0 ? (int)me.Rank : null, m.Filter != 0 ? (int)me.Rank : null);
        var r = saved ?? new RankStanding(RankingId(me), null, null, null, null, null, asOf);
        r = r with { RankingId = RankingId(me), AsOf = asOf > r.AsOf ? asOf : r.AsOf };
        r = m.Filter == 0
            ? r with { AllRank = (int)me.Rank, AllTotal = (int)m.Total }
            : r with { ClassRank = (int)me.Rank, ClassTotal = (int)m.Total, ClassFilter = m.Filter };
        if (r == saved) return;
        Rank = r;
        _store.Set(RankKeyPrefix + Character.Id, JsonSerializer.Serialize(r));
        Changed?.Invoke();
    }

    private static ulong RankingId(RankingEntry e) => ((ulong)e.Server << 48) | e.CharacterId;

    private RankStanding? LoadRank()
    {
        if (Character is null || _store.Get(RankKeyPrefix + Character.Id) is not { } json) return null;
        try
        {
            return JsonSerializer.Deserialize<RankStanding>(json);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    // ---- the goal rank: the scores of the lists the game sent, top 500 of ALL and of each class, per race (kept for the next start)
    private const string RankListKeyPrefix = "ranklist:";
    private readonly Dictionary<(int Race, int Filter), RankList> _lists = [];

    private RankList? ListOf(int race, int filter)
    {
        if (_lists.TryGetValue((race, filter), out var kept)) return kept;
        var loaded = RankList.Decode(_store.Get($"{RankListKeyPrefix}{race}:{filter}"));
        if (loaded is not null) _lists[(race, filter)] = loaded;
        return loaded;
    }

    /// <summary>Keeps the scores of a list (the lists of the other classes too: which one is mine is only known from my own row).</summary>
    private void RememberList(RankingMessage m)
    {
        if (!m.IsList || m.Entries.Count == 0) return;
        int race = m.Entries[0].Race;
        var scores = new Dictionary<int, long>();
        foreach (var e in m.Entries)
            if (e.Score <= long.MaxValue) scores[(int)e.Rank] = (long)e.Score;
        var list = new RankList(m.Deadline - BucketBook.Length, scores);
        if (_lists.TryGetValue((race, m.Filter), out var old) && old.AsOf > list.AsOf) return;   // an older list does not replace a newer one
        _lists[(race, m.Filter)] = list;
        _store.Set($"{RankListKeyPrefix}{race}:{m.Filter}", list.Encode());
        Changed?.Invoke();
    }

    /// <summary>How far I am from <paramref name="target"/> in ALL (<paramref name="allBoard"/>) or in my class; null when there is no goal (target below 1).</summary>
    public RankGoal? Goal(bool allBoard, int target)
    {
        if (target < 1) return null;
        int race = Matcher.MyRace() ?? (Character is null ? 0 : Servers.RaceOf(Character.Server));
        if (race == 0) return new RankGoal(target, GoalState.NoList, null, null, 0, null);
        if (!allBoard && Rank?.ClassFilter is not int filter) return new RankGoal(target, GoalState.NoClass, null, null, 0, null);
        int board = allBoard ? 0 : Rank!.ClassFilter!.Value;
        return RankGoals.Evaluate(ListOf(race, board), Points.Total, allBoard ? Rank?.AllRank : Rank?.ClassRank, target);
    }

    private void OnRanking(RankingMessage m, DateTimeOffset time)
    {
        RememberList(m);
        if (!m.IsList && m.Filter == 0 && m.Entries.Count > 0)
        {
            var me = m.Entries[0];
            SwitchCharacter(new CharacterKey(0, me.Name), time);
            Matcher.SetSelf(me.Name, me.Race, Character!.Server);
        }
        UpdateRank(m);
        RankingDeadline = m.Deadline;
        int offset = BucketBook.Normalize(m.Deadline.ToUnixTimeSeconds());
        if (RankingOffset is int saved && CircularDistance(saved, offset) <= OffsetJitterSeconds) return;
        RankingOffset = offset;
        _store.Set(RankingOffsetKey, offset.ToString(CultureInfo.InvariantCulture));   // (also kept without a server: what a server never heard of starts with)
        if (Character is { Server: not 0 } mine) _store.Set(OffsetKeyOf(mine.Server), offset.ToString(CultureInfo.InvariantCulture));
        _windows.SetOffset(offset, time);
        if (Mode == ResetMode.RankingReset) { Buckets.SetOffset(offset, time); AbyssBuckets.SetOffset(offset, time); }
        Changed?.Invoke();
    }

    /// <summary>What the list of items said last (when I entered a character or a map): the character that is entered next starts from it.</summary>
    private (ulong Total, DateTimeOffset Time)? _abyssListed;

    private void OnAbyss(StreamToken token, ulong total, DateTimeOffset time, bool exact)
    {
        if (exact)
        {
            // The list of items is how many I hold now, not a change: it only becomes the baseline. (It comes before the message that tells the new character:
            // the difference between two characters' points must not count as gained.)
            _abyssListed = (total, time);
            if (Abyss.Measuring) Abyss.Reset(total);
            Changed?.Invoke();
            return;
        }
        if (Abyss.OnPoint(token, total, time, exact) is not { } update) return;
        if (update.Rebased) AbyssBuckets.Interrupt(time);
        // A box tells what it gave just before the new total: when the total before was not known (this total only became the baseline) its amount is the gain.
        var reward = _reward is { } r && time - r.Time <= RewardWindow ? r.Amount : 0u;
        _reward = null;
        long delta = update.Delta == 0 && reward > 0 ? reward : update.Delta;
        if (delta > 0) SaveGains(_pairer.AddAbyss(delta, time, total, RecordSize()));   // (a drop is a purchase: not counted)
        Changed?.Invoke();
    }

    private void OnPoint(StreamToken token, ulong total, DateTimeOffset time, bool exact = false)
    {
        if (Points.OnPoint(token, total, time, exact) is not { } update) return;
        RememberTotal();
        if (update.Rebased)
        {
            Buckets.Interrupt(time);
            _windows.Interrupt(time);
        }
        if (update.Delta != 0)
        {
            Buckets.Add(update.Delta, time, RecordSize());
            var window = _windows.Add(update.Delta, time, RecordSize());
            // The period's first change started from the total before it; every change moves its end total.
            ulong before = (ulong)((long)total - update.Delta);
            _windowTotals[window] = _windowTotals.TryGetValue(window, out var seen)
                ? seen with { EndTotal = total, Last = time }
                : new PeriodSpan(before, total, time, time);
            var matched = Matcher.OnPoint(update.Delta, time);
            if (update.Delta > 0) SaveGains(_pairer.AddRank(update.Delta, time, matched?.Kind == KillKind.Monster));
            if (matched is { } k) Record(k);
        }
        Matcher.Expire(time);
        Drain();
        FlushWindows(time);
        Changed?.Invoke();
    }

    /// <summary>
    /// Makes the records of the periods that are over (and settled), every one in which rank points moved. Periods without any change
    /// are not made (nothing to see, and players who leave the meter on while idle must not fill the server).
    /// </summary>
    /// <param name="force">Also those that ended less than <see cref="WindowSettle"/> ago.</param>
    private void FlushWindows(DateTimeOffset now, bool force = false)
    {
        var closed = _windows.Closed;
        for (; _windowsDone < closed.Count; _windowsDone++)
        {
            var b = closed[_windowsDone];
            if (!force && b.End + WindowSettle > now) break;
            _windowTotals.Remove(b, out var span);
            if (b.Events == 0 || span is null || Character is null) continue;
            WindowClosed?.Invoke(BuildWindow(b, span));
        }
        if (_windowsDone > 0)
        {
            _windows.DropClosed(_windowsDone);
            _windowsDone = 0;
        }
    }

    /// <summary>The period that is running now (one in which the rank points moved), as the record it will become; null when there is none.</summary>
    public WindowRecord? CurrentWindow() =>
        Character is not null && _windows.Current is { Events: > 0 } b && _windowTotals.TryGetValue(b, out var span) ? BuildWindow(b, span) : null;

    private WindowRecord BuildWindow(Bucket b, PeriodSpan span)
    {
        int own = BucketBook.Normalize(b.Start.ToUnixTimeSeconds());                    // the second of the hour this period was cut at
        bool aligned = RankingOffset is int reset && CircularDistance(reset, own) <= OffsetJitterSeconds;
        // The whole hour between two of the game's resets, measured from its first second to its last: its totals are the totals at the resets.
        bool complete = aligned && !b.Partial && b.End - b.Start == BucketBook.Length;
        // (a hour cut in two - the measurement stopped and came back - has two periods with the same start: the kills of each begin at its own first change)
        var from = span.First.AddSeconds(-1) > b.Start ? span.First.AddSeconds(-1) : b.Start;
        var kills = _store.KillsSince(CharacterId, from).Where(k => k.Time < b.End)
            .Select(k => new WindowKill(k.Time.ToUnixTimeSeconds(), k.Kind, k.Delta, k.Server, k.Race, k.Name)).ToList();
        long unmatched = _store.UnmatchedSince(CharacterId, from).Where(g => g.Time < b.End).Sum(g => g.Delta);
        var parties = b.Parties.Select(p => new WindowParty(p.Key, p.Value.Gain, p.Value.Loss, p.Value.Events)).ToList();
        return new WindowRecord(CharacterId, Character!.Name, Character.Server, Rank?.RankingId, b.Start, b.End, own, span.First, span.Last,
            span.StartTotal, span.EndTotal, b.Gain, b.Loss, b.Events, aligned, complete, parties, kills, unmatched);
    }

    // The Abyss points of a kill come a moment (about 0.1 s) after its rank points, in a message of their own: a kill waits for them for this long.
    // The pairs of the last minutes are kept for a kill that is recorded late (its name came late).
    private readonly List<KillRecord> _held = [];
    private readonly List<AbyssGain> _pairs = [];
    private static readonly TimeSpan PairKeep = TimeSpan.FromSeconds(130);

    /// <summary>
    /// A duel or an arena round moves no rank points, so no period would exist for it and "내 기록" would not show it: the period it happened in is made (or extended back to it) without a change of points.
    /// </summary>
    private void TouchWindow(DateTimeOffset time)
    {
        if (Character is null || Points.Total is not { } total) return;
        int party = RecordSize();
        var window = _windows.Add(0, time, party);
        if (_windowTotals.TryGetValue(window, out var seen))
        {
            // (the period is there already: not one more change of points)
            window.Events--;
            window.Parties[party].Events--;
            _windowTotals[window] = seen with { First = time < seen.First ? time : seen.First, Last = time > seen.Last ? time : seen.Last };
        }
        else _windowTotals[window] = new PeriodSpan(total, total, time, time);
    }

    private void Record(KillRecord k)
    {
        if (k.Kind == KillKind.Duel) TouchWindow(k.Time);
        // (only while the Abyss points are followed: the rank points alone are final at once)
        if (k.Delta > 0 && k.Kind is KillKind.Kill or KillKind.Monster && Abyss.Total is not null)
        {
            int i = _pairs.FindIndex(g => g.RankTime == k.Time && g.RankAmount == k.Delta);
            if (i >= 0)
            {
                k = WithAbyss(k, _pairs[i]);
                _pairs.RemoveAt(i);
            }
            else if (LastMessage is { } now && now < k.Time + AbyssPairer.After)
            {
                _held.Add(k);
                return;
            }
        }
        SaveKill(k);
    }

    private static KillRecord WithAbyss(KillRecord k, AbyssGain g) => k with { Abyss = g.Amount, Zone = g.Zone };

    private void SaveKill(KillRecord k)
    {
        _store.AddKill(CharacterId, k);
        Kills.Add(k);
    }

    /// <summary>The kills that waited long enough for Abyss points (or all of them) are final without.</summary>
    private void FlushHeld(DateTimeOffset now, bool force = false)
    {
        if (_held.Count == 0) return;
        foreach (var k in _held.Where(k => force || now > k.Time + AbyssPairer.After).ToList())
        {
            _held.Remove(k);
            SaveKill(k);
        }
    }

    // ---- Abyss points by zone: every gain of Abyss points is paired with the rank points that came with it (a moment before or after: about 0.1 s later in the
    // recordings), and the share of the two tells where it was earned (AbyssZones).
    private readonly AbyssPairer _pairer = new();

    private void SaveGains(List<AbyssGain> gains)
    {
        foreach (var g in gains)
        {
            // Every gain counts, also the Abyss points that come alone (a box: 2026-12-16 the user asked for those); they have no zone and no kill.
            // (A drop, a purchase, never gets here.)
            _store.AddAbyssGain(CharacterId, g);
            AbyssBuckets.Add(g.Amount, g.Time);
            if (g.RankTime is null) continue;
            int i = _held.FindIndex(k => k.Time == g.RankTime && k.Delta == g.RankAmount);
            if (i >= 0)
            {
                var k = _held[i];
                _held.RemoveAt(i);
                SaveKill(WithAbyss(k, g));
            }
            else
            {
                _pairs.Add(g);
                _pairs.RemoveAll(p => g.Time - p.Time > PairKeep);
            }
        }
    }

    private bool Drain()
    {
        var gains = Matcher.TakeUnmatched();
        foreach (var g in gains)
        {
            _store.AddUnmatched(CharacterId, g);
            Kills.AddUnknown(g);
        }
        return gains.Count > 0;
    }

    private static int CircularDistance(int a, int b)
    {
        int d = Math.Abs(a - b);
        return Math.Min(d, 3600 - d);
    }
}

/// <param name="RankingId">My id in ranking rows (server code + character number), to find me in ranking lists.</param>
/// <param name="ClassFilter">Ranking filter of my class.</param>
/// <param name="AsOf">The ranking reset the ranks belong to.</param>
public sealed record RankStanding(ulong RankingId, int? AllRank, int? AllTotal, int? ClassRank, int? ClassTotal, int? ClassFilter,
    DateTimeOffset AsOf);
