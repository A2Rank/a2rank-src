namespace Aion2Meter.Core;

/// <summary>A gain of Abyss points and where it was earned (<see cref="AbyssZone.Unknown"/> when no rank points were seen with it or their share tells nothing).</summary>
public readonly record struct AbyssGain(DateTimeOffset Time, long Amount, AbyssZone Zone, DateTimeOffset? RankTime = null, long RankAmount = 0);

/// <summary>
/// Pairs every gain of Abyss points with the rank points that came with it, to tell by their share where it was earned (<see cref="AbyssZones"/>).
/// The two come in messages of their own, in either order (the Abyss points about 0.1 s after the rank points in the recordings of 2026-12-01); gains that come
/// together are paired in the order they came.
/// </summary>
public sealed class AbyssPairer
{
    /// <summary>The Abyss points can come this long before their rank points, or this long after.</summary>
    public static readonly TimeSpan Before = TimeSpan.FromSeconds(0.3), After = TimeSpan.FromSeconds(0.8);

    private readonly List<(DateTimeOffset Time, long Amount, bool Monster)> _ranks = [];
    private readonly List<(DateTimeOffset Time, long Amount)> _waiting = [];

    private static bool Fits(DateTimeOffset abyss, DateTimeOffset rank) => abyss - rank >= -Before && abyss - rank <= After;

    /// <summary>Rank points were gained (<paramref name="monster"/>: from a monster I killed).</summary>
    public List<AbyssGain> AddRank(long amount, DateTimeOffset time, bool monster = false)
    {
        int i = _waiting.FindIndex(a => Fits(a.Time, time));
        if (i < 0)
        {
            _ranks.Add((time, amount, monster));
            return [];
        }
        var abyss = _waiting[i];
        _waiting.RemoveAt(i);
        return [new AbyssGain(abyss.Time, abyss.Amount, AbyssZones.Of(amount, abyss.Amount, monster), time, amount)];
    }

    /// <summary>Abyss points were gained.</summary>
    public List<AbyssGain> AddAbyss(long amount, DateTimeOffset time)
    {
        int i = _ranks.FindIndex(r => Fits(time, r.Time));
        if (i < 0)
        {
            _waiting.Add((time, amount));
            return [];
        }
        var rank = _ranks[i];
        _ranks.RemoveAt(i);
        return [new AbyssGain(time, amount, AbyssZones.Of(rank.Amount, amount, rank.Monster), rank.Time, rank.Amount)];
    }

    /// <summary>Abyss points whose rank points did not come in time are final without a zone; rank points no Abyss points came to are forgotten.</summary>
    public List<AbyssGain> Expire(DateTimeOffset now)
    {
        _ranks.RemoveAll(r => now - r.Time > After);
        var gone = _waiting.Where(a => now - a.Time > Before).ToList();
        _waiting.RemoveAll(a => now - a.Time > Before);
        return [.. gone.Select(a => new AbyssGain(a.Time, a.Amount, AbyssZone.Unknown))];
    }

    /// <summary>Everything that waits is final now (measuring stops, another character).</summary>
    public List<AbyssGain> Flush()
    {
        var all = _waiting.Select(a => new AbyssGain(a.Time, a.Amount, AbyssZone.Unknown)).ToList();
        _waiting.Clear();
        _ranks.Clear();
        return all;
    }
}
