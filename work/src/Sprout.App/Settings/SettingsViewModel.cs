using System.Globalization;
using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Sprout.App.Tray;
using Sprout.Core;
using Sprout.Core.Apps;
using Sprout.Core.Moods;
using Sprout.Core.Nudges;
using Sprout.Core.Settings;

namespace Sprout.App.Settings;

/// <summary>What the settings window needs from outside itself. Tests stand in for all of it.</summary>
internal sealed record SettingsEnvironment
{
    /// <summary>Sprout is running in simulate mode: the moods are made up, the settings are not.</summary>
    public bool IsSimulated { get; init; }

    /// <summary>
    /// A build made while developing. Like simulate mode, it saves "start with Windows" without
    /// telling Windows, so a build from the source folder never becomes the startup program.
    /// </summary>
    public bool IsDevBuild { get; init; }

    /// <summary>Show the developer card (simulate mode). Dev builds, or whenever simulate mode is already on.</summary>
    public bool ShowDeveloper { get; init; }

    public string SettingsPath { get; init; } = SproutPaths.SettingsFile;

    /// <summary>Lets the user pick a program; returns its full path, or null when they cancelled.</summary>
    public Func<string?> PickProgram { get; init; } = () => null;

    /// <summary>Lets the user pick a folder; returns its full path, or null when they cancelled.</summary>
    public Func<string?> PickFolder { get; init; } = () => null;

    public Func<string, bool> FolderExists { get; init; } = Directory.Exists;

    public Func<DateTimeOffset> Now { get; init; } = () => DateTimeOffset.Now;

    public CultureInfo Culture { get; init; } = CultureInfo.CurrentCulture;
}

/// <summary>One of a few choices shown side by side.</summary>
internal sealed class ChoiceOption(string label, string group, Func<bool> isSelected, Action select) : ObservableObject
{
    public string Label { get; } = label;

    /// <summary>Choices with the same group exclude each other.</summary>
    public string Group { get; } = group;

    public bool IsSelected
    {
        get => isSelected();
        set
        {
            // Un-ticking is the other choice being ticked; only that one acts.
            if (value && !isSelected())
            {
                select();
            }
        }
    }

    public void Refresh() => OnPropertyChanged(nameof(IsSelected));
}

/// <summary>One line of an editable list: what it is, a detail, and a way to take it out.</summary>
/// <param name="RemoveName">What a screen reader calls the remove button, e.g. "Remove code.exe".</param>
internal sealed record SettingsRow(string Title, string? Detail, string RemoveName, IRelayCommand RemoveCommand);

/// <summary>
/// The settings window's state and controls. Every change is saved the moment it is made:
/// there is no OK or Cancel. It holds no window and touches neither the disk nor the
/// registry itself (the <c>save</c> function and the notes it is handed do that), so tests
/// can drive it directly.
/// </summary>
internal sealed class SettingsViewModel : ObservableObject
{
    private static readonly TimeSpan[] GapChoices =
        [TimeSpan.FromMinutes(15), TimeSpan.FromMinutes(30), TimeSpan.FromHours(1), TimeSpan.FromHours(2)];

    private readonly Func<Func<SproutSettings, SproutSettings>, SproutSettings?> _save;
    private readonly SettingsEnvironment _environment;
    private SproutSettings _settings;
    private TimeOnly _lastRecapTime = RecapTimes.Suggested;

