using Aion2Meter.Core;
using Aion2Meter.Protocol;
using Xunit;

public class AbyssTests
{
    private static readonly DateTimeOffset T0 = new(2026, 12, 1, 21, 0, 0, TimeSpan.FromHours(9));
    private static readonly StreamToken Token = new(new FlowKey("1.1.1.1", 1, "2.2.2.2", 2), 1);

    [Fact]
    public void The_count_is_read_from_a_real_message()
    {
        // 22:22:43 on 2026-12-01: 345,413 + 28 = 345,441 Abyss points held
        var m = Assert.IsType<ItemCountMessage>(MessageParser.Parse(Convert.FromHexString("1b560101005ada1500008100002333703761450500000000000102000000000000000000000000000b0000")));
        Assert.Equal(new ItemCountMessage(ItemCountMessage.AbyssPoints, 345_441), m);
        Assert.Null(MessageParser.Parse(Convert.FromHexString("1b560101005ada15000081000023337037614505")));   // cut
    }

    [Fact]
    public void ABoxGivesTwoItemsAtOnce()
    {
        // 2026-12-16 13:23:26: a box gave 37,587 Abyss points (1,263,360 -> 1,300,947) and another currency in one update
        var box = Convert.FromHexString("1b56020100b56b05000012000023337037d3d9130000000000010100000000000000000000000000310000010053f10200000e0000213370373873bf00000000000100000000000000000000000000310000");
        Assert.Equal(new ItemCountMessage(ItemCountMessage.AbyssPoints, 1_300_947), MessageParser.Parse(box));
        // three items without the Abyss points: not them
        var other = Convert.FromHexString("1b56030100d1eb050000160000213370373a41be000000000001000000000000000000000000000000090002005052020000110000795d8b0c0000000000000000015100000000000000000000000000090001001ac40200001300003733703760a504000000000001050000000000000000000000000a0000");
        Assert.NotEqual(ItemCountMessage.AbyssPoints, Assert.IsType<ItemCountMessage>(MessageParser.Parse(other)).Item);
    }

    [Fact]
    public void The_count_is_found_in_the_list_of_items()
    {
        // two items of the list: another one, then the Abyss points (345,413)
        var list = Convert.FromHexString("11561002e205" + "0547 0c00 00ba01 00 37337037 4f6a0700 00000000".Replace(" ", "") + "00" + "84190a00 00d401 00 23337037 45450500 00000000".Replace(" ", "") + "0102");
        Assert.Equal(new ItemCountMessage(ItemCountMessage.AbyssPoints, 345_413, Listed: true), MessageParser.Parse(list));
    }

    [Fact]
    public void Only_what_is_gained_is_counted_and_a_purchase_is_not()
    {
        using var store = new MeterStore(":memory:");
        var s = new MeterSession(store, ResetMode.OnTheHour, 3, T0);
        s.Start(T0);
        ulong rank = 41_000_000;
        s.Handle(new MessageEvent(Token, T0.AddSeconds(0.5), new PointMessage(rank)));
        void Total(uint v, int sec, bool hunt = true)
        {
            if (hunt) s.Handle(new MessageEvent(Token, T0.AddSeconds(sec - 0.05), new PointMessage(rank += 50)));   // (the rank points of a hunt)
            s.Handle(new MessageEvent(Token, T0.AddSeconds(sec), new ItemCountMessage(ItemCountMessage.AbyssPoints, v)));
        }
        Total(1_000_000, 1, hunt: false);   // the baseline
        Total(1_000_028, 2);   // +28
        Total(1_000_100, 3);   // +72
        Total(990_100, 4, hunt: false);     // bought something: -10,000, not counted
        Total(990_120, 5);     // +20
        Total(990_620, 7, hunt: false);     // +500 with no rank points (a box): counted too
        s.Handle(new MessageEvent(Token, T0.AddSeconds(30), new PointMessage(rank)));   // (any later message)
        Assert.Equal(620, s.AbyssBuckets.Current!.Gain);
        Assert.Equal(0, s.AbyssBuckets.Current.Loss);
        Assert.Equal(990_620UL, s.Abyss.Total);
    }

