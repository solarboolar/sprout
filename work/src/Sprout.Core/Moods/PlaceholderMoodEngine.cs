using Sprout.Core.Signals;

namespace Sprout.Core.Moods;

/// <summary>
/// Stand-in so the app and probe run before the real engine exists. Always Thriving.
/// Replaced by the real <c>MoodEngine</c> (plan/docs/PROJECT.md, thread "Mood engine").
/// </summary>
public sealed class PlaceholderMoodEngine : IMoodEngine
{
    public MoodResult Update(SystemSnapshot snapshot) =>
        MoodResult.Thriving(snapshot.At, "Mood engine not built yet.");
}
