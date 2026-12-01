using Aion2Meter.Core;
using Aion2Meter.Protocol;
using Xunit;

namespace Aion2Meter.Tests;

/// <summary>Field boss timers: the 01 91 message of the map's boss list (docs/PROTOCOL.md) and the alert schedule.</summary>
public class FieldBossTests
{

    private static DateTimeOffset Game(int month, int day, int hour, int minute, int second = 0) =>
        new(2026, month, day, hour, minute, second, FieldBosses.GameOffset);

    [Fact]
    public void The_boss_list_is_parsed_slot_by_slot()
    {
        var m = Assert.IsType<FieldBossMessage>(MessageParser.Parse(Convert.FromHexString(Real.BossList)));
        Assert.Equal(8, m.Entries.Count);
        Assert.Equal([0x0FD4, 0x0FD1, 0x0FD2, 0x0FD3, 0x0FD8, 0x0FD5, 0x0FD6, 0x0FD7], m.Entries.Select(e => (int)e.Id));
        Assert.Equal(1791937756579L, m.Entries.Single(e => e.Id == 0x0FD1).Millis);
        Assert.Equal(0L, m.Entries.Single(e => e.Id == 0x0FD2).Millis);
        Assert.Equal(DateTimeOffset.FromUnixTimeMilliseconds(1792159200000L), Game(10, 16, 23, 0));
    }

    [Fact]
    public void A_cut_or_foreign_message_is_not_a_boss_list()
    {
        var raw = Convert.FromHexString(Real.BossList);
        Assert.Null(MessageParser.Parse(raw.AsSpan(0, 40)));
        raw[2] = 1;
        Assert.Null(MessageParser.Parse(raw));
    }

    [Theory]
    [InlineData(10, 13, 23, 40, 10, 14, 1)]    // late evening: 01:00 of the next day
    [InlineData(10, 14, 0, 30, 10, 14, 1)]
    [InlineData(10, 14, 1, 0, 10, 14, 9)]      // exactly at the spawn: the next one (01 -> 09: 05 is gone)
    [InlineData(10, 14, 8, 59, 10, 14, 9)]
    [InlineData(10, 14, 12, 59, 10, 14, 13)]
    [InlineData(10, 14, 13, 0, 10, 14, 21)]
    [InlineData(10, 14, 21, 0, 10, 15, 1)]
    [InlineData(10, 14, 20, 59, 10, 14, 21)]
    public void Kaira_comes_at_fixed_game_hours(int mo, int d, int h, int mi, int emo, int ed, int eh)
    {
        Assert.Equal(Game(emo, ed, eh, 0), FieldBosses.NextKaira(Game(mo, d, h, mi)));
    }

    [Fact]
    public void Kaira_follows_the_game_clock_not_the_local_one()
    {
        var utcNow = Game(10, 14, 12, 30).ToUniversalTime();
        Assert.Equal(Game(10, 14, 13, 0), FieldBosses.NextKaira(utcNow));
        Assert.Equal(Game(10, 14, 13, 0), FieldBosses.NextKaira(utcNow.ToOffset(TimeSpan.FromHours(-5))));
    }

    [Theory]
    [InlineData(10, 14, 0, 0, 10, 14, 9)]
    [InlineData(10, 14, 8, 59, 10, 14, 9)]
    [InlineData(10, 14, 9, 0, 10, 14, 21)]      // exactly at the spawn: the next one
    [InlineData(10, 14, 20, 59, 10, 14, 21)]
    [InlineData(10, 14, 21, 0, 10, 15, 9)]
    [InlineData(10, 14, 23, 59, 10, 15, 9)]
    public void Agro_comes_at_nine_and_twenty_one_game_time(int mo, int d, int h, int mi, int emo, int ed, int eh)
    {
        Assert.Equal(Game(emo, ed, eh, 0), FieldBosses.NextAgro(Game(mo, d, h, mi)));
        Assert.Equal(Game(emo, ed, eh, 0), FieldBosses.NextAgro(Game(mo, d, h, mi).ToUniversalTime()));   // whatever the local clock
    }

    [Fact]
    public void An_alert_at_the_spawn_time_comes_once_just_after_it()
    {
        var alerts = new BossAlerts();
        var spawn = Game(10, 14, 13, 0);
        var chosen = new[] { 0 };
        List<BossAlert> Poll(DateTimeOffset now) => alerts.Poll([("감시자 카이라", spawn.AddHours(4)), ("감시자 카이라", spawn)], now, chosen);

        Assert.Empty(Poll(spawn.AddSeconds(-1)));
        var at = Assert.Single(Poll(spawn.AddSeconds(1)));
        Assert.Equal((0, "감시자 카이라 등장 (13:00)"), (at.MinutesBefore, at.Text));
        Assert.Empty(Poll(spawn.AddSeconds(2)));                    // once
        Assert.Empty(new BossAlerts().Poll([("감시자 카이라", spawn)], spawn.AddMinutes(5), chosen));   // an app started long after it says nothing
        Assert.Empty(new BossAlerts().Poll([("감시자 카이라", spawn)], spawn.AddSeconds(1), BossAlerts.Default));   // not chosen: nothing
    }

