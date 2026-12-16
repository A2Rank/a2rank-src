using Aion2Meter.Core;
using Aion2Meter.Protocol;
using Xunit;

public class SessionHandoffTests
{
    private static readonly DateTimeOffset T0 = new(2026, 12, 16, 3, 0, 0, TimeSpan.FromHours(9));
    private static readonly StreamToken Game = new(new FlowKey("206.127.156.159", 13328, "192.168.0.2", 3820), 1);
    private static readonly StreamToken Other = new(new FlowKey("206.127.156.159", 13328, "192.168.0.2", 4100), 1);

    /// <summary>A run that saw me enter the world on <see cref="Game"/>, and what it writes when it closes.</summary>
    private static SessionHandoff Written()
    {
        using var store = new MeterStore(":memory:");
        var s = new MeterSession(store, ResetMode.OnTheHour, 3, T0);
        s.Start(T0);
        s.Handle(new MessageEvent(Game, T0, new EnterWorldMessage(5123, "호현", 1019, Points: 1000)));
        s.Handle(new MessageEvent(Game, T0.AddSeconds(0.5), new ItemCountMessage(ItemCountMessage.AbyssPoints, 500_000, Listed: true)));
        s.Handle(new MessageEvent(Game, T0.AddSeconds(1), new PointMessage(1010)));
        var handoff = s.Handoff(T0.AddSeconds(2));
        Assert.NotNull(handoff);
        return SessionHandoff.FromJson(handoff!.ToJson())!;   // as it goes through the file
    }

    [Fact]
    public void TheNextRunKnowsMeOnTheSameConnection()
    {
        var handoff = Written();
        using var store = new MeterStore(":memory:");
        var s = new MeterSession(store, ResetMode.OnTheHour, 3, T0.AddSeconds(30));
        s.OfferHandoff(handoff);
        Assert.Null(s.Matcher.SelfEntity);
        s.Handle(new MessageEvent(Game, T0.AddSeconds(30), new PointMessage(1010)));
        Assert.Equal(5123u, s.Matcher.SelfEntity);
        Assert.Equal("호현", s.Matcher.SelfName);
        Assert.Equal(1019, s.Matcher.SelfServer);
        Assert.Equal(new CharacterKey(1019, "호현"), s.Character);
    }

    [Fact]
    public void TakenOverMeEndsWithTheConnection()
    {
        var handoff = Written();
        using var store = new MeterStore(":memory:");
        var s = new MeterSession(store, ResetMode.OnTheHour, 3, T0.AddSeconds(30));
        s.OfferHandoff(handoff);
        s.Handle(new MessageEvent(Game, T0.AddSeconds(30), new PartyDisbandedMessage()));   // (no points yet: the points have no connection)
        Assert.Equal(5123u, s.Matcher.SelfEntity);
        s.Handle(new ClosedEvent(Game, T0.AddSeconds(40)));   // the game left the world: the entity numbers of that connection mean nothing any more
        Assert.Null(s.Matcher.SelfEntity);
    }

    [Fact]
    public void AnotherConnectionIsNotMe()
    {
        var handoff = Written();
        using var store = new MeterStore(":memory:");
        var s = new MeterSession(store, ResetMode.OnTheHour, 3, T0.AddSeconds(30));
        s.OfferHandoff(handoff);
        s.Handle(new MessageEvent(Other, T0.AddSeconds(30), new PointMessage(1010)));   // the game was restarted: a new connection
        Assert.Null(s.Matcher.SelfEntity);
    }

    [Fact]
    public void AnOldHandoffIsDropped()
    {
        var handoff = Written();
        using var store = new MeterStore(":memory:");
        var s = new MeterSession(store, ResetMode.OnTheHour, 3, T0.AddMinutes(20));
        s.OfferHandoff(handoff);
        s.Handle(new MessageEvent(Game, T0.AddMinutes(20), new PointMessage(1010)));
        Assert.Null(s.Matcher.SelfEntity);
    }

    [Fact]
    public void TheTotalsGoOnWhereTheyWere()
    {
        var handoff = Written();
        Assert.Equal(1010UL, handoff.PointTotal);
        Assert.Equal(500_000UL, handoff.AbyssTotal);
        using var store = new MeterStore(":memory:");
        var s = new MeterSession(store, ResetMode.OnTheHour, 3, T0.AddSeconds(30));
        s.Start(T0.AddSeconds(30));
        s.OfferHandoff(handoff);
        // the first change after the restart counts in full, even a big one (more than a remembered total may differ)
        s.Handle(new MessageEvent(Game, T0.AddSeconds(31), new PointMessage(1010 + 40_000)));
        Assert.Equal(40_000, s.Buckets.Current!.Gain);
        Assert.Equal(1010UL + 40_000, s.Points.Total);
        s.Handle(new MessageEvent(Game, T0.AddSeconds(32), new ItemCountMessage(ItemCountMessage.AbyssPoints, 537_587)));
        Assert.Equal(537_587UL, s.Abyss.Total);
        Assert.Equal(Game.Flow, s.Abyss.ActiveFlow);   // went on from the handed over total, not a new baseline
    }
}
