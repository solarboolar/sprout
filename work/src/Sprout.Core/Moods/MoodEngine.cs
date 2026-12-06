using Sprout.Core.Actions;
using Sprout.Core.Apps;
using Sprout.Core.Signals;
using Sprout.Core.Time;

namespace Sprout.Core.Moods;

/// <summary>
/// The real mood engine (plan/docs/PLAN.md, Part 2). Feed it one snapshot per tick.
/// <para>
/// Each problem mood has an enter rule and a separate, easier-to-miss recover rule, and
/// most have to hold for a while before they count. That is what stops the mood
/// flickering. When several moods are on at once, <see cref="Thresholds.Priority"/>
/// decides which one is shown.
/// </para>
/// <para>
/// The engine only ever <em>offers</em> fixes. Nothing here quits, kills or deletes
/// anything; offers run only after the user confirms (CLAUDE.md, hard rule 1).
/// Not thread-safe: call <see cref="Update"/> from one thread, in time order.
/// </para>
/// </summary>
public sealed class MoodEngine : IMoodEngine
{
    /// <summary>Fallback order for moods that <see cref="Thresholds.Priority"/> leaves out.</summary>
    private static readonly Mood[] ProblemMoods = [Mood.Wilted, Mood.Scorched, Mood.RootBound, Mood.Drowsy];

    private readonly IClock _clock;
    private readonly Thresholds _thresholds;
    private readonly IBusyList _busyList;
    private readonly MoodEngineOptions _options;

    private readonly MoodState _wilted = new();
    private readonly MoodState _scorched = new();
    private readonly MoodState _drowsy = new();
    private readonly MoodState _rootBound = new();

    private readonly SustainTimer _wiltedEnter = new();
    private readonly SustainTimer _scorchedCpuEnter = new();
    private readonly SustainTimer _scorchedThrottleEnter = new();
    private readonly SustainTimer _drowsyEnter = new();
    private readonly SustainTimer _rootBoundEnter = new();

    private DateTimeOffset? _lastUpdate;

    /// <param name="clock">Source of "now" for every timer and for busy-list allowances.</param>
    /// <param name="thresholds">Defaults to <c>new Thresholds()</c>.</param>
    /// <param name="busyList">Apps the user said are supposed to be busy. Asked on every update, so it may change.</param>
    public MoodEngine(
        IClock clock,
        Thresholds? thresholds = null,
        IBusyList? busyList = null,
        MoodEngineOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(clock);
        _clock = clock;
        _thresholds = thresholds ?? new Thresholds();
        _busyList = busyList ?? BusyList.Empty;
        _options = options ?? new MoodEngineOptions();
    }

    public MoodResult Update(SystemSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);

        var now = _clock.Now;
        RestartTimersAfterAGap(now);
        _lastUpdate = now;

        var t = _thresholds;

        // Apps marked "allowed to be busy" are left out of culprit choice and of the CPU total.
        var candidates = new List<AppUsage>();
        var busyCpu = 0.0;
        foreach (var app in snapshot.Apps ?? [])
        {
            if (_busyList.IsAllowedBusy(app.App, now))
            {
                busyCpu += Math.Max(0, app.CpuPercent);
            }
            else
            {
                candidates.Add(app);
            }
        }

        var totalCpu = Math.Max(0, snapshot.Cpu.TotalPercent);
        var cpu = Math.Clamp(totalCpu - busyCpu, 0, totalCpu);
        var busyAppsLeftOut = totalCpu - cpu >= 0.5; // only worth mentioning when it changes the number

        // --- Wilted: memory running out ---
        var memory = snapshot.Memory;
        var memoryKnown = memory.TotalPhysicalBytes > 0;
        var wiltedTrigger = memoryKnown
            && memory.AvailablePercent < t.WiltedAvailablePercentBelow
            && (memory.CommitPercent > t.WiltedCommitPercentAbove
                || memory.HardFaultsPerSecond > t.WiltedHardFaultsPerSecondAbove);
        var wiltedRecover = memoryKnown && memory.AvailablePercent > t.WiltedRecoverAvailablePercentAbove;
        Step(_wilted, _wiltedEnter, wiltedTrigger, wiltedRecover, t.WiltedSustain, t.WiltedRecoverSustain, now);