    [Fact]
    public void The_spawn_that_just_passed_is_found()
    {
        Assert.Equal(Game(10, 14, 13, 0), FieldBosses.PreviousKaira(Game(10, 14, 13, 0)));
        Assert.Equal(Game(10, 14, 13, 0), FieldBosses.PreviousKaira(Game(10, 14, 14, 30)));
        Assert.Equal(Game(10, 13, 21, 0), FieldBosses.PreviousKaira(Game(10, 14, 0, 30)));
        Assert.Equal(Game(10, 13, 21, 0), FieldBosses.PreviousAgro(Game(10, 14, 8, 59)));
    }

    [Fact]
    public void Alerts_fire_ten_and_five_minutes_before_each_once()
    {
        var alerts = new BossAlerts();
        var spawn = Game(10, 14, 13, 0);
        List<BossAlert> Poll(DateTimeOffset now) => alerts.Poll([("감시자 카이라", spawn)], now, BossAlerts.Default);

        Assert.Empty(Poll(spawn.AddMinutes(-11)));
        var ten = Assert.Single(Poll(spawn.AddMinutes(-10)));
        Assert.Equal(10, ten.MinutesBefore);
        Assert.Equal("감시자 카이라 10분 전 (13:00)", ten.Text);
        Assert.Empty(Poll(spawn.AddMinutes(-9)));
        Assert.Equal(5, Assert.Single(Poll(spawn.AddMinutes(-5))).MinutesBefore);
        Assert.Empty(Poll(spawn.AddMinutes(-4)));
        Assert.Empty(Poll(spawn));
    }

    [Fact]
    public void An_app_started_inside_the_window_gets_only_the_latest_alert()
    {
        var alerts = new BossAlerts();
        var spawn = Game(10, 14, 13, 0);
        Assert.Equal(4, Assert.Single(alerts.Poll([("정령왕 아그로", spawn)], spawn.AddMinutes(-4), BossAlerts.Default)).MinutesBefore);   // the 5 minute alert, saying the 4 that are left
        Assert.Empty(alerts.Poll([("정령왕 아그로", spawn)], spawn.AddMinutes(-3), BossAlerts.Default));
        Assert.Empty(alerts.Poll([("정령왕 아그로", null)], spawn.AddMinutes(-3), BossAlerts.Default));   // switched off or not known
    }

    [Fact]
    public void An_app_started_seconds_before_a_spawn_rings_only_for_the_spawn()
    {
        var spawn = Game(10, 14, 13, 0);
        var alerts = new BossAlerts();
        int[] tenAndStart = [10, 0];
        Assert.Empty(alerts.Poll([("감시자 카이라", spawn)], spawn.AddSeconds(-17), tenAndStart));           // no "1분 전" 17 seconds before
        Assert.Equal(0, Assert.Single(alerts.Poll([("감시자 카이라", spawn)], spawn.AddSeconds(1), tenAndStart)).MinutesBefore);
        // the start is not chosen: the late alert still comes (else nothing would)
        Assert.Equal(1, Assert.Single(new BossAlerts().Poll([("감시자 카이라", spawn)], spawn.AddSeconds(-17), BossAlerts.Default)).MinutesBefore);
        // a chosen 1 minute alert on time still rings
        Assert.Equal(1, Assert.Single(new BossAlerts().Poll([("감시자 카이라", spawn)], spawn.AddSeconds(-59), [1, 0])).MinutesBefore);
    }

    [Fact]
    public void The_next_spawn_of_a_boss_alerts_again()
    {
        var alerts = new BossAlerts();
        var first = Game(10, 14, 9, 0);
        var second = first.AddHours(4);
        alerts.Poll([("감시자 카이라", first)], first.AddMinutes(-5), BossAlerts.Default);
        Assert.Equal(10, Assert.Single(alerts.Poll([("감시자 카이라", second)], second.AddMinutes(-10), BossAlerts.Default)).MinutesBefore);
    }

    [Fact]
    public void The_user_picks_the_minutes_and_only_those_ring()
    {
        var alerts = new BossAlerts();
        var spawn = Game(10, 14, 13, 0);
        List<BossAlert> Poll(DateTimeOffset now, params int[] minutes) => alerts.Poll([("감시자 카이라", spawn)], now, minutes);
        Assert.Empty(Poll(spawn.AddMinutes(-10), 1));
        Assert.Empty(Poll(spawn.AddMinutes(-5), 1));
        Assert.Equal(1, Assert.Single(Poll(spawn.AddMinutes(-1), 1)).MinutesBefore);
        Assert.Empty(Poll(spawn.AddSeconds(-30), 1));
        Assert.Empty(Poll(spawn.AddMinutes(-10)));                    // nothing picked: silence
        Assert.Empty(Poll(spawn.AddMinutes(-10), 7, 0, -3));          // numbers that are not offered are ignored
    }

    [Fact]
    public void A_late_alert_tells_the_minutes_that_really_are_left()
    {
        var alerts = new BossAlerts();
        var spawn = Game(10, 14, 13, 0);
        // the 10 minute alert is switched on seven minutes before the spawn
        var late = Assert.Single(alerts.Poll([("정령왕 아그로", spawn)], spawn.AddMinutes(-7), [10]));
        Assert.Equal(7, late.MinutesBefore);
    }

