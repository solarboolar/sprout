using System.IO;
using System.Runtime.InteropServices;
using Sprout.App.Interop;
using Sprout.App.Settings;
using Sprout.Core;
using Sprout.Core.Actions;
using Sprout.Core.Moods;
using Sprout.Core.Report;
using Sprout.Core.Signals;
using Sprout.Core.Simulation;
using Sprout.Storage;
using Sprout.Windows.Sensors;

namespace Sprout.App.Report;

/// <summary>
/// The report's data on a real PC: the history database, the listening ports, the Recycle
/// Bin and the sizes of a few folders. Everything is read, nothing is changed, and nothing
/// leaves this PC.
/// </summary>
/// <remarks>
/// The slow parts are cached (hard rule 4): the Recycle Bin for a minute, folder sizes for
/// ten. "Refresh" in the report asks for them fresh.
/// </remarks>
internal sealed class LiveReportData : IReportData
{
    /// <summary>A cache smaller than this isn't worth a line.</summary>
    public const long SmallestCacheBytes = 10L * 1024 * 1024;

    private static readonly TimeSpan BinGoodFor = TimeSpan.FromMinutes(1);
    private static readonly TimeSpan FoldersGoodFor = TimeSpan.FromMinutes(10);
    private static readonly Guid DownloadsFolder = new("374DE290-123F-4565-9164-39C4925E467B");

    private readonly string _databasePath;
    private readonly string? _settingsPath;
    private readonly Func<CacheHome, string> _cacheHome;
    private readonly Lock _gate = new();
    private readonly Lazy<WindowsPortSource> _ports = new(() => new WindowsPortSource());
    private IReadOnlyList<string> _scanFolders;
    private (BinSize? Bin, DateTimeOffset At)? _bin;
    private (MeasuredFolder Downloads, MeasuredFolder Temp, DateTimeOffset At)? _folders;
    private (LeftoverReport Report, DateTimeOffset At)? _leftovers;

    /// <param name="scanFolders">The folders the user chose to search for project leftovers (from settings.json).</param>
    /// <param name="databasePath">Tests pass their own; normally Sprout's history database.</param>
    /// <param name="settingsPath">Tests pass their own; normally Sprout's settings.json.</param>
    /// <param name="cacheHome">Tests pass their own; normally the user's profile and local app data folders.</param>
    public LiveReportData(
        IReadOnlyList<string> scanFolders,
        string? databasePath = null,
        string? settingsPath = null,
        Func<CacheHome, string>? cacheHome = null)
    {
        _scanFolders = [.. scanFolders];
        _databasePath = databasePath ?? SproutPaths.HistoryDatabase;
        _settingsPath = settingsPath;
        _cacheHome = cacheHome ?? Home;
    }

    public bool IsSimulated => false;

    public DateTimeOffset Now => DateTimeOffset.Now;

    public HistoryDigest History()
    {
        var now = Now;
        if (!File.Exists(_databasePath))
        {
            // Nothing recorded yet: don't create a database just to find it empty.
            return HistoryDigest.From([], [], now);
        }

        // Opened for the read and closed again: the report is looked at now and then, and
        // Sprout doesn't hold a second connection open in between.
        using var store = new SqliteHistoryStore(_databasePath);
        var from = HistoryDigest.StartOfWeek(now);
        var to = now.AddMinutes(1);
        return HistoryDigest.From(store.Range(from, to), store.Actions(from, to), now);
    }

    public IReadOnlyList<ListeningPort> Ports() => _ports.Value.ListListeners();

    public SpaceReport Space(bool fresh, CancellationToken cancellation)
    {
        var now = Now;
        (BinSize? Bin, DateTimeOffset At)? bin;
        (MeasuredFolder Downloads, MeasuredFolder Temp, DateTimeOffset At)? folders;
        lock (_gate)
        {
            bin = _bin;
            folders = _folders;
        }

        if (fresh || bin is null || now - bin.Value.At >= BinGoodFor)
        {
            var reading = new WindowsDiskSensor().ReadRecycleBin();
            bin = (reading is null ? null : new BinSize(reading.Bytes, reading.Items), now);
        }

        if (fresh || folders is null || now - folders.Value.At >= FoldersGoodFor)
        {
            var downloads = DownloadsPath();
            var temp = Path.GetTempPath();
            folders = (
                new MeasuredFolder("Downloads", downloads, FolderSizes.Measure(downloads, cancellation)),
                new MeasuredFolder("Temporary files", temp, FolderSizes.Measure(temp, cancellation)),
                now);
        }

        lock (_gate)
        {
            _bin = bin;
            _folders = folders;
        }

        return new SpaceReport(bin.Value.Bin, folders.Value.Downloads, folders.Value.Temp);
    }

