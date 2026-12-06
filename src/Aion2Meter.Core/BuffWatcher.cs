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
    public static readonly string[] Names = ["구원", "근성", "결계의 주문", "동면", "빙설의 갑주", "명령: 대역", "강철 보호막", "대자연의 숨결", "강인함", "전우 보호", "네자칸의 방패", "차단의 권능", "이중 갑옷", "고결의 갑주", "균형의 갑옷", "지켈의 축복", "착취", "돌격 자세", "파동의 갑주"];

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
        [122500402] = "전우 보호",                                  // 수호성, 6 s on himself (2026-12-07, in the recording of the cast: its effect on the caster)
        [123200003] = "네자칸의 방패", [123200004] = "네자칸의 방패", [123200005] = "네자칸의 방패",   // 수호성, 5 s on himself (123200003 seen at the cast)
        [182400301] = "차단의 권능", [182400401] = "차단의 권능", [182400501] = "차단의 권능",       // 호법성, 20 s on the caster and the party near him: a shield and +15 % defence
        [121900201] = "이중 갑옷", [121900401] = "이중 갑옷",                                  // 수호성, 14.5 s on himself (121900201 seen at the cast, 2026-12-07)
        [122300401] = "고결의 갑주", [122300501] = "고결의 갑주",                              // 수호성, 120 s on himself (122300401 seen at the cast)
        [111300001] = "균형의 갑옷",                                                          // 검성, 10 s on himself (2026-12-07, by the order of the casts; the screen says 충격계 저항 50 %)
        [112500001] = "지켈의 축복", [112500401] = "지켈의 축복", [112500501] = "지켈의 축복",  // 검성, 10 s on himself (112500001 seen at the cast)
        [113400271] = "착취", [113400571] = "착취",                                           // what 흡혈의 검 gives for 30 s to the caster and his party (the skill is named by the effect that stays)
        [114000101] = "돌격 자세", [114000501] = "돌격 자세",                                  // 검성, 12 s on himself (114000101 seen at the cast)
        [114100001] = "파동의 갑주", [114100401] = "파동의 갑주", [114100501] = "파동의 갑주",   // 검성, 10 s on himself (114100001 seen at the cast)
        [184400401] = "결계의 주문", [184400501] = "결계의 주문",   // 호법성, 4 s (3 s + 1 s of the talent): the life does not go under 10 % (the hits go on, no drop in them)
    };


    public static readonly TimeSpan Debounce = TimeSpan.FromSeconds(1);

    /// <summary>The same buff landing again while the first runs, or within this time after its end (the end message of a replaced one may come first), is a renewal.</summary>
    public static readonly TimeSpan RenewWindow = TimeSpan.FromSeconds(0.5);

    /// <summary>A buff that is nearly over when I aim at the one who has it is not told (the sound would come after it ended (half a second)).</summary>
    public static readonly TimeSpan MinLeft = TimeSpan.FromSeconds(0.5);

    /// <summary>The game shows a buff about 0.3 s longer than its message says (the message comes before the client applies it): the list window counts that on.</summary>
    public static readonly TimeSpan DisplayLag = TimeSpan.FromSeconds(0.3);

    /// <summary>The buff a defensive effect id stands for, or null.</summary>
    public static string? NameOf(uint effectId) => Effects.TryGetValue(effectId, out var n) ? n : null;

    private sealed class Active { public DateTimeOffset Applied, Until; public bool Told; public HashSet<uint> Handles = []; }

    private readonly Dictionary<(string Name, uint Target), Active> _active = [];
    private readonly Dictionary<(uint Target, uint Handle), Active> _byHandle = [];   // the handle of an effect (2A 38) -> its buff: the end message (2C 38) names the handle
    private uint _lastAimed;

    // The time in an effect message is the END of the effect on the server's clock (checked on 20 durations from 50 ms to 6 s: stamp - arrival - duration is the same 1.52 s, +-0.06 s, for all of them).
    // The server clock is some seconds off mine, so that number is estimated from the effects that come (the middle of the last ones); with it the time left of a buff that was already running when its player came into view is known.
    private readonly Queue<long> _skews = new();
    private const int SkewSamples = 40, SkewNeeded = 8;

    private void LearnSkew(EffectAppliedMessage a, DateTimeOffset time)
    {
        if (a.StartMs is < 1_700_000_000_000 or > 2_100_000_000_000 || a.DurationMs is 0 or > 3_600_000) return;
        _skews.Enqueue(a.StartMs - time.ToUnixTimeMilliseconds() - a.DurationMs);
        while (_skews.Count > SkewSamples) _skews.Dequeue();
    }

    /// <returns>When an effect with this end stamp ends by my clock, or null while the clock of the server is not known well enough.</returns>
    private DateTimeOffset? EndOf(long stampMs)
    {
        if (_skews.Count < SkewNeeded || stampMs < 1_700_000_000_000) return null;
        var sorted = _skews.Order().ToArray();
        return DateTimeOffset.FromUnixTimeMilliseconds(stampMs - sorted[sorted.Length / 2]);
    }

    /// <returns>The name of the buff when it just landed on the one I aim at (<paramref name="aimed"/>; 0 or null: none) or when I just aimed at an enemy that has it; null otherwise.</returns>
    public string? Observe(GameMessage message, uint? aimed, DateTimeOffset time, Func<uint, bool> isEnemy)
    {
        uint now = aimed ?? 0;
        bool aimChanged = now != _lastAimed;
        _lastAimed = now;
        if (message is DamageMessage { Stamp: >= 1541000000 and < 1542000000 } release && release.Source == release.Target && _active.TryGetValue(("동면", release.Target), out var ended) && ended.Until > time)
            ended.Until = time - DisplayLag;   // 동면 ended by himself earlier: the heal he gets on himself (skill key 1541) comes at that moment, none when it runs out
        if (message is EffectAppliedMessage learning) LearnSkew(learning, time);
        if (message is EffectEndedMessage endMessage)
        {
            // 2C 38: the time is up (3.0 s after a 3 s effect), or the effect is gone earlier (a dispel, a new application of the same, he ended it himself): reason 01 is the first, 07 / 10 / 12 / 13 the others in the recordings
            foreach (var (handle, _) in endMessage.Ended)
                if (_byHandle.Remove((endMessage.Target, handle), out var gone) && gone.Handles.Remove(handle) && gone.Handles.Count == 0 && gone.Until > time)
                    gone.Until = time;
            return null;
        }
        if (message is IdentityMessage { Effects: { Count: > 0 } carried } arrived)
        {
            // a player who comes into view with buffs on him (cast out of his and my view): the time left comes from the end stamp in the message (see LearnSkew); until the clock of the server is known the whole
            // time is taken as the most it can be, and the end message (2C 38) takes it off when it is over. Not told by sound in that case (it may be nearly over).
            foreach (var fx in carried)
            {
                if (!Effects.TryGetValue(fx.EffectId, out var carriedName) || fx.Handle == 0 || _byHandle.ContainsKey((arrived.Entity, fx.Handle))) continue;
                if (_active.TryGetValue((carriedName, arrived.Entity), out var have) && have.Until > time) { have.Handles.Add(fx.Handle); _byHandle[(arrived.Entity, fx.Handle)] = have; continue; }
                var most = time + TimeSpan.FromMilliseconds(fx.DurationMs);
                var known = EndOf(fx.StartMs);
                bool exact = known is { } k && k <= most + TimeSpan.FromSeconds(1);   // (a stamp that is later than the whole time cannot be)
                if (exact && known!.Value <= time) continue;                         // already over
                var estimated = new Active { Applied = time, Until = exact ? (known!.Value < most ? known.Value : most) : most, Told = !exact };
                estimated.Handles.Add(fx.Handle);
                _active[(carriedName, arrived.Entity)] = estimated;
                _byHandle[(arrived.Entity, fx.Handle)] = estimated;
            }
            return null;
        }
        if (message is EffectAppliedMessage a && Effects.TryGetValue(a.EffectId, out var name))
        {
            if (_active.Count > 64) Prune(time);
            var until = time + TimeSpan.FromMilliseconds(a.DurationMs);
            if (_active.TryGetValue((name, a.Target), out var known) && time - known.Applied <= Debounce)
                known.Until = known.Until > until ? known.Until : until;           // the second effect of the same one
            else
            {
                // the same buff landing again while the first still runs is a renewal (it replaces the first: the end message of that one comes with it): no new sound
                bool renewal = _active.TryGetValue((name, a.Target), out var running) && running.Until > time - RenewWindow;
                _active[(name, a.Target)] = known = new Active { Applied = time, Until = until, Told = renewal };
            }
            if (a.Handle != 0) { known.Handles.Add(a.Handle); _byHandle[(a.Target, a.Handle)] = known; }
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
            if ((wanted is null || wanted.Contains(n)) && _active.TryGetValue((n, now), out var buff) && buff.Until + DisplayLag > time)
                list.Add((n, (buff.Until + DisplayLag - time).TotalSeconds, Math.Max(0.1, (buff.Until + DisplayLag - buff.Applied).TotalSeconds)));
        list.Sort((a, b) => a.Item2.CompareTo(b.Item2));
        return list;
    }

    private void Prune(DateTimeOffset time)
    {
        foreach (var key in _active.Where(x => x.Value.Until < time).Select(x => x.Key).ToList()) _active.Remove(key);
        foreach (var key in _byHandle.Where(x => x.Value.Until < time).Select(x => x.Key).ToList()) _byHandle.Remove(key);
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
        _byHandle.Clear();
        _skews.Clear();
        _lastAimed = 0;
    }
}
