using Aion2Meter.Core;
using Aion2Meter.Protocol;

public class CooldownBoardTests
{
    private static readonly DateTimeOffset T0 = new(2026, 12, 7, 1, 21, 28, TimeSpan.Zero);

    [Fact]
    public void The_use_of_a_skill_of_mine_is_read()
    {
        // 2026-12-07 01:21:28 유스티엘의 권능, 01:21:29 고결한 기운
        Assert.Equal(17420040u, Assert.IsType<SkillCastMessage>(MessageParser.Parse(Convert.FromHexString("013800000008cf0901"))).SkillId);
        Assert.Equal(17440040u, Assert.IsType<SkillCastMessage>(MessageParser.Parse(Convert.FromHexString("0138000000281d0a01"))).SkillId);
        Assert.Null(MessageParser.Parse(Convert.FromHexString("013800041808cf0901")));   // another prefix: not mine
    }

    [Fact]
    public void The_cooldown_runs_down_from_the_base_time_shortened_by_the_reduction()
    {
        var board = new CooldownBoard();
        Assert.Empty(board.Snapshot(T0, 29.2));
        Assert.True(board.Observe(new SkillCastMessage(17420040), T0));
        Assert.False(board.Observe(new SkillCastMessage(123), T0));
        var now = board.Snapshot(T0, 29.2).Single();
        Assert.Equal("유스티엘의 권능", now.Name);
        Assert.Equal(42.48, now.Total, 2);
        Assert.Equal(42.48, now.Left, 2);
        Assert.Equal(12.48, board.Snapshot(T0.AddSeconds(30), 29.2).Single().Left, 2);
        Assert.Equal(0, board.Snapshot(T0.AddSeconds(60), 29.2).Single().Left);
        Assert.Equal(60, board.Snapshot(T0, 0).Single().Total);
    }

    [Fact]
    public void Summon_resurrection_and_salvation_use_their_level_for_the_base_time()
    {
        // 소환 부활 comes as 1B 38 00 00 and the id (2026-12-07 02:00:36), 구원 as 01 38 (02:00:39); levels 20 and 25 with 25.2% reduction: 82 s and 102 s before it
        Assert.Equal(17390040u, Assert.IsType<SkillCastMessage>(MessageParser.Parse(Convert.FromHexString("1b380000d8590901"))).SkillId);
        var board = new CooldownBoard();
        Assert.True(board.Observe(new SkillCastMessage(17390040), T0));
        Assert.True(board.Observe(new SkillCastMessage(17270052), T0));
        var both = board.Snapshot(T0, 0);
        Assert.Equal([("소환 부활", 82.0), ("구원", 112.0)], both.Select(c => (c.Name, c.Total)));
        board.Observe(new SkillLevelsMessage(new Dictionary<uint, int> { [17270000] = 20, [17390000] = 1 }), T0);
        Assert.Equal([120.0, 112.0], board.Snapshot(T0, 0).Select(c => c.Total));
    }

    [Fact]
    public void A_level_change_of_a_skill_is_read()
    {
        // 2026-12-07 02:06: 소환 부활 to 24, 구원 reset to 0
        var up = Assert.IsType<SkillLevelsMessage>(MessageParser.Parse(Convert.FromHexString("133801b059090101b05909011818000000000003")));
        Assert.Equal(24, up.Levels[17390000]);
        var board = new CooldownBoard();
        board.Observe(up, T0);
        board.Observe(new SkillCastMessage(17390040), T0);
        Assert.Equal(120 - 2 * 23, board.Snapshot(T0, 0).Single().Total);
        Assert.Equal(0, Assert.IsType<SkillLevelsMessage>(MessageParser.Parse(Convert.FromHexString("133801f084070101f08407010000000000000005"))).Levels[17270000]);
    }

    [Fact]
    public void Fixed_and_stepped_times_of_the_other_skills()
    {
        var board = new CooldownBoard();
        foreach (var id in new uint[] { 18240040, 18250050, 18440040 }) board.Observe(new SkillCastMessage(id), T0);
        Assert.Equal([90.0, 90.0, 142.0], board.Snapshot(T0, 0).Select(c => c.Total));   // 결계의 주문 at 20 (the default): 180 - 2 x 19 = 142 s (the user, 2026-12-07)
        board.Observe(new SkillLevelsMessage(new Dictionary<uint, int> { [18250000] = 4 }), T0);
        Assert.Equal(120, board.Snapshot(T0, 0)[1].Total);
    }

    [Fact]
    public void A_running_cooldown_keeps_the_reduction_of_the_moment_it_started()
    {
        // 질풍의 권능 gives +20 % right after its own cast: its own cooldown (90 s) must not change with it
        var board = new CooldownBoard();
        board.Observe(new SkillCastMessage(18250050), T0, 21.8);
        Assert.Equal(90 * (1 - 0.218), board.Snapshot(T0, 41.8).Single(c => c.Name == "질풍의 권능").Total, 3);
        board.Observe(new SkillCastMessage(18240040), T0.AddSeconds(1), 41.8);
        Assert.Equal(90 * (1 - 0.418), board.Snapshot(T0, 0).Single(c => c.Name == "차단의 권능").Total, 3);
    }

    [Fact]
    public void MyCastHasANewNumberSinceTheUpdate()
    {
        // 2026-12-16 13:44:11 (after that day's update): 59 CC instead of 01 38, the same bytes
        Assert.Equal(new SkillCastMessage(14_020_240), MessageParser.Parse(Convert.FromHexString("59cc00000090eed500")));
        Assert.Equal(new SkillCastMessage(14_020_240), MessageParser.Parse(Convert.FromHexString("013800000090eed500")));
    }
}
