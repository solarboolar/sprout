namespace Sprout.Core.Time;

/// <summary>Source of the current time. Inject it everywhere timing matters so tests can control it.</summary>
public interface IClock
{
    DateTimeOffset Now { get; }
}

public sealed class SystemClock : IClock
{
    public static readonly SystemClock Instance = new();

    public DateTimeOffset Now => DateTimeOffset.Now;
}
