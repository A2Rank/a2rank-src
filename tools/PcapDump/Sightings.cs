using Aion2Meter.Capture;
using Aion2Meter.Core;
using Aion2Meter.Protocol;

/// <summary>
/// --sightings: what the cooldown windows would see in a recording: every cast / effect sign of the followed skills by another player
/// (OtherCasts.Of) and the cut-off casts (OtherCasts.CanceledOf), with the time, the player's name, how it was seen and the level.
/// Usage: --sightings &lt;pcap&gt; [--list]
/// </summary>
static class Sightings
{
    public static void Run(string path, bool list, TextWriter output)
    {
        var pipeline = new Pipeline();
        var names = new Dictionary<uint, string>();
        uint me = 0;
        var counts = new SortedDictionary<string, int>();
        foreach (var f in PcapReader.Read(path))
            foreach (var e in pipeline.Feed(f.Data, f.LinkType, f.Time))
            {
                if (e is not MessageEvent { Message: var m }) continue;
                if (m is EnterWorldMessage w) me = w.Entity;
                if (m is IdentityMessage id) names[id.Entity] = id.Name;
                string N(uint x) => names.TryGetValue(x, out var n) ? n : "#" + x;
                string t = e.Time.ToOffset(TimeSpan.FromHours(9)).ToString("HH:mm:ss.fff");
                if (OtherCasts.Of(m, me) is { } s)
                {
                    string skill = CooldownBoard.Find(s.Group)?.Name ?? s.Group.ToString();
                    string how = s.Started ? "cast" : "effect";
                    counts[$"{skill} ({how})"] = counts.GetValueOrDefault($"{skill} ({how})") + 1;
                    if (list) output.WriteLine($"{t} {N(s.Entity)} {skill} {how} level={s.Level}");
                }
                else if (OtherCasts.CanceledOf(m) is { } c)
                {
                    string skill = CooldownBoard.Find(c.Group)?.Name ?? c.Group.ToString();
                    counts[$"{skill} (cut off)"] = counts.GetValueOrDefault($"{skill} (cut off)") + 1;
                    if (list) output.WriteLine($"{t} {N(c.Entity)} {skill} cut off");
                }
            }
        output.WriteLine($"-- {Path.GetFileName(path)} (me = {me})");
        foreach (var (k, v) in counts) output.WriteLine($"{v,6}  {k}");
    }
}

/// <summary>--aimed-trace: how the aimed target changes in a recording (entity, name by the matcher, name by the target watcher) and which tracked casts that entity makes while aimed at.</summary>
static class AimedTrace
{
    public static void Run(string path, TextWriter output)
    {
        var frames = PcapReader.Read(path).ToList();
        using var store = new MeterStore(":memory:");
        var session = new MeterSession(store, ResetMode.RankingReset, 3, frames[0].Time);
        session.Start(frames[0].Time);
        var pipeline = new Pipeline();
        var targets = new TargetWatcher();
        uint last = uint.MaxValue;
        foreach (var f in frames)
            foreach (var e in pipeline.Feed(f.Data, f.LinkType, f.Time))
            {
                session.Handle(e);
                if (e is not MessageEvent { Message: var m }) continue;
                targets.Observe(m, e.Time);
                if (m is ArenaRoundMessage or ArenaResultMessage or DuelStatusMessage) output.WriteLine($"{e.Time.ToOffset(TimeSpan.FromHours(9)):HH:mm:ss.fff} {m.GetType().Name}");
                string t = e.Time.ToOffset(TimeSpan.FromHours(9)).ToString("HH:mm:ss.fff");
                uint aimed = targets.Aimed;
                if (aimed != last)
                {
                    last = aimed;
                    output.WriteLine($"{t} aimed={aimed} matcher={(session.Matcher.Who(aimed) is { } w ? w.Name : "-")} watcher={(targets.AimedPlayer is { } p ? p.Name : "-")} enemy={session.Matcher.IsEnemy(aimed)}");
                }
                if (OtherCasts.Of(m, session.Matcher.SelfEntity ?? 0) is { } s && s.Entity == aimed && aimed != 0)
                    output.WriteLine($"{t}   cast by the aimed: {CooldownBoard.Find(s.Group)?.Name} ({(s.Started ? "cast" : "effect")}) known={session.Matcher.Who(s.Entity) is not null}");
            }
    }
}