    /// <param name="save">
    /// Applies a change to the saved settings and returns what is now saved, or null when
    /// saving failed. The change is a function, not a finished value, so it is applied to the
    /// file as it is at that moment and never undoes an edit made elsewhere.
    /// </param>
    public SettingsViewModel(
        SproutSettings settings,
        Func<Func<SproutSettings, SproutSettings>, SproutSettings?> save,
        SettingsEnvironment? environment = null)
    {
        _settings = settings;
        _save = save;
        _environment = environment ?? new SettingsEnvironment();

        AppearanceOptions =
        [
            AppearanceChoice("Match Windows", Appearance.System),
            AppearanceChoice("Light", Appearance.Light),
            AppearanceChoice("Dark", Appearance.Dark),
        ];
        MovementOptions =
        [
            MovementChoice("Off", PlantMovement.Off),
            MovementChoice("Gentle", PlantMovement.Gentle),
            MovementChoice("Lively", PlantMovement.Lively),
        ];
        ReminderOptions =
        [
            ReminderChoice("Less often each time", ReminderPace.LessOften),
            ReminderChoice("At the same pace", ReminderPace.Steady),
            ReminderChoice("Only once", ReminderPace.Once),
        ];

        ChangeHotkeyCommand = new RelayCommand(BeginHotkeyCapture);
        ClearHotkeyCommand = new RelayCommand(ClearHotkey);
        AddNeverQuitCommand = new RelayCommand(() => AddNeverQuit(NewNeverQuit));
        BrowseNeverQuitCommand = new RelayCommand(BrowseNeverQuit);
        AddBusyCommand = new RelayCommand(() => AddBusy(NewBusy));
        BrowseBusyCommand = new RelayCommand(BrowseBusy);
        AddFolderCommand = new RelayCommand(() => AddFolder(NewFolder));
        BrowseFolderCommand = new RelayCommand(BrowseFolder);
        ToggleAdvancedCommand = new RelayCommand(() =>
        {
            IsAdvancedOpen = !IsAdvancedOpen;
            Refresh();
        });
        ResetLimitsCommand = new RelayCommand(ResetLimits);
        WelcomeCommand = new RelayCommand(() => WelcomeRequested?.Invoke());
        OpenDataFolderCommand = new RelayCommand(() => OpenDataFolderRequested?.Invoke());
        StartupAppsCommand = new RelayCommand(() => StartupAppsRequested?.Invoke());

        Rebuild();
    }

    /// <summary>"Show the welcome again" was pressed.</summary>
    public event Action? WelcomeRequested;

    /// <summary>"Open the folder" (where Sprout keeps its data) was pressed.</summary>
    public event Action? OpenDataFolderRequested;

    /// <summary>The user wants to see Windows' own Startup apps list.</summary>
    public event Action? StartupAppsRequested;

    /// <summary>The settings as last saved.</summary>
    public SproutSettings Settings => _settings;

    public bool IsSimulated => _environment.IsSimulated;

    public string SimulatedNote =>
        "Simulate mode: the moods are made up, but these settings are real and are saved as you change them.";

    /// <summary>Set when a save failed; the window shows it until the next save works.</summary>
    public string? Notice { get; private set; }

    public bool HasNotice => !string.IsNullOrEmpty(Notice);

    // ---- your plant -------------------------------------------------------------------------

    public string PlantName
    {
        get => _settings.PlantName;
        set
        {
            var name = PlantNames.Clean(value);
            if (name is null)
            {
                NameNote = "A plant needs a name, so it kept the one it had.";
                Refresh();
                return;
            }

            NameNote = (value?.Trim().Length ?? 0) > name.Length && name.Length >= PlantNames.MaxLength
                ? $"Names can be up to {PlantNames.MaxLength} characters, so that one was shortened."
                : null;
            if (name == _settings.PlantName)
            {
                Refresh();
                return;
            }

            Edit(settings => settings with { PlantName = name });
        }
    }

    public string? NameNote { get; private set; }

    // ---- startup and shortcut ---------------------------------------------------------------

    public bool StartWithWindows
    {
        get => _settings.StartWithWindows;
        set
        {
            if (value != _settings.StartWithWindows)
            {
                Edit(settings => settings with { StartWithWindows = value });
            }
        }
    }

    /// <summary>Shown under "Start with Windows" when Windows and the setting don't simply agree.</summary>
    public string? StartupNote { get; private set; }

    /// <summary>Offer a way to Windows' own Startup apps list (when Sprout is switched off there).</summary>
    public bool CanOpenStartupApps { get; private set; }

    /// <summary>The shortcut as text ("Ctrl+Alt+H"), "None", or a prompt while a new one is being pressed.</summary>
    public string HotkeyText => IsCapturingHotkey
        ? "Press the new shortcut…"
        : HotkeyGesture.TryParse(_settings.Hotkey, out var gesture) ? gesture.ToString() : "None";

    /// <summary>
    /// For screen readers: the button is named by its label, so the shortcut it currently
    /// shows is said here, along with what pressing it does.
    /// </summary>
    public string HotkeyHelp => IsCapturingHotkey
        ? "Waiting for the new shortcut. Esc cancels."
        : $"Now {HotkeyText}. Press to change it.";