    [Fact]
    public void The_periods_continue_after_the_app_was_closed()
    {
        string path = Path.Combine(Path.GetTempPath(), "abyss-" + Guid.NewGuid().ToString("N") + ".db");
        try
        {
            using (var store = new MeterStore(path))
            {
                var s = new MeterSession(store, ResetMode.OnTheHour, 3, T0);
                s.Start(T0);
                s.Handle(new MessageEvent(Token, T0.AddSeconds(1), new EnterWorldMessage(13313, "아라", 1019)));
                s.Handle(new MessageEvent(Token, T0.AddSeconds(1.5), new PointMessage(41_000_000)));
                s.Handle(new MessageEvent(Token, T0.AddSeconds(2), new ItemCountMessage(ItemCountMessage.AbyssPoints, 1_000_000)));
                s.Handle(new MessageEvent(Token, T0.AddSeconds(2.95), new PointMessage(41_000_019)));
                s.Handle(new MessageEvent(Token, T0.AddSeconds(3), new ItemCountMessage(ItemCountMessage.AbyssPoints, 1_000_028)));
                s.Handle(new MessageEvent(Token, T0.AddSeconds(5), new PointMessage(41_000_019)));   // (any later message)
            }
            using (var store = new MeterStore(path))
            {
                var s = new MeterSession(store, ResetMode.OnTheHour, 3, T0.AddMinutes(5));
                Assert.Equal(28, s.AbyssBuckets.Current!.Gain);
                s.Start(T0.AddMinutes(5));
                s.Handle(new MessageEvent(Token, T0.AddMinutes(6), new ItemCountMessage(ItemCountMessage.AbyssPoints, 1_000_028)));
                s.Handle(new MessageEvent(Token, T0.AddMinutes(6.5), new PointMessage(41_000_019)));
                s.Handle(new MessageEvent(Token, T0.AddMinutes(7).AddSeconds(-0.05), new PointMessage(41_000_033)));
                s.Handle(new MessageEvent(Token, T0.AddMinutes(7), new ItemCountMessage(ItemCountMessage.AbyssPoints, 1_000_048)));
                s.Handle(new MessageEvent(Token, T0.AddMinutes(8), new PointMessage(41_000_033)));   // (any later message)
                Assert.Equal(48, s.AbyssBuckets.Current!.Gain);
                Assert.Equal(48, s.AbyssBuckets.DayTotal(Kst.Day(T0)).Gain);
            }
        }
        finally { foreach (var f in Directory.GetFiles(Path.GetTempPath(), Path.GetFileName(path) + "*")) try { File.Delete(f); } catch { } }
    }

    [Fact]
    public void The_gains_are_paired_with_their_rank_points_in_either_order()
    {
        var p = new AbyssPairer();
        Assert.Empty(p.AddRank(19, T0));                                                      // the rank points first, the Abyss points 0.1 s later
        var g = Assert.Single(p.AddAbyss(28, T0.AddSeconds(0.1)));
        Assert.Equal((28L, AbyssZone.Abyss), (g.Amount, g.Zone));
        Assert.Empty(p.AddAbyss(618, T0.AddSeconds(5)));                                      // the Abyss points first
        g = Assert.Single(p.AddRank(2905, T0.AddSeconds(5.1)));
        Assert.Equal((618L, AbyssZone.Sigong), (g.Amount, g.Zone));
        // two together are paired in the order they came
        p.AddRank(19, T0.AddSeconds(10)); p.AddRank(18, T0.AddSeconds(10.0));
        Assert.Equal([28L, 26L], new[] { p.AddAbyss(28, T0.AddSeconds(10.1)), p.AddAbyss(26, T0.AddSeconds(10.1)) }.SelectMany(x => x).Select(x => x.Amount));
    }

    [Fact]
    public void Abyss_points_without_rank_points_are_final_without_a_zone()
    {
        var p = new AbyssPairer();
        Assert.Empty(p.AddAbyss(40, T0));
        Assert.Empty(p.Expire(T0.AddSeconds(0.2)));                                           // its rank points could still come
        var g = Assert.Single(p.Expire(T0.AddSeconds(0.5)));
        Assert.Equal((40L, AbyssZone.Unknown), (g.Amount, g.Zone));
        Assert.Empty(p.Expire(T0.AddSeconds(30)));
    }

