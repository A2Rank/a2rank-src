using Aion2Meter.Protocol;
using System.Text.Json;

namespace Aion2Meter.Core;

/// <summary>
/// A cast of a member of my party as the relay passes it (docs/PARTY_COOLDOWN.md): the skill group, the level the skill had and the 재시전 감소 (percent) at the moment of the cast.
/// 0 is "level not known" (a skill with a fixed time).
/// </summary>
public sealed record RelayCast(uint Group, int Level, double Reduction)
{
    public string ToJson() => JsonSerializer.Serialize(new Dictionary<string, object> { ["s"] = Group, ["l"] = Level, ["r"] = Math.Round(Reduction, 1), ["v"] = 1 });

    /// <summary>Reads what the relay passed; null when it is not a cast of a skill of the table or the numbers are out of range.</summary>
    public static RelayCast? Parse(JsonElement cast)
    {
        try
        {
            if (cast.ValueKind != JsonValueKind.Object || !cast.TryGetProperty("s", out var s) || !s.TryGetUInt32(out uint group) || CooldownBoard.Find(group) is null) return null;
            int level = cast.TryGetProperty("l", out var l) && l.TryGetInt32(out int lv) ? lv : 0;
            double reduction = cast.TryGetProperty("r", out var r) && r.TryGetDouble(out double rd) ? rd : 0;
            if (level is < 0 or > 99 || reduction is < 0 or > 90 || double.IsNaN(reduction)) return null;
            return new RelayCast(group, level, reduction);
        }
        catch (InvalidOperationException) { return null; }
    }
}

/// <summary>The cooldowns of the members of my party, from the casts they sent: (member, skill) → when and with what level and reduction. The time is fixed when the cast arrives.</summary>
public sealed class PartyCooldownBoard
{
    private sealed record Entry(DateTimeOffset At, int Level, double Reduction, bool Estimated);

    /// <summary>The reduction taken for a member who does not use the app (his own is not known).</summary>
    public const double EstimatedReduction = 25;

    /// <summary>No skill of the table has a cooldown shorter than this, so a second sighting inside it is the same cast.</summary>
    public static readonly TimeSpan SameCast = TimeSpan.FromSeconds(10);
    private readonly Dictionary<(ulong Member, uint Group), Entry> _casts = [];

    /// <summary>A cast the member's own app sent: it replaces what was seen of him.</summary>
    public bool Observe(ulong member, RelayCast cast, DateTimeOffset now)
    {
        if (CooldownBoard.Find(cast.Group) is null) return false;
        _casts[(member, cast.Group)] = new Entry(now, cast.Level, cast.Reduction, false);
        _appUsers.Add(member);
        return true;
    }

    /// <summary>
    /// A cast of a member seen in the game (he may not use the app): his level and reduction are not known, so the default level and <see cref="EstimatedReduction"/> are taken. It does not replace a cast of his own app.
    /// <paramref name="started"/>: it is the start of a cast with a cast time (1C 38), not an effect that landed. A cast that is cut off is started again within seconds (the same player started 소환 부활 again 1.9 s, 3.5 s and 7.6 s later in
    /// the recordings), and one cast may be reported several times: the latest start counts. An effect lands on every target of one cast: the first counts and the others within <see cref="SameCast"/> are the same cast.
    /// </summary>
    public bool Observe(ulong member, uint group, DateTimeOffset now, bool started = false, int level = 0)
    {
        if (CooldownBoard.Find(group) is null) return false;
        if (_casts.TryGetValue((member, group), out var known) && now - known.At < SameCast && (!started || !known.Estimated)) return false;
        _casts[(member, group)] = new Entry(now, level, _reductions.GetValueOrDefault(member, EstimatedReduction), true);
        return true;
    }

    private readonly Dictionary<ulong, double> _reductions = [];
    private readonly HashSet<ulong> _appUsers = [];

    /// <summary>His own app sent a cast: his real reduction comes with it, the official page is not needed.</summary>
    public bool UsesApp(ulong member) => _appUsers.Contains(member);

    /// <summary>The reduction of a member who does not use the app, read from his page of the official character search: it takes the place of the fixed estimate, also for his casts that were seen already.</summary>
    public void SetReduction(ulong member, double percent)
    {
        percent = Math.Clamp(percent, 0, 90);
        _reductions[member] = percent;
        foreach (var key in _casts.Where(c => c.Key.Member == member && c.Value.Estimated).Select(c => c.Key).ToList())
            _casts[key] = _casts[key] with { Reduction = percent };
    }

