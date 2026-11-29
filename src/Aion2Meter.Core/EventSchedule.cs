using System.Globalization;
using System.Text.Json;
using Aion2Meter.Protocol;

namespace Aion2Meter.Core;

/// <summary>A weekly event: on these weekdays (0 = Sunday ... 6 = Saturday, like <see cref="DayOfWeek"/>) at this time of day, game (Korean) time.</summary>
public sealed record WeeklyRule(int[] Days, TimeSpan Time)
{
    /// <summary>The last start at or before <paramref name="now"/>.</summary>
    public DateTimeOffset Previous(DateTimeOffset now)
    {
        var offset = FieldBosses.GameOffset;
        var game = now.ToOffset(offset);
        for (int d = 0; d <= 7; d++)
        {
            var day = game.Date.AddDays(-d);
            if (!Days.Contains((int)day.DayOfWeek)) continue;
            var at = new DateTimeOffset(day + Time, offset);
            if (at <= now) return at;
        }
        return now.AddDays(-7);
    }

    /// <summary>The first start after <paramref name="now"/>.</summary>
    public DateTimeOffset Next(DateTimeOffset now)
    {
        var offset = FieldBosses.GameOffset;
        var game = now.ToOffset(offset);
        for (int d = 0; d <= 7; d++)
        {
            var day = game.Date.AddDays(d);
            if (!Days.Contains((int)day.DayOfWeek)) continue;
            var at = new DateTimeOffset(day + Time, offset);
            if (at > now) return at;
        }
        return now.AddDays(7);   // (no weekday at all: not a rule that can be made from the file)
    }
}

/// <summary>What the update note says about one server: when the 아티팩트 점령전 and when 수호신장 나흐마 start each week.</summary>
public sealed record ServerRules(WeeklyRule Artifact, WeeklyRule Nahma);

/// <summary>
/// The default times from the update notes (the server reads the note on Wednesday morning, 05:00-06:00, and hands the table to the apps):
/// {"v":1,"week":"2026-12-02","table_week":"2026-11-25","servers":{"시엘":{"a":{"d":[3,6],"t":"22:30"},"n":{"d":[5,0],"t":"22:30"}}, ...}}.
/// The table only comes with a server rematch (every two or three weeks). "week" is the last Wednesday whose note was read and confirmed the table (it had it, or it was out
/// without one: nothing changed); "table_week" the Wednesday of the note that has the table. When the times can be used: <see cref="UsableIn"/>; else the game's own times are waited for.
/// </summary>
public sealed class ScheduleDefaults
{
    public DateOnly Week { get; }
    public IReadOnlyDictionary<string, ServerRules> Servers { get; }

    /// <summary>The Wednesday of the game week of the note that has this table (the table is in force from then on); null when the file does not say.</summary>
    public DateOnly? TableWeek { get; }

    /// <summary>When the server last read the notes and found this table still valid (the "checked" of the file); null when it does not say.</summary>
    public DateTimeOffset? Checked { get; }

    public ScheduleDefaults(DateOnly week, IReadOnlyDictionary<string, ServerRules> servers, DateTimeOffset? checkedAt = null, DateOnly? tableWeek = null) => (Week, Servers, Checked, TableWeek) = (week, servers, checkedAt, tableWeek);

    /// <summary>
    /// Can these times be used in the game week that starts on <paramref name="thisWeek"/> (a Wednesday)? The server rematch that brings a new table comes every 2 to 3 weeks
    /// (<see cref="Weekly.RematchMinDays"/>, <see cref="Weekly.RematchMaxDays"/>; the player's rule, 11/11 and 11/25 fit it): until the 2 weeks are over the table cannot have changed, in the week after
    /// they are (and the one after) it is used only when the note of the week was read (<see cref="Week"/>: no new table came with it), and after the 3 weeks a newer table must exist that we do not have.
    /// </summary>
    public bool UsableIn(DateOnly thisWeek)
    {
        if (TableWeek is not { } table) return Week == thisWeek;
        int age = thisWeek.DayNumber - table.DayNumber;
        if (age < 0) return false;
        if (age < Weekly.RematchMinDays) return true;
        if (age < Weekly.RematchMaxDays) return Week == thisWeek;
        return false;
    }

