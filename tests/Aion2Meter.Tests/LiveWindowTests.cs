using Aion2Meter.Core;
using Aion2Meter.Protocol;
using Xunit;

public class LiveWindowTests
{
    private static readonly DateTimeOffset T0 = new(2026, 12, 1, 21, 0, 0, TimeSpan.FromHours(9));
    private static readonly StreamToken Token = new(new FlowKey("1.1.1.1", 1, "2.2.2.2", 2), 1);

    [Fact]
    public void The_running_period_is_a_record_before_it_ends()
    {
        using var store = new MeterStore(":memory:");
        var s = new MeterSession(store, ResetMode.OnTheHour, 3, T0);
        s.Start(T0);
        void Feed(GameMessage m, double sec) => s.Handle(new MessageEvent(Token, T0.AddSeconds(sec), m));
        Assert.Null(s.CurrentWindow());                                    // nothing moved yet
        Feed(new EnterWorldMessage(13313, "아라", 1019), 1);
        Feed(new PointMessage(41_000_000), 2);
        Assert.Null(s.CurrentWindow());                                    // (the first total is only the baseline)
        Feed(new PointMessage(41_000_019), 10);
        Feed(new PointMessage(41_000_050), 20);
        var w = Assert.IsType<WindowRecord>(s.CurrentWindow());
        Assert.Equal((50L, 0L, 2), (w.Gain, w.Loss, w.Events));
        Assert.Contains("\"gain\":50", w.ToJson());
    }
}
