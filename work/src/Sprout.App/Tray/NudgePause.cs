using Sprout.Core.Time;

namespace Sprout.App.Tray;

/// <summary>
/// "Pause nudges for 1 hour" from the tray menu. The notifications step reads
/// <see cref="IsPaused"/> before sending anything. Not saved: a restart ends the pause.
/// </summary>
internal sealed class NudgePause(IClock clock)
{
    public static readonly TimeSpan Length = TimeSpan.FromHours(1);

    private DateTimeOffset? _until;

    /// <summary>When the pause ends, or null when nudges are not paused.</summary>
    public DateTimeOffset? Until => _until is { } until && clock.Now < until ? until : null;

    public bool IsPaused => Until is not null;

    public void Pause() => _until = clock.Now + Length;

    public void Resume() => _until = null;
}
