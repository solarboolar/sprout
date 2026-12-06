using Sprout.Core.Apps;

namespace Sprout.Core.History;

/// <summary>Limits for <see cref="LeakDetector"/>. The defaults are the plan's (Part 6).</summary>
public sealed record LeakDetectorOptions
{
    /// <summary>Slowest growth that counts, in MB per hour.</summary>
    public double MinMegabytesPerHour { get; init; } = 300;

    /// <summary>How long the growth must have lasted.</summary>
    public TimeSpan MinDuration { get; init; } = TimeSpan.FromHours(2);

    /// <summary>The app must currently use at least this much private memory (1.5 GB).</summary>
    public long MinCurrentBytes { get; init; } = 1536L * 1024 * 1024;

    /// <summary>
    /// How many recorded minutes in a row an app may be missing from the top apps before its run
    /// is considered over (it quit, or shrank out of the list). Minutes with no sample at all,
    /// such as sleep, don't count.
    /// </summary>
    public int MaxMissingSamples { get; init; } = 5;

    /// <summary>
    /// If an app's memory falls below this fraction of the minute before, it is treated as
    /// restarted and the evidence starts again.
    /// </summary>
    public double RestartDropFraction { get; init; } = 0.5;
}

/// <summary>
/// Finds apps whose private memory keeps growing: likely leaks, worth a restart.
/// <para>
/// For each app still running at the end of the history it looks at the current run (since the
/// app last started, restarted or reappeared) and flags it when all of these hold over a
/// stretch of at least <see cref="LeakDetectorOptions.MinDuration"/> ending now:
/// </para>
/// <list type="number">
/// <item>the app is over <see cref="LeakDetectorOptions.MinCurrentBytes"/> now;</item>
/// <item>its robust trend is at least <see cref="LeakDetectorOptions.MinMegabytesPerHour"/>. The
/// trend is a Theil–Sen slope: the median of the slopes between every pair of points, so a
/// spike, a dip or one big jump can't fake or hide it the way first-versus-last can;</item>
/// <item>the growth is steady: split into four equal parts, the typical size of each part is
/// higher than the one before by at least a quarter of what the minimum rate would add.</item>
/// </list>
/// The longest stretch that passes is reported, so a run that was flat and then started
/// leaking reports only the leaking part. Pure and stateless: safe to call from any thread.
/// </summary>
public sealed class LeakDetector : ILeakDetector
{
    private const double BytesPerMegabyte = 1024d * 1024d;

    /// <summary>A stretch is reduced to at most this many points before fitting the trend.</summary>
    private const int MaxBins = 48;

    private const int Parts = 4;
    private const int MinPointsPerPart = 3;
    private const double MinPartGrowthShare = 0.25;
    private const int CurrentSizePoints = 5;

    private readonly LeakDetectorOptions _options;

    public LeakDetector(LeakDetectorOptions? options = null)
    {
        _options = options ?? new LeakDetectorOptions();
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(_options.MinMegabytesPerHour, nameof(options));
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(_options.MinDuration, TimeSpan.Zero, nameof(options));
        ArgumentOutOfRangeException.ThrowIfNegative(_options.MinCurrentBytes, nameof(options));
        ArgumentOutOfRangeException.ThrowIfNegative(_options.MaxMissingSamples, nameof(options));
        ArgumentOutOfRangeException.ThrowIfNegative(_options.RestartDropFraction, nameof(options));
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(_options.RestartDropFraction, 1, nameof(options));
    }

    /// <summary>Suspects, fastest growing first. <paramref name="history"/> may be in any order.</summary>
    public IReadOnlyList<LeakSuspect> Detect(IReadOnlyList<MinuteSample> history)
    {
        ArgumentNullException.ThrowIfNull(history);
        if (history.Count == 0)
        {
            return [];
        }

        var ordered = history.OrderBy(sample => sample.Minute).ToArray();
        var runs = new Dictionary<AppId, AppRun>();
        for (var index = 0; index < ordered.Length; index++)
        {
            var sample = ordered[index];
            foreach (var app in sample.TopApps)
            {
                if (!runs.TryGetValue(app.App, out var run))
                {
                    run = new AppRun();
                    runs.Add(app.App, run);
                }

                run.Add(index, sample.Minute, app, _options);
            }
        }

        var suspects = new List<LeakSuspect>();
        foreach (var (app, run) in runs)
        {
            var stillRunning = ordered.Length - 1 - run.LastIndex <= _options.MaxMissingSamples;
            if (stillRunning && Evaluate(app, run) is { } suspect)
            {
                suspects.Add(suspect);
            }
        }

        return suspects
            .OrderByDescending(suspect => suspect.MegabytesPerHour)
            .ThenBy(suspect => suspect.App.ExecutablePath, StringComparer.OrdinalIgnoreCase)
            .ToArray();
    }

