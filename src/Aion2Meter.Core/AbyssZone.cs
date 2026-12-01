namespace Aion2Meter.Core;

/// <summary>Where Abyss points were earned, told from how many came with the rank points (the game gives the same kill a fixed share of both).</summary>
public enum AbyssZone { Unknown = 0, Abyss = 1, Sigong = 2 }

public static class AbyssZones
{
    /// <summary>
    /// Abyss points per rank point of a player kill (2026-12-01 recordings): in the Abyss 1.45 and, once the weekly limit is full, a tenth of it (0.145);
    /// in 시공 2.30 and, once the limit is full, 0.21 to 0.23 or 0.30 (both seen in 시공 on 2026-12-01, 0.30 from 23:43 on). Monsters give another share (2.14 in the Abyss, 중층): but 시공 gives points for players only, so
    /// what came with a monster is the Abyss whatever the share.
    /// </summary>
    private static readonly (double Ratio, AbyssZone Zone)[] Known =
        [(1.45, AbyssZone.Abyss), (0.145, AbyssZone.Abyss), (2.30, AbyssZone.Sigong), (0.21, AbyssZone.Sigong), (0.23, AbyssZone.Sigong), (0.30, AbyssZone.Sigong)];

    /// <summary>The zone a kill's <paramref name="abyss"/> points belong to, or <see cref="AbyssZone.Unknown"/> when no ratio fits or two zones fit (small amounts round alike).</summary>
    /// <param name="monster">The rank points came from a monster I killed (not from a player).</param>
    public static AbyssZone Of(long rank, long abyss, bool monster = false)
    {
        if (rank <= 0 || abyss <= 0) return AbyssZone.Unknown;
        if (monster) return AbyssZone.Abyss;
        AbyssZone? found = null;
        foreach (var (ratio, zone) in Known)
        {
            double expected = rank * ratio;
            if (Math.Abs(abyss - expected) > Math.Max(1.5, expected * 0.03)) continue;
            if (found is { } other && other != zone) return AbyssZone.Unknown;
            found = zone;
        }
        return found ?? AbyssZone.Unknown;
    }

    public static string Label(AbyssZone zone) => zone switch { AbyssZone.Abyss => "어비스", AbyssZone.Sigong => "시공", _ => "" };
}
