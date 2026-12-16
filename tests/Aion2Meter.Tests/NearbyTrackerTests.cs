using Aion2Meter.Core;
using Aion2Meter.Protocol;
using Xunit;

namespace Aion2Meter.Tests;

public class NearbyTrackerTests
{
    private static readonly DateTimeOffset T0 = new(2026, 12, 16, 12, 0, 0, TimeSpan.Zero);
    private static readonly TimeSpan Window = TimeSpan.FromSeconds(20);

    [Fact]
    public void A_player_that_came_into_view_is_present_for_the_window()
    {
        var t = new NearbyTracker();
        t.Identity(5, "가나", 1019, T0);
        Assert.Equal([("가나", 1019)], t.Present(T0.AddSeconds(19), Window, (_, _) => true));
        Assert.Empty(t.Present(T0.AddSeconds(21), Window, (_, _) => true));
    }

    [Fact]
    public void A_player_who_left_my_view_stays_five_seconds_then_is_gone_until_named_again()
    {
        var t = new NearbyTracker();
        t.Identity(5, "가나", 1019, T0);
        t.Gone(5, T0.AddSeconds(1));
        t.Touch(5, T0.AddSeconds(2));   // (a late hit from out of view does not keep them)
        Assert.Single(t.Present(T0.AddSeconds(6), Window, (_, _) => true));
        Assert.Empty(t.Present(T0.AddSeconds(7), Window, (_, _) => true));
        t.Touch(5, T0.AddSeconds(8));
        Assert.Empty(t.Present(T0.AddSeconds(9), Window, (_, _) => true));
        t.Identity(5, "가나", 1019, T0.AddSeconds(10));
        Assert.Single(t.Present(T0.AddSeconds(11), Window, (_, _) => true));
    }

    [Fact]
    public void The_left_view_message_reads()   // (47 36 from the 2026-12-16 recording)
    {
        Assert.Equal(new EntityGoneMessage(13747, 0x04), MessageParser.Parse(Convert.FromHexString("4736B36B044F")));
        Assert.Equal(new EntityGoneMessage(34, 0x01), MessageParser.Parse(Convert.FromHexString("4736220100")));
        Assert.Null(MessageParser.Parse(Convert.FromHexString("4736B36B04")));
    }

    [Fact]
    public void Doing_something_keeps_the_player_here()
    {
        var t = new NearbyTracker();
        t.Identity(5, "가나", 1019, T0);
        t.Touch(5, T0.AddSeconds(15));
        Assert.Single(t.Present(T0.AddSeconds(30), Window, (_, _) => true));
        Assert.Empty(t.Present(T0.AddSeconds(40), Window, (_, _) => true));
    }

    [Fact]
    public void An_unnamed_entity_is_ignored()
    {
        var t = new NearbyTracker();
        t.Touch(9, T0);
        Assert.Empty(t.Present(T0, Window, (_, _) => true));
    }

    [Fact]
    public void Only_the_wanted_players_are_listed_once_each()
    {
        var t = new NearbyTracker();
        t.Identity(5, "가나", 1019, T0);
        t.Identity(6, "가나", 1019, T0.AddSeconds(1));   // the same player with a new number after coming into view again
        t.Identity(7, "다라", 1018, T0.AddSeconds(2));
        var list = t.Present(T0.AddSeconds(3), Window, (name, _) => name == "가나");
        Assert.Equal([("가나", 1019)], list);
    }

    [Fact]
    public void The_most_recent_comes_first()
    {
        var t = new NearbyTracker();
        t.Identity(5, "가나", 1019, T0);
        t.Identity(7, "다라", 1018, T0.AddSeconds(5));
        Assert.Equal(["다라", "가나"], t.Present(T0.AddSeconds(6), Window, (_, _) => true).Select(x => x.Name));
    }
}
