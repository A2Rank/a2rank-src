using Aion2Meter.Core;
using Aion2Meter.Protocol;
using Xunit;

public class BuffWatcherTests
{
    private static readonly DateTimeOffset T0 = new(2026, 12, 2, 1, 0, 0, TimeSpan.FromHours(9));
    private const uint Enemy = 500, Friend = 600;
    private static bool IsEnemy(uint e) => e == Enemy;
    private static readonly GameMessage Other = new PointMessage(0);   // (any message: the aim is looked at with every one)

    private static EffectAppliedMessage Effect(uint target, uint effect, uint source = 0, uint duration = 3000) => new(target, source == 0 ? target : source, effect, duration, 0x13);

    [Theory]
    [InlineData(172700201u, "구원")]    // the caster's own effect
    [InlineData(172700001u, "구원")]    // the effect on whoever it reaches
    [InlineData(113800401u, "근성")]    // 3 s
    [InlineData(113800501u, "근성")]    // 4 s (with the talent)
    [InlineData(184400401u, "결계의 주문")]    // 호법성
    [InlineData(154100401u, "동면")]           // 마도성
    [InlineData(154100501u, "동면")]
    [InlineData(152300501u, "빙설의 갑주")]
    [InlineData(161700005u, "명령: 대역")]
    [InlineData(151600401u, "강철 보호막")]
    [InlineData(143500501u, "대자연의 숨결")]
    [InlineData(100200001u, "강인함")]
    [InlineData(184400501u, "결계의 주문")]
    public void A_chosen_buff_on_the_enemy_I_aim_at_is_told(uint effect, string name) =>
        Assert.Equal(name, new BuffWatcher().Observe(Effect(Enemy, effect), Enemy, T0, IsEnemy));

    [Fact]
    public void A_buff_of_another_player_that_lands_on_me_is_told_once_and_my_own_is_not()
    {
        const uint Me = 77, Healer = 88;
        var w = new BuffWatcher();
        Assert.Equal("구원", w.ObserveSelf(Effect(Me, 172700001, source: Healer), Me, T0));                // what a 구원 of someone else puts on me
        Assert.Null(w.ObserveSelf(Effect(Me, 172700001, source: Healer), Me, T0.AddSeconds(0.05)));       // (the same cast)
        Assert.Equal("구원", w.ObserveSelf(Effect(Me, 172700001, source: Healer), Me, T0.AddSeconds(30)));
        Assert.Equal("결계의 주문", w.ObserveSelf(Effect(Me, 184400401, source: Healer), Me, T0.AddSeconds(31)));
        Assert.Equal("전우 보호", w.ObserveSelf(Effect(Me, 122500402, source: Healer), Me, T0.AddSeconds(32)));              // the buffs of 수호성 and 호법성 (2026-12-07)
        Assert.Equal("네자칸의 방패", w.ObserveSelf(Effect(Me, 123200003, source: Healer), Me, T0.AddSeconds(33)));
        Assert.Equal("차단의 권능", w.ObserveSelf(Effect(Me, 182400301, source: Healer), Me, T0.AddSeconds(34)));
        Assert.Null(w.ObserveSelf(Effect(Me, 172700201), Me, T0.AddSeconds(60)));                        // my own 구원 on myself
        Assert.Null(w.ObserveSelf(Effect(Healer, 172700001, source: Me), Me, T0.AddSeconds(61)));        // on someone else
        Assert.Null(w.ObserveSelf(Effect(Me, 100000311, source: Healer), Me, T0.AddSeconds(62)));        // another effect
        Assert.Null(w.ObserveSelf(Effect(Me, 172700001, source: Healer), null, T0.AddSeconds(63)));      // I am not known
    }

    [Fact]
    public void Only_the_aimed_enemy_counts()
    {
        var w = new BuffWatcher();
        Assert.Null(w.Observe(Effect(Enemy, 172700201), null, T0, IsEnemy));       // nobody aimed
        Assert.Null(w.Observe(Effect(Enemy, 172700201), Friend, T0, IsEnemy));     // another one aimed
        Assert.Null(w.Observe(Effect(Friend, 172700201), Friend, T0, IsEnemy));    // a friend (not an enemy) aimed
    }

