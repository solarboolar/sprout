namespace Sprout.Core.Moods;

/// <summary>
/// Settings for <see cref="MoodEngine"/> that are not mood thresholds. Like
/// <see cref="Thresholds"/>, these are starting values to tune from real use.
/// </summary>
public sealed record MoodEngineOptions
{
    /// <summary>
    /// The longest pause between two updates that still counts as continuous time.
    /// After a longer pause (sleep, hibernate, a stalled sampler) or a clock that
    /// jumped backwards, every timer starts again, so time spent asleep never counts
    /// towards a mood. Moods already showing stay until they recover normally.
    /// </summary>
    public TimeSpan MaxSampleGap { get; init; } = TimeSpan.FromMinutes(2);

    /// <summary>An app using less memory than this is never blamed for Wilted.</summary>
    public long CulpritMinPrivateBytes { get; init; } = 500L * 1024 * 1024;

    /// <summary>An app whose CPU% + GPU% is below this is never blamed for Scorched or Drowsy.</summary>
    public double CulpritMinCpuGpuPercent { get; init; } = 10;

    /// <summary>
    /// The user's "never quit" list (<c>SproutSettings.NeverQuit</c>): executable names
    /// such as "code.exe" or "code", or full paths. These apps can still be named as the
    /// culprit, but quitting or restarting them is never offered.
    /// </summary>
    public IReadOnlyList<string> NeverQuit { get; init; } = [];
}