    [Fact]
    public void The_alert_sound_is_a_valid_wav_that_gets_quieter_and_longer_with_repeats()
    {
        var one = AlertTone.Build(1, 70);
        Assert.Equal("RIFF", System.Text.Encoding.ASCII.GetString(one, 0, 4));
        Assert.Equal("WAVE", System.Text.Encoding.ASCII.GetString(one, 8, 4));
        Assert.Equal(one.Length - 8, BitConverter.ToInt32(one, 4));
        Assert.True(Build(2).Length > Build(1).Length);
        int Peak(byte[] wav) { int p = 0; for (int i = 44; i + 1 < wav.Length; i += 2) p = Math.Max(p, Math.Abs((int)BitConverter.ToInt16(wav, i))); return p; }
        Assert.True(Peak(AlertTone.Build(1, 100)) > Peak(AlertTone.Build(1, 40)));
        Assert.Equal(0, Peak(AlertTone.Build(1, 0)));
        Assert.True(Peak(AlertTone.Build(1, 100)) < short.MaxValue);
        static byte[] Build(int times) => AlertTone.Build(times, 70);
    }
}

public class DingDongTests
{
    private static int Peak(byte[] wav) { int peak = 0; for (int i = 44; i + 1 < wav.Length; i += 2) peak = Math.Max(peak, Math.Abs(BitConverter.ToInt16(wav, i))); return peak; }

    [Fact]
    public void The_debuff_tone_is_two_notes_longer_than_the_target_tone_and_follows_the_volume()
    {
        var ding = AlertTone.BuildDingDong(60);
        Assert.True(ding.Length > AlertTone.BuildShort(60).Length * 3);                   // about 0.7 s against 0.2 s
        Assert.True(Peak(AlertTone.BuildDingDong(100)) > Peak(AlertTone.BuildDingDong(40)));
        Assert.Equal(0, Peak(AlertTone.BuildDingDong(0)));
        Assert.True(Peak(AlertTone.BuildDingDong(100)) < short.MaxValue);
        // the second note starts after the first has mostly died away: the signal is lower just before it than at the start
        int Slice(int fromMs, int toMs) { int p = 0; for (int i = 44 + fromMs * 44 * 2; i < 44 + toMs * 44 * 2 && i + 1 < ding.Length; i += 2) p = Math.Max(p, Math.Abs(BitConverter.ToInt16(ding, i))); return p; }
        Assert.True(Slice(0, 20) > Slice(200, 235));
        Assert.True(Slice(240, 260) > Slice(200, 235));
    }
}

public class RisingToneTests
{
    private static int Peak(byte[] wav) { int peak = 0; for (int i = 44; i + 1 < wav.Length; i += 2) peak = Math.Max(peak, Math.Abs(BitConverter.ToInt16(wav, i))); return peak; }

    [Fact]
    public void The_alert_for_the_one_I_aim_at_sounds_different_from_the_one_for_me()
    {
        var rising = AlertTone.BuildRising(60);
        Assert.NotEqual(AlertTone.BuildDingDong(60), rising);
        Assert.True(rising.Length < AlertTone.BuildDingDong(60).Length);                  // quicker
        Assert.True(Peak(AlertTone.BuildRising(100)) > Peak(AlertTone.BuildRising(40)));
        Assert.Equal(0, Peak(AlertTone.BuildRising(0)));
        Assert.True(Peak(AlertTone.BuildRising(100)) < short.MaxValue);
    }
}

/// <summary>The times of the 아티쟁 and 나흐마: from the game's packets (07 E3, 01 91) first, else the defaults of the week from the update note; all new each Wednesday 05:00.</summary>
public class EventScheduleTests
{
    // the first bytes of the 07 E3 message seen at 12:59:40 on 2026-11-29: two entries (ids 1001 and 2001), last start 11-28 22:43:14 / 22:49:15 KST, next start 12-02 22:30:00 KST
    private static readonly byte[] Real = Convert.FromHexString("07e300000201e90300000300504d6522a2010000c09ff236a201000001d1070000030078cf6a22a2010000c09ff236a2010000");
    private static readonly TimeSpan Kst = TimeSpan.FromHours(9);
    private static readonly StreamToken Token = new(new FlowKey("10.0.0.1", 13328, "192.168.0.2", 50001), 0);
    private static DateTimeOffset At(int month, int day, int hour, int minute, int second = 0) => new(2026, month, day, hour, minute, second, Kst);
    private static MessageEvent Msg(GameMessage m, DateTimeOffset time) => new(Token, time, m);

    private const string Defaults = """
        {"v":1,"week":"2026-11-25","table_week":"2026-11-25","servers":{"이슈타르":{"a":{"d":[3,6],"t":"22:30"},"n":{"d":[5,0],"t":"22:30"}},"시엘":{"a":{"d":[3,6],"t":"22:00"},"n":{"d":[5,0],"t":"22:00"}}}}
        """;

    private static MeterSession Session(MeterStore store, DateTimeOffset now, int server = 1019)
    {
        var s = new MeterSession(store, ResetMode.OnTheHour, 3, now);
        s.Handle(Msg(new EnterWorldMessage(13313, "아라", (ushort)server, 18_500_000), now));
        return s;
    }

