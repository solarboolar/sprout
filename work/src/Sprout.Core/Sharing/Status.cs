using System.Text.Json;
using System.Text.Json.Serialization;
using Sprout.Core.Moods;

namespace Sprout.Core.Sharing;

/// <summary>
/// The read-only status file (<c>%LocalAppData%\Sprout\status.json</c>) that the app writes
/// when local sharing is on, and that Sprout.Mcp serves to AI agents. Bump
/// <see cref="StatusJson.CurrentSchemaVersion"/> on breaking changes.
/// </summary>
public sealed record StatusDocument(
    int SchemaVersion,
    DateTimeOffset UpdatedAt,
    string PlantName,
    Mood Mood,
    string Summary,
    StatusCulprit? Culprit,
    IReadOnlyList<StatusVital> Vitals,
    IReadOnlyList<StatusApp> TopApps,
    IReadOnlyList<StatusMoodSpan> Last24Hours);

public sealed record StatusCulprit(string Name, string ExecutablePath, string Why);

public sealed record StatusVital(Vital Vital, VitalLevel Level, string Reason);

public sealed record StatusApp(string Name, string ExecutablePath, double MemoryMegabytes, double CpuPercent);

public sealed record StatusMoodSpan(DateTimeOffset From, DateTimeOffset To, Mood Mood);

public static class StatusJson
{
    public const int CurrentSchemaVersion = 1;

    public static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) },
    };

    public static string Serialize(StatusDocument document) => JsonSerializer.Serialize(document, Options);

    public static StatusDocument? Deserialize(string json) => JsonSerializer.Deserialize<StatusDocument>(json, Options);
}