    public bool IsCapturingHotkey { get; private set; }

    public bool HasHotkey => HotkeyGesture.TryParse(_settings.Hotkey, out _);

    /// <summary>Why the shortcut isn't working ("used by another app"), or how to press a new one.</summary>
    public string? HotkeyNote { get; private set; }

    public IRelayCommand ChangeHotkeyCommand { get; }

    public IRelayCommand ClearHotkeyCommand { get; }

    // ---- appearance -------------------------------------------------------------------------

    public IReadOnlyList<ChoiceOption> AppearanceOptions { get; }

    /// <summary>How much the plant moves in the flyout: not at all, a little, or more.</summary>
    public IReadOnlyList<ChoiceOption> MovementOptions { get; }

    // ---- nudges -----------------------------------------------------------------------------

    public bool NudgesEnabled
    {
        get => _settings.Nudges.Enabled;
        set => EditNudges(nudges => nudges with { Enabled = value });
    }

    public bool QuietHold
    {
        get => _settings.Nudges.QuietDuringCallsAndFullScreen;
        set => EditNudges(nudges => nudges with { QuietDuringCallsAndFullScreen = value });
    }

    public IReadOnlyList<ChoiceOption> GapOptions { get; private set; } = [];

    public IReadOnlyList<ChoiceOption> ReminderOptions { get; }

    /// <summary>The chosen reminder pace spelled out with the chosen gap, e.g. "after 30 minutes, then 2 hours…".</summary>
    public string ReminderDetail => SettingsText.Reminders(_settings.Nudges);

    public bool RecapEnabled
    {
        get => _settings.Nudges.NightlyRecapAt is not null;
        set
        {
            RecapNote = null;
            EditNudges(nudges => nudges with { NightlyRecapAt = value ? nudges.NightlyRecapAt ?? _lastRecapTime : null });
        }
    }

    public string RecapTimeText
    {
        get => RecapTimes.Format(_settings.Nudges.NightlyRecapAt ?? _lastRecapTime, _environment.Culture);
        set
        {
            if (!RecapTimes.TryParse(value, _environment.Culture, out var time))
            {
                RecapNote = $"That isn't a time of day, so the recap stayed where it was. Try {RecapTimes.Format(RecapTimes.Suggested, _environment.Culture)}.";
                Refresh();
                return;
            }

            RecapNote = null;
            _lastRecapTime = time;
            EditNudges(nudges => nudges with { NightlyRecapAt = time });
        }
    }

    public string? RecapNote { get; private set; }

    // ---- apps Sprout leaves alone -----------------------------------------------------------

    public IReadOnlyList<SettingsRow> NeverQuitRows { get; private set; } = [];

    public bool HasNoNeverQuit => NeverQuitRows.Count == 0;

    /// <summary>The text box next to "Add".</summary>
    public string NewNeverQuit { get; set; } = string.Empty;

    public string? NeverQuitNote { get; private set; }

    public IRelayCommand AddNeverQuitCommand { get; }

    public IRelayCommand BrowseNeverQuitCommand { get; }

    public IReadOnlyList<SettingsRow> BusyRows { get; private set; } = [];

    public bool HasNoBusy => BusyRows.Count == 0;

    public string NewBusy { get; set; } = string.Empty;

    public string? BusyNote { get; private set; }

    public IRelayCommand AddBusyCommand { get; }

    public IRelayCommand BrowseBusyCommand { get; }

    // ---- developer leftovers ----------------------------------------------------------------

    public IReadOnlyList<SettingsRow> FolderRows { get; private set; } = [];

    public bool HasNoFolders => FolderRows.Count == 0;

    public string NewFolder { get; set; } = string.Empty;

    public string? FolderNote { get; private set; }

    public IRelayCommand AddFolderCommand { get; }

    public IRelayCommand BrowseFolderCommand { get; }

    // ---- advanced: limits -------------------------------------------------------------------

    public bool IsAdvancedOpen { get; private set; }

    public string AdvancedButtonText => IsAdvancedOpen ? "Hide the limits" : "Show the limits";

    public IRelayCommand ToggleAdvancedCommand { get; }