    [Fact]
    public void Other_effects_are_not_told_and_the_same_buff_rings_once()
    {
        var w = new BuffWatcher();
        Assert.Null(w.Observe(Effect(Enemy, 100000311), Enemy, T0, IsEnemy));                       // a stun
        Assert.Null(w.Observe(Effect(Enemy, 113800091), Enemy, T0, IsEnemy));                       // the other effect of 근성: no change in the damage taken
        Assert.Equal("구원", w.Observe(Effect(Enemy, 172700201), Enemy, T0, IsEnemy));
        Assert.Null(w.Observe(Effect(Enemy, 172700001), Enemy, T0.AddSeconds(0.05), IsEnemy));      // the second effect of the same 구원
        Assert.Equal("구원", w.Observe(Effect(Enemy, 172700201), Enemy, T0.AddSeconds(30), IsEnemy)); // a new one
    }

    [Fact]
    public void Aiming_at_an_enemy_that_already_has_the_buff_rings_when_enough_of_it_is_left()
    {
        var w = new BuffWatcher();
        Assert.Null(w.Observe(Effect(Enemy, 113800401), null, T0, IsEnemy));                       // 근성 lands, nobody aimed (3 s)
        Assert.Null(w.Observe(Other, null, T0.AddSeconds(1), IsEnemy));
        Assert.Equal("근성", w.Observe(Other, Enemy, T0.AddSeconds(1.5), IsEnemy));                // aimed with 1.5 s left
        Assert.Null(w.Observe(Other, Enemy, T0.AddSeconds(1.6), IsEnemy));                         // (the same aim goes on)
        Assert.Null(w.Observe(Other, Friend, T0.AddSeconds(1.7), IsEnemy));
        Assert.Null(w.Observe(Other, Enemy, T0.AddSeconds(1.8), IsEnemy));                         // aimed again: it rang already
    }

    [Fact]
    public void A_buff_that_is_nearly_over_or_over_does_not_ring_and_the_length_comes_from_the_message()
    {
        var w = new BuffWatcher();
        w.Observe(Effect(Enemy, 172700201), null, T0, IsEnemy);
        Assert.Null(w.Observe(Other, Enemy, T0.AddSeconds(2.7), IsEnemy));                         // 0.3 s left: too late for a sound
        var v = new BuffWatcher();
        v.Observe(Effect(Enemy, 113800501, duration: 5000), null, T0, IsEnemy);                    // the longer 근성 (a talent)
        Assert.Equal("근성", v.Observe(Other, Enemy, T0.AddSeconds(3.5), IsEnemy));
        var u = new BuffWatcher();
        u.Observe(Effect(Enemy, 113800401), null, T0, IsEnemy);
        Assert.Null(u.Observe(Other, Enemy, T0.AddSeconds(10), IsEnemy));                          // over
    }

    [Fact]
    public void The_list_shows_the_buffs_on_the_aimed_enemy_with_the_time_left_shortest_first()
    {
        var w = new BuffWatcher();
        w.Observe(Effect(Enemy, 100200001, duration: 5000), Enemy, T0, IsEnemy);
        w.Observe(Effect(Enemy, 152300501, duration: 6000), Enemy, T0.AddSeconds(1), IsEnemy);
        var list = w.Snapshot(Enemy, T0.AddSeconds(2), IsEnemy);
        Assert.Equal(["강인함", "빙설의 갑주"], list.Select(x => x.Name));
        Assert.Equal(3.3, list[0].Left, 3);    // 3 s + the 0.3 s the game shows more
        Assert.Equal(5.3, list[0].Total, 3);
        Assert.Empty(w.Snapshot(null, T0.AddSeconds(2), IsEnemy));            // not aimed
        Assert.Empty(w.Snapshot(Friend, T0.AddSeconds(2), IsEnemy));          // not an enemy
        Assert.Single(w.Snapshot(Enemy, T0.AddSeconds(5.5), IsEnemy));        // one is over
    }

