namespace Aion2Meter.Core;

/// <summary>
/// Who is in my view now. The game sends a player's identity (name, server) when they come into view and nothing tells when they leave, so a player counts as nearby for a while
/// after the last sign of them: their identity, or anything they did (a hit, a periodic effect, a cast). Used from the UI timer only.
/// </summary>
public sealed class NearbyTracker
{
    private const int MaxKnown = 4000;
    private readonly Dictionary<uint, (string Name, int Server, DateTimeOffset Seen)> _byEntity = [];
    private readonly Dictionary<uint, DateTimeOffset> _gone = [];   // (left my view at; still shown for a short while)

    /// <summary>How long a player who left my view stays in the list.</summary>
    public static readonly TimeSpan GoneGrace = TimeSpan.FromSeconds(5);

    /// <summary>A player came into view (or was named again).</summary>
    public void Identity(uint entity, string name, int server, DateTimeOffset time)
    {
        if (name.Length == 0 || entity == 0) return;
        if (_byEntity.Count >= MaxKnown) Forget(time - TimeSpan.FromMinutes(1));
        if (_byEntity.Count >= MaxKnown) { _byEntity.Clear(); _gone.Clear(); }
        _byEntity[entity] = (name, server, time);
        _gone.Remove(entity);
    }

    /// <summary>The entity did something: it is still here (a number that was never named is ignored).</summary>
    public void Touch(uint entity, DateTimeOffset time)
    {
        if (!_gone.ContainsKey(entity) && _byEntity.TryGetValue(entity, out var known) && time > known.Seen) _byEntity[entity] = known with { Seen = time };
    }

    /// <summary>The entity left my view (47 36): kept for <see cref="GoneGrace"/>, then not nearby until it is named again.</summary>
    public void Gone(uint entity, DateTimeOffset time)
    {
        if (_byEntity.ContainsKey(entity) && !_gone.ContainsKey(entity)) _gone[entity] = time;
    }

    /// <summary>The players seen within <paramref name="within"/> that <paramref name="wanted"/> accepts, one entry for each name and server, most recently seen first.</summary>
    public List<(string Name, int Server)> Present(DateTimeOffset now, TimeSpan within, Func<string, int, bool> wanted) =>
        [.. _byEntity.Where(x => now - x.Value.Seen <= within && (!_gone.TryGetValue(x.Key, out var left) || now - left <= GoneGrace)).Select(x => x.Value).Where(x => wanted(x.Name, x.Server))
            .GroupBy(x => (x.Name, x.Server)).Select(g => (g.Key.Name, g.Key.Server, Seen: g.Max(x => x.Seen)))
            .OrderByDescending(x => x.Seen).ThenBy(x => x.Name, StringComparer.Ordinal).Select(x => (x.Name, x.Server))];

    private void Forget(DateTimeOffset before)
    {
        foreach (var key in _byEntity.Where(x => x.Value.Seen < before).Select(x => x.Key).ToList()) { _byEntity.Remove(key); _gone.Remove(key); }
    }
}
