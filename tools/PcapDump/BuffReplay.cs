using Aion2Meter.Capture;
using Aion2Meter.Core;
using Aion2Meter.Protocol;

/// <summary>--buff-replay: runs a recording like the app does and prints each defensive buff effect with the aimed entity, enemy state and identity of the target.</summary>
static class BuffReplay
{
    public static void Run(string path, string? character, TextWriter output)
    {
        var frames = PcapReader.Read(path).ToList();
        using var store = new MeterStore(":memory:");
        if (character is not null) store.Set("character", character);
        var session = new MeterSession(store, ResetMode.RankingReset, 3, frames[0].Time);
        session.Start(frames[0].Time);
        var pipeline = new Pipeline();
        var targets = new TargetWatcher();
        var buffs = new BuffWatcher(); uint lastAimed = 0;
        var ids = new Dictionary<uint, IdentityMessage>();
        foreach (var f in frames)
            foreach (var e in pipeline.Feed(f.Data, f.LinkType, f.Time))
            {
                session.Handle(e);
                if (e is not MessageEvent { Message: var m }) continue;
                if (m is IdentityMessage im) { ids[im.Entity] = im; if (Environment.GetEnvironmentVariable("SNAP") == "1" && im.Effects is { Count: > 0 } carried) foreach (var fx in carried) if (BuffWatcher.NameOf(fx.EffectId) is { } carriedName) output.WriteLine($"{e.Time.ToOffset(TimeSpan.FromHours(9)):HH:mm:ss.fff} CARRIED {im.Name}/{im.Server} entity={im.Entity} {carriedName} dur={fx.DurationMs}ms"); }
                if (m is EnterWorldMessage ew) output.WriteLine($"{e.Time.ToOffset(TimeSpan.FromHours(9)):HH:mm:ss} enter {ew.Name}/{ew.Server} entity={ew.Entity}");
                var aimedAt = targets.Observe(m, e.Time);
                if (aimedAt is not null && Environment.GetEnvironmentVariable("TARGETS") == "1") output.WriteLine($"{e.Time.ToOffset(TimeSpan.FromHours(9)):HH:mm:ss.fff} TARGET class {aimedAt.ClassCode} name {aimedAt.Name} id {aimedAt.Id} server {aimedAt.Server} race {aimedAt.Race} | mine: server {session.Matcher.SelfServer} race {session.Matcher.MyRace()} arena {session.Matcher.InArena} self {session.Matcher.SelfName}");
                if (targets.Aimed != lastAimed) { lastAimed = targets.Aimed; output.WriteLine($"{e.Time.ToOffset(TimeSpan.FromHours(9)):HH:mm:ss.fff} aimed -> {lastAimed} ({(ids.TryGetValue(lastAimed, out var q) ? q.Name + "/" + q.ClassCode + "/srv" + q.Server : "?")}) snap=[{string.Join(", ", buffs.Snapshot(lastAimed, e.Time, _ => true).Select(x => $"{x.Name} {x.Left:0.0}s"))}] dbg={Dbg(targets)} info={(targets.AimedPlayer is { } ap ? ap.Name + "/" + ap.Server : "NULL")}"); }
                var told = buffs.Observe(m, targets.Aimed, e.Time, session.Matcher.IsEnemy);
                if (m is EffectAppliedMessage a && (a.EffectId / 10000 is 11380 or 17270 or 18440 || Environment.GetEnvironmentVariable("ALLFX") == "1" && (a.Target == lastAimed || a.Source == lastAimed)))
                {
                    ids.TryGetValue(a.Target, out var who);
                    output.WriteLine($"{e.Time.ToOffset(TimeSpan.FromHours(9)):HH:mm:ss.fff} effect {a.EffectId} dur {a.DurationMs} target {a.Target} ({who?.Name}/{who?.ClassCode}/race{who?.Race}) aimed {targets.Aimed} enemy {session.Matcher.IsEnemy(a.Target)} myRace {session.Matcher.MyRace()} told {told}");
                }
            }
    }

    private static string Dbg(Aion2Meter.Core.TargetWatcher t)
    {
        var f = typeof(Aion2Meter.Core.TargetWatcher);
        var cur = (uint)f.GetField("_current", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.GetValue(t)!;
        var mon = (Dictionary<uint, long>)f.GetField("_monsters", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.GetValue(t)!;
        var who = (Dictionary<ushort, (string Name, int Server)>)f.GetField("_whoOf", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.GetValue(t)!;
        return $"raw={cur} mon={mon.ContainsKey(cur)} who={(cur <= ushort.MaxValue && who.TryGetValue((ushort)cur, out var w) ? w.Name + "/" + w.Server : "none")}";
    }
}