    [Fact]
    public void A_dongmyeon_ended_early_by_himself_leaves_the_list()
    {
        var w = new BuffWatcher();
        w.Observe(Effect(Enemy, 154100401, duration: 7000), Enemy, T0, IsEnemy);
        Assert.Single(w.Snapshot(Enemy, T0.AddSeconds(2), IsEnemy));
        w.Observe(new DamageMessage(Enemy, Enemy, 4, 10000, 26304, [], 1541000413), Enemy, T0.AddSeconds(2.6), IsEnemy);
        Assert.Empty(w.Snapshot(Enemy, T0.AddSeconds(2.7), IsEnemy));
    }

    private static EffectAppliedMessage WithHandle(uint target, uint effect, uint handle, uint duration = 3000) => new(target, target, effect, duration, 0x13, handle, 0);
    private static EffectEndedMessage Ended(uint target, params uint[] handles) => new(target, [.. handles.Select(h => (h, (byte)1))]);

    [Fact]
    public void The_end_message_takes_a_buff_off_the_list_when_it_ends_early()
    {
        var w = new BuffWatcher();
        w.Observe(WithHandle(Enemy, 172700201, 77), Enemy, T0, IsEnemy);
        Assert.Single(w.Snapshot(Enemy, T0.AddSeconds(1), IsEnemy));
        w.Observe(Ended(Enemy, 77), Enemy, T0.AddSeconds(1.2), IsEnemy);          // ended by something else after 1.2 s
        Assert.Single(w.Snapshot(Enemy, T0.AddSeconds(1.4), IsEnemy));            // (the half second the game shows more is still counted)
        Assert.Empty(w.Snapshot(Enemy, T0.AddSeconds(1.6), IsEnemy));
    }

    [Fact]
    public void An_end_message_of_another_handle_or_another_player_changes_nothing()
    {
        var w = new BuffWatcher();
        w.Observe(WithHandle(Enemy, 172700201, 77), Enemy, T0, IsEnemy);
        w.Observe(Ended(Enemy, 78), Enemy, T0.AddSeconds(0.5), IsEnemy);
        w.Observe(Ended(Friend, 77), Enemy, T0.AddSeconds(0.5), IsEnemy);
        Assert.Single(w.Snapshot(Enemy, T0.AddSeconds(2), IsEnemy));
    }

    [Fact]
    public void The_two_effects_of_one_cast_end_the_buff_when_both_are_gone()
    {
        var w = new BuffWatcher();
        w.Observe(WithHandle(Enemy, 172700201, 77), Enemy, T0, IsEnemy);
        w.Observe(WithHandle(Enemy, 172700001, 78), Enemy, T0.AddSeconds(0.05), IsEnemy);
        w.Observe(Ended(Enemy, 77), Enemy, T0.AddSeconds(0.3), IsEnemy);         // one of them is replaced
        Assert.Single(w.Snapshot(Enemy, T0.AddSeconds(2), IsEnemy));
        w.Observe(Ended(Enemy, 78), Enemy, T0.AddSeconds(2.5), IsEnemy);
        Assert.Empty(w.Snapshot(Enemy, T0.AddSeconds(3), IsEnemy));
    }

    [Fact]
    public void A_player_who_comes_into_view_with_a_buff_has_it_on_the_list_and_is_not_told_by_sound()
    {
        var w = new BuffWatcher();
        var seen = new IdentityMessage(Enemy, "적", 60, 2, 2004, Effects: [new EffectAppliedMessage(Enemy, Enemy, 113800401, 3000, 0x13, 5, 0)]);
        Assert.Null(w.Observe(seen, Enemy, T0, IsEnemy));
        var list = w.Snapshot(Enemy, T0.AddSeconds(1), IsEnemy);
        Assert.Equal("근성", Assert.Single(list).Name);
        Assert.Null(w.Observe(Other, Friend, T0.AddSeconds(1.1), IsEnemy));
        Assert.Null(w.Observe(Other, Enemy, T0.AddSeconds(1.2), IsEnemy));       // aimed at him again: no sound for a buff whose time is not known
        w.Observe(Ended(Enemy, 5), Enemy, T0.AddSeconds(1.5), IsEnemy);
        Assert.Empty(w.Snapshot(Enemy, T0.AddSeconds(2), IsEnemy));
    }

