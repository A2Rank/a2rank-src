using Aion2Meter.Protocol;

namespace Aion2Meter.Core;

/// <summary>
/// The party marks (징표) that are on the field now, by number: what the party-mark message (3A 92) tells. A message that names an entity puts the mark there (a mark is on one target at a time,
/// so the old holder of the number loses it); one with entity 0 takes it off. The number 10 is the one shown as 0 (the keys go 1..9, 0).
/// </summary>
public sealed class MarkBoard
{
    private readonly SortedDictionary<int, (uint Entity, string Name)> _marks = [];

    /// <summary>The mark's name as shown: 1..9, and 0 for 10.</summary>
    public static string Label(int number) => number == 10 ? "0" : number.ToString();

    /// <returns>True when the board changed.</returns>
    public bool Observe(GameMessage message)
    {
        if (message is PartyEndedMessage or PartyDisbandedMessage) { bool any = _marks.Count > 0; Clear(); return any; }   // the party is over: its marks go
        if (message is PartyFormedMessage) { bool any = _marks.Count > 0; Clear(); return any; }   // a new connection (a zone change, a log-in) or a new party: the server sends the party first and then the marks of those in view; the rest are gone with the zone (2026-12-05: marks stay while a party member is in the zone, all go when everyone left it)
        if (message is not MarkMessage m) return false;
        if (m.Entity == 0) return _marks.Remove(m.Number);
        if (_marks.TryGetValue(m.Number, out var have) && have == (m.Entity, m.Name)) return false;
        _marks[m.Number] = (m.Entity, m.Name);
        return true;
    }

    /// <summary>The marks in the order of the keys (1..9, then 0): label, name of the one carrying it, and its entity number.</summary>
    public List<(string Label, string Name, uint Entity)> Snapshot() =>
        [.. _marks.OrderBy(x => x.Key == 10 ? 11 : x.Key).Select(x => (Label(x.Key), x.Value.Name, x.Value.Entity))];

    /// <summary>One alert per marked one within this time.</summary>
    public static readonly TimeSpan AlertGap = TimeSpan.FromSeconds(30);

    private readonly Dictionary<uint, DateTimeOffset> _alerted = [];

    /// <returns>The label and name of a marked player that has just come into my view (his identity message names the entity), at most once per <see cref="AlertGap"/>; null otherwise.</returns>
    public (string Label, string Name)? Appeared(GameMessage message, uint self, DateTimeOffset time)
    {
        uint entity = message is IdentityMessage i ? i.Entity : 0;   // players only (an NPC with a mark does not ring)
        if (entity == 0 || entity == self) return null;
        foreach (var (number, mark) in _marks)
        {
            if (mark.Entity != entity) continue;
            if (_alerted.TryGetValue(entity, out var last) && time - last < AlertGap) return null;
            if (_alerted.Count > 64) _alerted.Clear();
            _alerted[entity] = time;
            return (Label(number), mark.Name);
        }
        return null;
    }

    private bool _inParty;
    private int _selfLeft;

    /// <summary>
    /// The marks go when I leave a party and when I join one (in the game they are all gone then); they stay when only another member leaves (a party of one is still my party).
    /// Call it after each message with whether the tracker sees a party and how many times I left one.
    /// </summary>
    /// <returns>True when the board changed.</returns>
    public bool PartyState(bool inParty, int selfLeft)
    {
        bool clear = false;
        if (selfLeft != _selfLeft) { _selfLeft = selfLeft; _inParty = false; clear = true; }
        if (inParty && !_inParty) { _inParty = true; clear = true; }
        if (!clear) return false;
        bool had = _marks.Count > 0;
        Clear();
        return had;
    }

    public void Clear() { _marks.Clear(); _alerted.Clear(); }
}