    /// <summary>The rules for a server (by its name, as in the note), or null.</summary>
    public ServerRules? Of(string? serverName) => serverName is not null && Servers.TryGetValue(serverName, out var rules) ? rules : null;

    /// <summary>Reads the file; anything that is not what is expected (not a time of the evening, no weekday) gives null: a wrong default is worse than none.</summary>
    public static ScheduleDefaults? Parse(string? json)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(json)) return null;
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("week", out var w) || w.ValueKind != JsonValueKind.String
                || !DateOnly.TryParseExact(w.GetString(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var week)
                || !root.TryGetProperty("servers", out var servers) || servers.ValueKind != JsonValueKind.Object) return null;
            var map = new Dictionary<string, ServerRules>();
            foreach (var s in servers.EnumerateObject())
                if (Rule(s.Value, "a") is { } a && Rule(s.Value, "n") is { } n) map[s.Name] = new ServerRules(a, n);
            DateOnly? tableWeek = root.TryGetProperty("table_week", out var tw) && tw.ValueKind == JsonValueKind.String
                && DateOnly.TryParseExact(tw.GetString(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsedTable) ? parsedTable : null;
            DateTimeOffset? checkedAt = root.TryGetProperty("checked", out var c) && c.ValueKind == JsonValueKind.String && DateTimeOffset.TryParse(c.GetString(), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var parsedAt) ? parsedAt : null;
            return map.Count == 0 ? null : new ScheduleDefaults(week, map, checkedAt, tableWeek);
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException or FormatException) { return null; }
    }

    private static WeeklyRule? Rule(JsonElement server, string name)
    {
        if (!server.TryGetProperty(name, out var r) || r.ValueKind != JsonValueKind.Object || !r.TryGetProperty("d", out var d) || d.ValueKind != JsonValueKind.Array
            || !r.TryGetProperty("t", out var t) || !TimeSpan.TryParseExact(t.GetString(), @"hh\:mm", CultureInfo.InvariantCulture, out var time)
            || time < TimeSpan.FromHours(6) || time >= TimeSpan.FromHours(24)) return null;
        var days = d.EnumerateArray().Where(x => x.ValueKind == JsonValueKind.Number && x.TryGetInt32(out _)).Select(x => x.GetInt32()).Where(x => x is >= 0 and <= 6).Distinct().ToArray();
        return days.Length is 0 or > 7 ? null : new WeeklyRule(days, time);
    }
}

public static class Weekly
{
    /// <summary>A server rematch (a new table of times in the update note) comes every 2 to 3 weeks.</summary>
    public const int RematchMinDays = 14, RematchMaxDays = 21;

    /// <summary>The start of this game week: the last Wednesday 05:00 (game time) at or before <paramref name="now"/>. The update note comes out on Wednesday morning, the game's times can change then:
    /// times told before it are not used after it until they are told again.</summary>
    public static DateTimeOffset Start(DateTimeOffset now)
    {
        var offset = FieldBosses.GameOffset;
        var game = now.ToOffset(offset);
        var day = game.Date;
        while (day.DayOfWeek != DayOfWeek.Wednesday) day = day.AddDays(-1);
        var start = new DateTimeOffset(day.AddHours(5), offset);
        return start <= now ? start : start.AddDays(-7);
    }

    /// <summary>The last 05:00 (game time) at or before <paramref name="now"/>: the server reads the update notes every morning from then on (05:00-10:00).</summary>
    public static DateTimeOffset LastRead(DateTimeOffset now)
    {
        var offset = FieldBosses.GameOffset;
        var game = now.ToOffset(offset);
        var at = new DateTimeOffset(game.Date.AddHours(5), offset);
        return at <= now ? at : at.AddDays(-1);
    }

    /// <summary>The Wednesday that starts the week (what "week" in the defaults file names).</summary>
    public static DateOnly WeekOf(DateTimeOffset now) => DateOnly.FromDateTime(Start(now).ToOffset(FieldBosses.GameOffset).Date);
}