    [Fact]
    public void A_period_adds_the_gains_up_by_zone()
    {
        using var store = new MeterStore(":memory:");
        var s = new MeterSession(store, ResetMode.OnTheHour, 3, T0);
        s.Start(T0);
        void Feed(GameMessage m, double sec) => s.Handle(new MessageEvent(Token, T0.AddSeconds(sec), m));
        Feed(new EnterWorldMessage(13313, "아라", 1019), 1);
        Feed(new PointMessage(41_000_000), 2);
        Feed(new ItemCountMessage(ItemCountMessage.AbyssPoints, 100_000, Listed: true), 2);
        ulong rank = 41_000_000, held = 100_000;
        void Gain(long r, long a, double sec)
        {
            rank += (ulong)r; held += (ulong)a;
            Feed(new PointMessage(rank), sec);
            Feed(new ItemCountMessage(ItemCountMessage.AbyssPoints, (uint)held), sec + 0.1);
        }
        Gain(19, 28, 10);        // the Abyss
        Gain(2905, 618, 20);     // 시공 (the limit is full)
        Gain(55, 79, 30);        // the Abyss
        Feed(new ItemCountMessage(ItemCountMessage.AbyssPoints, (uint)(held - 1000)), 40);   // bought: not a gain
        Feed(new PointMessage(rank), 60);                                                      // (any later message)
        Assert.Equal((107L, 618L, 0L), store.AbyssGainSums("1019:아라", T0, T0.AddHours(1)));
        Assert.Equal((0L, 0L, 0L), store.AbyssGainSums("1019:아라", T0.AddHours(1), T0.AddHours(2)));
    }

    [Fact]
    public void What_came_with_a_monster_is_the_abyss_whatever_the_share()
    {
        Assert.Equal(AbyssZone.Abyss, AbyssZones.Of(46, 98, monster: true));     // 2.14
        Assert.Equal(AbyssZone.Abyss, AbyssZones.Of(105, 242, monster: true));   // (2.30 as a player kill would be 시공)
        var p = new AbyssPairer();
        p.AddRank(46, T0, monster: true);
        Assert.Equal(AbyssZone.Abyss, Assert.Single(p.AddAbyss(98, T0.AddSeconds(0.1))).Zone);
    }

    private static (MeterSession, Action<GameMessage, double>) Fight(MeterStore store)
    {
        var s = new MeterSession(store, ResetMode.OnTheHour, 3, T0);
        s.Start(T0);
        void Feed(GameMessage m, double sec) => s.Handle(new MessageEvent(Token, T0.AddSeconds(sec), m));
        Feed(new EnterWorldMessage(13313, "아라", 1019), 1);
        Feed(new IdentityMessage(3068, "료이치", 55, 2, 2004), 1.1);
        Feed(new PointMessage(41_000_000), 2);                                             // baselines
        Feed(new ItemCountMessage(ItemCountMessage.AbyssPoints, 100_000, Listed: true), 2);
        return (s, Feed);
    }

    [Fact]
    public void A_kill_takes_the_abyss_points_that_come_a_moment_after_its_rank_points()
    {
        using var store = new MeterStore(":memory:");
        var (s, feed) = Fight(store);
        feed(new DeathMessage(3068, 13313, 1019, "아라", 1, true), 10);
        feed(new PointMessage(41_000_019), 10.02);
        Assert.Equal(0, s.Kills.KillCount);                                                 // waits for them
        feed(new ItemCountMessage(ItemCountMessage.AbyssPoints, 100_028), 10.12);
        var kill = Assert.Single(Assert.Single(s.Kills.Sorted()).Entries!);
        Assert.Equal((19L, 28L, AbyssZone.Abyss), (kill.Delta, kill.Abyss, kill.Zone));
        Assert.Equal(28, Assert.Single(store.KillsSince("1019:아라", T0)).Abyss);          // and keeps them
    }

    [Fact]
    public void A_kill_without_abyss_points_is_final_a_moment_later_and_points_that_came_first_are_found()
    {
        using var store = new MeterStore(":memory:");
        var (s, feed) = Fight(store);
        feed(new DeathMessage(3068, 13313, 1019, "아라", 1, true), 10);
        feed(new PointMessage(41_000_019), 10.02);
        feed(new PointMessage(41_000_019), 11);                                              // (any later message)
        Assert.Equal((1, 0L), (s.Kills.KillCount, s.Kills.Sorted()[0].Entries![0].Abyss));
        feed(new DeathMessage(3069, 13313, 1019, "아라", 1, true), 20);
        feed(new IdentityMessage(3069, "카린", 55, 2, 2004), 20);
        feed(new ItemCountMessage(ItemCountMessage.AbyssPoints, 100_065), 20.0);            // before the rank points
        feed(new PointMessage(41_000_064), 20.05);
        Assert.Equal(65, s.Kills.Sorted().SelectMany(t => t.Entries!).Single(e => e.Name == "카린").Abyss);
    }