    public string MemoryFreePercent
    {
        get => Number(Limits.MemoryFreePercent);
        set => SetLimit(value, (limits, number) => limits with { MemoryFreePercent = number }, SimpleLimits.MemoryFreePercentRange);
    }

    public string MemoryMinutes
    {
        get => Number(Limits.MemoryMinutes);
        set => SetLimit(value, (limits, number) => limits with { MemoryMinutes = number }, SimpleLimits.MemoryMinutesRange);
    }

    public string CpuPercent
    {
        get => Number(Limits.CpuPercent);
        set => SetLimit(value, (limits, number) => limits with { CpuPercent = number }, SimpleLimits.CpuPercentRange);
    }

    public string CpuMinutes
    {
        get => Number(Limits.CpuMinutes);
        set => SetLimit(value, (limits, number) => limits with { CpuMinutes = number }, SimpleLimits.CpuMinutesRange);
    }

    public string BatteryPercent
    {
        get => Number(Limits.BatteryPercent);
        set => SetLimit(value, (limits, number) => limits with { BatteryPercent = number }, SimpleLimits.BatteryPercentRange);
    }

    public string DiskFreePercent
    {
        get => Number(Limits.DiskFreePercent);
        set => SetLimit(value, (limits, number) => limits with { DiskFreePercent = number }, SimpleLimits.DiskFreePercentRange);
    }

    public string DiskFreeGigabytes
    {
        get => Number(Limits.DiskFreeGigabytes);
        set => SetLimit(value, (limits, number) => limits with { DiskFreeGigabytes = number }, SimpleLimits.DiskFreeGigabytesRange);
    }

    public string? LimitsNote { get; private set; }

    /// <summary>The limits are Sprout's own: nothing to reset.</summary>
    public bool LimitsAreStandard => Limits == SimpleLimits.Defaults;

    public IRelayCommand ResetLimitsCommand { get; }

    // ---- developer and footer ---------------------------------------------------------------

    public bool ShowDeveloper => _environment.ShowDeveloper;

    public bool SimulateMode
    {
        get => _settings.SimulateMode;
        set
        {
            if (value != _settings.SimulateMode)
            {
                Edit(settings => settings with { SimulateMode = value });
            }
        }
    }

    public string SimulateModeNote => _settings.SimulateMode == _environment.IsSimulated
        ? "Made-up readings instead of this PC's, for looking at every mood. Takes effect the next time Sprout starts."
        : "Saved. Quit Sprout and start it again for this to take effect.";

    public string SettingsPath => _environment.SettingsPath;

    public IRelayCommand WelcomeCommand { get; }

    public IRelayCommand OpenDataFolderCommand { get; }

    public IRelayCommand StartupAppsCommand { get; }

    private SimpleLimits Limits => SimpleLimits.From(_settings.Thresholds);

    /// <summary>Shows settings that were changed somewhere else: by hand in the file, or by the report.</summary>
    public void Load(SproutSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        _settings = settings;
        Notice = null;
        Rebuild();
        Refresh();
    }

    /// <summary>What Windows says about starting Sprout at sign-in, after a change or when the window opens.</summary>
    /// <param name="failed">Windows refused the change that was just asked for.</param>
    public void ShowStartupState(StartupState state, bool failed = false)
    {
        CanOpenStartupApps = false;
        if (_environment.IsSimulated)
        {
            StartupNote = _settings.StartWithWindows
                ? "Simulate mode: the choice is saved, but Windows isn't told, so a test run never ends up in your startup."
                : null;
        }
        else if (_environment.IsDevBuild)
        {
            StartupNote = _settings.StartWithWindows
                ? "Development build: the choice is saved, but Windows isn't told. The installed Sprout follows it the next time it starts."
                : null;
        }
        else if (failed)
        {
            StartupNote = "Windows didn't let Sprout change its startup list, so nothing changed there.";
        }
        else if (state == StartupState.SwitchedOffInWindows && _settings.StartWithWindows)
        {
            StartupNote = "Windows has Sprout switched off in its own Startup apps list, and that switch wins.";
            CanOpenStartupApps = true;
        }
        else
        {
            StartupNote = null;
        }

        Refresh();
    }

    /// <summary>Whether the shortcut could be registered: null when it works, otherwise why not.</summary>
    public void ShowHotkeyProblem(string? problem)
    {
        if (!IsCapturingHotkey)
        {
            HotkeyNote = problem;
            Refresh();
        }
    }

