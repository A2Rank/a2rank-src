using Aion2Meter.Protocol;

namespace Aion2Meter.Core;

/// <summary>
/// The cooldowns of my own skills. The server tells that I used a skill (<see cref="SkillCastMessage"/>) but not how long it must rest: the time is the base time of the skill (a table here)
/// shortened by my 재시전 시간 감소 (what the user types in the settings: the game's stat sheet does not carry it, 2026-12-07).
/// </summary>
public sealed class CooldownBoard
{
    /// <summary>A followed skill: the base cooldown at level 1 and what each further level takes off (seconds), before the reduction. The id is the group of the skill (the cast id / 10000: 17270052 is 구원).</summary>
    public sealed record TrackedSkill(uint Group, string Name, double Seconds, double PerLevel = 0, int DefaultLevel = 1, int BelowLevel = 0, double BelowSeconds = 0)
    {
        /// <summary>The time with the reduction (percent) taken off.</summary>
        public double After(int level, double reductionPercent) => Math.Max(0, At(level) * (1 - Math.Clamp(reductionPercent, 0, 90) / 100));

        /// <summary>BelowLevel/BelowSeconds: under that level the skill rests that long instead (질풍의 권능: 120 s under level 5, 90 s from there).</summary>
        public double At(int level) => level < BelowLevel ? BelowSeconds : Math.Max(1, Seconds - PerLevel * (Math.Max(1, level) - 1));
    }

    /// <summary>The skills only the window of the aimed player shows (the party window leaves them out): 근성, 동면, 명령: 대역, 충격 해제.</summary>
    public static readonly IReadOnlySet<uint> AimedOnly = new HashSet<uint> { 1138, 1541, 1617, 1002 };

    /// <summary>The skills that are followed. 소환 부활 and 구원 get 2 s shorter per level (the user, 2026-12-07: 120 s and 150 s at level 1); the default level is used until the skill list tells the real one.</summary>
    public static readonly IReadOnlyList<TrackedSkill> Skills =
    [
        new(1742, "유스티엘의 권능", 60),
        new(1739, "소환 부활", 120, 2, 20),
        new(1727, "구원", 150, 2, 20),
        new(1232, "네자칸의 방패", 60),
        new(1225, "전우 보호", 120),
        new(1824, "차단의 권능", 90),
        new(1825, "질풍의 권능", 90, 0, 25, 5, 120),
        new(1844, "결계의 주문", 180, 2, 20),
        new(1138, "근성", 150, 2, 20),   // 2:30 at level 1, 2 s less per level (1:52 at 20); the user, 2026-12-07
        new(1541, "동면", 180, 2, 20),   // 3 min at level 1 (the user, 2026-12-07), 2 s less per level
        new(1617, "명령: 대역", 60),   // 1 min at every level (the user, 2026-12-07)
        new(1002,"충격 해제 (강인함)", 60, 1, 20),   // 60 s at level 1, 1 s less per level (41 s at 20); seen as the 강인함 it puts on the caster (effect 1002000xx / 1002001xx, 5 s or 7 s); 41 s at level 20 (the user, 2026-12-07); the reduction applies, only other recast-shortening skills do not touch it
    ];

    private readonly Dictionary<uint, (DateTimeOffset At, double? Reduction)> _castAt = [];
    private readonly Dictionary<uint, int> _levels = [];

    /// <returns>I used one of the followed skills just now.</returns>
    /// <param name="reductionPercent">My reduction at this moment: the cooldown is fixed by it when the skill is used (a later change, e.g. the 20 % that 질풍의 권능 gives right after its own cast, does not touch a cooldown that already runs).</param>
    public bool Observe(GameMessage message, DateTimeOffset time, double? reductionPercent = null)
    {
        if (message is SkillLevelsMessage list)
        {
            foreach (var (id, level) in list.Levels) _levels[id / 10000] = level;
            return false;
        }
        if (message is not SkillCastMessage cast || !Skills.Any(s => s.Group == cast.SkillId / 10000)) return false;
        _castAt[cast.SkillId / 10000] = (time, reductionPercent);
        return true;
    }