    private LeakSuspect? Evaluate(AppId app, AppRun run)
    {
        var points = run.Points;
        var end = points[^1].At;
        var runSpan = end - points[0].At;
        if (runSpan < _options.MinDuration)
        {
            return null;
        }

        var recent = points.Skip(points.Count - Math.Min(CurrentSizePoints, points.Count)).Select(p => p.Bytes);
        if (Median(recent) < _options.MinCurrentBytes)
        {
            return null;
        }

        // Longest stretch first: the whole run, then half of it, and so on down to the minimum.
        var span = runSpan;
        while (true)
        {
            if (Assess(app, run.DisplayName, points, end - span) is { } suspect)
            {
                return suspect;
            }

            if (span <= _options.MinDuration)
            {
                return null;
            }

            var half = TimeSpan.FromTicks(span.Ticks / 2);
            span = half < _options.MinDuration ? _options.MinDuration : half;
        }
    }

    /// <summary>Checks the stretch from the last point at or before <paramref name="from"/> to the end.</summary>
    private LeakSuspect? Assess(AppId app, string displayName, List<Point> points, DateTimeOffset from)
    {
        var start = 0;
        for (var i = points.Count - 1; i > 0; i--)
        {
            if (points[i].At <= from)
            {
                start = i;
                break;
            }
        }

        var first = points[start].At;
        var over = points[^1].At - first;
        if (over < _options.MinDuration || over <= TimeSpan.Zero)
        {
            return null;
        }

        // Steady: each quarter of the stretch sits clearly above the one before.
        var parts = new List<long>[Parts];
        for (var part = 0; part < Parts; part++)
        {
            parts[part] = [];
        }

        var bins = new List<Point>[MaxBins];
        for (var i = start; i < points.Count; i++)
        {
            var elapsed = (points[i].At - first).Ticks;
            parts[Math.Min(Parts - 1, (int)(elapsed * Parts / over.Ticks))].Add(points[i].Bytes);
            var bin = Math.Min(MaxBins - 1, (int)(elapsed * MaxBins / over.Ticks));
            (bins[bin] ??= []).Add(points[i]);
        }

        if (parts.Any(part => part.Count < MinPointsPerPart))
        {
            return null;
        }

        var minStep = MinPartGrowthShare * _options.MinMegabytesPerHour * BytesPerMegabyte * over.TotalHours / Parts;
        var levels = parts.Select(part => (double)Median(part)).ToArray();
        for (var part = 1; part < Parts; part++)
        {
            if (levels[part] - levels[part - 1] < minStep)
            {
                return null;
            }
        }

        // Trend: Theil–Sen over the stretch, thinned to one robust point per bin.
        var thinned = new List<(double Hours, double Megabytes)>(MaxBins);
        foreach (var bin in bins)
        {
            if (bin is null)
            {
                continue;
            }

            thinned.Add((
                bin.Average(p => (p.At - first).TotalHours),
                Median(bin.Select(p => p.Bytes)) / BytesPerMegabyte));
        }

        var slopes = new List<double>(thinned.Count * (thinned.Count - 1) / 2);
        for (var i = 0; i < thinned.Count; i++)
        {
            for (var j = i + 1; j < thinned.Count; j++)
            {
                var hours = thinned[j].Hours - thinned[i].Hours;
                if (hours > 0)
                {
                    slopes.Add((thinned[j].Megabytes - thinned[i].Megabytes) / hours);
                }
            }
        }

        if (slopes.Count == 0)
        {
            return null;
        }

        slopes.Sort();
        var middle = slopes.Count / 2;
        var megabytesPerHour = slopes.Count % 2 == 1 ? slopes[middle] : (slopes[middle - 1] + slopes[middle]) / 2;
        if (megabytesPerHour < _options.MinMegabytesPerHour)
        {
            return null;
        }

        var fromBytes = (long)(thinned[0].Megabytes * BytesPerMegabyte);
        var toBytes = (long)(thinned[^1].Megabytes * BytesPerMegabyte);
        return new LeakSuspect(app, displayName, fromBytes, toBytes, over, megabytesPerHour);
    }

    private static long Median(IEnumerable<long> values)
    {
        var sorted = values.ToArray();
        Array.Sort(sorted);
        var middle = sorted.Length / 2;
        return sorted.Length % 2 == 1 ? sorted[middle] : sorted[middle - 1] + ((sorted[middle] - sorted[middle - 1]) / 2);
    }

    private readonly record struct Point(DateTimeOffset At, long Bytes);

    /// <summary>One app's current run: its points since it last started, restarted or reappeared.</summary>
    private sealed class AppRun
    {
        public List<Point> Points { get; } = [];

        public string DisplayName { get; private set; } = string.Empty;

        /// <summary>Index (in time order) of the last sample that listed the app.</summary>
        public int LastIndex { get; private set; } = -1;

        public void Add(int index, DateTimeOffset at, AppMinute app, LeakDetectorOptions options)
        {
            if (index == LastIndex)
            {
                return; // listed twice in one sample: keep the first
            }

            if (Points.Count > 0)
            {
                var missing = index - LastIndex - 1;
                var restarted = app.PrivateBytes < Points[^1].Bytes * options.RestartDropFraction;
                if (missing > options.MaxMissingSamples || restarted)
                {
                    Points.Clear();
                }
            }

            Points.Add(new Point(at, app.PrivateBytes));
            LastIndex = index;
            DisplayName = app.DisplayName;
        }
    }
}
