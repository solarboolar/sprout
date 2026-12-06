using System.Text.Json;

namespace Sprout.Core.Growth;

/// <summary>Which taskbar a tray icon is drawn for. A light taskbar needs the dark-edged icons.</summary>
public enum TaskbarTheme
{
    Light,
    Dark,
}

/// <summary>
/// The <c>pack.json</c> that describes a folder of Sprout art. Every path is a template,
/// relative to the folder, so a pack can lay its files out however it likes.
/// <para>Placeholders: <c>{stage}</c> (seed, sprout, sapling, bloom), <c>{mood}</c> (thriving,
/// wilted, scorched, drowsy, rootbound), <c>{taskbar}</c> (light, dark), <c>{size}</c> (a tray
/// size in pixels) and <c>{unlock}</c> (an unlock id with dots as dashes, e.g. pot-speckled).</para>
/// <para>A template set to null means "this pack has none of these": the next pack is asked.</para>
/// </summary>
public sealed record SpritePackManifest
{
    public const int CurrentFormatVersion = 1;

    /// <summary>The layout a folder gets when it has no pack.json: the same as the built-in art.</summary>
    public static SpritePackManifest Default { get; } = new();

    public int FormatVersion { get; init; } = CurrentFormatVersion;

    public string Name { get; init; } = "Unnamed pack";

    public string? Author { get; init; }

    public string? Description { get; init; }

    /// <summary>Width and height of a character sprite in pixels. Shown at whole-number scales.</summary>
    public int SpriteSize { get; init; } = 32;

    /// <summary>One character sprite per stage and mood.</summary>
    public string? Sprite { get; init; } = "{stage}/{mood}.png";

    /// <summary>One tray image per mood, size and taskbar theme.</summary>
    public string? Tray { get; init; } = "tray/{taskbar}/{mood}-{size}.png";

    /// <summary>One .ico per mood and taskbar theme, holding every tray size.</summary>
    public string? TrayIcon { get; init; } = "tray/{taskbar}/{mood}.ico";

    /// <summary>The tray sizes this pack draws, in pixels.</summary>
    public IReadOnlyList<int> TraySizes { get; init; } = [16, 20, 24, 32];

    /// <summary>A preview of each streak unlock.</summary>
    public string? Cosmetic { get; init; } = "cosmetics/{unlock}.png";
}

/// <summary>Reads and writes <c>pack.json</c>. Comments and trailing commas are fine: people edit it by hand.</summary>
public static class SpritePackJson
{
    public static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        WriteIndented = true,
    };

    public static string Serialize(SpritePackManifest manifest) => JsonSerializer.Serialize(manifest, Options);

    /// <exception cref="JsonException">The text is not a valid manifest.</exception>
    public static SpritePackManifest Deserialize(string json) =>
        JsonSerializer.Deserialize<SpritePackManifest>(json, Options)
        ?? throw new JsonException("pack.json is empty.");
}