    [Fact]
    public void The_schedule_message_gives_the_next_start_of_each_event()
    {
        var m = Assert.IsType<EventScheduleMessage>(MessageParser.Parse(Real));
        Assert.Equal([1001u, 2001u], m.Entries.Select(e => e.Id));
        Assert.All(m.Entries, e => Assert.Equal(At(12, 2, 22, 30), DateTimeOffset.FromUnixTimeMilliseconds(e.NextMillis)));
        Assert.Equal(At(11, 28, 22, 43, 14), DateTimeOffset.FromUnixTimeMilliseconds(m.Entries[0].LastMillis));
    }

    [Fact]
    public void A_time_from_the_game_is_used_and_kept_after_a_restart()
    {
        using var store = new MeterStore(":memory:");
        var t = At(11, 29, 13, 0);
        var s = Session(store, t);
        Assert.Null(s.NextArtifact(t).At);
        s.Handle(Msg((GameMessage)MessageParser.Parse(Real)!, t));
        Assert.Equal((At(12, 2, 22, 30), MeterSession.TimeSource.Packet), s.NextArtifact(t.AddMinutes(1)));
        var again = Session(store, t.AddMinutes(5));
        again.LoadSchedule(t.AddMinutes(5));
        Assert.Equal(At(12, 2, 22, 30), again.NextArtifact(t.AddMinutes(6)).At);
    }

    [Fact]
    public void A_time_the_game_told_belongs_to_the_server_it_was_told_on()
    {
        using var store = new MeterStore(":memory:");
        var t = At(11, 29, 13, 0);
        var s = Session(store, t);                                           // 이슈타르
        s.SetDefaults("""{"v":1,"week":"2026-11-25","table_week":"2026-11-25","servers":{"이슈타르":{"a":{"d":[3,6],"t":"22:30"},"n":{"d":[5,0],"t":"22:30"}},"아리엘":{"a":{"d":[3,6],"t":"21:30"},"n":{"d":[5,0],"t":"21:30"}}}}""");
        s.Handle(Msg((GameMessage)MessageParser.Parse(Real)!, t));           // the game told 12-02 22:30 on 이슈타르
        Assert.Equal((At(12, 2, 22, 30), MeterSession.TimeSource.Packet), s.NextArtifact(t.AddMinutes(1)));

        s.Handle(Msg(new EnterWorldMessage(13313, "다른캐릭", 1006, 1_000_000), t.AddMinutes(2)));   // now 아리엘
        var other = s.NextArtifact(t.AddMinutes(3));
        Assert.Equal(MeterSession.TimeSource.Default, other.Source);          // not the time of the other server
        Assert.Equal(21, other.At!.Value.ToOffset(Kst).Hour);

        s.Handle(Msg(new EnterWorldMessage(13313, "아라", 1019, 18_500_000), t.AddMinutes(4)));      // back on 이슈타르: what it told is still there
        Assert.Equal((At(12, 2, 22, 30), MeterSession.TimeSource.Packet), s.NextArtifact(t.AddMinutes(5)));
    }

    [Fact]
    public void The_next_nahma_is_the_earliest_time_ahead_in_its_slots_and_not_the_agro_slot()
    {
        using var store = new MeterStore(":memory:");
        var t = At(11, 29, 13, 0);
        var s = Session(store, t);
        long evening = At(11, 29, 22, 30).ToUnixTimeMilliseconds(), agro = At(11, 29, 21, 0).ToUnixTimeMilliseconds();
        s.Handle(Msg(new FieldBossMessage([(0x0FD6, evening), (0x0FD5, evening), (0x0FD1, agro), (0x0FD2, 0), (0x0FD3, 0), (0x0FD4, evening)]), t));
        Assert.Equal(At(11, 29, 22, 30), s.NextNahma(t).At);
        // a list with no time (the boss is up): what was told stays until it is past
        s.Handle(Msg(new FieldBossMessage([(0x0FD4, 0)]), t.AddSeconds(10)));
        Assert.Equal(At(11, 29, 22, 30), s.NextNahma(t.AddSeconds(11)).At);
    }

    [Fact]
    public void Without_a_packet_the_default_of_my_server_gives_the_next_start_by_weekday_and_time()
    {
        using var store = new MeterStore(":memory:");
        var thursday = At(11, 26, 10, 0);
        var s = Session(store, thursday);   // server 1019 = 이슈타르
        Assert.Equal((null, MeterSession.TimeSource.None), s.NextNahma(thursday));
        Assert.True(s.SetDefaults(Defaults));
        Assert.Equal((At(11, 27, 22, 30), MeterSession.TimeSource.Default), s.NextNahma(thursday));    // Friday
        Assert.Equal((At(11, 28, 22, 30), MeterSession.TimeSource.Default), s.NextArtifact(thursday)); // Saturday
        Assert.Equal(At(11, 29, 22, 30), s.NextNahma(At(11, 27, 23, 0)).At);                           // Friday is over: Sunday
        var other = Session(store, thursday, server: 1001);   // 시엘: 22:00
        other.LoadSchedule(thursday);
        Assert.Equal(At(11, 27, 22, 0), other.NextNahma(thursday).At);
    }

