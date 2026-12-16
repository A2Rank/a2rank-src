using System.Text.Json;
using Aion2Meter.Capture;
using Aion2Meter.Core;
using Aion2Meter.Protocol;

/// <summary>
/// --release-check: runs recordings through what the next release adds, the way the app does it, and prints what it would do:
/// the players pinned in the kill list (count at least the pin threshold), the alert when I aim at one of them, the names on the screen when they are near (at most N),
/// party disbands, and the hand-off of my character over a restart in the middle of the recording.
/// </summary>
static class ReleaseCheck
{
    private static readonly TimeSpan PumpEvery = TimeSpan.FromMilliseconds(100);   // the app's UI timer
    private static readonly TimeSpan NearbyWithin = TimeSpan.FromSeconds(20);

    public static void Run(IEnumerable<string> paths, string? character, int threshold, int max, TextWriter output)
    {
        foreach (var path in paths)
        {
            output.WriteLine($"=== {Path.GetFileName(path)}");
            try { One(path, character, threshold, max, output); }
            catch (Exception e) { output.WriteLine("  FAILED: " + e.Message); }
        }
    }

    private static string T(DateTimeOffset t) => t.ToOffset(TimeSpan.FromHours(9)).ToString("HH:mm:ss");

    private static MeterSession NewSession(MeterStore store, string? character, int threshold, DateTimeOffset start)
    {
        if (character is not null) store.Set("character", character);
        var s = new MeterSession(store, ResetMode.RankingReset, threshold, start);
        s.Start(start);
        return s;
    }

    private static void One(string path, string? character, int threshold, int max, TextWriter output)
    {
        var frames = PcapReader.Read(path).ToList();
        if (frames.Count == 0) { output.WriteLine("  (empty)"); return; }
        var events = new List<CaptureEvent>();
        var pipeline = new Pipeline();
        foreach (var f in frames) events.AddRange(pipeline.Feed(f.Data, f.LinkType, f.Time));
        output.WriteLine($"  {T(frames[0].Time)}-{T(frames[^1].Time)}, {events.Count} events");

        using var store = new MeterStore(":memory:");
        var session = NewSession(store, character, threshold, frames[0].Time);
        var targets = new TargetWatcher();
        var nearby = new NearbyTracker();
        HashSet<(string, int)> pinned = [];
        DateTimeOffset nextPump = default;
        string shown = "";
        int alerts = 0, nearbyChanges = 0, disbands = 0, maxShown = 0;
        var pinnedSeen = new HashSet<(string, int)>();
        var rang = new Dictionary<(string, int), DateTimeOffset>();   // (as the app: once a minute for the same player)

        foreach (var e in events)
        {
            if (e is MessageEvent { Message: var m })
            {
                // what the app does on the packet thread: aim alert, and who is near
                if (targets.Observe(m, e.Time) is { } who && who.ClassCode != 0 && pinned.Contains((who.Name, who.Server))
                    && !(rang.TryGetValue((who.Name, who.Server), out var last) && e.Time - last < TimeSpan.FromMinutes(1)) && (rang[(who.Name, who.Server)] = e.Time) == e.Time)
                {
                    alerts++;
                    output.WriteLine($"  {T(e.Time)} ALERT aimed at {who.Name}/{who.Server} ({PlayerClass.Name(who.ClassCode)}), killed {session.Kills.Sorted().FirstOrDefault(x => x.Name == who.Name && x.Server == who.Server)?.Count}x this hour");
                }
                switch (m)
                {
                    case IdentityMessage id: nearby.Identity(id.Entity, id.Name, id.Server, e.Time); break;
                    case DamageMessage d: nearby.Touch(d.Source, e.Time); break;
                    case PeriodicMessage p: nearby.Touch(p.Source, e.Time); break;
                    case OtherCastMessage c: nearby.Touch(c.Entity, e.Time); break;
                    case EntityGoneMessage g: nearby.Gone(g.Entity, e.Time); break;
                }
                if (m is PartyDisbandedMessage or PartyEndedMessage)
                {
                    int before = session.Party.Members.Count;
                    session.Handle(e);
                    disbands++;
                    output.WriteLine($"  {T(e.Time)} PARTY {m} members {before} -> {session.Party.Members.Count} (party id {(session.Party.PartyId is null ? "none" : "kept")})");
                    continue;
                }
            }
            var selfBefore = session.Matcher.SelfEntity;
            int membersBefore = session.Party.Members.Count;
            session.Handle(e);
            if (session.Matcher.SelfEntity != selfBefore && Environment.GetEnvironmentVariable("SELF") == "1") output.WriteLine($"  {T(e.Time)} self {selfBefore} -> {session.Matcher.SelfEntity} on {e.GetType().Name} {(e is MessageEvent me2 ? me2.Message.GetType().Name : "")} flow {e.Token.Flow.DestinationPort}");
            if (session.Party.Members.Count != membersBefore) output.WriteLine($"  {T(e.Time)} party members {membersBefore} -> {session.Party.Members.Count}");

            if (e.Time < nextPump) continue;
            nextPump = e.Time + PumpEvery;
            // what the app's timer does: the pinned players, and the names on the screen
            var kills = session.Kills;
            pinned = [.. kills.Sorted().Where(kills.IsPinned).Select(x => (x.Name, x.Server))];
            foreach (var p in pinned)
                if (pinnedSeen.Add(p)) output.WriteLine($"  {T(e.Time)} pinned {p.Item1}/{p.Item2} (killed {threshold}x)");
            var counts = kills.Sorted().GroupBy(x => (x.Name, x.Server)).ToDictionary(g => g.Key, g => g.First().Count);
            var present = nearby.Present(e.Time, NearbyWithin, (n, s) => pinned.Contains((n, s))).Take(max)
                .OrderByDescending(x => counts.GetValueOrDefault(x)).ThenBy(x => x.Name, StringComparer.Ordinal).ToList();   // (as the app orders them)
            string now = string.Join(", ", present.Select(x => x.Name));
            if (now != shown)
            {
                nearbyChanges++;
                maxShown = Math.Max(maxShown, present.Count);
                output.WriteLine($"  {T(e.Time)} SCREEN [{now}]");
                shown = now;
            }
        }
        output.WriteLine($"  me: {session.Matcher.SelfName}/{session.Matcher.SelfServer} entity {session.Matcher.SelfEntity}; kills {session.Kills.KillCount}, pinned {pinned.Count}, aim alerts {alerts}, screen changes {nearbyChanges} (most at once {maxShown}), party ends {disbands}");

        Handoff(events, character, threshold, session, output);
    }

