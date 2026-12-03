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
        Assert.Equal(3, list[0].Left, 3);
        Assert.Equal(5, list[0].Total, 3);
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
}