    /// <summary>My cast was cut off right after it started (<see cref="CastCanceledMessage"/>): no cooldown runs.</summary>
    public void Cancel(uint group, DateTimeOffset time)
    {
        if (_castAt.TryGetValue(group, out var cast) && Math.Abs((time - cast.At).TotalSeconds) < 5) _castAt.Remove(group);
    }

    public static TrackedSkill? Find(uint group) => Skills.FirstOrDefault(s => s.Group == group);

    /// <summary>The level the start of my own cast carries (<see cref="OtherCastMessage"/> with my entity): it is the real level of the skill, whatever the skill list said last.</summary>
    public void NoteLevel(uint group, int level)
    {
        if (Find(group) is not null && level is > 0 and < 100) _levels[group] = level;
    }

    /// <summary>The level my skill has now (the default until the game told).</summary>
    public int LevelOf(TrackedSkill skill) => _levels.GetValueOrDefault(skill.Group, skill.DefaultLevel);

    /// <summary>The cooldown of a skill with the reduction (percent) taken off.</summary>
    public double Total(TrackedSkill skill, double reductionPercent) =>
        skill.After(_levels.GetValueOrDefault(skill.Group, skill.DefaultLevel), reductionPercent);

    /// <summary>The skills used since the start: seconds left (0 = ready) and the whole time, in the order of the table, without the skills the user hides (by group).</summary>
    public List<(string Name, double Left, double Total)> Snapshot(DateTimeOffset now, double reductionPercent, IReadOnlyCollection<uint>? hidden = null)
    {
        var list = new List<(string, double, double)>();
        foreach (var skill in Skills)
        {
            if (hidden?.Contains(skill.Group) == true || !_castAt.TryGetValue(skill.Group, out var cast)) continue;
            var at = cast.At;
            double total = Total(skill, cast.Reduction ?? reductionPercent);
            list.Add((skill.Name, Math.Max(0, (at - now).TotalSeconds + total), total));
        }
        return list;
    }

    /// <summary>
    /// My 재시전 시간 감소 (percent) from the stat sheet: it is the sum of two stats, 385 (negative, e.g. -1470 = 14.70) and 215 (e.g. 1000 = 10.00); the game shows their sum as -24.7%.
    /// Four sheets with the value read off the stat window agreed (2026-12-07: 29.2, 24.7, 19.7, 25.2); null when the sheet has neither.
    /// </summary>
    public const int StatA = 385, StatB = 215;

    public static double? ReductionOf(StatsMessage stats)
    {
        bool a = stats.Values.TryGetValue(385, out var first), b = stats.Values.TryGetValue(215, out var second);
        if (!a && !b) return null;
        return Math.Clamp((-first + second) / 100.0, 0, 90);
    }

    public void Clear() { _castAt.Clear(); _levels.Clear(); }
}

/// <summary>
/// Follows my 재시전 시간 감소: the stat sheet that comes when I enter a zone (<see cref="StatsMessage"/>) sets it, and the changes that come later (<see cref="StatChangeMessage"/>, e.g. when I change
/// equipment) keep it up to date without leaving the zone.
/// </summary>
public sealed class ReductionTracker
{
    private int _first, _second;
    private bool _known;

    /// <summary>The reduction in percent, null until a stat sheet came.</summary>
    public double? Percent => _known ? Math.Clamp((-_first + _second) / 100.0, 0, 90) : null;

    /// <returns>The value changed.</returns>
    public bool Observe(GameMessage message, uint self)
    {
        double? before = Percent;
        switch (message)
        {
            case StatsMessage sheet:
                _first = sheet.Values.GetValueOrDefault(CooldownBoard.StatA);
                _second = sheet.Values.GetValueOrDefault(CooldownBoard.StatB);
                _known = true;
                break;
            case StatChangeMessage change when _known && self != 0 && change.Entity == self:
                foreach (var (id, value) in change.Changes)
                {
                    if (id == CooldownBoard.StatA) _first = value;
                    else if (id == CooldownBoard.StatB) _second = value;
                }
                break;
        }
        return Percent != before;
    }

    public void Clear() { _known = false; _first = _second = 0; }
}