    /// <summary>Stops a first run in the middle of the recording, writes its hand-off the way the app does on exit, and starts a second run on the rest with it.</summary>
    private static void Handoff(List<CaptureEvent> events, string? character, int threshold, MeterSession full, TextWriter output)
    {
        if (events.Count < 10) return;
        int cut = events.Count / 2;
        using var storeA = new MeterStore(":memory:");
        var a = NewSession(storeA, character, threshold, events[0].Time);
        foreach (var e in events.Take(cut)) a.Handle(e);
        var at = events[cut - 1].Time;
        var written = a.Handoff(at);
        if (written is null) { output.WriteLine($"  handoff at {T(at)}: nothing to write (me {a.Matcher.SelfName ?? "unknown"}, flow {(a.Matcher.SelfEntity is null ? "-" : "?")})"); return; }
        var read = SessionHandoff.FromJson(written.ToJson())!;

        using var storeB = new MeterStore(":memory:");   // (no saved character: only the hand-off can tell)
        var b = new MeterSession(storeB, ResetMode.RankingReset, threshold, events[cut].Time);
        b.Start(events[cut].Time);
        string? note = null;
        b.HandoffNote += s => note ??= s;
        b.OfferHandoff(read);
        DateTimeOffset? knownAt = null;
        foreach (var e in events.Skip(cut))
        {
            b.Handle(e);
            if (knownAt is null && b.Matcher.SelfEntity is not null) knownAt = e.Time;
        }
        bool same = b.Matcher.SelfEntity == full.Matcher.SelfEntity && b.Matcher.SelfName == full.Matcher.SelfName;
        output.WriteLine($"  handoff at {T(at)}: wrote {read.Name}/{read.Server} entity {read.Entity}; second run knew me {(knownAt is null ? "NEVER" : $"after {(knownAt.Value - events[cut].Time).TotalSeconds:0.0}s")} " +
                         $"as {b.Matcher.SelfName}/{b.Matcher.SelfServer} entity {b.Matcher.SelfEntity} -> {(same ? "same as the full run" : "DIFFERENT from the full run")}; {note}");
    }
}