    [Fact]
    public void A_time_from_the_game_wins_over_the_default_and_is_forgotten_on_wednesday_morning()
    {
        using var store = new MeterStore(":memory:");
        var thursday = At(11, 26, 10, 0);
        var s = Session(store, thursday);
        s.SetDefaults(Defaults);
        s.Handle(Msg(new FieldBossMessage([(0x0FD4, At(11, 27, 22, 30).ToUnixTimeMilliseconds())]), thursday));   // the game says Friday 22:30, as the note does
        Assert.Equal((At(11, 27, 22, 30), MeterSession.TimeSource.Packet), s.NextNahma(thursday));
        // Wednesday 12-02 05:00: a new game week. What the game told in the old one is not used any more; the table (7 days old: no rematch can have come yet) still gives the times
        Assert.Equal((At(12, 4, 22, 30), MeterSession.TimeSource.Default), s.NextNahma(At(12, 2, 5, 0)));
        Assert.Equal((At(12, 2, 22, 30), MeterSession.TimeSource.Default), s.NextArtifact(At(12, 2, 5, 0)));
        // two weeks on without the note of the week read, the table is not certain any more: nothing
        Assert.Equal((null, MeterSession.TimeSource.None), s.NextNahma(At(12, 9, 5, 0)));
        // the table of the new week (23:00), then a packet of the new week: they agree, the packet is the time
        Assert.True(s.SetDefaults(Defaults.Replace("2026-11-25", "2026-12-02").Replace("\"t\":\"22:30\"", "\"t\":\"23:00\"")));
        Assert.Equal(At(12, 4, 23, 0), s.NextNahma(At(12, 2, 6, 0)).At);
        s.Handle(Msg(new FieldBossMessage([(0x0FD4, At(12, 4, 23, 0).ToUnixTimeMilliseconds())]), At(12, 2, 6, 5)));
        Assert.Equal((At(12, 4, 23, 0), MeterSession.TimeSource.Packet), s.NextNahma(At(12, 2, 6, 10)));
    }

    [Fact]
    public void A_time_of_the_game_that_does_not_match_the_table_switches_the_table_off_for_that_week()
    {
        using var store = new MeterStore(":memory:");
        var thursday = At(11, 26, 10, 0);
        var s = Session(store, thursday);
        var notes = new List<string>();
        s.ScheduleNote += notes.Add;
        s.SetDefaults(Defaults);
        Assert.Equal(At(11, 28, 22, 30), s.NextArtifact(thursday).At);                      // from the table
        s.Handle(Msg(new FieldBossMessage([(0x0FD4, At(11, 27, 23, 0).ToUnixTimeMilliseconds())]), thursday));   // the game says Friday 23:00, the table 22:30
        Assert.Single(notes);
        Assert.Equal((At(11, 27, 23, 0), MeterSession.TimeSource.Packet), s.NextNahma(thursday));
        Assert.Equal((null, MeterSession.TimeSource.None), s.NextArtifact(thursday));       // the other event too: the table is not trusted this week
        var again = Session(store, thursday.AddMinutes(1));
        again.LoadSchedule(thursday.AddMinutes(1));
        Assert.Equal(MeterSession.TimeSource.None, again.NextArtifact(thursday.AddMinutes(2)).Source);   // (kept after a restart)
        // the next game week the table is used again (it is young and no rematch can have come)
        Assert.Equal(At(12, 2, 22, 30), s.NextArtifact(At(12, 2, 6, 0)).At);
    }

    [Fact]
    public void A_time_the_game_told_gives_the_next_ones_of_the_week_but_not_across_the_wednesday_update()
    {
        using var store = new MeterStore(":memory:");
        var friday = At(11, 27, 12, 0);
        var s = Session(store, friday);   // no table at all (no consent)
        s.Handle(Msg(new FieldBossMessage([(0x0FD4, At(11, 27, 22, 30).ToUnixTimeMilliseconds())]), friday));
        Assert.Equal((At(11, 27, 22, 30), MeterSession.TimeSource.Packet), s.NextNahma(friday));
        // Friday 22:30 has passed: Sunday 22:30, the same time of day (the weekdays of the event are fixed)
        Assert.Equal((At(11, 29, 22, 30), MeterSession.TimeSource.Learned), s.NextNahma(At(11, 27, 23, 0)));
        // Sunday 22:30 has passed: the next Friday is after the Wednesday update, which can change the times: not known
        Assert.Equal((null, MeterSession.TimeSource.None), s.NextNahma(At(11, 29, 23, 0)));
        // a time on a weekday the event does not have teaches nothing
        s.Handle(Msg(new FieldBossMessage([(0x0FD4, At(11, 30, 22, 30).ToUnixTimeMilliseconds())]), At(11, 29, 23, 5)));   // a Monday
        Assert.Equal((null, MeterSession.TimeSource.None), s.NextNahma(At(12, 1, 0, 0)));
    }

    [Fact]
    public void The_nearest_of_the_four_events_comes_first()
    {
        using var store = new MeterStore(":memory:");
        var t = At(11, 29, 13, 5);
        var s = Session(store, t);
        s.Handle(Msg(new FieldBossMessage([(0x0FD4, At(11, 29, 22, 30).ToUnixTimeMilliseconds())]), t));
        s.Handle(Msg((GameMessage)MessageParser.Parse(Real)!, t));
        var list = s.UpcomingEvents(t);
        Assert.Equal(["감시자 카이라", "나흐마", "아티쟁", "정령왕 아그로"], list.Select(x => x.Name).Order());
        Assert.Equal(At(11, 29, 21, 0), list[0].At);   // the next one of Kaira or Agro at 21:00 (Kaira's 13:00 just passed)
        Assert.Equal("아티쟁", list[^1].Name);
        Assert.Equal(list.OrderBy(x => x.At).ToList(), list);
    }

