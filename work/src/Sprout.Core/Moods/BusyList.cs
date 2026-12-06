using Sprout.Core.Apps;

namespace Sprout.Core.Moods;

/// <summary>How long an app is allowed to be busy without counting against the mood.</summary>
public enum BusyScope
{
    OneHour,
    Today,
    Always,
}

/// <summary>"This app is supposed to be busy": excluded from culprit choice and CPU totals while active.</summary>
public sealed record BusyAllowance(AppId App, BusyScope Scope, DateTimeOffset GrantedAt)
{
    public bool IsActive(DateTimeOffset now) => Scope switch
    {
        BusyScope.OneHour => now < GrantedAt.AddHours(1),
        BusyScope.Today => now.ToLocalTime().Date == GrantedAt.ToLocalTime().Date,
        BusyScope.Always => true,
        _ => false,
    };
}

public interface IBusyList
{
    bool IsAllowedBusy(AppId app, DateTimeOffset now);
}

public sealed class BusyList(IEnumerable<BusyAllowance> allowances) : IBusyList
{
    private readonly BusyAllowance[] _allowances = allowances.ToArray();

    public static readonly BusyList Empty = new([]);

    public bool IsAllowedBusy(AppId app, DateTimeOffset now) =>
        _allowances.Any(a => a.App == app && a.IsActive(now));
}