    public LeftoverReport Leftovers(bool fresh, CancellationToken cancellation)
    {
        var now = Now;
        IReadOnlyList<string> scanFolders;
        lock (_gate)
        {
            if (!fresh && _leftovers is { } cached && now - cached.At < FoldersGoodFor)
            {
                return cached.Report;
            }

            scanFolders = _scanFolders;
        }

        var caches = new List<CacheFinding>();
        foreach (var cache in DevLeftoverRules.KnownCaches)
        {
            var folder = Path.Combine(_cacheHome(cache.Home), cache.RelativePath);
            if (FolderSizes.Measure(folder, cancellation) is { } bytes && bytes >= SmallestCacheBytes)
            {
                caches.Add(new CacheFinding(cache, folder, bytes));
            }
        }

        var projects = new List<ProjectLeftover>();
        foreach (var folder in scanFolders)
        {
            projects.AddRange(FolderSizes.FindLeftovers(folder, cancellation));
        }

        var report = new LeftoverReport(
            caches,
            [.. projects.OrderByDescending(leftover => leftover.Bytes).Take(FolderSizes.MostLeftovers)],
            scanFolders,
            CanChooseFolders: true);

        lock (_gate)
        {
            // Only keep it if the folders weren't changed while it was being measured.
            if (ReferenceEquals(scanFolders, _scanFolders))
            {
                _leftovers = (report, now);
            }
        }

        return report;
    }

    public void NoteFix(FixOffer fix)
    {
        lock (_gate)
        {
            switch (fix)
            {
                case EmptyRecycleBinFix:
                    _bin = null;
                    break;
                case RunCleanupCommandFix:
                    _leftovers = null;
                    break;
            }
        }
    }

    public void SetScanFolders(IReadOnlyList<string> folders)
    {
        var chosen = UseScanFolders(folders);
        SettingsStore.Update(settings => settings with { CleanupScanFolders = chosen }, _settingsPath);
    }

    /// <summary>
    /// The folder list was changed somewhere else (the settings window, or the file by hand)
    /// and is already saved: search these from now on. Returns the list as it is used.
    /// </summary>
    public IReadOnlyList<string> UseScanFolders(IReadOnlyList<string> folders)
    {
        IReadOnlyList<string> chosen = [.. folders
            .Where(folder => !string.IsNullOrWhiteSpace(folder))
            .Select(folder => folder.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase)];

        lock (_gate)
        {
            if (!chosen.SequenceEqual(_scanFolders, StringComparer.OrdinalIgnoreCase))
            {
                _scanFolders = chosen;
                _leftovers = null; // measured for the old list
            }
        }

        return chosen;
    }

    private static string Home(CacheHome home) => Environment.GetFolderPath(home == CacheHome.LocalAppData
        ? Environment.SpecialFolder.LocalApplicationData
        : Environment.SpecialFolder.UserProfile);

    /// <summary>The user's Downloads folder, wherever they keep it.</summary>
    private static string DownloadsPath()
    {
        if (NativeMethods.SHGetKnownFolderPath(DownloadsFolder, 0, 0, out var pointer) == 0)
        {
            try
            {
                if (Marshal.PtrToStringUni(pointer) is { Length: > 0 } path)
                {
                    return path;
                }
            }
            finally
            {
                Marshal.FreeCoTaskMem(pointer);
            }
        }

        return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads");
    }
}

/// <summary>
/// Simulate mode's report: a made-up week, made-up servers and made-up folders. It reads
/// nothing from this PC, so a simulated report (and a picture of it) shows nothing real.
/// </summary>
internal sealed class SimulatedReportData(Func<DateTimeOffset> now, Func<Mood> current) : IReportData
{
    private const long Megabyte = 1024 * 1024;

    public bool IsSimulated => true;

    public DateTimeOffset Now => now();

    public HistoryDigest History()
    {
        var at = Now;
        return HistoryDigest.From(SimulatedWeek.Minutes(at, current()), SimulatedWeek.Actions(at), at);
    }

    public IReadOnlyList<ListeningPort> Ports() => SimulatedWeek.Ports();

    public SpaceReport Space(bool fresh, CancellationToken cancellation) => new(
        new BinSize(3277 * Megabyte, 128),
        new MeasuredFolder("Downloads", @"C:\Users\you\Downloads", 18842 * Megabyte),
        new MeasuredFolder("Temporary files", @"C:\Users\you\AppData\Local\Temp", 2150 * Megabyte));

    public LeftoverReport Leftovers(bool fresh, CancellationToken cancellation) => new(
        [
            new CacheFinding(Cache("NuGet packages"), @"C:\Users\you\.nuget\packages", 4403 * Megabyte),
            new CacheFinding(Cache("npm cache"), @"C:\Users\you\AppData\Local\npm-cache", 1946 * Megabyte),
            new CacheFinding(Cache("pip cache"), @"C:\Users\you\AppData\Local\pip\Cache", 620 * Megabyte),
        ],
        [
            new ProjectLeftover(LeftoverKind.PythonEnvironment, @"C:\Code\ml-playground", [@"C:\Code\ml-playground\.venv"], 1229 * Megabyte),
            new ProjectLeftover(LeftoverKind.NodeModules, @"C:\Code\webshop", [@"C:\Code\webshop\node_modules"], 890 * Megabyte),
            new ProjectLeftover(LeftoverKind.BuildOutput, @"C:\Code\Notes.App", [@"C:\Code\Notes.App\bin", @"C:\Code\Notes.App\obj"], 340 * Megabyte),
        ],
        [@"C:\Code"],
        CanChooseFolders: false);

    public void NoteFix(FixOffer fix)
    {
        // Simulated fixes change nothing, so the made-up sizes stay as they are.
    }

    public void SetScanFolders(IReadOnlyList<string> folders)
    {
        // Made-up folders stay made up.
    }

    private static KnownCache Cache(string name) => DevLeftoverRules.KnownCaches.First(cache => cache.Name == name);
}