    [Fact]
    public void A_defaults_file_that_is_not_what_is_expected_is_refused()
    {
        Assert.Null(ScheduleDefaults.Parse(null));
        Assert.Null(ScheduleDefaults.Parse("{}"));
        Assert.Null(ScheduleDefaults.Parse("""{"v":1,"week":"2026-11-25","servers":{"시엘":{"a":{"d":[3],"t":"03:00"},"n":{"d":[5],"t":"22:00"}}}}"""));   // 03:00 is not an evening
        Assert.Null(ScheduleDefaults.Parse("""{"v":1,"week":"2026-11-25","servers":{"시엘":{"a":{"d":[],"t":"22:00"},"n":{"d":[5],"t":"22:00"}}}}"""));         // no weekday
        Assert.NotNull(ScheduleDefaults.Parse(Defaults));
    }

    [Fact]
    public void The_week_starts_on_wednesday_at_five()
    {
        Assert.Equal(At(11, 25, 5, 0), Weekly.Start(At(11, 25, 5, 0)));
        Assert.Equal(At(11, 18, 5, 0), Weekly.Start(At(11, 25, 4, 59)));
        Assert.Equal(At(11, 25, 5, 0), Weekly.Start(At(11, 29, 13, 0)));
        Assert.Equal(new DateOnly(2026, 11, 25), Weekly.WeekOf(At(12, 2, 4, 30)));
        Assert.Equal(new DateOnly(2026, 12, 2), Weekly.WeekOf(At(12, 2, 5, 0)));
    }

    [Fact]
    public void The_artifact_alert_says_start_not_spawn()
    {
        var alerts = new BossAlerts();
        var start = At(12, 2, 22, 30);
        Assert.Equal("아티쟁 10분 전 (22:30)", Assert.Single(alerts.Poll([(BossAlert.ArtifactName, start)], start.AddMinutes(-10), [10, 0])).Text);
        Assert.Equal("아티쟁 시작 (22:30)", Assert.Single(alerts.Poll([(BossAlert.ArtifactName, start)], start.AddSeconds(2), [10, 0])).Text);
    }
}

public class ScheduleConsentTests
{
    [Fact]
    public void Withdrawing_the_consent_forgets_the_defaults_but_not_what_the_game_told()
    {
        using var store = new MeterStore(":memory:");
        var thursday = new DateTimeOffset(2026, 11, 26, 10, 0, 0, TimeSpan.FromHours(9));
        var s = new MeterSession(store, ResetMode.OnTheHour, 3, thursday);
        s.Handle(new MessageEvent(new StreamToken(new FlowKey("10.0.0.1", 13328, "192.168.0.2", 50001), 0), thursday, new EnterWorldMessage(13313, "아라", 1019, 18_500_000)));
        s.SetDefaults("""{"v":1,"week":"2026-11-25","servers":{"이슈타르":{"a":{"d":[3,6],"t":"22:30"},"n":{"d":[5,0],"t":"22:30"}}}}""");
        Assert.NotNull(s.NextNahma(thursday).At);
        s.ClearDefaults();
        Assert.Null(s.NextNahma(thursday).At);
        var again = new MeterSession(store, ResetMode.OnTheHour, 3, thursday);
        again.LoadSchedule(thursday);
        Assert.Null(again.Defaults);
    }
}

public class UpcomingEventsTests
{
    [Fact]
    public void Kaira_and_agro_at_the_same_hour_are_both_first_with_the_same_time()
    {
        using var store = new MeterStore(":memory:");
        var now = new DateTimeOffset(2026, 11, 29, 13, 5, 0, TimeSpan.FromHours(9));
        var s = new MeterSession(store, ResetMode.OnTheHour, 3, now);
        var first = s.UpcomingEvents(now).TakeWhile(e => e.At == s.UpcomingEvents(now)[0].At).Select(e => e.Name).Order().ToList();
        Assert.Equal(["감시자 카이라", "정령왕 아그로"], first);   // 21:00 for both
    }
}

public class ReadDaysTests
{
    private static readonly TimeSpan Kst = TimeSpan.FromHours(9);
    private static DateTimeOffset At(int month, int day, int hour, int minute) => new(2026, month, day, hour, minute, 0, Kst);

    [Fact]
    public void The_last_read_is_the_last_five_in_the_morning()
    {
        Assert.Equal(At(12, 2, 5, 0), Weekly.LastRead(At(12, 2, 5, 0)));
        Assert.Equal(At(12, 1, 5, 0), Weekly.LastRead(At(12, 2, 4, 59)));
        Assert.Equal(At(12, 4, 5, 0), Weekly.LastRead(At(12, 4, 23, 0)));
    }