    [Fact]
    public void The_time_left_of_a_buff_that_a_player_brought_into_view_comes_from_the_end_stamp()
    {
        var w = new BuffWatcher();
        const long Skew = 1520;   // the server clock is 1.52 s ahead of mine: every effect that lands tells (end stamp - arrival - duration) = this
        for (int i = 0; i < 10; i++)
        {
            var t = T0.AddSeconds(-20 + i);
            w.Observe(new EffectAppliedMessage(Friend, Friend, 100000311, 3000, 0x13, (uint)(i + 1), t.ToUnixTimeMilliseconds() + 3000 + Skew), null, t, IsEnemy);
        }
        // he comes into view with a 구원 that has 1.2 s left (3 s long)
        long end = T0.ToUnixTimeMilliseconds() + 1200 + Skew;
        w.Observe(new IdentityMessage(Enemy, "적", 60, 2, 2004, Effects: [new EffectAppliedMessage(Enemy, Enemy, 172700201, 3000, 0x13, 40, end)]), Enemy, T0, IsEnemy);
        var list = w.Snapshot(Enemy, T0, IsEnemy);
        Assert.Equal(1.2 + BuffWatcher.DisplayLag.TotalSeconds, Assert.Single(list).Left, 2);
    }

    [Fact]
    public void A_buff_brought_into_view_that_is_already_over_by_its_stamp_is_not_listed()
    {
        var w = new BuffWatcher();
        for (int i = 0; i < 10; i++)
        {
            var t = T0.AddSeconds(-20 + i);
            w.Observe(new EffectAppliedMessage(Friend, Friend, 100000311, 3000, 0x13, (uint)(i + 1), t.ToUnixTimeMilliseconds() + 3000 + 1520), null, t, IsEnemy);
        }
        long end = T0.ToUnixTimeMilliseconds() - 2000 + 1520;
        w.Observe(new IdentityMessage(Enemy, "적", 60, 2, 2004, Effects: [new EffectAppliedMessage(Enemy, Enemy, 172700201, 3000, 0x13, 40, end)]), Enemy, T0, IsEnemy);
        Assert.Empty(w.Snapshot(Enemy, T0.AddSeconds(0.1), IsEnemy));
    }

    [Fact]
    public void A_buff_that_lands_again_while_the_first_still_runs_is_not_told_again()
    {
        var w = new BuffWatcher();
        Assert.Equal("강인함", w.Observe(Effect(Enemy, 100200101, duration: 7000), Enemy, T0, IsEnemy));
        Assert.Null(w.Observe(Effect(Enemy, 100200101, duration: 7000), Enemy, T0.AddSeconds(3), IsEnemy));            // renewed after 3 s: no sound
        Assert.Equal("강인함", w.Observe(Effect(Enemy, 100200101, duration: 7000), Enemy, T0.AddSeconds(11), IsEnemy)); // after it was over: a new one
    }

    [Fact]
    public void A_renewal_is_not_told_when_the_end_message_of_the_first_comes_before_it()
    {
        var w = new BuffWatcher();
        Assert.Equal("강인함", w.Observe(WithHandle(Enemy, 100200101, 5, 7000), Enemy, T0, IsEnemy));
        w.Observe(Ended(Enemy, 5), Enemy, T0.AddSeconds(2), IsEnemy);                                       // replaced: its end comes first
        Assert.Null(w.Observe(WithHandle(Enemy, 100200101, 6, 7000), Enemy, T0.AddSeconds(2.05), IsEnemy));
    }
}
