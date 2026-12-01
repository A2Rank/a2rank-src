namespace Aion2Meter.Core;

/// <summary>A gain of Abyss points and where it was earned (<see cref="AbyssZone.Unknown"/> when no rank points were seen with it or their share tells nothing).</summary>
public readonly record struct AbyssGain(DateTimeOffset Time, long Amount, AbyssZone Zone, DateTimeOffset? RankTime = null, long RankAmount = 0, ulong Held = 0, int Party = 1);

/// <summary>
/// Pairs every gain of Abyss points with the rank points that came with it, to tell by their share where it was earned (<see cref="AbyssZones"/>).
/// The two come in messages of their own, in either order (the Abyss points about 0.1 s after the rank points in the recordings of 2026-12-01); gains that come
/// together are paired in the order they came.
/// </summary>
public sealed class AbyssPairer
{
    /// <summary>The Abyss points can come this long before their rank points, or this long after.</summary>
    public static readonly TimeSpan Before = TimeSpan.FromSeconds(0.3), After = TimeSpan.FromSeconds(0.8);

    private static readonly List<AbyssGain> None = [];   // (never changed by anyone)
    private readonly List<(DateTimeOffset Time, long Amount, bool Monster)> _ranks = [];
    private readonly List<(DateTimeOffset Time, long Amount, ulong Held, int Party)> _waiting = [];

    private static bool Fits(DateTimeOffset abyss, DateTimeOffset rank) => abyss - rank >= -Before && abyss - rank <= After;

    /// <summary>A hunt gives at most about 2.3 Abyss points per rank point (2.5 for the smallest, rounded ones): more than three times is something else that came at the same moment (a box opened between two kills).</summary>
    private static bool Plausible(long rank, long abyss) => abyss <= rank * 3 + 2;

    /// <summary>Rank points were gained (<paramref name="monster"/>: from a monster I killed).</summary>
    public List<AbyssGain> AddRank(long amount, DateTimeOffset time, bool monster = false)
    {
        int i = _waiting.FindIndex(a => Fits(a.Time, time) && Plausible(amount, a.Amount));
        if (i < 0)
        {
            _ranks.Add((time, amount, monster));
            return [];
        }
        var abyss = _waiting[i];
        _waiting.RemoveAt(i);
        return [new AbyssGain(abyss.Time, abyss.Amount, AbyssZones.Of(amount, abyss.Amount, monster), time, amount, abyss.Held, abyss.Party)];
    }

    /// <summary>Abyss points were gained (<paramref name="held"/>: how many I hold now, <paramref name="party"/>: the people in my party).</summary>
    public List<AbyssGain> AddAbyss(long amount, DateTimeOffset time, ulong held = 0, int party = 1)
    {
        int i = _ranks.FindIndex(r => Fits(time, r.Time) && Plausible(r.Amount, amount));
        if (i < 0)
        {
            _waiting.Add((time, amount, held, party));
            return [];
        }
        var rank = _ranks[i];
        _ranks.RemoveAt(i);
        return [new AbyssGain(time, amount, AbyssZones.Of(rank.Amount, amount, rank.Monster), rank.Time, rank.Amount, held, party)];
    }

    /// <summary>Abyss points whose rank points did not come in time are final without a zone; rank points no Abyss points came to are forgotten.</summary>
    public List<AbyssGain> Expire(DateTimeOffset now)
    {
        // (called with every message: nothing waits most of the time, and then nothing is allocated)
        if (_ranks.Count == 0 && _waiting.Count == 0) return None;
        _ranks.RemoveAll(r => now - r.Time > After);
        var gone = _waiting.Where(a => now - a.Time > Before).ToList();
        _waiting.RemoveAll(a => now - a.Time > Before);
        return [.. gone.Select(a => new AbyssGain(a.Time, a.Amount, AbyssZone.Unknown, null, 0, a.Held, a.Party))];
    }

    /// <summary>Everything that waits is final now (measuring stops, another character).</summary>
    public List<AbyssGain> Flush()
    {
        var all = _waiting.Select(a => new AbyssGain(a.Time, a.Amount, AbyssZone.Unknown, null, 0, a.Held, a.Party)).ToList();
        _waiting.Clear();
        _ranks.Clear();
        return all;
    }
}