    [Fact]
    public void A_kill_whose_name_comes_late_still_finds_its_abyss_points()
    {
        using var store = new MeterStore(":memory:");
        var (s, feed) = Fight(store);
        feed(new DeathMessage(3070, 13313, 1019, "아라", 1, true), 30);                      // (the victim's name is not known yet)
        feed(new PointMessage(41_000_019), 30.02);
        feed(new ItemCountMessage(ItemCountMessage.AbyssPoints, 100_028), 30.12);
        feed(new IdentityMessage(3070, "서연", 55, 2, 2004), 35);
        Assert.Equal(28, s.Kills.Sorted().SelectMany(t => t.Entries!).Single(e => e.Name == "서연").Abyss);
    }

    [Fact]
    public void A_whole_list_of_items_in_a_1B56_is_only_a_baseline()
    {
        // 2026-12-01 23:39:25: a box was opened and the game sent every item again (131 items); the Abyss points in it: 5,904,215
        var list = Convert.FromHexString("1b568301" + "0100" + "795b1000" + "00" + "9500" + "00" + "23337037" + "57175a00" + "0000000000010100" + new string('0', 600));
        var m = Assert.IsType<ItemCountMessage>(MessageParser.Parse(list));
        Assert.Equal(new ItemCountMessage(ItemCountMessage.AbyssPoints, 5_904_215, Listed: true), m);
        Assert.Null(MessageParser.Parse(Convert.FromHexString("1b560302" + "0064151300009500006" + "49fcf1f" + new string('0', 100))));   // another kind of item message: not read
    }

    [Fact]
    public void Abyss_points_of_a_box_that_came_with_a_kill_are_not_a_hunt()
    {
        var p = new AbyssPairer();
        p.AddRank(2250, T0);
        Assert.Empty(p.AddAbyss(42_479, T0.AddSeconds(0.05)));                                 // 19 per rank point: not paired
        Assert.Empty(p.AddAbyss(7_000, T0.AddSeconds(0.06)));                                  // more than three times the rank points: not paired either
        Assert.Single(p.AddAbyss(675, T0.AddSeconds(0.1)));                                    // the kill's own points still pair
        var q = new AbyssPairer();
        q.AddRank(2250, T0);
        Assert.Single(q.AddAbyss(5_175, T0.AddSeconds(0.05)));                                 // 2.3 times: a hunt
        Assert.Empty(p.Expire(T0.AddSeconds(5)).Where(g => g.RankTime is not null));
    }

    [Fact]
    public void A_period_knows_what_I_held_and_the_party_of_each_gain()
    {
        using var store = new MeterStore(":memory:");
        var s = new MeterSession(store, ResetMode.OnTheHour, 3, T0);
        s.Start(T0);
        void Feed(GameMessage m, double sec) => s.Handle(new MessageEvent(Token, T0.AddSeconds(sec), m));
        Feed(new EnterWorldMessage(13313, "아라", 1019), 1);
        Feed(new PointMessage(41_000_000), 1.5);
        Feed(new ItemCountMessage(ItemCountMessage.AbyssPoints, 100_000, Listed: true), 2);
        Feed(new PointMessage(41_000_019), 9.95);
        Feed(new ItemCountMessage(ItemCountMessage.AbyssPoints, 100_028), 10);
        Feed(new PointMessage(41_000_100), 19.95);
        Feed(new ItemCountMessage(ItemCountMessage.AbyssPoints, 100_145), 20);
        Feed(new PointMessage(41_000_100), 30);                                              // (any later message)
        var stats = store.AbyssPeriod("1019:아라", T0, T0.AddHours(1));
        Assert.Equal((145L, 2, 100_000UL, 100_145UL), (stats.Gain, stats.Events, stats.StartHeld, stats.EndHeld));
        Assert.Equal([(1, 145L, 2)], stats.Parties);
        Assert.Equal(0, store.AbyssPeriod("1019:아라", T0.AddHours(1), T0.AddHours(2)).Events);
    }

