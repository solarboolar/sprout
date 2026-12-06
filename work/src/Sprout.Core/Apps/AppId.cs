using System.Text.Json.Serialization;

namespace Sprout.Core.Apps;

/// <summary>
/// Identifies an app by its executable path, compared case-insensitively.
/// All processes of one app (for example a browser's helper processes) are
/// grouped under a single <see cref="AppId"/> by the app usage source.
/// </summary>
public readonly record struct AppId
{
    [JsonConstructor]
    public AppId(string executablePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(executablePath);
        ExecutablePath = executablePath.Trim();
    }

    public string ExecutablePath { get; }

    /// <summary>File name such as <c>chrome.exe</c>. Works for Windows paths on any OS.</summary>
    [JsonIgnore]
    public string FileName
    {
        get
        {
            var path = ExecutablePath ?? string.Empty;
            var cut = path.LastIndexOfAny(['\\', '/']);
            return cut >= 0 ? path[(cut + 1)..] : path;
        }
    }

    public bool Equals(AppId other) =>
        string.Equals(ExecutablePath, other.ExecutablePath, StringComparison.OrdinalIgnoreCase);

    public override int GetHashCode() =>
        StringComparer.OrdinalIgnoreCase.GetHashCode(ExecutablePath ?? string.Empty);

    public override string ToString() => ExecutablePath ?? string.Empty;
}
