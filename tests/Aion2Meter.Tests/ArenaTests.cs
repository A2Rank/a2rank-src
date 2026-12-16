using Aion2Meter.Core;
using Aion2Meter.Protocol;

namespace Aion2Meter.Tests;

public class ArenaTests
{
    private static readonly DateTimeOffset T0 = new(2026, 12, 3, 14, 0, 0, TimeSpan.FromHours(9));

    [Fact]
    public void The_end_of_an_arena_match_is_read_from_the_recorded_messages()
    {
        var lost = Assert.IsType<ArenaResultMessage>(MessageParser.Parse(Convert.FromHexString("28e302c10500000201d98701000000ee0300030000")));
        Assert.Equal((100313u, 0, 3), (lost.CharacterId, lost.Wins, lost.Losses));
        var won = Assert.IsType<ArenaResultMessage>(MessageParser.Parse(Convert.FromHexString("28e302f50500000301513800000000ee0303000003")));
        Assert.Equal((14417u, 3, 0), (won.CharacterId, won.Wins, won.Losses));
    }

    [Theory]
    [InlineData(3, 0, 3, 0)]
    [InlineData(0, 3, 0, 3)]
    [InlineData(2, 1, 2, 1)]
    [InlineData(0, 0, 0, 0)]
    public void Every_round_of_an_arena_match_is_a_kill_or_a_death_against_the_one_I_fought(int wins, int losses, int kills, int deaths)
    {
        var matcher = new KillMatcher();
        matcher.EnterWorld(10, "나", 1, 1019);
        matcher.OnIdentity(new IdentityMessage(20, "상대", 50, 2, 2002));
        matcher.Damage.Add(new DamageMessage(10, 20, 0x02, 1000, 500, [], 1000000), 10, T0);
        matcher.Damage.Add(new DamageMessage(20, 10, 0x02, 1000, 300, [], 1000000), 10, T0.AddSeconds(1));
        var records = matcher.OnArena(new ArenaResultMessage(99, wins, losses), T0.AddSeconds(5));
        Assert.Equal(kills, records.Count(r => r.Delta > 0));
        Assert.Equal(deaths, records.Count(r => r.Delta < 0));
        Assert.All(records, r => Assert.Equal("상대", r.Name));
        if (records.Count == 0) return;
        Assert.Equal(300, records[0].Damage!.Dealt);   // (the damage of the match is on the first one only)
        Assert.All(records.Skip(1), r => Assert.Null(r.Damage));
    }

    [Fact]
    public void A_round_is_a_kill_or_a_death_when_it_ends_and_the_end_of_the_match_adds_only_the_missing_ones()
    {
        var matcher = new KillMatcher();
        matcher.EnterWorld(10, "나", 1, 1019);
        matcher.OnIdentity(new IdentityMessage(20, "상대", 50, 1, 1006, 0, 0, 5054));
        matcher.Damage.Add(new DamageMessage(20, 10, 0x02, 1000, 300, [], 1000000), 10, T0);
        var won = matcher.OnArenaRound(new ArenaRoundMessage(14417, 5054), T0.AddSeconds(2));    // the one I fought lost the round
        Assert.NotNull(won);
        Assert.Equal((1, "상대", 300L), (Math.Sign(won!.Delta), won.Name, won.Damage!.Dealt));
        matcher.EnterWorld(10, "나", 1, 1019);                                                    // (a round that I lose brings me into the world again: his identity is forgotten)
        var lost = matcher.OnArenaRound(new ArenaRoundMessage(5054, 14417), T0.AddSeconds(30));
        Assert.Equal(-1, Math.Sign(lost!.Delta));
        matcher.Damage.Add(new DamageMessage(20, 10, 0x02, 1000, 100, [], 1000000), 10, T0.AddSeconds(40));
        var rest = matcher.OnArena(new ArenaResultMessage(14417, 2, 1), T0.AddSeconds(50));        // 2:1 in all: one more win is missing
        Assert.Single(rest);
        Assert.True(rest[0].Delta > 0);
    }

    [Fact]
    public void The_one_I_duel_is_hostile_whatever_the_race_until_the_result()
    {
        var parsed = Assert.IsType<DuelStatusMessage>(MessageParser.Parse(Convert.FromHexString("0994d34900003428000002b45006ed98b8ed9884e4640cec8898ed98b8eb9190ebb6808d9d2838a2010000")));
        Assert.Equal((10292u, (byte)2, "호현", "수호두부"), (parsed.MyEntity, parsed.State, parsed.FirstName, parsed.SecondName));
        var matcher = new KillMatcher();
        matcher.EnterWorld(10292, "호현", 1, 1019);
        matcher.OnIdentity(new IdentityMessage(12900, "수호두부", 50, 1, 1019));   // the same race and server (another server of my race is hostile since 2026-12-16)
        Assert.False(matcher.IsEnemy(12900));
        matcher.OnDuelStatus(parsed);
        Assert.True(matcher.IsEnemy(12900));
        Assert.False(matcher.IsEnemy(10292));
        matcher.OnDuel(new DuelMessage(12900, 10292, "수호두부", "호현"), T0);
        Assert.False(matcher.IsEnemy(12900));
    }


    [Fact]
    public void The_one_who_asked_for_the_duel_is_hostile_although_the_message_names_his_entity_as_mine()
    {
        // 2026-12-07: when the other one asks for the duel, the status message carries HIS entity as "my entity" and his name first
        var matcher = new KillMatcher();
        matcher.EnterWorld(985, "호현", 1, 1019);
        matcher.OnIdentity(new IdentityMessage(9505, "수호두부", 50, 1, 1019));
        matcher.OnDuelStatus(new DuelStatusMessage(9505, 2, "수호두부", "호현"));
        Assert.True(matcher.IsEnemy(9505));
        Assert.False(matcher.IsEnemy(985));
    }
    [Fact]
    public void Everyone_in_the_arena_is_hostile_whatever_the_race()
    {
        var matcher = new KillMatcher();
        matcher.EnterWorld(10, "나", 1, 1019);
        matcher.OnIdentity(new IdentityMessage(20, "상대", 50, 1, 1019));   // the same race and server as mine
        Assert.False(matcher.IsEnemy(20));
        matcher.NoteArena();
        Assert.True(matcher.IsEnemy(20));
        Assert.False(matcher.IsEnemy(10));
        matcher.ClearConnection();
        Assert.False(matcher.InArena);
    }
}
