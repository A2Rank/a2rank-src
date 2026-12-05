using System.Diagnostics;
using Aion2Meter.Protocol;

/// <summary>--parse-bench: how long the identity messages (45 36) of the message caches take to parse (the effect scan is part of it).</summary>
static class ParseBench
{
    public static void Run(string dir, TextWriter output)
    {
        var msgs = new List<byte[]>();
        foreach (var f in Directory.EnumerateFiles(dir, "*.msgs"))
            foreach (var line in File.ReadLines(f))
            {
                int a = line.IndexOf('\t'), b = line.IndexOf('\t', a + 1);
                if (string.CompareOrdinal(line, a + 1, "4536", 0, 4) == 0) msgs.Add(Convert.FromHexString(line[(b + 1)..]));
            }
        output.WriteLine($"{msgs.Count} identity messages, {msgs.Average(x => x.Length):0} bytes on average");
        foreach (var m in msgs.Take(2000)) MessageParser.Parse(m);   // warm up
        var sw = Stopwatch.StartNew();
        int found = 0;
        foreach (var m in msgs) if (MessageParser.Parse(m) is IdentityMessage { Effects.Count: > 0 }) found++;
        sw.Stop();
        output.WriteLine($"parsed in {sw.Elapsed.TotalMilliseconds:0} ms = {sw.Elapsed.TotalMilliseconds * 1000 / msgs.Count:0.0} us per message; {found} with effects");
    }
}