        // --- Scorched: CPU flat out, or busy and throttled ---
        // "Busy" for the throttle rule means at or above the recover level, so a PC that is
        // merely saving power while idle is never mistaken for one that is overheating.
        var performance = snapshot.Cpu.ProcessorPerformancePercent;
        var cpuHigh = cpu > t.ScorchedCpuPercentAbove;
        var throttled = performance is { } speed
            && speed < t.ScorchedThrottlePerformancePercentBelow
            && cpu >= t.ScorchedRecoverCpuPercentBelow;
        var scorchedRecover = cpu < t.ScorchedRecoverCpuPercentBelow;
        StepScorched(cpuHigh, throttled, scorchedRecover, now);

        // --- Drowsy: on battery, low, not charging ---
        var battery = snapshot.Battery;
        var onBattery = battery.HasBattery && !battery.OnAcPower && !battery.IsCharging;
        var drowsyTrigger = onBattery && battery.ChargePercent is { } low && low < t.DrowsyBatteryPercentBelow;
        var drowsyRecover = !onBattery
            || (battery.ChargePercent is { } charge && charge > t.DrowsyRecoverBatteryPercentAbove);
        Step(_drowsy, _drowsyEnter, drowsyTrigger, drowsyRecover, TimeSpan.Zero, TimeSpan.Zero, now);

        // --- Root-bound: system drive nearly full ---
        var disk = snapshot.SystemDisk;
        var diskKnown = disk.TotalBytes > 0;
        var rootBoundTrigger = diskKnown
            && (disk.FreePercent < t.RootBoundFreePercentBelow || disk.FreeBytes < t.RootBoundFreeBytesBelow);
        var rootBoundRecover = diskKnown
            && disk.FreePercent > t.RootBoundRecoverFreePercentAbove
            && disk.FreeBytes > t.RootBoundRecoverFreeBytesAbove;
        Step(_rootBound, _rootBoundEnter, rootBoundTrigger, rootBoundRecover, TimeSpan.Zero, TimeSpan.Zero, now);

        // --- Vitals ---
        VitalStatus[] vitals =
        [
            new(Vital.Memory, Level(_wilted, _wiltedEnter), MemoryReason(memory, memoryKnown)),
            new(Vital.Heat, Level(_scorched, _scorchedCpuEnter, _scorchedThrottleEnter), HeatReason(cpu, performance, throttled, busyAppsLeftOut)),
            new(Vital.Battery, Level(_drowsy, _drowsyEnter), BatteryReason(battery)),
            new(Vital.Space, Level(_rootBound, _rootBoundEnter), SpaceReason(disk, diskKnown)),
        ];

