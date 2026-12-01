namespace Aion2Meter.Core;

/// <summary>The two field bosses with a timer: 감시자 카이라 and 정령왕 아그로, both at fixed game hours.</summary>
public static class FieldBosses
{
    /// <summary>The game's clock (Korea, no daylight saving): the fixed hours below are in this time.</summary>
    public static readonly TimeSpan GameOffset = TimeSpan.FromHours(9);

    private static readonly int[] KairaHours = [1, 9, 13, 21];
    private static readonly int[] AgroHours = [9, 21];

    /// <summary>The next 감시자 카이라 after <paramref name="now"/>: 01, 09, 13 or 21 o'clock game time (fixed by the game since 2026-11).</summary>
    public static DateTimeOffset NextKaira(DateTimeOffset now) => NextAt(KairaHours, now);

    /// <summary>The next 정령왕 아그로 after <paramref name="now"/>: 09 or 21 o'clock game time (it used to be 12 hours after it was taken).</summary>
    public static DateTimeOffset NextAgro(DateTimeOffset now) => NextAt(AgroHours, now);

    /// <summary>The last 감시자 카이라 spawn at or before <paramref name="now"/> (for the alert at the spawn time itself, which comes just after it).</summary>
    public static DateTimeOffset PreviousKaira(DateTimeOffset now) => PreviousAt(KairaHours, now);

    /// <summary>The last 정령왕 아그로 spawn at or before <paramref name="now"/>.</summary>
    public static DateTimeOffset PreviousAgro(DateTimeOffset now) => PreviousAt(AgroHours, now);

    // 시공: every day at 02, 05, 08 ... 23 o'clock game time (every 3 hours); 균열 지대: Tuesday and Thursday at 22:00 game time
    private static readonly int[] SigongHours = [2, 5, 8, 11, 14, 17, 20, 23];
    private static readonly WeeklyRule RiftRule = new([2, 4], new TimeSpan(22, 0, 0));

    public static DateTimeOffset NextSigong(DateTimeOffset now) => NextAt(SigongHours, now);
    public static DateTimeOffset PreviousSigong(DateTimeOffset now) => PreviousAt(SigongHours, now);
    public static DateTimeOffset NextRift(DateTimeOffset now) => RiftRule.Next(now);
    public static DateTimeOffset PreviousRift(DateTimeOffset now) => RiftRule.Previous(now);

    private static DateTimeOffset PreviousAt(int[] hours, DateTimeOffset now)
    {
        var game = now.ToOffset(GameOffset);
        DateTimeOffset? best = null;
        foreach (int day in new[] { -1, 0 })
            foreach (int hour in hours)
            {
                var at = new DateTimeOffset(game.Year, game.Month, game.Day, hour, 0, 0, GameOffset).AddDays(day);
                if (at <= now && (best is null || at > best)) best = at;
            }
        return best!.Value;
    }

    private static DateTimeOffset NextAt(int[] hours, DateTimeOffset now)
    {
        var game = now.ToOffset(GameOffset);
        foreach (int hour in hours)
        {
            var at = new DateTimeOffset(game.Year, game.Month, game.Day, hour, 0, 0, GameOffset);
            if (at > now) return at;
        }
        return new DateTimeOffset(game.Year, game.Month, game.Day, hours[0], 0, 0, GameOffset).AddDays(1);
    }
}

/// <summary>One alert: the boss, the spawn it is about, and how many minutes are left.</summary>
public sealed record BossAlert(string Boss, DateTimeOffset Spawn, int MinutesBefore)
{
    /// <summary>The name the 아티쟁 goes under in alerts (it has no boss, so its time says "시작" instead of "등장").</summary>
    public const string ArtifactName = "아티쟁";
    public const string NahmaName = "나흐마";
    public const string SigongName = "시공";
    public const string RiftName = "균열 지대";

    /// <summary>Contents that "start" (the alert at the time itself says 시작) rather than a boss that appears (등장).</summary>
    private static readonly string[] StartNames = [ArtifactName, SigongName, RiftName];

    public string Text => MinutesBefore == 0 ? $"{Boss} {(StartNames.Contains(Boss) ? "시작" : "등장")} ({Spawn.ToOffset(FieldBosses.GameOffset):HH:mm})" : $"{Boss} {MinutesBefore}분 전 ({Spawn.ToOffset(FieldBosses.GameOffset):HH:mm})";
}

/// <summary>Tells when a boss alert is due: at each chosen number of minutes (10, 5, 1) before a spawn, and at the spawn time itself (0), each once per spawn (an app started inside the window gets only the latest one).</summary>
public sealed class BossAlerts
{
    /// <summary>What the user can pick: minutes before a spawn.</summary>
    public static readonly int[] Choices = [10, 5, 1, 0];   // 0: at the spawn time itself

    public static readonly int[] Default = [10, 5];

    /// <summary>How late after a spawn its "등장" alert may still come (the app asks once a second).</summary>
    private static readonly TimeSpan SpawnGrace = TimeSpan.FromSeconds(30);

    private readonly HashSet<(string Boss, long Spawn, int Minutes)> _fired = [];

    /// <param name="spawns">The next spawn per boss name (null: not known / switched off).</param>
    public List<BossAlert> Poll(IEnumerable<(string Boss, DateTimeOffset? Spawn)> spawns, DateTimeOffset now, IEnumerable<int> minutesBefore)
    {
        var chosen = minutesBefore.Where(Choices.Contains).Distinct().OrderByDescending(x => x).ToArray();   // largest first
        var due = new List<BossAlert>();
        foreach (var (boss, spawn) in spawns)
        {
            if (spawn is not { } at) continue;
            if (at <= now)
            {
                // the spawn time itself: a spawn that has just passed (within 30 s) is told once
                if (chosen.Contains(0) && now - at <= SpawnGrace && _fired.Add((boss, at.ToUnixTimeSeconds(), 0))) due.Add(new BossAlert(boss, at, 0));
                continue;
            }
            int pending = -1;
            foreach (int minutes in chosen.Where(m => m > 0))
            {
                if (now < at - TimeSpan.FromMinutes(minutes)) continue;
                if (_fired.Add((boss, at.ToUnixTimeSeconds(), minutes))) pending = minutes;   // the later threshold replaces the earlier one
            }
            // an alert that comes late (app started, threshold switched on inside the window) says the minutes that really are left
            if (pending > 0)
            {
                var left = at - now;
                bool late = left < TimeSpan.FromMinutes(pending) - TimeSpan.FromSeconds(3);
                if (late && left <= TimeSpan.FromMinutes(1) && chosen.Contains(0)) continue;   // the spawn's own alert comes within a minute: one ring, not "1분 전" and then the spawn
                due.Add(new BossAlert(boss, at, Math.Min(pending, Math.Max(1, (int)Math.Ceiling(left.TotalMinutes)))));
            }
        }
        // keep the set small: spawns long gone
        _fired.RemoveWhere(f => f.Spawn < now.ToUnixTimeSeconds() - 3600);
        return due;
    }
}