    /// <summary>
    /// The keys pressed while a new shortcut is being captured, as text ("Ctrl+Alt+J").
    /// Returns true when it was taken; a combination that can't be a shortcut keeps the
    /// capture going and says why.
    /// </summary>
    public bool CaptureHotkey(string pressed)
    {
        if (!IsCapturingHotkey)
        {
            return false;
        }

        if (!HotkeyGesture.TryParse(pressed, out var gesture))
        {
            HotkeyNote = "A shortcut needs Ctrl, Alt or the Windows key, plus one more key. Esc cancels.";
            Refresh();
            return false;
        }

        IsCapturingHotkey = false;
        HotkeyNote = null;
        var text = gesture.ToString();
        if (text == _settings.Hotkey)
        {
            Refresh();
            return true;
        }

        return Edit(settings => settings with { Hotkey = text });
    }

    public void CancelHotkeyCapture()
    {
        if (IsCapturingHotkey)
        {
            IsCapturingHotkey = false;
            HotkeyNote = null;
            Refresh();
        }
    }

    private void BeginHotkeyCapture()
    {
        IsCapturingHotkey = true;
        HotkeyNote = "Hold Ctrl, Alt or the Windows key and press one more key. Esc cancels.";
        Refresh();
    }

    private void ClearHotkey()
    {
        IsCapturingHotkey = false;
        HotkeyNote = null;
        if (_settings.Hotkey.Length == 0)
        {
            Refresh();
            return;
        }

        Edit(settings => settings with { Hotkey = string.Empty });
    }

    private void EditNudges(Func<NudgeSettings, NudgeSettings> change)
    {
        if (change(_settings.Nudges) == _settings.Nudges)
        {
            Refresh();
            return;
        }

        Edit(settings => settings with { Nudges = change(settings.Nudges) });
    }

    private void AddNeverQuit(string? text)
    {
        if (!NeverQuitEntries.TryClean(text, out var entry))
        {
            NeverQuitNote = string.IsNullOrWhiteSpace(text)
                ? "Type a program's name, like code.exe, or choose one with Browse."
                : "That doesn't look like a program. Type a name like code.exe, or a full path.";
            Refresh();
            return;
        }

        if (ReferenceEquals(NeverQuitEntries.Add(_settings.NeverQuit, entry), _settings.NeverQuit))
        {
            NeverQuitNote = $"{entry} is already on the list.";
            NewNeverQuit = string.Empty;
            Refresh();
            return;
        }

        NeverQuitNote = null;
        NewNeverQuit = string.Empty;
        Edit(settings => settings with { NeverQuit = NeverQuitEntries.Add(settings.NeverQuit, entry) });
    }

    private void BrowseNeverQuit()
    {
        if (_environment.PickProgram() is { Length: > 0 } path)
        {
            // By name, not by path: the name still fits after the program updates itself into a new folder.
            AddNeverQuit(NeverQuitEntries.FileNameOf(path));
        }
    }

    private void AddBusy(string? text)
    {
        // The engine tells apps apart by their full path, so a bare name is not enough here.
        if (!NeverQuitEntries.TryClean(text, out var path) || !path.Contains('\\'))
        {
            BusyNote = string.IsNullOrWhiteSpace(text)
                ? "Choose a program with Browse, or type its full path."
                : "This list needs the program's full path, like C:\\Tools\\render.exe. Browse fills it in for you.";
            Refresh();
            return;
        }

        var app = new AppId(path);
        var now = _environment.Now();
        if (_settings.BusyAllowances.Any(allowance => allowance.App == app && allowance.Scope == BusyScope.Always))
        {
            BusyNote = $"{NeverQuitEntries.FileNameOf(path)} is already on the list.";
            NewBusy = string.Empty;
            Refresh();
            return;
        }

        BusyNote = null;
        NewBusy = string.Empty;
        Edit(settings => settings with
        {
            BusyAllowances = BusyAllowanceEdits.AllowAlways(BusyAllowanceEdits.StillActive(settings.BusyAllowances, now), app, now),
        });
    }

    private void BrowseBusy()
    {
        if (_environment.PickProgram() is { Length: > 0 } path)
        {
            AddBusy(path);
        }
    }

