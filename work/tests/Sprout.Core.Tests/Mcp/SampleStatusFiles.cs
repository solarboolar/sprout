using Sprout.Core.Sharing;

namespace Sprout.Core.Tests.Mcp;

/// <summary>
/// Sample status files, written exactly as the app writes status.json, and a temp folder to
/// put them in. Every test gets its own folder, so tests can run side by side.
/// </summary>
public sealed class SampleStatusFiles : IDisposable
{
    /// <summary>The moment the samples say they were written.</summary>
    public static readonly DateTimeOffset WrittenAt = new(2026, 3, 14, 10, 15, 0, TimeSpan.Zero);

    /// <summary>A struggling PC: memory nearly full, one clear culprit, a day of history.</summary>
    public const string Wilted = """
        {
          "schemaVersion": 1,
          "updatedAt": "2026-03-14T10:15:00+00:00",
          "plantName": "Fern",
          "mood": "wilted",
          "summary": "Memory is nearly full. Pixel Studio is using the most.",
          "culprit": {
            "name": "Pixel Studio",
            "executablePath": "C:\\Program Files\\Pixel Studio\\pixelstudio.exe",
            "why": "Using 9.8 GB of memory"
          },
          "vitals": [
            { "vital": "memory", "level": "bad", "reason": "0.9 GB free of 16 GB" },
            { "vital": "heat", "level": "watch", "reason": "CPU at 71%" },
            { "vital": "battery", "level": "normal", "reason": "Plugged in" },
            { "vital": "space", "level": "normal", "reason": "212 GB free of 512 GB" }
          ],
          "topApps": [
            { "name": "Web Browser", "executablePath": "C:\\Program Files\\Web Browser\\browser.exe", "memoryMegabytes": 3120.44, "cpuPercent": 38.04 },
            { "name": "Pixel Studio", "executablePath": "C:\\Program Files\\Pixel Studio\\pixelstudio.exe", "memoryMegabytes": 10035.26, "cpuPercent": 12.5 },
            { "name": "Chat", "executablePath": "C:\\Apps\\Chat\\chat.exe", "memoryMegabytes": 640.5, "cpuPercent": 0.8 },
            { "name": "Code Editor", "executablePath": "C:\\Apps\\Code Editor\\editor.exe", "memoryMegabytes": 1480, "cpuPercent": 4.2 },
            { "name": "Music", "executablePath": "C:\\Apps\\Music\\music.exe", "memoryMegabytes": 310.25, "cpuPercent": 1.1 }
          ],
          "last24Hours": [
            { "from": "2026-03-13T10:15:00+00:00", "to": "2026-03-14T08:45:00+00:00", "mood": "thriving" },
            { "from": "2026-03-14T08:45:00+00:00", "to": "2026-03-14T09:15:00+00:00", "mood": "scorched" },
            { "from": "2026-03-14T09:15:00+00:00", "to": "2026-03-14T09:45:00+00:00", "mood": "thriving" },
            { "from": "2026-03-14T09:45:00+00:00", "to": "2026-03-14T10:15:00+00:00", "mood": "wilted" }
          ]
        }
        """;

    /// <summary>A healthy PC that Sprout has only been watching for two hours.</summary>
    public const string Thriving = """
        {
          "schemaVersion": 1,
          "updatedAt": "2026-03-14T10:15:00+00:00",
          "plantName": "Fern",
          "mood": "thriving",
          "summary": "All good.",
          "culprit": null,
          "vitals": [
            { "vital": "memory", "level": "normal", "reason": "9.1 GB free of 16 GB" },
            { "vital": "heat", "level": "normal", "reason": "CPU at 6%" },
            { "vital": "battery", "level": "normal", "reason": "No battery" },
            { "vital": "space", "level": "normal", "reason": "212 GB free of 512 GB" }
          ],
          "topApps": [
            { "name": "Web Browser", "executablePath": "C:\\Program Files\\Web Browser\\browser.exe", "memoryMegabytes": 1210, "cpuPercent": 2.5 }
          ],
          "last24Hours": [
            { "from": "2026-03-14T08:15:00+00:00", "to": "2026-03-14T10:15:00+00:00", "mood": "thriving" }
          ]
        }
        """;

    /// <summary>Valid, but with every optional part left out. Tools must cope.</summary>
    public const string Sparse = """
        { "schemaVersion": 1, "updatedAt": "2026-03-14T10:15:00+00:00", "mood": "thriving" }
        """;

    /// <summary>Written by a future Sprout this server doesn't understand.</summary>
    public const string NewerSchema = """
        { "schemaVersion": 99, "updatedAt": "2026-03-14T10:15:00+00:00", "mood": "thriving", "somethingNew": true }
        """;

    private readonly string _directory =
        Path.Combine(Path.GetTempPath(), "sprout-mcp-tests-" + Guid.NewGuid().ToString("N"));

    public SampleStatusFiles() => Directory.CreateDirectory(_directory);

    /// <summary>Where status.json would be. Nothing is there until <see cref="Write"/> is called.</summary>
    public string StatusFile => Path.Combine(_directory, "status.json");

    public string Write(string json)
    {
        File.WriteAllText(StatusFile, json);
        return StatusFile;
    }

    /// <summary>Writes a sample as if the app had just written it: same content, updated "now".</summary>
    public string WriteFresh(string json, DateTimeOffset now)
    {
        var document = StatusJson.Deserialize(json)!;
        var shift = now - document.UpdatedAt;
        return Write(StatusJson.Serialize(document with
        {
            UpdatedAt = now,
            Last24Hours = [.. (document.Last24Hours ?? []).Select(span => span with { From = span.From + shift, To = span.To + shift })],
        }));
    }

    public void Dispose()
    {
        try
        {
            Directory.Delete(_directory, recursive: true);
        }
        catch (IOException)
        {
            // Best effort: a leftover temp folder is harmless.
        }
    }
}
