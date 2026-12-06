using Sprout.App.Flyout;
using Sprout.App.Health;
using Sprout.App.Tray;
using Sprout.Core.Actions;
using Sprout.Core.Growth;
using Sprout.Core.Moods;
using Sprout.Core.Nudges;
using Sprout.Core.Settings;

namespace Sprout.App.Nudges;

/// <summary>
/// Turns readings into notifications and button presses into requests. The planner in
/// Sprout.Core decides when; this class shows, withdraws and listens.
/// <para>
/// A notification never does anything by itself. "Fix it" only raises
/// <see cref="FixRequested"/>, which the app hands to the confirm dialog: the one place a
/// fix can be agreed to (CLAUDE.md, hard rule 1).
/// </para>
/// Call everything from the UI thread; button presses are brought back to it through
/// <c>post</c>.
/// </summary>
internal sealed class NudgeService : IDisposable
{
    public const string RecapTag = "recap";

    /// <summary>A nudge left in the notification centre goes away by itself after this long.</summary>
    private static readonly TimeSpan NudgeLifetime = TimeSpan.FromHours(8);

    private static readonly TimeSpan RecapLifetime = TimeSpan.FromHours(12);

    private readonly NudgePlanner _planner;
    private NudgeSettings _settings;
    private readonly NudgePause _pause;
    private readonly Func<IToastSender> _createSender;
    private readonly Action<Action> _post;
    private string _plantName;
    private readonly bool _simulated;
    private readonly Func<GrowthStage, Mood, string?> _artFor;
    private readonly DayTally _tally;
    private readonly RecapPlanner _recap;

    private IToastSender? _sender;
    private HealthUpdate? _latest;
    private Nudge? _shown;

    /// <param name="createSender">Called once, when the first notification is due.</param>
    /// <param name="post">Runs an action on the UI thread.</param>
    /// <param name="artFor">The picture file for a stage and mood, or null for none.</param>
    /// <param name="zone">When the day starts and what time the recap is at. Defaults to this PC's time zone.</param>
    public NudgeService(
        NudgePlanner planner,
        NudgeSettings settings,
        NudgePause pause,
        Func<IToastSender> createSender,
        Action<Action> post,
        string plantName,
        bool simulated = false,
        Func<GrowthStage, Mood, string?>? artFor = null,
        TimeZoneInfo? zone = null)
    {
        _planner = planner;
        _settings = settings;
        _pause = pause;
        _createSender = createSender;
        _post = post;
        _plantName = plantName;
        _simulated = simulated;
        _artFor = artFor ?? ((_, _) => null);
        _tally = new DayTally(zone);
        _recap = new RecapPlanner(zone);
    }

    /// <summary>"Fix it" was pressed and that fix is still on offer. The listener must ask before acting.</summary>
    public event Action<FixOffer>? FixRequested;

    /// <summary>"Why?" was pressed: show the numbers behind the mood.</summary>
    public event Action? WhyRequested;

    /// <summary>A notification was clicked: show the flyout.</summary>
    public event Action? OpenRequested;

    /// <summary>A notification was just handed to Windows.</summary>
    public event Action? Sent;

    /// <summary>
    /// What the user chose in Settings: on or off, quiet times, the gap, the pace and the
    /// recap time. A change counts from the next reading; a nudge already sent stays as it is.
    /// </summary>
    public NudgeSettings Settings
    {
        get => _settings;
        set => _settings = value ?? throw new ArgumentNullException(nameof(value));
    }

    /// <summary>The name notifications are sent in.</summary>
    public string PlantName
    {
        get => _plantName;
        set
        {
            if (!string.IsNullOrWhiteSpace(value))
            {
                _plantName = value;
                _planner.PlantName = value;
            }
        }
    }

    /// <summary>The nudge currently on screen or in the notification centre, if any.</summary>
    public Nudge? Shown => _shown;

    /// <summary>Takes one reading: withdraws a nudge whose problem is over, sends one that is due.</summary>
    /// <param name="userIsLooking">The flyout or the confirm dialog is open.</param>
    public void OnHealth(HealthUpdate update, bool userIsLooking)
    {
        ArgumentNullException.ThrowIfNull(update);
        _latest = update;
        var result = update.Result;
        _tally.Add(result);

        if (_shown is { } shown && shown.Mood != result.Mood)
        {
            // The problem went away (or a worse one took over): its nudge has nothing left to offer.
            _sender?.Remove(shown.Tag);
            _shown = null;
        }

        var context = new NudgeContext(_pause.IsPaused, userIsLooking);
        var decision = _planner.Decide(result, update.Snapshot.Quiet, _settings, context);
        if (decision.Nudge is { } nudge)
        {
            Show(nudge, update.Stage);
        }

        if (_recap.IsDue(result.At, _settings.NightlyRecapAt, _tally)
            && _planner.InterruptionHold(result.At, update.Snapshot.Quiet, _settings, context) == NudgeHold.None)
        {
            _recap.MarkSent(result.At);
            ShowRecap(update);
        }
    }

