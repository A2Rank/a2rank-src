namespace Aion2Meter.Core;

/// <summary>
/// Finds the game's close button (a thin white X) in a grey picture of the top right corner of the game window.
/// The inventory, the ESC menu and every window opened from it show that X near the top right corner; the game view does not
/// (2026-12-16 screenshots at 3840x1600: X about 31 px wide, centre 50-57 px from the right edge and 54-61 px from the top;
/// on 90 screenshots the score was 0.81-0.86 with a menu and at most 0.46 without).
/// The full screen pages (season missions and the like) show a golden back arrow in the same corner instead: it counts too
/// (2026-12-16 13:10 at 3840x1600: 58 x 42 px, from 36 to 93 px left of the right edge and 39 to 80 px below the top).
/// The interface scale of the game is looked for from 0.8 to 1.3 times; both stay anchored to the top right corner, so each size is looked for only near its own place
/// (on those screenshots scaled to 0.8-1.3 around the corner: menus 0.74 or more, the game view at most 0.46).
/// </summary>
public static class CloseButtonMatch
{
    /// <summary>A score at or above this means the X is there.</summary>
    public const double Threshold = 0.65;

    /// <summary>The width of the X at a window 1600 pixels high.</summary>
    public const double ButtonAt1600 = 30;

    /// <summary>The box to look in, at a window 1600 pixels high: from this far left of the right edge ...</summary>
    public const double BoxLeftAt1600 = 135;
    /// <summary>... to this far left of the right edge ...</summary>
    public const double BoxRightAt1600 = 12;
    /// <summary>... and from this far below the top ...</summary>
    public const double BoxTopAt1600 = 12;
    /// <summary>... to this far below the top.</summary>
    public const double BoxBottomAt1600 = 135;

    /// <summary>The box to picture in a game window (client area) of the given size: left, top, width, height in its pixels.</summary>
    public static (int X, int Y, int Width, int Height) Box(int windowWidth, int windowHeight)
    {
        double k = windowHeight / 1600.0;
        int left = windowWidth - (int)Math.Round(BoxLeftAt1600 * k), right = windowWidth - (int)Math.Round(BoxRightAt1600 * k);
        int top = (int)Math.Round(BoxTopAt1600 * k), bottom = (int)Math.Round(BoxBottomAt1600 * k);
        return (left, top, right - left, bottom - top);
    }

    /// <summary>Where the middle of the X is at a window 1600 pixels high and the interface at its usual size: this far left of the right edge and below the top (both grow with the interface scale).</summary>
    private const double CrossRightAt1600 = 53.5, CrossDownAt1600 = 57.5;
    /// <summary>The same for the middle of the back arrow.</summary>
    private const double ArrowRightAt1600 = 64.5, ArrowDownAt1600 = 59.5;
    /// <summary>How far from that place the middle may be, at a window 1600 pixels high.</summary>
    private const double SlackAt1600 = 16;

    private const int TemplateSize = 22;
    private static readonly double[] Scales = [0.8, 0.9, 1.0, 1.15, 1.3];   // (the game's interface scale)

    /// <summary>The back arrow of a full screen page, its brightness in cells of 3 x 3 pixels at a window 1600 pixels high (24 x 18 cells).</summary>
    private const string ArrowCells =
        "020202020202020202020202020202020202020202020202" +
        "020202020202020201010103140101010202020202020202" +
        "020202020202020101011784120101010101020202020202" +
        "02020202020201010242cf52010101010101010202020202" +
        "020202020201010b82e7bc07010101010101010202020202" +
        "02020202020129bef0eb5901010101010101010102020202" +
        "020202020465e8ebecde1601010101010101030404040202" +
        "0202021aa9f7f6f2ece3b1adaa8a64110138afb9b76f0202" +
        "020247dbf8f3f8f7eeeee9eda0718a954ad5d2d183050202" +
        "020268b9af9fa69fa9a2a1964b888877a6a1ab9c0c010202" +
        "020202369da99f91989a8d1912676c989091811801020202" +
        "02020101127aaea495981601010103030303010102020202" +
        "02020201010149a29ea83d01010101010101010102020202" +
        "02020202020101208ea08903010101010101010102020202" +
        "0202020202010101095ebb33010101010101010202020202" +
        "02020202020201010101358f070101010101020202020202" +
        "02020202020202020101010d1d0101010102020202020202" +
        "020202020202020202020101010102020202020202020202";
    private const int ArrowWidth = 24, ArrowHeight = 18;
    private const double ArrowCellAt1600 = 3;
    private static readonly double[] ArrowScales = [0.8, 0.9, 1.0, 1.15, 1.3];
    private static readonly Pattern Arrow = new(Enumerable.Range(0, ArrowWidth * ArrowHeight).Select(i => (float)Convert.ToByte(ArrowCells.Substring(i * 2, 2), 16)).ToArray(), ArrowWidth, ArrowHeight);
    private static readonly Pattern Cross = new(MakeX(TemplateSize), TemplateSize, TemplateSize);

    /// <summary>A picture to look for, with what the correlation needs of it.</summary>
    private sealed class Pattern(float[] cells, int width, int height)
    {
        public readonly float[] Cells = cells;
        public readonly int Width = width, Height = height;
        public readonly double Mean = cells.Average();
        public readonly double Spread = Math.Sqrt(cells.Sum(v => (v - cells.Average()) * (v - cells.Average())));
    }

