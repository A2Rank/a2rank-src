using System.Text.Json;
using Aion2Meter.Core;
using Aion2Meter.Protocol;

public class PartyCooldownTests
{
    private static readonly DateTimeOffset T0 = new(2026, 12, 7, 3, 0, 0, TimeSpan.Zero);

    [Fact]
    public void A_cast_goes_through_json_and_back()
    {
        var cast = new RelayCast(1739, 24, 24.7);
        using var doc = JsonDocument.Parse(cast.ToJson());
        Assert.Equal(cast, RelayCast.Parse(doc.RootElement));
    }

    [Theory]
    [InlineData("{\"s\":9999,\"l\":1,\"r\":1}")]    // not a skill of the table
    [InlineData("{\"s\":1739,\"l\":500,\"r\":1}")]  // level out of range
    [InlineData("{\"s\":1739,\"l\":20,\"r\":95}")]  // reduction out of range
    [InlineData("{\"x\":1}")]
    [InlineData("[1]")]
    public void What_does_not_fit_is_left_out(string json)
    {
        using var doc = JsonDocument.Parse(json);
        Assert.Null(RelayCast.Parse(doc.RootElement));
    }

    [Fact]
    public void The_cooldown_of_a_member_runs_from_the_arrival_with_his_level_and_reduction()
    {
        var names = new Dictionary<ulong, string> { [1] = "수호두부", [2] = "프라임" };
        var board = new PartyCooldownBoard();
        Assert.True(board.Observe(1, new RelayCast(1739, 20, 25), T0));                // 소환 부활 at 20: 82 s, 25 % off = 61.5 s
        Assert.False(board.Observe(1, new RelayCast(9999, 1, 0), T0));
        board.Observe(2, new RelayCast(1232, 0, 10), T0);                              // 네자칸의 방패: 60 s fixed, 10 % off = 54 s
        var list = board.Snapshot(T0.AddSeconds(10), names);
        Assert.Equal(["네자칸의 방패 (프라)", "소환 부활 (수호)"], list.Select(c => c.Name).Order(StringComparer.Ordinal));
        var rez = list.Single(c => c.Name.StartsWith("소환"));
        Assert.Equal(61.5, rez.Total, 2);
        Assert.Equal(51.5, rez.Left, 2);
        Assert.Equal(0, board.Snapshot(T0.AddSeconds(100), names).Single(c => c.Name.StartsWith("소환")).Left);
        Assert.Single(board.Snapshot(T0, new Dictionary<ulong, string> { [2] = "프라임" }));   // 수호두부 left the party
    }

    [Fact]
    public void The_short_name_grows_while_another_member_starts_the_same()
    {
        var names = new Dictionary<ulong, string> { [1] = "수프", [2] = "수프라임", [3] = "철수", [4] = "" };
        Assert.Equal("철수", PartyCooldownBoard.Label("철수", 3, names));
        Assert.Equal("수프", PartyCooldownBoard.Label("수프", 1, names));   // 수프라임 starts with 수프, but 수프 is whole: it stays
        Assert.Equal("수프라임", PartyCooldownBoard.Label("수프라임", 2, new Dictionary<ulong, string> { [2] = "수프라임", [5] = "수프라이" }));   // two and three characters clash: the whole name
        Assert.Equal("수프라", PartyCooldownBoard.Label("수프라임", 2, new Dictionary<ulong, string> { [2] = "수프라임", [5] = "수프트" }));
        Assert.Equal("??", PartyCooldownBoard.Label("", 4, names));
    }

    [Fact]
    public void My_own_character_id_is_the_member_with_my_name()
    {
        var party = new PartyTracker();
        Assert.Null(party.SelfId("나"));
        party.Handle(new PartyFormedMessage(77, "나", "guid", [(88, "친구")]), "나");
        Assert.Equal(77ul, party.SelfId("나"));
        Assert.Equal(["나", "친구"], party.Members.Values.Order());
        Assert.Null(party.SelfId("모르는"));
    }

    [Fact]
    public void The_start_of_a_cast_of_somebody_is_read()
    {
        // 2026-12-07 02:00:36 my own 소환 부활 (entity 15440, skill 17390040, level 20)
        var cast = Assert.IsType<OtherCastMessage>(MessageParser.Parse(Convert.FromHexString("1c38d07801d85909011400d078000000005917df3f01")));
        Assert.Equal((15440u, 17390040u, 20), (cast.Entity, cast.SkillId, cast.Level));
    }