    private void AddFolder(string? text)
    {
        var folder = text?.Trim().Trim('"').Trim() ?? string.Empty;
        if (folder.Length == 0)
        {
            FolderNote = "Choose a folder with Browse, or type its full path.";
            Refresh();
            return;
        }

        if (!Path.IsPathFullyQualified(folder) || !_environment.FolderExists(folder))
        {
            FolderNote = "Sprout can't find that folder. Type its full path, like C:\\Code, or use Browse.";
            Refresh();
            return;
        }

        folder = Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder));
        if (_settings.CleanupScanFolders.Contains(folder, StringComparer.OrdinalIgnoreCase))
        {
            FolderNote = "That folder is already on the list.";
            NewFolder = string.Empty;
            Refresh();
            return;
        }

        FolderNote = null;
        NewFolder = string.Empty;
        Edit(settings => settings with
        {
            CleanupScanFolders = settings.CleanupScanFolders.Contains(folder, StringComparer.OrdinalIgnoreCase)
                ? settings.CleanupScanFolders
                : [.. settings.CleanupScanFolders, folder],
        });
    }

    private void BrowseFolder()
    {
        if (_environment.PickFolder() is { Length: > 0 } folder)
        {
            AddFolder(folder);
        }
    }

    private void SetLimit(string? text, Func<SimpleLimits, double, SimpleLimits> with, (double Min, double Max) range)
    {
        var typed = text?.Trim().TrimEnd('%').Trim() ?? string.Empty;
        if (!double.TryParse(typed, NumberStyles.Float, _environment.Culture, out var number)
            && !double.TryParse(typed, NumberStyles.Float, CultureInfo.InvariantCulture, out number))
        {
            LimitsNote = "That isn't a number, so the limit stayed as it was.";
            Refresh();
            return;
        }

        LimitsNote = number < range.Min || number > range.Max
            ? $"That limit can be between {Number(range.Min)} and {Number(range.Max)}, so it was set to the nearest."
            : null;

        var wanted = with(Limits, number).Clamped();
        if (wanted == Limits)
        {
            Refresh();
            return;
        }

        // Only the one limit is carried over: the rest is read from the file as it is at that moment.
        Edit(settings => settings with { Thresholds = with(SimpleLimits.From(settings.Thresholds), number).ApplyTo(settings.Thresholds) });
    }

    private void ResetLimits()
    {
        LimitsNote = null;
        if (LimitsAreStandard)
        {
            Refresh();
            return;
        }

        Edit(settings => settings with { Thresholds = SimpleLimits.Defaults.ApplyTo(settings.Thresholds) });
    }

    private bool Edit(Func<SproutSettings, SproutSettings> change)
    {
        if (_save(change) is not { } saved)
        {
            Notice = "Sprout couldn't save that. settings.json may be open in another program, or was changed by hand and no longer reads.";
            Refresh();
            return false;
        }

        Notice = null;
        _settings = saved;
        Rebuild();
        Refresh();
        return true;
    }

    /// <summary>The lists and the choices that depend on what is saved.</summary>
    private void Rebuild()
    {
        if (_settings.Nudges.NightlyRecapAt is { } recap)
        {
            _lastRecapTime = recap;
        }

        var gaps = GapChoices.Contains(_settings.Nudges.MinimumGapPerProblem)
            ? GapChoices
            : [.. GapChoices.Append(_settings.Nudges.MinimumGapPerProblem).Order()]; // a gap typed into the file by hand
        if (GapOptions.Count != gaps.Length || !GapOptions.Select(option => option.Label).SequenceEqual(gaps.Select(SettingsText.Duration)))
        {
            GapOptions = [.. gaps.Select(gap => new ChoiceOption(
                SettingsText.Duration(gap),
                "Gap",
                () => _settings.Nudges.MinimumGapPerProblem == gap,
                () => EditNudges(nudges => nudges with { MinimumGapPerProblem = gap })))];
        }

        NeverQuitRows = [.. _settings.NeverQuit.Select(entry => new SettingsRow(
            NeverQuitEntries.FileNameOf(entry),
            entry.Contains('\\') ? entry : null,
            $"Remove {NeverQuitEntries.FileNameOf(entry)}",
            new RelayCommand(() =>
            {
                NeverQuitNote = null;
                Edit(settings => settings with { NeverQuit = NeverQuitEntries.Remove(settings.NeverQuit, entry) });
            })))];

        var now = _environment.Now();
        BusyRows = [.. BusyAllowanceEdits.StillActive(_settings.BusyAllowances, now).Select(allowance => new SettingsRow(
            NeverQuitEntries.FileNameOf(allowance.App.ExecutablePath),
            $"{BusyAllowanceEdits.Describe(allowance, _environment.Culture)} · {allowance.App.ExecutablePath}",
            $"Remove {NeverQuitEntries.FileNameOf(allowance.App.ExecutablePath)}",
            new RelayCommand(() =>
            {
                BusyNote = null;
                Edit(settings => settings with { BusyAllowances = BusyAllowanceEdits.Remove(settings.BusyAllowances, allowance.App) });
            })))];

        FolderRows = [.. _settings.CleanupScanFolders.Select(folder => new SettingsRow(
            folder,
            null,
            $"Remove {folder}",
            new RelayCommand(() =>
            {
                FolderNote = null;
                Edit(settings => settings with
                {
                    CleanupScanFolders = [.. settings.CleanupScanFolders.Where(kept => !string.Equals(kept, folder, StringComparison.OrdinalIgnoreCase))],
                });
            })))];
    }

    private ChoiceOption AppearanceChoice(string label, Appearance appearance) => new(
        label,
        "Appearance",
        () => _settings.Appearance == appearance,
        () => Edit(settings => settings with { Appearance = appearance }));

    private ChoiceOption MovementChoice(string label, PlantMovement movement) => new(
        label,
        "Movement",
        () => _settings.PlantMovement == movement,
        () => Edit(settings => settings with { PlantMovement = movement }));

    private ChoiceOption ReminderChoice(string label, ReminderPace pace) => new(
        label,
        "Reminders",
        () => _settings.Nudges.Reminders == pace,
        () => EditNudges(nudges => nudges with { Reminders = pace }));

    private string Number(double value) => value.ToString("0.##", _environment.Culture);

    /// <summary>The settings are replaced as a whole, so every binding is asked to look again.</summary>
    private void Refresh()
    {
        OnPropertyChanged(string.Empty);
        foreach (var option in AppearanceOptions.Concat(MovementOptions).Concat(GapOptions).Concat(ReminderOptions))
        {
            option.Refresh();
        }
    }
}