    /// <summary>The best match of the X or the back arrow in the picture (-1..1).</summary>
    /// <param name="gray">Brightness 0-255, row by row.</param>
    /// <param name="windowHeight">The height of the game window, for the size of the X (the game scales its interface with the height).</param>
    public static double Score(ReadOnlySpan<byte> gray, int width, int height, int windowHeight)
    {
        double best = -1;
        foreach (double scale in Scales)
        {
            double step = ButtonAt1600 * windowHeight / 1600.0 * scale / TemplateSize;   // source pixels per template pixel
            int w = (int)(width / step), h = (int)(height / step);
            if (w < TemplateSize || h < TemplateSize) continue;
            var small = Shrink(gray, width, height, w, h, step);
            best = Math.Max(best, BestMatch(small, w, h, Cross, Around(CrossRightAt1600, CrossDownAt1600, scale, windowHeight, step)));
        }
        foreach (double scale in ArrowScales)
        {
            double step = ArrowCellAt1600 * windowHeight / 1600.0 * scale;
            int w = (int)(width / step), h = (int)(height / step);
            if (w < ArrowWidth || h < ArrowHeight) continue;
            var small = Shrink(gray, width, height, w, h, step);
            best = Math.Max(best, BestMatch(small, w, h, Arrow, Around(ArrowRightAt1600, ArrowDownAt1600, scale, windowHeight, step)));
        }
        return best;
    }

    /// <summary>The picture averaged down to w x h (each pixel the mean of the source pixels it covers).</summary>
    private static float[] Shrink(ReadOnlySpan<byte> gray, int width, int height, int w, int h, double step)
    {
        var small = new float[w * h];
        for (int y = 0; y < h; y++)
        {
            int y0 = (int)(y * step), y1 = Math.Min(height, Math.Max(y0 + 1, (int)((y + 1) * step)));
            for (int x = 0; x < w; x++)
            {
                int x0 = (int)(x * step), x1 = Math.Min(width, Math.Max(x0 + 1, (int)((x + 1) * step)));
                int sum = 0;
                for (int sy = y0; sy < y1; sy++)
                    for (int sx = x0; sx < x1; sx++) sum += gray[sy * width + sx];
                small[y * w + x] = (float)sum / ((y1 - y0) * (x1 - x0));
            }
        }
        return small;
    }

    /// <summary>Where in the shrunk picture the middle of a pattern may be: its place at this interface scale, give or take the slack.</summary>
    private static (double X, double Y, double Slack) Around(double rightAt1600, double downAt1600, double scale, int windowHeight, double step)
    {
        double k = windowHeight / 1600.0;
        return ((BoxLeftAt1600 - rightAt1600 * scale) * k / step, (downAt1600 * scale - BoxTopAt1600) * k / step, SlackAt1600 * k / step);
    }

    /// <summary>The highest normalised cross-correlation of a pattern over the picture, with its middle near a place.</summary>
    private static double BestMatch(float[] picture, int w, int h, Pattern pattern, (double X, double Y, double Slack) near)
    {
        int tw = pattern.Width, th = pattern.Height;
        var template = pattern.Cells;
        int x0 = Math.Max(0, (int)Math.Floor(near.X - near.Slack - tw / 2.0)), x1 = Math.Min(w - tw, (int)Math.Ceiling(near.X + near.Slack - tw / 2.0));
        int y0 = Math.Max(0, (int)Math.Floor(near.Y - near.Slack - th / 2.0)), y1 = Math.Min(h - th, (int)Math.Ceiling(near.Y + near.Slack - th / 2.0));
        double best = -1;
        for (int oy = y0; oy <= y1; oy++)
            for (int ox = x0; ox <= x1; ox++)
            {
                double sum = 0, squares = 0, cross = 0;
                for (int y = 0; y < th; y++)
                {
                    int row = (oy + y) * w + ox, trow = y * tw;
                    for (int x = 0; x < tw; x++)
                    {
                        double v = picture[row + x];
                        sum += v;
                        squares += v * v;
                        cross += v * template[trow + x];
                    }
                }
                double variance = squares - sum * sum / (tw * th);
                if (variance < 1) continue;   // a flat patch matches nothing
                double score = (cross - sum * pattern.Mean) / (Math.Sqrt(variance) * pattern.Spread);
                if (score > best) best = score;
            }
        return best;
    }

    /// <summary>Two thin diagonal strokes on a dark square.</summary>
    private static float[] MakeX(int t)
    {
        var x = new float[t * t];
        double c = (t - 1) / 2.0, stroke = t * 0.07 + 0.5;
        for (int py = 0; py < t; py++)
            for (int px = 0; px < t; px++)
            {
                double dx = px - c, dy = py - c;
                double distance = Math.Min(Math.Abs(dx - dy), Math.Abs(dx + dy)) / Math.Sqrt(2);
                bool inside = Math.Max(Math.Abs(dx), Math.Abs(dy)) <= c * 0.95;
                x[py * t + px] = inside && distance <= stroke ? 1 : 0;
            }
        return x;
    }
}