    [Fact]
    public void Casts_of_others_are_told_by_the_cast_message_or_the_effect_of_the_skill()
    {
        const uint Me = 1, Friend = 2;
        Assert.Equal((Friend, 1739u, true, 20), OtherCasts.Of(new OtherCastMessage(Friend, 17390040, 20), Me));
        Assert.Null(OtherCasts.Of(new OtherCastMessage(Me, 17390040, 20), Me));                                          // mine: I know
        Assert.Null(OtherCasts.Of(new OtherCastMessage(Friend, 11790000, 5), Me));                                       // a skill that is not followed
        Assert.Equal((Friend, 1825u, false, 0), OtherCasts.Of(new EffectAppliedMessage(Friend, Friend, 182500501, 22500, 19), Me)); // 질풍의 권능 on himself
        Assert.Equal((Friend, 1727u, false, 0), OtherCasts.Of(new EffectAppliedMessage(Me, Friend, 172701471, 3000, 19), Me));      // 구원 that reached me
        Assert.Null(OtherCasts.Of(new EffectAppliedMessage(Friend, Me, 182500501, 22500, 19), Me));                       // my own effect on somebody
        Assert.Null(OtherCasts.Of(new EffectAppliedMessage(Friend, Friend, 100000322, 3000, 19), Me));                    // 넘어짐: no skill of the table
    }

    [Fact]
    public void A_seen_cast_is_an_estimate_counted_once_and_never_replaces_the_cast_of_his_own_app()
    {
        var names = new Dictionary<ulong, string> { [1] = "수호두부" };
        var board = new PartyCooldownBoard();
        Assert.True(board.Observe(1, 1727u, T0));
        Assert.False(board.Observe(1, 1727u, T0.AddSeconds(1)));          // the same 구원 landing on another
        var seen = board.Snapshot(T0, names).Single();
        Assert.Equal("구원 (수호·추정)", seen.Name);
        Assert.Equal(112 * 0.75, seen.Total, 2);                           // level 20 by default, 25 % off
        board.Observe(1, new RelayCast(1727, 25, 40), T0.AddSeconds(2));   // his app tells his real reduction
        var own = board.Snapshot(T0.AddSeconds(2), names).Single();
        Assert.Equal(("구원 (수호)", Math.Round(102 * 0.6, 2)), (own.Name, Math.Round(own.Total, 2)));
        Assert.False(board.Observe(1, 1727u, T0.AddSeconds(5)));           // seen again within 10 s: still the same cast
    }

    [Fact]
    public void Two_members_of_the_same_class_casting_together_do_not_hide_each_other()
    {
        // the same skill of two 호법성 within a second: each has his own line (the same cast is only the same caster seen twice)
        var names = new Dictionary<ulong, string> { [1] = "수호두부", [2] = "프라임" };
        var board = new PartyCooldownBoard();
        Assert.True(board.Observe(1, 1825u, T0));
        Assert.True(board.Observe(2, 1825u, T0.AddSeconds(0.4)));
        Assert.False(board.Observe(1, 1825u, T0.AddSeconds(0.5)));       // his own second sighting
        Assert.Equal(["질풍의 권능 (수호·추정)", "질풍의 권능 (프라·추정)"], board.Snapshot(T0, names).Select(c => c.Name));
    }

    [Fact]
    public void A_cast_that_starts_again_within_seconds_counts_from_the_latest_start()
    {
        // 2026-12-06: the same player started 소환 부활 again 1.9 s after (a cut-off cast is tried again)
        var names = new Dictionary<ulong, string> { [1] = "수호두부" };
        var board = new PartyCooldownBoard();
        Assert.True(board.Observe(1, 1739u, T0, started: true));
        Assert.True(board.Observe(1, 1739u, T0.AddSeconds(1.9), started: true));
        Assert.Equal(82 * 0.75, board.Snapshot(T0.AddSeconds(1.9), names).Single().Left, 2);   // from the second start
        // effects of one cast (every target gets one) keep the first
        Assert.True(board.Observe(1, 1727u, T0));
        Assert.False(board.Observe(1, 1727u, T0.AddSeconds(0.3)));
    }

