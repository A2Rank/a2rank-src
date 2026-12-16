using Aion2Meter.Core;
using Aion2Meter.Protocol;

public class SameServerKillTests
{
    private static readonly DateTimeOffset T0 = new(2026, 12, 16, 12, 3, 30, TimeSpan.Zero);

    [Fact]
    public void Someone_of_my_server_killed_by_another_server_of_my_race_is_not_my_kill()
    {
        // 2026-12-16 21:03: 1018 against 1019, both race 1; a 1019 player died at the hands of a 1018 player as my points came
        var matcher = new KillMatcher();
        matcher.EnterWorld(10, "호현", 1, 1019);
        matcher.OnIdentity(new IdentityMessage(20, "뀻", 50, 1, 1019));          // of my server
        matcher.OnIdentity(new IdentityMessage(30, "광주", 50, 1, 1018));        // of the other server
        matcher.OnIdentity(new IdentityMessage(40, "동료", 50, 1, 1019));
        matcher.OnDeath(new DeathMessage(20, 30, 1018, "광주", 1, true), T0);
        Assert.Null(matcher.OnPoint(70, T0.AddMilliseconds(50)));                   // not 뀻: unknown
        matcher.OnDeath(new DeathMessage(30, 40, 1019, "동료", 1, true), T0.AddSeconds(2));
        Assert.Equal("광주", matcher.OnPoint(14, T0.AddSeconds(2.05))?.Name);       // the one of the other server is
    }

    [Fact]
    public void Another_server_of_my_race_is_hostile_and_mine_is_not()
    {
        var matcher = new KillMatcher();
        matcher.EnterWorld(10, "호현", 1, 1019);
        matcher.OnIdentity(new IdentityMessage(20, "뀻", 50, 1, 1019));
        matcher.OnIdentity(new IdentityMessage(30, "광주", 50, 1, 1018));
        matcher.OnIdentity(new IdentityMessage(40, "마족", 50, 2, 2002));
        Assert.False(matcher.IsEnemy(20));
        Assert.True(matcher.IsEnemy(30));
        Assert.True(matcher.IsEnemy(40));
        Assert.False(matcher.IsEnemy(10));
    }

    [Fact]
    public void My_death_at_the_hands_of_another_server_of_my_race_is_found_without_my_entity()
    {
        var matcher = new KillMatcher();
        matcher.SetSelf("호현", 1, 1019);   // (entity not known yet: after a restart)
        matcher.OnDeath(new DeathMessage(99, 30, 1018, "광주", 1, true), T0);
        Assert.Equal("광주", matcher.OnPoint(-60, T0.AddMilliseconds(50))?.Name);
    }
}
