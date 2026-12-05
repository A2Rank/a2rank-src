using Aion2Meter.Protocol;

namespace Aion2Meter.Core;

/// <summary>
/// Tells at once, from the packet thread, who I aim at: the class of a player is learned from the identity message (45 36) when they come into view, and the target
/// messages name them. Kept apart from the session, which works in the UI timer (every 100 ms, later in a big fight): an alert must not wait for that.
/// Safe to call from several threads (one per network adapter).
/// <para>
/// Rules (2026-11-23 recordings, both directions): my click makes the server send 34 38 + the entity within 20-50 ms (<see cref="TargetMessage.Select"/>): that always counts, also for the
/// same one as before. 35 38 follows it, is repeated every 0.5-1.3 s while I fight the target and comes alone when the game aims for me: it counts only for another entity
/// than the current one, and not for one that was aimed at or cleared in the last second (the echo that comes with a clear).
/// </para>
/// </summary>
public sealed class TargetWatcher
{
    private const int MaxKnown = 20000;
    private static readonly TimeSpan EchoWindow = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan SameClick = TimeSpan.FromMilliseconds(200);
    private readonly object _lock = new();
    private readonly Dictionary<ushort, TargetedPlayer> _known = [];
    private readonly Dictionary<uint, DateTimeOffset> _recent = [];
    private uint _current;

    private readonly Dictionary<ushort, uint> _entityOf = [];
    private readonly Dictionary<ushort, (string Name, int Server)> _whoOf = [];
    private readonly Dictionary<uint, long> _monsters = [];   // monster entity -> when it was seen (a count): the numbers are reused, so what was seen last decides
    private readonly Dictionary<ushort, long> _whoAt = [];
    private long _seq;

    /// <summary>
    /// The entity number of what I aim at now (0: none), the number the damage and effect messages use; read from another thread than the packet thread.
    /// The target message names a player by the raw number of its identity (45 36), which is not the entity number (2026-11-24: 10925 -> entity 5421); a monster has no identity and its two numbers are one.
    /// </summary>
    public uint Aimed
    {
        get
        {
            lock (_lock) return _current == 0 ? 0 : _current <= ushort.MaxValue && _entityOf.TryGetValue((ushort)_current, out var entity) ? entity : _current;
        }
    }
    private uint _awaiting;   // the target whose class was unknown: an identity message for it may still come

    /// <summary>
    /// Name and server of the player I aim at now; null when I aim at nothing, at a monster (one that was seen appearing: a monster has no identity and its number could be the raw number of a player),
    /// or at someone whose identity or server was not seen.
    /// </summary>
    public (string Name, int Server)? AimedPlayer
    {
        get
        {
            lock (_lock)
            {
                if (_current == 0 || _current > ushort.MaxValue) return null;
                if (_monsters.TryGetValue(_current, out var monsterAt) && (!_whoAt.TryGetValue((ushort)_current, out var whoAt) || monsterAt > whoAt)) return null;   // a monster, unless the player with this number came into view after it
                return _whoOf.TryGetValue((ushort)_current, out var who) && who.Name.Length > 0 && Servers.IsValid(who.Server) ? who : null;
            }
        }
    }

    /// <summary>For the log: identity messages seen, the biggest entity number among them, targets that counted.</summary>
    public int Identities { get; private set; }
    public int MaxSeen { get; private set; }
    public int Targets { get; private set; }

    /// <summary>Looks at one message; returns the player when I just aimed at someone (new, or by a click), otherwise null.</summary>
    public TargetedPlayer? Observe(GameMessage message, DateTimeOffset time)
    {
        switch (message)
        {
            case IdentityMessage { RawId: not 0 } m:
                lock (_lock)
                {
                    if (_known.Count >= MaxKnown) _known.Clear();
                    _known[m.RawId] = new TargetedPlayer(m.ClassCode, m.Name, 0, m.Server, m.Race);
                    if (_entityOf.Count >= MaxKnown) _entityOf.Clear();
                    _entityOf[m.RawId] = m.Entity;
                    if (_whoOf.Count >= MaxKnown) { _whoOf.Clear(); _whoAt.Clear(); }
                    _whoOf[m.RawId] = (m.Name, m.Server);
                    _whoAt[m.RawId] = ++_seq;
                    if (m.RawId > MaxSeen) MaxSeen = m.RawId;
                    Identities++;
                    if (_awaiting == m.RawId && m.ClassCode != 0) { _awaiting = 0; return _known[m.RawId] with { Id = m.RawId }; }   // the one I aim at was not known yet: tell now
                }
                return null;
            case DamageMessage { Flags: var fl } d when (fl & 0x02) != 0:
                return Learn(d.Source, d.SkillKey);
            case PeriodicMessage p:
                return Learn(p.Source, p.SkillKey);
            case SpawnMessage { Entity: var spawned } when !Entities.IsPlayer(spawned):
                lock (_lock)
                {
                    if (_monsters.Count >= MaxKnown) _monsters.Clear();
                    _monsters[spawned] = ++_seq;
                }
                return null;
            case TargetMessage m:
                lock (_lock)
                {
                    if (m.RawId == 0)
                    {
                        if (_current != 0) _recent[_current] = time;
                        _current = 0;
                        _awaiting = 0;
                        return null;
                    }
                    if (!m.Select)
                    {
                        if (m.RawId == _current) return null;                                                          // repeated while I fight it
                        if (_recent.TryGetValue(m.RawId, out var last) && time - last < EchoWindow) return null;      // the echo of a click or a clear
                    }
                    else if (m.RawId == _current && _recent.TryGetValue(m.RawId, out var set) && time - set < SameClick) return null;   // the click's 35 38 came first (same millisecond) and rang already: its 34 38 is the same click
                    _current = m.RawId;
                    if (_recent.Count > 64) _recent.Clear();
                    _recent[m.RawId] = time;
                    _awaiting = 0;
                    Targets++;
                    if (m.RawId <= ushort.MaxValue && _known.TryGetValue((ushort)m.RawId, out var who) && who.ClassCode != 0) return who with { Id = m.RawId };
                    _awaiting = m.RawId;
                    return new TargetedPlayer(0, "", m.RawId);
                }
            default:
                return null;
        }
    }

    /// <summary>A player I never saw come into view (the app started later) shows their class by what they cast: the skill number starts with it (5678 of 5678 agreed with the identity message).</summary>
    private TargetedPlayer? Learn(uint entity, uint skillKey)
    {
        if (!Entities.IsPlayer(entity)) return null;
        int cls = PlayerClass.FromSkillKey(skillKey);
        ushort raw = cls == 0 ? (ushort)0 : PlayerClass.RawIdOf(entity);
        if (raw == 0) return null;
        lock (_lock)
        {
            if (_known.TryGetValue(raw, out var k) && k.ClassCode != 0) return null;
            if (_known.Count >= MaxKnown) _known.Clear();
            _known[raw] = new TargetedPlayer(cls, k?.Name ?? "", 0, k?.Server ?? 0, k?.Race ?? 0);
            if (_awaiting == raw) { _awaiting = 0; return _known[raw] with { Id = raw }; }   // the one I aim at was not known yet: tell now
        }
        return null;
    }

    /// <summary>The connection or the character changed: what was known may be stale.</summary>
    public void Clear()
    {
        lock (_lock) { _known.Clear(); _recent.Clear(); _current = 0; _awaiting = 0; }
    }
}
