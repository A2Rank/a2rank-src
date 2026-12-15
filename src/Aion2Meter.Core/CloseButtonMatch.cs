namespace Aion2Meter.Core;

/// <summary>
/// Finds the game's close button (a thin white X) in a grey picture of the top right corner of the game window.
/// The inventory, the ESC menu and every window opened from it show that X near the top right corner; the game view does not
/// (2026-12-16 screenshots at 3840x1600: X about 31 px wide, centre 50-57 px from the right edge and 54-61 px from the top;
/// on 90 screenshots the score was 0.81-0.86 with a menu and at most 0.46 without).
/// </summary>
public static class CloseButtonMatch
{
    /// <summary>A score at or above this means the X is there.</summary>
    public const double Threshold = 0.65;

    /// <summary>The width of the X at a window 1600 pixels high.</summary>
    public const double ButtonAt1600 = 30;

    /// <summary>The box to look in, at a window 1600 pixels high: from this far left of the right edge ...</summary>
    public const double BoxLeftAt1600 = 95;
    /// <summary>... to this far left of the right edge ...</summary>
    public const double BoxRightAt1600 = 20;
    /// <summary>... and from this far below the top ...</summary>
    public const double BoxTopAt1600 = 20;
    /// <summary>... to this far below the top.</summary>
    public const double BoxBottomAt1600 = 100;

    /// <summary>The box to picture in a game window (client area) of the given size: left, top, width, height in its pixels.</summary>
    public static (int X, int Y, int Width, int Height) Box(int windowWidth, int windowHeight)
    {
        double k = windowHeight / 1600.0;
        int left = windowWidth - (int)Math.Round(BoxLeftAt1600 * k), right = windowWidth - (int)Math.Round(BoxRightAt1600 * k);
        int top = (int)Math.Round(BoxTopAt1600 * k), bottom = (int)Math.Round(BoxBottomAt1600 * k);
        return (left, top, right - left, bottom - top);
    }

    private const int TemplateSize = 22;
    private static readonly double[] Scales = [0.85, 1.0, 1.18];
    private static readonly float[] Template = MakeX(TemplateSize);
    private static readonly double TemplateMean = Template.Average();
    private static readonly double TemplateSpread = Math.Sqrt(Template.Sum(v => (v - TemplateMean) * (v - TemplateMean)));

    /// <summary>The best match of the X in the picture (-1..1).</summary>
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
            best = Math.Max(best, BestMatch(small, w, h));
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

    /// <summary>The highest normalised cross-correlation of the X template over the picture.</summary>
    private static double BestMatch(float[] picture, int w, int h)
    {
        const int t = TemplateSize;
        double best = -1;
        for (int oy = 0; oy + t <= h; oy++)
            for (int ox = 0; ox + t <= w; ox++)
            {
                double sum = 0, squares = 0, cross = 0;
                for (int y = 0; y < t; y++)
                {
                    int row = (oy + y) * w + ox, trow = y * t;
                    for (int x = 0; x < t; x++)
                    {
                        double v = picture[row + x];
                        sum += v;
                        squares += v * v;
                        cross += v * Template[trow + x];
                    }
                }
                double variance = squares - sum * sum / (t * t);
                if (variance < 1) continue;   // a flat patch matches nothing
                double score = (cross - sum * TemplateMean) / (Math.Sqrt(variance) * TemplateSpread);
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