        // --- Worst wins ---
        var tick = new Tick(snapshot.At, now, vitals, candidates, cpu, throttled, busyAppsLeftOut);
        return WorstActiveMood() switch
        {
            Mood.Wilted => Wilted(tick, memory),
            Mood.Scorched => Scorched(tick, performance),
            Mood.Drowsy => Drowsy(tick, battery),
            Mood.RootBound => RootBound(tick, disk),
            _ => new MoodResult(snapshot.At, Mood.Thriving, ThrivingSummary(vitals), vitals, null, null, []),
        };
    }

    // ---- One result per mood: summary, culprit, explanation and offered fixes ----

    private MoodResult Wilted(Tick tick, MemoryReading memory)
    {
        var t = _thresholds;
        var top = tick.Candidates
            .Where(a => a.PrivateBytes >= _options.CulpritMinPrivateBytes)
            .MaxBy(a => a.PrivateBytes);
        var culprit = top is null
            ? null
            : new Culprit(top.App, NameOf(top), $"Using {MoodText.Bytes(top.PrivateBytes)} of memory.");
        var lasted = _wilted.ActiveFor(tick.Now);

        var facts = new List<ExplanationFact>
        {
            new(
                "Free memory",
                $"{MoodText.Bytes(memory.AvailablePhysicalBytes)} of {MoodText.Bytes(memory.TotalPhysicalBytes)} ({MoodText.Percent(memory.AvailablePercent)})",
                $"below {MoodText.Percent(t.WiltedAvailablePercentBelow)}{MoodText.For(t.WiltedSustain)}"),
            new(
                "Memory promised to apps",
                $"{MoodText.Percent(memory.CommitPercent)} of the limit",
                $"above {MoodText.Percent(t.WiltedCommitPercentAbove)}"),
            new(
                "Reads from the page file",
                $"{MoodText.Number(memory.HardFaultsPerSecond, "0")} per second",
                $"above {MoodText.Number(t.WiltedHardFaultsPerSecondAbove, "0.#")} per second"),
        };
        if (top is not null)
        {
            facts.Add(new("Biggest memory user", $"{NameOf(top)}, {MoodText.Bytes(top.PrivateBytes)}"));
        }

        facts.Add(new(
            "Recovers when",
            $"free memory stays above {MoodText.Percent(t.WiltedRecoverAvailablePercentAbove)}{MoodText.For(t.WiltedRecoverSustain)}"));

        return new MoodResult(
            tick.At,
            Mood.Wilted,
            "Memory is nearly full." + (culprit is null ? string.Empty : $" {culprit.DisplayName} is using the most."),
            tick.Vitals,
            culprit,
            new Explanation(Vital.Memory, "Memory has been nearly full" + Lasting(lasted) + ".", facts, lasted),
            top is not null && CanOfferQuit(top.App)
                ? [new RestartAppFix(top.App, NameOf(top)), new QuitAppFix(top.App, NameOf(top))]
                : []);
    }

    private MoodResult Scorched(Tick tick, double? performance)
    {
        var t = _thresholds;
        var top = BusiestApp(tick.Candidates);
        var culprit = top is null
            ? null
            : new Culprit(top.App, NameOf(top), $"Using {ProcessorAndGraphics(top)}.");
        var lasted = _scorched.ActiveFor(tick.Now);

        var facts = new List<ExplanationFact>
        {
            new(
                "Processor use",
                MoodText.Percent(tick.Cpu) + (tick.BusyAppsLeftOut ? " (not counting apps marked as busy)" : string.Empty),
                $"above {MoodText.Percent(t.ScorchedCpuPercentAbove)}{MoodText.For(t.ScorchedCpuSustain)}"),
            new(
                "Processor speed",
                performance is { } p ? $"{MoodText.Percent(p)} of normal" : "Not available",
                $"below {MoodText.Percent(t.ScorchedThrottlePerformancePercentBelow)} while busy"
                    + (t.ScorchedThrottleSustain > TimeSpan.Zero ? "," + MoodText.For(t.ScorchedThrottleSustain) : string.Empty)),
        };
        if (top is not null)
        {
            facts.Add(new("Busiest app", $"{NameOf(top)}, {CpuAndGpu(top)}"));
        }

        facts.Add(new(
            "Recovers when",
            $"processor use stays below {MoodText.Percent(t.ScorchedRecoverCpuPercentBelow)}{MoodText.For(t.ScorchedRecoverSustain)}"));

        var summary = tick.Throttled
            ? "The PC is working hard and has slowed down to cope."
            : "The processor is working flat out.";
        var why = tick.Throttled
            ? "The processor is busy but running slower than normal, which usually means the PC is hot. This has gone on" + Lasting(lasted) + "."
            : "The processor has been working hard" + Lasting(lasted) + ".";

        return new MoodResult(
            tick.At,
            Mood.Scorched,
            summary + (culprit is null ? string.Empty : $" {culprit.DisplayName} is the busiest app."),
            tick.Vitals,
            culprit,
            new Explanation(Vital.Heat, why, facts, lasted),
            top is not null && CanOfferQuit(top.App)
                ? [new QuitAppFix(top.App, NameOf(top)), new RestartAppFix(top.App, NameOf(top))]
                : []);
    }

    private MoodResult Drowsy(Tick tick, BatteryReading battery)
    {
        var t = _thresholds;
        var top = BusiestApp(tick.Candidates);
        var culprit = top is null
            ? null
            : new Culprit(top.App, NameOf(top), $"Using {ProcessorAndGraphics(top)} while on battery.");
        var lasted = _drowsy.ActiveFor(tick.Now);
        var chargeText = battery.ChargePercent is { } c ? MoodText.Percent(c) : null;

        var facts = new List<ExplanationFact>
        {
            new(
                "Battery charge",
                chargeText ?? "Not available",
                $"below {MoodText.Percent(t.DrowsyBatteryPercentBelow)} while not plugged in"),
            new("Energy saver", battery.EnergySaverOn ? "On" : "Off"),
        };
        if (top is not null)
        {
            facts.Add(new("Busiest app on battery", $"{NameOf(top)}, {CpuAndGpu(top)}"));
        }

        facts.Add(new(
            "Recovers when",
            $"it's plugged in, or the charge is above {MoodText.Percent(t.DrowsyRecoverBatteryPercentAbove)}"));

        var fixes = new List<FixOffer>(2);
        if (!battery.EnergySaverOn)
        {
            fixes.Add(new OpenEnergySaverFix());
        }

        if (top is not null && CanOfferQuit(top.App))
        {
            fixes.Add(new QuitAppFix(top.App, NameOf(top)));
        }

        return new MoodResult(
            tick.At,
            Mood.Drowsy,
            chargeText is null ? "Battery is low and not charging." : $"Battery is at {chargeText} and not charging.",
            tick.Vitals,
            culprit,
            new Explanation(
                Vital.Battery,
                "The battery has been low and not charging" + Lasting(lasted) + ".",
                facts,
                lasted),
            fixes);
    }

    /// <summary>No app is to blame for a full drive. Clean-up offers come later from the report.</summary>
    private MoodResult RootBound(Tick tick, DiskReading disk)
    {
        var t = _thresholds;
        var lasted = _rootBound.ActiveFor(tick.Now);
        var drive = DriveName(disk);
        ExplanationFact[] facts =
        [
            new(
                $"Free space on {drive}",
                $"{MoodText.Bytes(disk.FreeBytes)} of {MoodText.Bytes(disk.TotalBytes)} ({MoodText.Percent(disk.FreePercent)})",
                $"below {MoodText.Percent(t.RootBoundFreePercentBelow)} or below {MoodText.Bytes(t.RootBoundFreeBytesBelow)}"),
            new(
                "Recovers when",
                $"free space is above {MoodText.Percent(t.RootBoundRecoverFreePercentAbove)} and above {MoodText.Bytes(t.RootBoundRecoverFreeBytesAbove)}"),
        ];

        return new MoodResult(
            tick.At,
            Mood.RootBound,
            $"Drive {drive} is nearly full: {MoodText.Bytes(disk.FreeBytes)} left.",
            tick.Vitals,
            null,
            new Explanation(Vital.Space, $"Drive {drive} has been nearly full" + Lasting(lasted) + ".", facts, lasted),
            []);
    }

    // ---- State machine ----

    /// <summary>
    /// A pause longer than <see cref="MoodEngineOptions.MaxSampleGap"/> (sleep, hibernate) or a
    /// clock that went backwards breaks every "has held for N minutes" claim, so start them over.
    /// </summary>
    private void RestartTimersAfterAGap(DateTimeOffset now)
    {
        if (_lastUpdate is not { } last || (now >= last && now - last <= _options.MaxSampleGap))
        {
            return;
        }

        _wiltedEnter.Reset();
        _scorchedCpuEnter.Reset();
        _scorchedThrottleEnter.Reset();
        _drowsyEnter.Reset();
        _rootBoundEnter.Reset();
        _wilted.RestartClock(now);
        _scorched.RestartClock(now);
        _drowsy.RestartClock(now);
        _rootBound.RestartClock(now);
    }

    private static void Step(
        MoodState state,
        SustainTimer enter,
        bool trigger,
        bool recover,
        TimeSpan enterSustain,
        TimeSpan recoverSustain,
        DateTimeOffset now)
    {
        if (state.Active)
        {
            // The trigger wins over the recover rule if thresholds are ever set so both hold.
            state.StepRecovery(recover && !trigger, now, recoverSustain);
        }
        else if (enter.Step(trigger, now, enterSustain))
        {
            state.Enter(enter.Since ?? now);
            enter.Reset();
        }
    }

    /// <summary>Scorched has two ways in, each with its own timer, and one way out.</summary>
    private void StepScorched(bool cpuHigh, bool throttled, bool recover, DateTimeOffset now)
    {
        if (_scorched.Active)
        {
            _scorched.StepRecovery(recover && !cpuHigh && !throttled, now, _thresholds.ScorchedRecoverSustain);
            return;
        }

        var byCpu = _scorchedCpuEnter.Step(cpuHigh, now, _thresholds.ScorchedCpuSustain);
        var byThrottle = _scorchedThrottleEnter.Step(throttled, now, _thresholds.ScorchedThrottleSustain);
        if (!byCpu && !byThrottle)
        {
            return;
        }

        // The trouble started when the first of the two began.
        var since = now;
        if (_scorchedCpuEnter.Since is { } a && a < since)
        {
            since = a;
        }

        if (_scorchedThrottleEnter.Since is { } b && b < since)
        {
            since = b;
        }

        _scorched.Enter(since);
        _scorchedCpuEnter.Reset();
        _scorchedThrottleEnter.Reset();
    }

    private Mood WorstActiveMood()
    {
        var best = Mood.Thriving;
        var bestRank = int.MaxValue;
        for (var i = 0; i < ProblemMoods.Length; i++)
        {
            var mood = ProblemMoods[i];
            if (!StateOf(mood).Active)
            {
                continue;
            }

            // Listed moods rank by their place in Priority; unlisted ones come after, in the default order.
            var listed = IndexInPriority(mood);
            var rank = listed >= 0 ? listed : (int.MaxValue / 2) + i;
            if (rank < bestRank)
            {
                best = mood;
                bestRank = rank;
            }
        }

        return best;
    }

    private int IndexInPriority(Mood mood)
    {
        var priority = _thresholds.Priority;
        if (priority is null)
        {
            return -1;
        }

        for (var i = 0; i < priority.Count; i++)
        {
            if (priority[i] == mood)
            {
                return i;
            }
        }

        return -1;
    }

    private MoodState StateOf(Mood mood) => mood switch
    {
        Mood.Wilted => _wilted,
        Mood.Scorched => _scorched,
        Mood.Drowsy => _drowsy,
        Mood.RootBound => _rootBound,
        _ => throw new ArgumentOutOfRangeException(nameof(mood), mood, "Not a problem mood."),
    };

    // ---- Culprits and fixes ----

    private AppUsage? BusiestApp(IReadOnlyList<AppUsage> candidates) =>
        candidates
            .Where(a => CpuPlusGpu(a) >= _options.CulpritMinCpuGpuPercent)
            .MaxBy(CpuPlusGpu);

    private static double CpuPlusGpu(AppUsage app) => Math.Max(0, app.CpuPercent) + Math.Max(0, app.GpuPercent ?? 0);

    /// <summary>
    /// Hard rule 2: never offer to quit protected processes. The engine only sees an executable
    /// path, so this is the name-based part (system processes, terminals, Sprout itself, the
    /// user's never-quit list). Session and elevation checks belong to
    /// <see cref="IProtectedProcessPolicy"/>, which the actions layer runs again before acting.
    /// </summary>
    private bool CanOfferQuit(AppId app)
    {
        var fileName = app.FileName;
        var name = WithoutExe(fileName);
        if (ProtectedProcessDefaults.System.Contains(name)
            || ProtectedProcessDefaults.Terminals.Contains(name)
            || ProtectedProcessDefaults.Self.Contains(name))
        {
            return false;
        }

        foreach (var raw in _options.NeverQuit ?? [])
        {
            var entry = raw?.Trim();
            if (string.IsNullOrEmpty(entry))
            {
                continue;
            }

            var isPath = entry.Contains('\\') || entry.Contains('/');
            var matches = isPath
                ? string.Equals(entry, app.ExecutablePath, StringComparison.OrdinalIgnoreCase)
                : string.Equals(WithoutExe(entry), name, StringComparison.OrdinalIgnoreCase);
            if (matches)
            {
                return false;
            }
        }

        return true;
    }

    private static string WithoutExe(string fileName) =>
        fileName.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? fileName[..^4] : fileName;

    private static string NameOf(AppUsage app) =>
        string.IsNullOrWhiteSpace(app.DisplayName) ? app.App.FileName : app.DisplayName;

    // ---- Wording ----

    private static VitalLevel Level(MoodState state, params SustainTimer[] enterTimers)
    {
        if (state.Active)
        {
            return VitalLevel.Bad;
        }

        return enterTimers.Any(timer => timer.Running) ? VitalLevel.Watch : VitalLevel.Normal;
    }

    private static string MemoryReason(MemoryReading memory, bool known) => known
        ? $"{MoodText.Bytes(memory.AvailablePhysicalBytes)} free of {MoodText.Bytes(memory.TotalPhysicalBytes)}"
        : "Not available";

    private static string HeatReason(double cpu, double? performance, bool throttled, bool busyAppsLeftOut)
    {
        var reason = $"CPU at {MoodText.Percent(cpu)}";
        if (throttled && performance is { } speed)
        {
            reason += $", slowed to {MoodText.Percent(speed)} speed";
        }

        if (busyAppsLeftOut)
        {
            reason += ", not counting apps marked as busy";
        }

        return reason;
    }

    private static string BatteryReason(BatteryReading battery)
    {
        if (!battery.HasBattery)
        {
            return "No battery";
        }

        if (battery.ChargePercent is not { } charge)
        {
            return "Charge level not available";
        }

        var state = battery.IsCharging ? "charging" : battery.OnAcPower ? "plugged in" : "on battery";
        return $"{MoodText.Percent(charge)}, {state}";
    }

    private static string SpaceReason(DiskReading disk, bool known) => known
        ? $"{MoodText.Bytes(disk.FreeBytes)} free of {MoodText.Bytes(disk.TotalBytes)}"
        : "Not available";

    private static string ThrivingSummary(IReadOnlyList<VitalStatus> vitals)
    {
        var watching = vitals
            .Where(v => v.Level == VitalLevel.Watch)
            .Select(v => v.Vital switch
            {
                Vital.Memory => "memory",
                Vital.Heat => "the heat",
                Vital.Battery => "the battery",
                _ => "disk space",
            })
            .ToList();

        return watching.Count == 0
            ? "All good."
            : $"All good for now. Keeping an eye on {string.Join(" and ", watching)}.";
    }

    private static string DriveName(DiskReading disk)
    {
        var root = (disk.DriveRoot ?? string.Empty).TrimEnd('\\', '/');
        return root.Length == 0 ? "the system drive" : root;
    }

    /// <summary>"78% of the processor and 90% of the graphics card".</summary>
    private static string ProcessorAndGraphics(AppUsage app)
    {
        var text = $"{MoodText.Percent(Math.Max(0, app.CpuPercent))} of the processor";
        return app.GpuPercent is { } gpu && gpu > 0
            ? $"{text} and {MoodText.Percent(gpu)} of the graphics card"
            : text;
    }

    /// <summary>"78% CPU, 90% GPU".</summary>
    private static string CpuAndGpu(AppUsage app)
    {
        var text = $"{MoodText.Percent(Math.Max(0, app.CpuPercent))} CPU";
        return app.GpuPercent is { } gpu && gpu > 0 ? $"{text}, {MoodText.Percent(gpu)} GPU" : text;
    }

    /// <summary>" for 5 minutes", or nothing when it has only just started.</summary>
    private static string Lasting(TimeSpan lasted) =>
        lasted >= TimeSpan.FromSeconds(1) ? " for " + MoodText.Elapsed(lasted) : string.Empty;

    // ---- Small pieces of state ----

    /// <summary>What every mood's result needs from the current update.</summary>
    /// <param name="Candidates">Apps that may be blamed: everything not marked as allowed to be busy.</param>
    /// <param name="Cpu">Total CPU without the apps marked as allowed to be busy.</param>
    private readonly record struct Tick(
        DateTimeOffset At,
        DateTimeOffset Now,
        IReadOnlyList<VitalStatus> Vitals,
        IReadOnlyList<AppUsage> Candidates,
        double Cpu,
        bool Throttled,
        bool BusyAppsLeftOut);

    /// <summary>Tracks how long a condition has held without a break.</summary>
    private sealed class SustainTimer
    {
        public DateTimeOffset? Since { get; private set; }

        public bool Running => Since is not null;

        /// <summary>True once <paramref name="holds"/> has been true for <paramref name="sustain"/> in a row.</summary>
        public bool Step(bool holds, DateTimeOffset now, TimeSpan sustain)
        {
            if (!holds)
            {
                Since = null;
                return false;
            }

            Since ??= now;
            return now - Since.Value >= sustain;
        }

        public void Reset() => Since = null;
    }

    /// <summary>Whether one problem mood is on, since when, and how its recovery is going.</summary>
    private sealed class MoodState
    {
        private readonly SustainTimer _recovery = new();
        private DateTimeOffset _since;

        public bool Active { get; private set; }

        public void Enter(DateTimeOffset since)
        {
            Active = true;
            _since = since;
            _recovery.Reset();
        }

        public void StepRecovery(bool recovered, DateTimeOffset now, TimeSpan sustain)
        {
            if (_recovery.Step(recovered, now, sustain))
            {
                Active = false;
                _recovery.Reset();
            }
        }

        public TimeSpan ActiveFor(DateTimeOffset now) => Active && now > _since ? now - _since : TimeSpan.Zero;

        /// <summary>After a gap in time: keep the mood, but count its duration and recovery from now.</summary>
        public void RestartClock(DateTimeOffset now)
        {
            _recovery.Reset();
            if (Active)
            {
                _since = now;
            }
        }
    }
}