    [Fact]
    public void The_defaults_file_tells_when_the_server_last_looked()
    {
        var d = ScheduleDefaults.Parse("""{"v":1,"week":"2026-12-02","table_week":"2026-11-25","checked":"2026-12-04T20:10:00Z","servers":{"시엘":{"a":{"d":[3,6],"t":"22:00"},"n":{"d":[5,0],"t":"22:00"}}}}""");
        Assert.NotNull(d);
        Assert.Equal(new DateOnly(2026, 12, 2), d!.Week);
        Assert.Equal(new DateTimeOffset(2026, 12, 4, 20, 10, 0, TimeSpan.Zero), d.Checked);
    }
}

public class RematchRhythmTests
{
    private const string Json = """{"v":1,"week":"WEEK","table_week":"2026-11-25","checked":"2026-12-01T20:10:00Z","servers":{"시엘":{"a":{"d":[3,6],"t":"22:00"},"n":{"d":[5,0],"t":"22:00"}}}}""";

    private static ScheduleDefaults File(string week) => ScheduleDefaults.Parse(Json.Replace("WEEK", week))!;

    [Theory]
    [InlineData("2026-11-25", "2026-11-25", true)]    // the week of the table itself
    [InlineData("2026-11-25", "2026-12-02", true)]    // the next week: a rematch cannot have come yet (2 weeks at least), even if its note was not read
    [InlineData("2026-11-25", "2026-12-09", false)]   // 2 weeks later a new table may have come: this week's note was not read
    [InlineData("2026-12-09", "2026-12-09", true)]    // ... its note was read and had no table: the table stays (the next one is due the week after)
    [InlineData("2026-12-09", "2026-12-16", false)]   // 3 weeks: a new table must exist and we do not have it, whatever the notes read so far say
    [InlineData("2026-12-16", "2026-12-16", false)]
    [InlineData("2026-11-25", "2026-11-18", false)]   // (a table of a week to come)
    public void A_table_is_used_while_it_can_still_be_in_force(string confirmedWeek, string thisWeek, bool usable)
    {
        Assert.Equal(usable, File(confirmedWeek).UsableIn(DateOnly.Parse(thisWeek)));
    }

    [Fact]
    public void A_file_without_a_table_week_is_used_only_in_its_confirmed_week()
    {
        var d = ScheduleDefaults.Parse("""{"v":1,"week":"2026-11-25","servers":{"시엘":{"a":{"d":[3,6],"t":"22:00"},"n":{"d":[5,0],"t":"22:00"}}}}""")!;
        Assert.True(d.UsableIn(new DateOnly(2026, 11, 25)));
        Assert.False(d.UsableIn(new DateOnly(2026, 12, 2)));
    }

    [Fact]
    public void The_times_follow_the_table_in_the_week_after_without_a_new_file()
    {
        using var store = new MeterStore(":memory:");
        var kst = TimeSpan.FromHours(9);
        var thursday = new DateTimeOffset(2026, 12, 3, 10, 0, 0, kst);   // the week of 12-02: the note was not read, the table of 11-25 is 7 days old
        var s = new MeterSession(store, ResetMode.OnTheHour, 3, thursday);
        s.Handle(new MessageEvent(new StreamToken(new FlowKey("10.0.0.1", 13328, "192.168.0.2", 50001), 0), thursday, new EnterWorldMessage(13313, "아라", 1001, 18_500_000)));
        s.SetDefaults("""{"v":1,"week":"2026-11-25","table_week":"2026-11-25","checked":"2026-12-02T20:10:00Z","servers":{"시엘":{"a":{"d":[3,6],"t":"22:00"},"n":{"d":[5,0],"t":"22:00"}}}}""");
        Assert.Equal(new DateTimeOffset(2026, 12, 4, 22, 0, 0, kst), s.NextNahma(thursday).At);
    }
}

/// <summary>A party formed before the meter was started: its members are known by character id (the status messages) and linked to their name and raw id by the character id of the identity message.</summary>
public class PartyBeforeStartTests
{
    private static readonly StreamToken Token = new(new FlowKey("10.0.0.1", 13328, "192.168.0.2", 50001), 0);
    private static readonly DateTimeOffset T0 = new(2026, 11, 29, 17, 30, 0, TimeSpan.FromHours(9));
    private static MessageEvent Msg(GameMessage m, double seconds) => new(Token, T0.AddSeconds(seconds), m);

    // the first 240 bytes of the identity message of 잔흔 (2026-11-29 17:20:05), then what is in the middle of it, then `u32 112476 | 00 00 | 0x03ee` as at the end of the real one
    private static byte[] IdentityOf잔흔()
    {
        var head = Convert.FromHexString("4536e25b0320a4010706ec9e94ed9d9412000000010280d285b60947b301624700b4ec46019a3c431e8601d1db03d1db03281f0000281f000000000000000000009053030090530300f0490200f049020002000000a0860100a086010070991400709914000100000001404dcb01fcdfcc01f8175302fb03340800000000fb0306ec9584eba6ac0100010000000000000000000000000000001211");
        var message = new byte[1400];
        head.CopyTo(message, 0);
        Convert.FromHexString("0100015cb701000000ee03").CopyTo(message, 1307 - 3);
        return message;
    }

    [Fact]
    public void The_identity_message_gives_the_character_id()
    {
        var identity = Assert.IsType<IdentityMessage>(MessageParser.Parse(IdentityOf잔흔()));
        Assert.Equal(("잔흔", (ushort)0x5be2, 112476u), (identity.Name, identity.RawId, identity.CharacterId));   // (the raw id of that moment: a later identity of the same player had another one)
    }