    public bool KnowsReduction(ulong member) => _reductions.ContainsKey(member);

    /// <summary>A member's cast that was seen start was cut off: no cooldown runs (only a cast seen in the game, not one his own app sent after it was done).</summary>
    public void Cancel(ulong member, uint group, DateTimeOffset now)
    {
        if (_casts.TryGetValue((member, group), out var e) && e.Estimated && Math.Abs((now - e.At).TotalSeconds) < 5) _casts.Remove((member, group));
    }

    /// <summary>Seconds left (0 = ready) and the whole time of every cast, named "skill (name)"; casts of members who left (not in <paramref name="names"/>) are left out.</summary>
    public List<(string Name, double Left, double Total)> Snapshot(DateTimeOffset now, IReadOnlyDictionary<ulong, string> names, IReadOnlyCollection<uint>? hidden = null, bool plain = false)
    {
        var list = new List<(string, double, double)>();
        foreach (var skill in CooldownBoard.Skills)
        {
            if (hidden?.Contains(skill.Group) == true) continue;
            foreach (var ((member, group), entry) in _casts.Where(c => c.Key.Group == skill.Group).OrderBy(c => c.Value.At))
            {
                if (!names.TryGetValue(member, out string? name)) continue;
                double total = skill.After(entry.Level > 0 ? entry.Level : skill.DefaultLevel, entry.Reduction);
                list.Add((plain ? $"{skill.Name}{(entry.Estimated ? " (추정)" : "")}" : $"{skill.Name} ({Label(name, member, names)}{(entry.Estimated ? "·추정" : "")})", Math.Max(0, (entry.At - now).TotalSeconds + total), total));
            }
        }
        return list;
    }

    /// <summary>Drops the casts that began before <paramref name="before"/> (no skill rests longer than that), so a board that watches everybody in view does not grow.</summary>
    public void Forget(DateTimeOffset before)
    {
        foreach (var key in _casts.Where(c => c.Value.At < before).Select(c => c.Key).ToList()) _casts.Remove(key);
    }

    /// <summary>The short name: the first two characters, three (and so on) while another member of the party starts the same; the whole name at the end; "??" while the name is not known.</summary>
    public static string Label(string name, ulong member, IReadOnlyDictionary<ulong, string> names)
    {
        if (name.Length == 0) return "??";
        for (int length = Math.Min(2, name.Length); length < name.Length; length++)
        {
            string prefix = name[..length];
            if (!names.Any(n => n.Key != member && n.Value.Length >= length && n.Value[..length] == prefix)) return prefix;
        }
        return name;
    }

    public void Clear() { _casts.Clear(); _reductions.Clear(); _appUsers.Clear(); }
}

/// <summary>
/// Which cast of a skill of the table the game shows of another player: the start of a skill with a cast time (<see cref="OtherCastMessage"/>) or an effect of the skill landing (2A 38; its id is the skill's key times 10 plus a number, so id / 100000 is the group).
/// One cast may show several times (a 구원 lands on everybody it reaches): the board counts them once.
/// </summary>
public static class OtherCasts
{
    /// <returns>The entity and the group of the skill whose cast was cut off.</returns>
    public static (uint Entity, uint Group)? CanceledOf(GameMessage message) =>
        message is CastCanceledMessage c && c.Entity != 0 && CooldownBoard.Find(c.SkillId / 10000) is not null ? (c.Entity, c.SkillId / 10000) : null;

    /// <returns>The player entity and the group of the skill (Started: the start of a cast, not an effect; Level: the skill level the start message carries, 0 for an effect), null when the message is no such sign.</returns>
    public static (uint Entity, uint Group, bool Started, int Level)? Of(GameMessage message, uint self)
    {
        switch (message)
        {
            case OtherCastMessage c when c.Entity != 0 && c.Entity != self && CooldownBoard.Find(c.SkillId / 10000) is not null:
                return (c.Entity, c.SkillId / 10000, true, c.Level);
            case EffectAppliedMessage a when a.Source != 0 && a.Source != self && a.EffectId >= 100_000_000 && a.Kind == 19 && CooldownBoard.Find(a.EffectId / 100000) is { } found && (found.Group != 1002 || a.Target == a.Source):   // (1002 = 강인함: only the one a player puts on himself)
                return (a.Source, a.EffectId / 100000, false, 0);
            default:
                return null;
        }
    }
}
