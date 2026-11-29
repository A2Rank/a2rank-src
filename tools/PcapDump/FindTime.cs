using System.Buffers.Binary;
using Aion2Meter.Capture;

/// <summary>--find-time from to file...: every place in the raw frames that holds a time inside [from, to) (KST, "MM-dd HH:mm") as epoch seconds / milliseconds (u32, u64), or as a time left (seconds / milliseconds) that ends there from the frame's own time.</summary>
static class FindTime
{
    public static void Run(string from, string to, IEnumerable<string> files, TextWriter output)
    {
        var kst = TimeSpan.FromHours(9);
        DateTimeOffset Parse(string s) => new(DateTime.ParseExact("2026-" + s, "yyyy-MM-dd HH:mm", null), kst);
        var lo = Parse(from); var hi = Parse(to);
        long loS = lo.ToUnixTimeSeconds(), hiS = hi.ToUnixTimeSeconds(), loM = loS * 1000, hiM = hiS * 1000;
        foreach (var file in files)
        {
            int hits = 0;
            foreach (var f in PcapReader.Read(file))
            {
                var d = f.Data.AsSpan();
                long now = f.Time.ToUnixTimeSeconds(), nowM = f.Time.ToUnixTimeMilliseconds();
                for (int i = 0; i + 4 <= d.Length; i++)
                {
                    long v = BinaryPrimitives.ReadUInt32LittleEndian(d[i..]);
                    string? kind = v >= loS && v < hiS ? "epoch s (u32)"
                        : now + v >= loS && now + v < hiS ? "left s (u32)"
                        : nowM + v >= loM && nowM + v < hiM ? "left ms (u32)" : null;
                    if (i + 8 <= d.Length)
                    {
                        long w = BinaryPrimitives.ReadInt64LittleEndian(d[i..]);
                        string? k8 = w >= loM && w < hiM ? "epoch ms (u64)" : w >= loS && w < hiS ? "epoch s (u64)"
                            : nowM + w >= loM && nowM + w < hiM ? "left ms (u64)" : now + w >= loS && now + w < hiS ? "left s (u64)" : null;
                        kind ??= k8;
                    }
                    if (kind is null) continue;
                    hits++;
                    int a = Math.Max(0, i - (Environment.GetEnvironmentVariable("FT_BEFORE") is { } fb ? int.Parse(fb) : 8)), b = Math.Min(d.Length, i + (Environment.GetEnvironmentVariable("FT_AFTER") is { } fa ? int.Parse(fa) : 16));
                    if (hits <= 40) output.WriteLine($"{Path.GetFileName(file)} {f.Time.ToOffset(kst):MM-dd HH:mm:ss} off {i} {kind}: {Convert.ToHexString(d[a..b])}");
                }
            }
            output.WriteLine($"{Path.GetFileName(file)}: {hits} hits");
        }
    }
}