    [Fact]
    public void A_cast_that_was_cut_off_runs_no_cooldown()
    {
        // 2026-12-07 04:20:12: 소환 부활 started (1C 38) and cut off 0.65 s later (21 38), the game ran no cooldown
        var cut = Assert.IsType<CastCanceledMessage>(MessageParser.Parse(Convert.FromHexString("2138c5390000d859090100")));
        Assert.NotEqual(0u, cut.Entity);
        Assert.Equal(17390040u, cut.SkillId);
        Assert.Equal((cut.Entity, 1739u), OtherCasts.CanceledOf(cut));

        var board = new PartyCooldownBoard();
        board.Observe(1, 1739u, T0, started: true);
        board.Cancel(1, 1739u, T0.AddSeconds(0.65));
        Assert.Empty(board.Snapshot(T0.AddSeconds(1), new Dictionary<ulong, string> { [1] = "수호두부" }));
    }

    [Fact]
    public void The_recast_reduction_is_read_from_the_official_page()
    {
        // 2026-12-07, one character: 환상 147 (-14.7%), the 기타 title +5% and one board +5% were the 24.7% of the game
        const string info = """{"stat":{"statList":[{"name":"시간[시엘]","statSecondList":["전투 속도 +13.3%"],"type":"Time","value":133},{"name":"환상[카이시넬]","statSecondList":["재시전 시간 -14.7%","철벽 관통 +14.7%"],"type":"Illusion","value":147}]},"title":{"titleList":[{"equipCategory":"Defense","equipStatList":[{"desc":"피해 내성 +5%"}]},{"equipCategory":"Etc","equipStatList":[{"desc":"전투 속도 +5%"},{"desc":"재시전 시간 감소 +5%"}]}]},"daevanion":{"boardList":[{"id":71,"open":1},{"id":75,"open":1},{"id":99,"open":0}]}}""";
        Assert.Equal(19.7, NcCharacterData.RecastOfInfo(info), 3);
        Assert.Equal(0, NcCharacterData.RecastOfInfo("not json"));
    }

    [Fact]
    public void A_read_reduction_replaces_the_fixed_estimate_also_for_casts_seen_before()
    {
        var names = new Dictionary<ulong, string> { [1] = "수호두부" };
        var board = new PartyCooldownBoard();
        board.Observe(1, 1727u, T0);
        Assert.Equal(112 * 0.75, board.Snapshot(T0, names).Single().Total, 2);   // 구원 at level 20: 112 s, the fixed 25 %
        board.SetReduction(1, 24.7);
        Assert.True(board.KnowsReduction(1));
        Assert.Equal(112 * 0.753, board.Snapshot(T0, names).Single().Total, 2);
        board.Observe(1, 1232u, T0.AddSeconds(30));
        Assert.Equal(60 * 0.753, board.Snapshot(T0.AddSeconds(30), names).Single(x => x.Name.StartsWith("네자칸")).Total, 2);
    }

    [Fact]
    public void The_level_in_the_start_of_a_cast_is_used()
    {
        // 2026-12-07: the level byte of 1C 38 is the caster's real level (my own casts: 24 when I had set 24, else 20; others: 20, 21, 23)
        var names = new Dictionary<ulong, string> { [1] = "수호두부" };
        var board = new PartyCooldownBoard();
        board.Observe(1, 1739u, T0, started: true, level: 23);
        Assert.Equal((120 - 2 * 22) * 0.75, board.Snapshot(T0, names).Single().Total, 2);
        var mine = new CooldownBoard();
        mine.NoteLevel(1739, 24);
        Assert.Equal(24, mine.LevelOf(CooldownBoard.Find(1739)!));
        mine.NoteLevel(1739, 0);   // nonsense is ignored
        Assert.Equal(24, mine.LevelOf(CooldownBoard.Find(1739)!));
    }

    [Fact]
    public void Shock_release_is_seen_as_the_toughness_a_player_puts_on_himself_and_gets_the_reduction()
    {
        // 강인함 (100200001 / 100200101) is always applied by the player to himself in the recordings (4425 of 4425); 충격 해제 is 41 s at level 20, the reduction applies (the user, 2026-12-07)
        const uint Me = 1, Friend = 2;
        Assert.Equal((Friend, 1002u, false, 0), OtherCasts.Of(new EffectAppliedMessage(Friend, Friend, 100200001, 5000, 19), Me));
        Assert.Null(OtherCasts.Of(new EffectAppliedMessage(Me, Friend, 100200001, 5000, 19), Me));   // put on somebody else: not this skill
        var names = new Dictionary<ulong, string> { [1] = "수호두부" };
        var board = new PartyCooldownBoard();
        board.Observe(1, 1002u, T0);
        Assert.Equal(41 * 0.75, board.Snapshot(T0, names).Single().Total, 2);   // the fixed 25 % of a member who does not use the app
    }
}