    /// <summary>
    /// The user has seen the current problem some other way: opened the flyout, pressed
    /// "Not now" there, or answered the confirm dialog. No nudge about it for a while.
    /// </summary>
    public void Acknowledge()
    {
        if (_latest is { Result.Mood: not Mood.Thriving } latest)
        {
            _planner.Acknowledge(latest.Result.Mood, latest.Result.At);
        }
    }

    /// <summary>A confirmed fix did its job: one for the recap.</summary>
    public void RecordFix() => _tally.AddFix(_latest?.Result.At ?? DateTimeOffset.Now);

    /// <summary>Simulate mode: show the recap now, whatever the time.</summary>
    public void ShowRecapNow()
    {
        if (_latest is { } latest)
        {
            ShowRecap(latest);
        }
    }

    public void Dispose()
    {
        // Nothing stays behind with buttons nobody is listening to.
        _sender?.Dispose();
        _sender = null;
        _shown = null;
    }

    /// <summary>
    /// The fix to ask about when "Fix it" is pressed: the one the nudge offered, if the
    /// latest reading still offers it. A nudge can sit in the notification centre while things
    /// change; an offer that no longer stands is not passed on.
    /// </summary>
    internal static FixOffer? FixStillOnOffer(Nudge? nudge, MoodResult? latest)
    {
        if (nudge?.Fix is not { } offered || latest is null || latest.Mood != nudge.Mood)
        {
            return null;
        }

        return latest.Fixes.FirstOrDefault(fix => fix.Id == offered.Id);
    }

    /// <summary>The buttons under a nudge. "Fix it" only when there is a fix to ask about.</summary>
    internal static IReadOnlyList<ToastButton> ButtonsFor(Nudge nudge)
    {
        var buttons = new List<ToastButton>(3);
        if (nudge.Fix is not null)
        {
            buttons.Add(new ToastButton(NudgeText.FixButton, ToastAction.Fix));
        }

        buttons.Add(new ToastButton(NudgeText.WhyButton, ToastAction.Why));
        buttons.Add(new ToastButton(NudgeText.NotTodayButton, ToastAction.NotToday));
        return buttons;
    }

    private IToastSender Sender()
    {
        if (_sender is null)
        {
            _sender = _createSender();
            _sender.Activated += (tag, action) => _post(() => OnActivated(tag, action));
        }

        return _sender;
    }

    private void Show(Nudge nudge, GrowthStage stage)
    {
        string[] lines = nudge.FixHint is null ? [nudge.Body] : [nudge.Body, nudge.FixHint];
        Sender().Show(new ToastRequest(
            nudge.Tag,
            nudge.Title,
            lines,
            ButtonsFor(nudge),
            _artFor(stage, nudge.Mood),
            $"{_plantName}, {FlyoutState.Label(nudge.Mood).ToLowerInvariant()}",
            SimulatedNote(),
            NudgeLifetime));
        _shown = nudge;
        Sent?.Invoke();
    }

    private void ShowRecap(HealthUpdate update)
    {
        Sender().Show(new ToastRequest(
            RecapTag,
            RecapPlanner.Title(_plantName),
            [RecapPlanner.Line(_tally)],
            [],
            _artFor(update.Stage, update.Result.Mood),
            $"{_plantName}, {FlyoutState.Label(update.Result.Mood).ToLowerInvariant()}",
            SimulatedNote(),
            RecapLifetime));
        Sent?.Invoke();
    }

    private string? SimulatedNote() => _simulated ? "Simulated: these readings are made up" : null;

    private void OnActivated(string tag, ToastAction action)
    {
        if (_sender is null)
        {
            return; // Sprout is closing.
        }

        if (tag == RecapTag)
        {
            OpenRequested?.Invoke();
            return;
        }

        // Pressing any part of a notification takes it off the screen.
        var nudge = _shown is { } shown && shown.Tag == tag ? shown : null;
        if (nudge is not null)
        {
            _shown = null;
        }

        switch (action)
        {
            case ToastAction.Fix:
                if (FixStillOnOffer(nudge, _latest?.Result) is { } fix && FixRequested is { } ask)
                {
                    ask(fix);
                }
                else
                {
                    // Things changed since the nudge was sent: show how they stand now instead.
                    OpenRequested?.Invoke();
                }

                break;

            case ToastAction.Why:
                WhyRequested?.Invoke();
                break;

            case ToastAction.NotToday:
                if (MoodOf(tag) is { } mood)
                {
                    _planner.NotToday(mood, _latest?.Result.At ?? DateTimeOffset.Now);
                }

                break;

            default:
                OpenRequested?.Invoke();
                break;
        }
    }

    private static Mood? MoodOf(string tag)
    {
        foreach (var mood in Enum.GetValues<Mood>())
        {
            if (Nudge.TagFor(mood) == tag)
            {
                return mood;
            }
        }

        return null;
    }
}