    [Fact]
    public void A_party_known_only_by_status_messages_gets_the_names_of_its_members_from_their_identity_messages()
    {
        using var store = new MeterStore(":memory:");
        var s = new MeterSession(store, ResetMode.OnTheHour, 3, T0);
        s.Start(T0);
        s.Handle(Msg(new EnterWorldMessage(13313, "호현", 1019, 3_000_000), 1));
        s.Handle(Msg(new PartyStatusMessage(112476), 2));              // the party was there before the meter: only the status messages say who is in it
        s.Handle(Msg(new PartyStatusMessage(32282), 3));
        Assert.Equal(3, s.Party.Size);
        Assert.Empty(s.Party.Names);                                    // no names yet
        s.Handle(Msg(new IdentityMessage(3300, "다른사람", 55, 1, 1019, 0x2222, 13, 5555), 4));   // somebody who is not in the party
        Assert.Empty(s.Party.Names);
        s.Handle(Msg(new IdentityMessage(3245, "잔흔", 55, 1, 1019, 0x5be2, 17, 112476), 5));    // a member comes into view
        Assert.Equal(["잔흔"], s.Party.Names);
        s.Handle(Msg(new IdentityMessage(3246, "뽀삐", 55, 1, 1019, 0x0c80, 18, 32282), 6));
        Assert.Equal(["뽀삐", "잔흔"], s.Party.Names.Order());
        Assert.Equal(3, s.Party.Size);                                  // (naming does not change the size)
    }
}

public class SigongAndRiftTests
{
    private static readonly TimeSpan Kst = TimeSpan.FromHours(9);
    private static DateTimeOffset At(int month, int day, int hour, int minute = 0) => new(2026, month, day, hour, minute, 0, Kst);

    [Fact]
    public void The_sigong_comes_every_three_hours_from_two_o_clock()
    {
        Assert.Equal(At(11, 29, 5), FieldBosses.NextSigong(At(11, 29, 2, 0)));     // 02:00 itself has started
        Assert.Equal(At(11, 29, 2), FieldBosses.NextSigong(At(11, 29, 1, 59)));
        Assert.Equal(At(11, 29, 5), FieldBosses.NextSigong(At(11, 29, 4, 59)));
        Assert.Equal(At(11, 29, 23), FieldBosses.NextSigong(At(11, 29, 22, 30)));
        Assert.Equal(At(11, 30, 2), FieldBosses.NextSigong(At(11, 29, 23, 30)));  // after 23:00: 02:00 the next day
    }

    [Fact]
    public void The_previous_sigong_is_the_one_that_has_just_started()
    {
        Assert.Equal(At(11, 29, 14), FieldBosses.PreviousSigong(At(11, 29, 14, 0)));
        Assert.Equal(At(11, 29, 14), FieldBosses.PreviousSigong(At(11, 29, 16, 59)));
        Assert.Equal(At(11, 28, 23), FieldBosses.PreviousSigong(At(11, 29, 1, 30)));
    }

    [Fact]
    public void The_rift_is_on_tuesday_and_thursday_at_22()
    {
        // 2026-12-01 is a Tuesday, 12-03 a Thursday, 12-06 a Sunday
        Assert.Equal(At(12, 1, 22), FieldBosses.NextRift(At(11, 29, 13)));         // Sunday: the Tuesday
        Assert.Equal(At(12, 3, 22), FieldBosses.NextRift(At(12, 1, 22, 1)));       // Tuesday 22:01: the Thursday
        Assert.Equal(At(12, 8, 22), FieldBosses.NextRift(At(12, 3, 22, 1)));       // Thursday evening: next Tuesday
        Assert.Equal(At(12, 1, 22), FieldBosses.PreviousRift(At(12, 2, 10)));
        Assert.Equal(At(12, 3, 22), FieldBosses.PreviousRift(At(12, 6, 10)));
    }

    [Fact]
    public void They_are_in_the_nearest_event_only_when_ticked_and_the_alert_says_start()
    {
        using var store = new MeterStore(":memory:");
        var now = At(11, 29, 13, 5);
        var s = new MeterSession(store, ResetMode.OnTheHour, 3, now);
        Assert.DoesNotContain(s.UpcomingEvents(now).Select(e => e.Name), n => n is "시공" or "균열 지대");
        var all = s.UpcomingEvents(now, sigong: true, rift: true);
        Assert.Equal(At(11, 29, 14), all.First(e => e.Name == "시공").At);
        Assert.Equal(At(12, 1, 22), all.First(e => e.Name == "균열 지대").At);
        Assert.Equal("시공", all[0].Name);   // 14:00 is the nearest
        var alerts = new BossAlerts();
        Assert.Equal("시공 시작 (14:00)", Assert.Single(alerts.Poll([("시공", (DateTimeOffset?)At(11, 29, 14))], At(11, 29, 14).AddSeconds(2), [0])).Text);
        Assert.Equal("균열 지대 10분 전 (22:00)", Assert.Single(alerts.Poll([("균열 지대", (DateTimeOffset?)At(12, 1, 22))], At(12, 1, 21, 50), [10])).Text);
    }
}
