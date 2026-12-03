using Aion2Meter.Capture;
using Aion2Meter.Core;
using Aion2Meter.Protocol;

/// <summary>--buff-stats: over recordings, the clock offset of the effect stamps, the effects an identity brings, and how the ends (2C 38) of the defensive buffs come.</summary>
static class BuffStats
{
    public static void Run(IEnumerable<string> paths, TextWriter output)
    {
        var offsets = new List<long>();
        var gaps = new Dictionary<string, List<double>>();
        var reasons = new Dictionary<string, int>();
        int snapshots = 0, snapshotBuffs = 0, ends = 0, endsKnown = 0;
        foreach (var path in paths)
        {
            var pipeline = new Pipeline();
            var open = new Dictionary<(uint, uint), (string Name, DateTimeOffset Time, uint Dur)>();
            foreach (var f in PcapReader.Read(path))
                foreach (var e in pipeline.Feed(f.Data, f.LinkType, f.Time))
                {
                    if (e is not MessageEvent { Message: var m }) continue;
                    if (m is EffectAppliedMessage a)
                    {
                        if (a.StartMs > 0 && offsets.Count < 200000) offsets.Add(e.Time.ToUnixTimeMilliseconds() - a.StartMs);
                        if (BuffWatcher.NameOf(a.EffectId) is { } n) open[(a.Target, a.Handle)] = (n, e.Time, a.DurationMs);
                    }
                    else if (m is IdentityMessage { Effects: { Count: > 0 } fx }) { snapshots++; foreach (var x in fx) if (BuffWatcher.NameOf(x.EffectId) is { } sn) { snapshotBuffs++; open[(x.Target, x.Handle)] = (sn + " SNAP", e.Time, x.DurationMs); } }
                    else if (m is EffectEndedMessage end)
                        foreach (var (h, reason) in end.Ended)
                        {
                            ends++;
                            if (!open.Remove((end.Target, h), out var o)) continue;
                            endsKnown++;
                            string key = $"{o.Name} {o.Dur / 1000.0:0.#}s reason {reason:x2}";
                            if (!gaps.TryGetValue(key, out var l)) gaps[key] = l = [];
                            l.Add((e.Time - o.Time).TotalSeconds);
                        }
                }
        }
        offsets.Sort();
        if (offsets.Count > 0) output.WriteLine($"offset arrival - stamp (ms), {offsets.Count} effects: min {offsets[0]}  p1 {offsets[offsets.Count / 100]}  p50 {offsets[offsets.Count / 2]}  p99 {offsets[offsets.Count * 99 / 100]}  max {offsets[^1]}");
        output.WriteLine($"identity messages with effects: {snapshots}, of them buffs of the list: {snapshotBuffs}; ends: {ends}, of them for a known buff: {endsKnown}");
        foreach (var (k, l) in gaps.OrderByDescending(x => x.Value.Count))
        {
            l.Sort();
            output.WriteLine($"{k,-40} n={l.Count,-5} gap(s) min {l[0]:0.00} p50 {l[l.Count / 2]:0.00} max {l[^1]:0.00}");
        }
    }
}

static class OffsetTrace
{
    public static void Run(string path, TextWriter output)
    {
        var pipeline = new Pipeline();
        var byMinute = new SortedDictionary<string, List<long>>();
        foreach (var f in PcapReader.Read(path))
            foreach (var e in pipeline.Feed(f.Data, f.LinkType, f.Time))
                if (e is MessageEvent { Message: EffectAppliedMessage { StartMs: > 1_700_000_000_000 and < 2_100_000_000_000 } a })
                {
                    string k = e.Time.ToOffset(TimeSpan.FromHours(9)).ToString("HH:mm");
                    if (!byMinute.TryGetValue(k, out var l)) byMinute[k] = l = [];
                    l.Add(e.Time.ToUnixTimeMilliseconds() - a.StartMs);
                }
        foreach (var (k, l) in byMinute) { l.Sort(); output.WriteLine($"{k} n={l.Count,-4} min {l[0],6} p10 {l[l.Count / 10],6} p50 {l[l.Count / 2],6} max {l[^1],6}"); }
    }
}

static class StampCheck
{
    /// <summary>(stamp - arrival - duration) per effect: if the stamp is the end time of the effect on the server's clock, this is the same small number for every duration.</summary>
    public static void Run(string path, TextWriter output)
    {
        var pipeline = new Pipeline();
        var byDur = new SortedDictionary<uint, List<long>>();
        foreach (var f in PcapReader.Read(path))
            foreach (var e in pipeline.Feed(f.Data, f.LinkType, f.Time))
                if (e is MessageEvent { Message: EffectAppliedMessage { StartMs: > 1_700_000_000_000 and < 2_100_000_000_000, DurationMs: > 0 and < 4_000_000_000 } a })
                {
                    if (!byDur.TryGetValue(a.DurationMs, out var l)) byDur[a.DurationMs] = l = [];
                    l.Add(a.StartMs - e.Time.ToUnixTimeMilliseconds() - a.DurationMs);
                }
        foreach (var (d, l) in byDur.Where(x => x.Value.Count >= 30)) { l.Sort(); output.WriteLine($"dur {d,7} n={l.Count,-5} stamp-arrival-dur: min {l[0],7} p10 {l[l.Count / 10],7} p50 {l[l.Count / 2],7} p90 {l[l.Count * 9 / 10],7} max {l[^1],7}"); }
    }
}

static class SnapshotCheck
{
    /// <summary>For a buff seen in an identity message: the end predicted from its stamp and the skew of the effects before it, against the time its end message (reason 01) came.</summary>
    public static void Run(IEnumerable<string> paths, TextWriter output)
    {
        var errors = new List<double>();
        int noSkew = 0;
        foreach (var path in paths)
        {
            var pipeline = new Pipeline();
            var skews = new Queue<long>();
            var open = new Dictionary<(uint, uint), DateTimeOffset>();
            foreach (var f in PcapReader.Read(path))
                foreach (var e in pipeline.Feed(f.Data, f.LinkType, f.Time))
                {
                    if (e is not MessageEvent { Message: var m }) continue;
                    if (m is EffectAppliedMessage { StartMs: > 1_700_000_000_000 and < 2_100_000_000_000, DurationMs: > 0 and <= 3_600_000 } a)
                    {
                        skews.Enqueue(a.StartMs - e.Time.ToUnixTimeMilliseconds() - a.DurationMs);
                        while (skews.Count > 40) skews.Dequeue();
                    }
                    else if (m is IdentityMessage { Effects: { Count: > 0 } fx })
                    {
                        foreach (var x in fx.Where(x => BuffWatcher.NameOf(x.EffectId) is not null))
                        {
                            if (skews.Count < 8) { noSkew++; continue; }
                            open[(x.Target, x.Handle)] = DateTimeOffset.FromUnixTimeMilliseconds(x.StartMs - skews.Order().ElementAt(skews.Count / 2));
                        }
                    }
                    else if (m is EffectEndedMessage end)
                        foreach (var (h, reason) in end.Ended)
                            if (reason == 1 && open.Remove((end.Target, h), out var predicted)) errors.Add((e.Time - predicted).TotalSeconds);
        }
        }
        errors.Sort();
        output.WriteLine($"snapshot buffs checked: {errors.Count} (no skew yet: {noSkew}); actual end - predicted end (s): min {errors[0]:0.00} p10 {errors[errors.Count / 10]:0.00} p50 {errors[errors.Count / 2]:0.00} p90 {errors[errors.Count * 9 / 10]:0.00} max {errors[^1]:0.00}");
    }
}
