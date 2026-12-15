using System.Text.Json;
using Aion2Meter.Protocol;

namespace Aion2Meter.Core;

/// <summary>
/// Who I am (the game tells it only when I enter the world), written when the app closes and read when it starts again:
/// after an update or a restart the app knows my character at once instead of waiting for the next zone move.
/// Used only for the very game connection it was written for (<see cref="Flow"/>) and only within <see cref="MaxAge"/>.
/// </summary>
public sealed record SessionHandoff(
    string Source, int SourcePort, string Destination, int DestinationPort,
    DateTimeOffset SavedAt,
    uint Entity, string Name, int Server, int Race, int Class, uint CharacterId)
{
    /// <summary>An older hand-off is not used.</summary>
    public static readonly TimeSpan MaxAge = TimeSpan.FromMinutes(10);

    [System.Text.Json.Serialization.JsonIgnore]
    public FlowKey Flow => new(Source, SourcePort, Destination, DestinationPort);

    /// <summary>Written for this connection and recent enough.</summary>
    public bool Fits(FlowKey flow, DateTimeOffset now) => flow == Flow && now - SavedAt >= TimeSpan.Zero && now - SavedAt <= MaxAge;

    public string ToJson() => JsonSerializer.Serialize(this);

    public static SessionHandoff? FromJson(string json)
    {
        try { return JsonSerializer.Deserialize<SessionHandoff>(json); }
        catch (JsonException) { return null; }
    }
}
