using Aion2Meter.Protocol;

namespace Aion2Meter.Core;

/// <summary>
/// Buffs that the enemy I aim at has (the ones in the buff bar of the target): 구원 and 근성 for now, the effects that make the target take almost no damage for their time
/// (the recordings of 2026-12-01: the damage hits on the target fell by 94 to 97 % for exactly the time the message tells): 구원 172700001 / 172700101 / 172700201 (3 s) and 근성
/// 113800401 (3 s) / 113800501 (4 s), in the effect-applied message 2A 38 of every player in view. 결계의 주문 (호법성, the caster and the party near him: the life does not go under 10 %,
/// so the hits go on) is 184400401 / 184400501, 4 s. All three come with the 30 s effect 100300001 ("무적 중복 불가"). (113800091 is another effect of 근성, 3 s, with no change in the damage: not used.) It rings when such a buff lands on the one I aim at, and when I aim at an
/// enemy that already has one (as long as at least <see cref="MinLeft"/> of it is left: the message tells how long it lasts, 3000 ms in the recordings). One alert per application:
/// a 구원 tells one effect to its caster and one to everyone it reaches (the same name within <see cref="Debounce"/> is one application).
/// </summary>
public sealed class BuffWatcher
{
    /// <summary>The buffs that can be chosen.</summary>
    public static readonly string[] Names = ["구원", "근성", "결계의 주문", "동면", "빙설의 갑주", "명령: 대역", "강철 보호막", "대자연의 숨결", "강인함"];

    private static readonly Dictionary<uint, string> Effects = new()
    {
        [172700001] = "구원", [172700101] = "구원", [172700201] = "구원",
        [113800401] = "근성", [113800501] = "근성",
        [154100401] = "동면", [154100501] = "동면",   // 마도성, 7 s, on himself only (kind 13); no 100300001 with it; the damage on him stops for it, but he can end it himself earlier (no message for that)
        [152300401] = "빙설의 갑주", [152300501] = "빙설의 갑주",   // 마도성, 6 s, on himself (the damage on him fell by about 63 % in the recordings)
        [161700005] = "명령: 대역", [161700015] = "명령: 대역",   // 정령성, 6 s: the damage he takes is shared with his spirit (a hit about 58 % smaller, twice as many hits); lands on the spirit and on the player
        [151600401] = "강철 보호막",                                // 60 s, on himself: a shield (no change in the number of hits)
        [143500401] = "대자연의 숨결", [143500501] = "대자연의 숨결",   // 6 s / 10 s, on himself: no drop in the damage (a heal over time?), told as a defensive buff all the same
        [100200001] = "강인함", [100200101] = "강인함",   // 5 s / 7 s, no end message and no early refresh in the recordings (837 applications): the end is the time the message tells
        [184400401] = "결계의 주문", [184400501] = "결계의 주문",   // 호법성, 4 s (3 s + 1 s of the talent): the life does not go under 10 % (the hits go on, no drop in them)
    };

    public static readonly TimeSpan Debounce = TimeSpan.FromSeconds(1);

    /// <summary>A buff that is nearly over when I aim at the one who has it is not told (the sound would come after it ended (half a second)).</summary>
    public static readonly TimeSpan MinLeft = TimeSpan.FromSeconds(0.5);

    private sealed class Active { public DateTimeOffset Applied, Until; public bool Told; }

    private readonly Dictionary<(string Name, uint Target), Active> _active = [];
    private uint _lastAimed;

    /// <returns>The name of the buff when it just landed on the one I aim at (<paramref name="aimed"/>; 0 or null: none) or when I just aimed at an enemy that has it; null otherwise.</returns>
    public string? Observe(GameMessage message, uint? aimed, DateTimeOffset time, Func<uint, bool> isEnemy)
    {
        uint now = aimed ?? 0;
        bool aimChanged = now != _lastAimed;
        _lastAimed = now;
        if (message is DamageMessage { Stamp: >= 1541000000 and < 1542000000 } release && release.Source == release.Target && _active.TryGetValue(("동면", release.Target), out var ended) && ended.Until > time)
            ended.Until = time;   // 동면 ended by himself earlier: the heal he gets on himself (skill key 1541) comes at that moment, none when it runs out
        if (message is EffectAppliedMessage a && Effects.TryGetValue(a.EffectId, out var name))
        {
            if (_active.Count > 64) Prune(time);
            var until = time + TimeSpan.FromMilliseconds(a.DurationMs);
            if (_active.TryGetValue((name, a.Target), out var known) && time - known.Applied <= Debounce)
                known.Until = known.Until > until ? known.Until : until;           // the second effect of the same one
            else
                _active[(name, a.Target)] = known = new Active { Applied = time, Until = until };
            if (a.Target == now && !known.Told && isEnemy(a.Target))
            {
                known.Told = true;
                return name;
            }
            return null;
        }
        if (!aimChanged || now == 0 || !isEnemy(now)) return null;
        foreach (var n in Names)
            if (_active.TryGetValue((n, now), out var buff) && !buff.Told && buff.Until - time >= MinLeft)
            {
                buff.Told = true;
                return n;
            }
        return null;
    }

    /// <returns>The buffs (only the <paramref name="wanted"/> ones when given) that are on the enemy I aim at now with the time each has left (the shortest first): for the list window (ver2).</returns>
    public List<(string Name, double Left, double Total)> Snapshot(uint? aimed, DateTimeOffset time, Func<uint, bool> isEnemy, IReadOnlyCollection<string>? wanted = null)
    {
        var list = new List<(string, double, double)>();
        if (aimed is not uint now || now == 0 || !isEnemy(now)) return list;
        foreach (var n in Names)
            if ((wanted is null || wanted.Contains(n)) && _active.TryGetValue((n, now), out var buff) && buff.Until > time)
                list.Add((n, (buff.Until - time).TotalSeconds, Math.Max(0.1, (buff.Until - buff.Applied).TotalSeconds)));
        list.Sort((a, b) => a.Item2.CompareTo(b.Item2));
        return list;
    }

    private void Prune(DateTimeOffset time)
    {
        foreach (var key in _active.Where(x => x.Value.Until < time).Select(x => x.Key).ToList()) _active.Remove(key);
    }

    private readonly Dictionary<string, DateTimeOffset> _selfLast = [];

    /// <returns>The name of the buff when it just landed on me from another player (my own 구원 or 결계의 주문 on myself is not told: I know); null otherwise.</returns>
    public string? ObserveSelf(GameMessage message, uint? self, DateTimeOffset time)
    {
        if (self is not uint me || message is not EffectAppliedMessage a || a.Target != me || a.Source == me || !Effects.TryGetValue(a.EffectId, out var name)) return null;
        if (_selfLast.TryGetValue(name, out var last) && time - last <= Debounce) return null;
        _selfLast[name] = time;
        return name;
    }

    public void Clear()
    {
        _selfLast.Clear();
        _active.Clear();
        _lastAimed = 0;
    }
}