    [Theory]
    [InlineData(19, 28, AbyssZone.Abyss)]        // 1.45
    [InlineData(55, 79, AbyssZone.Abyss)]
    [InlineData(2490, 355, AbyssZone.Abyss)]     // 0.145: the limit is full
    [InlineData(105, 242, AbyssZone.Sigong)]     // 2.30
    [InlineData(1021, 2349, AbyssZone.Sigong)]
    [InlineData(2182, 655, AbyssZone.Sigong)]    // 0.30
    [InlineData(231, 70, AbyssZone.Sigong)]
    [InlineData(2905, 618, AbyssZone.Sigong)]    // 0.21
    [InlineData(4572, 972, AbyssZone.Sigong)]
    [InlineData(46, 98, AbyssZone.Unknown)]      // 2.14: the share of monsters in the Abyss, which no player kill has
    [InlineData(5, 1, AbyssZone.Unknown)]        // too small to tell
    [InlineData(100, 50, AbyssZone.Unknown)]     // fits nothing
    [InlineData(0, 10, AbyssZone.Unknown)]
    public void The_zone_is_told_from_the_share_of_abyss_points(long rank, long abyss, AbyssZone zone) => Assert.Equal(zone, AbyssZones.Of(rank, abyss));

    [Fact]
    public void Another_characters_list_of_items_is_not_a_gain()
    {
        using var store = new MeterStore(":memory:");
        var s = new MeterSession(store, ResetMode.OnTheHour, 3, T0);
        s.Start(T0);
        void Feed(GameMessage m, double sec) => s.Handle(new MessageEvent(Token, T0.AddSeconds(sec), m));
        Feed(new EnterWorldMessage(13313, "방귀", 1019), 1);
        Feed(new PointMessage(41_000_000), 1.5);
        Feed(new ItemCountMessage(ItemCountMessage.AbyssPoints, 345_000, Listed: true), 2);
        Feed(new PointMessage(41_000_019), 2.95);
        Feed(new ItemCountMessage(ItemCountMessage.AbyssPoints, 345_028), 3);
        Feed(new PointMessage(41_000_019), 4);   // (any later message)
        // the other character: its list of items comes first, its enter message seven seconds later (22:35:18 and 22:35:25 in the recording)
        Feed(new ItemCountMessage(ItemCountMessage.AbyssPoints, 5_909_885, Listed: true), 10);
        Assert.Equal(28, s.AbyssBuckets.Current!.Gain);
        Feed(new EnterWorldMessage(7113, "본캐", 1019), 17);
        Feed(new PointMessage(41_000_021), 17.5);
        Feed(new PointMessage(41_000_040), 17.95);
        Feed(new ItemCountMessage(ItemCountMessage.AbyssPoints, 5_909_900), 18);              // +15 after the list: counted, for the new character
        Feed(new PointMessage(41_000_040), 19);                                                // (any later message)
        Assert.Equal(15, s.AbyssBuckets.Current!.Gain);
        Feed(new ItemCountMessage(ItemCountMessage.AbyssPoints, 5_829_900), 19);              // bought
        Feed(new EnterWorldMessage(13313, "방귀", 1019), 30);
        Feed(new ItemCountMessage(ItemCountMessage.AbyssPoints, 345_028, Listed: true), 31);   // its list again (a map change): nothing gained
        Assert.Equal(28, s.AbyssBuckets.Current!.Gain);
    }

    [Fact]
    public void A_box_counts_even_without_a_total_before()
    {
        // 2026-12-16 13:38:52: a box gave 38,067 Abyss points; the app did not know the total before (no list since it started)
        var reward = Convert.FromHexString("3ae31950000019047644dd6a944600f8a6c50223337037b394000021337037c0ff0000");
        Assert.Equal(new RewardMessage(38_067), MessageParser.Parse(reward));
        using var store = new MeterStore(":memory:");
        var s = new MeterSession(store, ResetMode.OnTheHour, 3, T0);
        s.Start(T0);
        s.Handle(new MessageEvent(Token, T0.AddSeconds(1), MessageParser.Parse(reward)!));
        s.Handle(new MessageEvent(Token, T0.AddSeconds(1.05), new ItemCountMessage(ItemCountMessage.AbyssPoints, 1_339_014)));
        s.Handle(new MessageEvent(Token, T0.AddSeconds(5), new ItemCountMessage(ItemCountMessage.AbyssPoints, 1_368_339)));   // the next box, now against the total before: +29,325
        s.Handle(new MessageEvent(Token, T0.AddSeconds(10), new PointMessage(1)));   // (any later message)
        Assert.Equal(38_067 + 29_325, s.AbyssBuckets.Current!.Gain);
    }
}