/// <summary>Wording shared by the settings window and the welcome.</summary>
internal static class SettingsText
{
    /// <summary>"15 minutes", "1 hour", "2 hours", "90 minutes".</summary>
    public static string Duration(TimeSpan time)
    {
        if (time >= TimeSpan.FromHours(1) && time.TotalMinutes % 60 == 0)
        {
            var hours = (int)time.TotalHours;
            return hours == 1 ? "1 hour" : $"{hours} hours";
        }

        var minutes = (int)Math.Round(time.TotalMinutes);
        return minutes == 1 ? "1 minute" : $"{minutes} minutes";
    }

    /// <summary>The reminder pace in full, with the user's own gap worked in.</summary>
    public static string Reminders(NudgeSettings nudges)
    {
        ArgumentNullException.ThrowIfNull(nudges);
        var gap = nudges.MinimumGapPerProblem;
        switch (nudges.Reminders)
        {
            case ReminderPace.Once:
                return "One nudge per problem. Nothing more until it has gone away and come back.";

            case ReminderPace.Steady:
                return $"While a problem lasts, a reminder every {Duration(gap)}.";

            default:
                // The planner's own arithmetic: each wait is four times the one before, up to eight hours.
                var options = new NudgeOptions();
                var longest = options.LongestReminderGap > gap ? options.LongestReminderGap : gap;
                var second = TimeSpan.FromSeconds(Math.Min(gap.TotalSeconds * options.ReminderBackoff, longest.TotalSeconds));
                var third = TimeSpan.FromSeconds(Math.Min(gap.TotalSeconds * options.ReminderBackoff * options.ReminderBackoff, longest.TotalSeconds));
                return second == third
                    ? $"While a problem lasts, a reminder after {Duration(gap)}, then every {Duration(second)}."
                    : $"While a problem lasts, a reminder after {Duration(gap)}, then {Duration(second)}, then every {Duration(third)}.";
        }
    }
}
