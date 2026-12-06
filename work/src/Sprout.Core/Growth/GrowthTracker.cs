using Sprout.Core.Actions;
using Sprout.Core.Moods;

namespace Sprout.Core.Growth;

/// <summary>
/// Sprout's growth rules. Pure: every method returns a new <see cref="PlantState"/> and
/// never changes the one passed in.
/// <list type="bullet">
/// <item>Growth points come from time spent Thriving and from fixed problems. They never go down.</item>
/// <item>A stage needs both enough age and enough points, so stages can't go backwards.</item>
/// <item>A care day is a calendar day with some Thriving time or a fix. The streak counts care
/// days in a row, forgiving short breaks. A longer break starts a new streak; nothing is lost.</item>
/// <item>Unlocks are earned when the streak first reaches their day count, and kept for good.</item>
/// </list>
/// Days are taken from the timestamps passed in (their own UTC offset), so pass local time.
/// </summary>
public sealed class GrowthTracker : IGrowthTracker
{
    // Thousands of 5-second ticks don't add up to a whole number exactly.
    private const double PointsTolerance = 1e-9;

    private readonly GrowthRules _rules;
    private readonly StageRequirement[] _stagesHighestFirst;
    private readonly StreakUnlock[] _unlocksByStreak;

    public GrowthTracker()
        : this(GrowthRules.Default)
    {
    }

    public GrowthTracker(GrowthRules rules)
    {
        ArgumentNullException.ThrowIfNull(rules);
        _rules = rules;
        _stagesHighestFirst = rules.Stages.OrderByDescending(s => s.Stage).ToArray();
        _unlocksByStreak = rules.Unlocks.OrderBy(u => u.StreakDays).ToArray();
    }

    public GrowthRules Rules => _rules;

    /// <inheritdoc />
    public PlantState Advance(PlantState state, MoodResult mood, TimeSpan elapsed)
    {
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(mood);

        var today = DayOf(mood.At);
        var settled = WithLapsedStreakCleared(state, today);

        if (mood.Mood != Mood.Thriving || elapsed <= TimeSpan.Zero)
        {
            return settled;
        }

        var credited = elapsed < _rules.MaxCreditedGap ? elapsed : _rules.MaxCreditedGap;
        var earned = credited.TotalHours * _rules.PointsPerHealthyHour;
        return WithCareOn(settled with { GrowthPoints = settled.GrowthPoints + earned }, today);
    }

    /// <inheritdoc />
    public PlantState RecordFix(PlantState state, FixOffer fix, DateTimeOffset at)
    {
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(fix);

        var today = DayOf(at);
        var settled = WithLapsedStreakCleared(state, today);
        return WithCareOn(settled with { GrowthPoints = settled.GrowthPoints + _rules.PointsPerFix }, today);
    }

    /// <inheritdoc />
    public GrowthStage StageOf(PlantState state, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(state);

        var age = now - state.BornAt;
        foreach (var requirement in _stagesHighestFirst)
        {
            if (Meets(state, age, requirement))
            {
                return requirement.Stage;
            }
        }

        return GrowthStage.Seed;
    }

    /// <summary>The current stage, what the next one still needs, and the next streak unlock.</summary>
    public GrowthProgress ProgressOf(PlantState state, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(state);

        var stage = StageOf(state, now);
        var age = now - state.BornAt;

        StageRequirement? next = null;
        for (var i = _stagesHighestFirst.Length - 1; i >= 0; i--)
        {
            var candidate = _stagesHighestFirst[i];
            if (candidate.Stage > stage)
            {
                next = candidate;
                break;
            }
        }

        StreakUnlock? nextUnlock = null;
        foreach (var unlock in _unlocksByStreak)
        {
            if (!state.Unlocks.Contains(unlock.Id))
            {
                nextUnlock = unlock;
                break;
            }
        }

        if (next is null)
        {
            return new GrowthProgress(stage, null, 0, TimeSpan.Zero, nextUnlock);
        }

        var pointsNeeded = Math.Max(0, next.MinPoints - state.GrowthPoints);
        if (pointsNeeded <= PointsTolerance)
        {
            pointsNeeded = 0;
        }

        var timeNeeded = next.MinAge > age ? next.MinAge - age : TimeSpan.Zero;
        return new GrowthProgress(stage, next.Stage, pointsNeeded, timeNeeded, nextUnlock);
    }

    private static DateOnly DayOf(DateTimeOffset at) => DateOnly.FromDateTime(at.DateTime);

    private static bool Meets(PlantState state, TimeSpan age, StageRequirement requirement) =>
        age >= requirement.MinAge && state.GrowthPoints + PointsTolerance >= requirement.MinPoints;

    private bool HasLapsed(DateOnly lastCareDay, DateOnly today) =>
        today.DayNumber - lastCareDay.DayNumber > _rules.StreakGraceDays + 1;

    /// <summary>Keeps the stored streak truthful: after a long break it reads 0 until the next care day.</summary>
    private PlantState WithLapsedStreakCleared(PlantState state, DateOnly today)
    {
        if (state.CareStreakDays > 0 && state.LastCareDay is { } last && HasLapsed(last, today))
        {
            return state with { CareStreakDays = 0 };
        }

        return state;
    }

    /// <summary>Counts <paramref name="today"/> as a care day, once.</summary>
    private PlantState WithCareOn(PlantState state, DateOnly today)
    {
        int streak;
        if (state.LastCareDay is { } last)
        {
            if (today.DayNumber <= last.DayNumber)
            {
                // Already counted today (or the clock stepped back): nothing to add.
                return state;
            }

            streak = HasLapsed(last, today) ? 1 : Math.Max(state.CareStreakDays, 0) + 1;
        }
        else
        {
            streak = 1;
        }

        return state with
        {
            CareStreakDays = streak,
            LastCareDay = today,
            Unlocks = WithUnlocksFor(state.Unlocks, streak),
        };
    }

    private IReadOnlyList<string> WithUnlocksFor(IReadOnlyList<string> current, int streak)
    {
        List<string>? result = null;
        foreach (var unlock in _unlocksByStreak)
        {
            if (unlock.StreakDays > streak)
            {
                break;
            }

            if ((result ?? current).Contains(unlock.Id))
            {
                continue;
            }

            result ??= new List<string>(current);
            result.Add(unlock.Id);
        }

        return result is null ? current : result;
    }
}
