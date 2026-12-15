using Aion2Meter.Core;

namespace Aion2Meter.Tests;

public class CloseButtonMatchTests
{
    /// <summary>A box as the app pictures it, at a window 1600 high: a busy background (stripes and noise), with or without a thin white X 30 px wide.</summary>
    private static (byte[] Gray, int Width, int Height) Corner(bool withX, int windowWidth = 3840, int windowHeight = 1600)
    {
        var (bx, by, w, h) = CloseButtonMatch.Box(windowWidth, windowHeight);
        double k = windowHeight / 1600.0;
        var random = new Random(7);
        var gray = new byte[w * h];
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
                gray[y * w + x] = (byte)(40 + ((x / 9 + y / 13) % 3) * 25 + random.Next(20));
        if (withX)
        {
            // the X's centre: 55 px from the right edge and 58 px from the top, in window pixels
            double cx = windowWidth - 55 * k - bx, cy = 58 * k - by, half = 15 * k;
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    double dx = x - cx, dy = y - cy;
                    if (Math.Max(Math.Abs(dx), Math.Abs(dy)) > half) continue;
                    if (Math.Min(Math.Abs(dx - dy), Math.Abs(dx + dy)) / Math.Sqrt(2) <= 1.6 * k) gray[y * w + x] = 230;
                }
        }
        return (gray, w, h);
    }

    [Fact]
    public void FindsTheCloseButton()
    {
        var (gray, w, h) = Corner(withX: true);
        Assert.True(CloseButtonMatch.Score(gray, w, h, 1600) >= CloseButtonMatch.Threshold);
    }

    [Fact]
    public void NoButtonNoMatch()
    {
        var (gray, w, h) = Corner(withX: false);
        Assert.True(CloseButtonMatch.Score(gray, w, h, 1600) < CloseButtonMatch.Threshold);
    }

    [Fact]
    public void FollowsTheWindowSize()
    {
        // a 1920x1080 window: the game draws its interface smaller, in proportion to the height
        var (gray, w, h) = Corner(withX: true, 1920, 1080);
        Assert.True(CloseButtonMatch.Score(gray, w, h, 1080) >= CloseButtonMatch.Threshold);
        var (plain, pw, ph) = Corner(withX: false, 1920, 1080);
        Assert.True(CloseButtonMatch.Score(plain, pw, ph, 1080) < CloseButtonMatch.Threshold);
    }

    [Fact]
    public void BoxSitsInTheTopRightCorner()
    {
        var (x, y, w, h) = CloseButtonMatch.Box(3840, 1600);
        Assert.Equal((3745, 20, 75, 80), (x, y, w, h));
    }
}
