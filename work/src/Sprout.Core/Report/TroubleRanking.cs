using Sprout.Core.Apps;
using Sprout.Core.History;
using Sprout.Core.Moods;

namespace Sprout.Core.Report;

/// <summary>Limits for <see cref="TroubleRanking"/>. The defaults match the mood engine's own culprit rules.</summary>
public sealed record TroubleOptions
{
    /// <summary>An app using less memory than this is never blamed for a Wilted minute.</summary>
    public long MinPrivateBytes { get; init; } = 500L * 1024 * 1024;

    /// <summary>An app using less processor than this is never blamed for a Scorched or Drowsy minute.</summary>
    public double MinCpuPercent { get; init; } = 10;

    /// <summary>How many apps to list.</summary>
    public int MaxApps { get; init; } = 5;
}

/// <summary>An app and the time it spent as the likely cause of a problem.</summary>
/// <param name="ByMood">The same time split by mood. Only moods with time are listed.</param>
public sealed record TroubleMaker(AppId App, string DisplayName, TimeSpan Total, IReadOnlyDictionary<Mood, TimeSpan> ByMood);

/// <summary>Who was behind the problems in a stretch of history.</summary>
/// <param name="Apps">Most time first.</param>
/// <param name="ProblemTime">All the recorded time that wasn't Thriving.</param>
/// <param name="NoOneToBlame">Problem time with no app behind it: a full drive, or no app that stood out.</param>
public sealed record TroubleReport(IReadOnlyList<TroubleMaker> Apps, TimeSpan ProblemTime, TimeSpan NoOneToBlame);

/// <summary>
/// "Who caused the most trouble": adds up, per app, the minutes it was the likely cause of
/// a problem mood. Pure and stateless.
/// </summary>
/// <remarks>
/// History keeps each minute's mood and its biggest apps, not the culprit the engine named
/// at the time. So the cause is worked out again the way the engine picks one: the biggest
/// memory user for a Wilted minute, the busiest app for a Scorched or Drowsy one, and nobody
/// for Root-bound (a full drive is not one app's doing). History keeps only each minute's
/// top apps by memory, so a small app that was briefly busy can be missed.
/// </remarks>
public static class TroubleRanking
{
    private static readonly TimeSpan Minute = TimeSpan.FromMinutes(1);

    public static TroubleReport Rank(IEnumerable<MinuteSample> samples, TroubleOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(samples);
        options ??= new TroubleOptions();

        var apps = new Dictionary<AppId, Tally>();
        var problemTime = TimeSpan.Zero;
        var unblamed = TimeSpan.Zero;
        foreach (var sample in samples)
        {
            if (sample.Mood == Mood.Thriving)
            {
                continue;
            }

            problemTime += Minute;
            if (Blamed(sample, options) is not { } app)
            {
                unblamed += Minute;
                continue;
            }

            if (!apps.TryGetValue(app.App, out var tally))
            {
                tally = new Tally();
                apps.Add(app.App, tally);
            }

            tally.DisplayName = app.DisplayName;
            tally.ByMood[sample.Mood] = tally.ByMood.GetValueOrDefault(sample.Mood) + Minute;
        }

        var ranked = apps
            .Select(pair => new TroubleMaker(
                pair.Key,
                pair.Value.DisplayName,
                pair.Value.ByMood.Values.Aggregate(TimeSpan.Zero, (sum, time) => sum + time),
                pair.Value.ByMood))
            .OrderByDescending(maker => maker.Total)
            .ThenBy(maker => maker.DisplayName, StringComparer.OrdinalIgnoreCase)
            .ThenBy(maker => maker.App.ExecutablePath, StringComparer.OrdinalIgnoreCase)
            .Take(Math.Max(0, options.MaxApps))
            .ToArray();

        return new TroubleReport(ranked, problemTime, unblamed);
    }

    private static AppMinute? Blamed(MinuteSample sample, TroubleOptions options) => sample.Mood switch
    {
        Mood.Wilted => sample.TopApps
            .Where(app => app.PrivateBytes >= options.MinPrivateBytes)
            .MaxBy(app => app.PrivateBytes),
        Mood.Scorched or Mood.Drowsy => sample.TopApps
            .Where(app => app.CpuPercent >= options.MinCpuPercent)
            .MaxBy(app => app.CpuPercent),
        _ => null,
    };

    private sealed class Tally
    {
        public string DisplayName { get; set; } = string.Empty;

        public Dictionary<Mood, TimeSpan> ByMood { get; } = [];
    }
}
