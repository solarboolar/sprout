using Sprout.App.Interop;

namespace Sprout.App;

/// <summary>
/// Makes sure one Sprout runs per signed-in user. A second launch does not start a second
/// tray icon: it asks the first one to open its flyout, then exits.
/// </summary>
internal sealed class SingleInstance : IDisposable
{
    private readonly Mutex _mutex;
    private readonly EventWaitHandle _openRequested;
    private RegisteredWaitHandle? _wait;

    private SingleInstance(Mutex mutex, EventWaitHandle openRequested)
    {
        _mutex = mutex;
        _openRequested = openRequested;
    }

    /// <summary>
    /// Null when another Sprout already runs in this scope.
    /// </summary>
    /// <param name="scope">Simulate mode uses its own scope, so it can run beside the real one.</param>
    public static SingleInstance? TryAcquire(string scope)
    {
        var mutex = new Mutex(initiallyOwned: false, MutexName(scope));
        bool owned;
        try
        {
            owned = mutex.WaitOne(TimeSpan.Zero);
        }
        catch (AbandonedMutexException)
        {
            // The previous Sprout was ended without cleaning up. The mutex is ours now.
            owned = true;
        }

        if (!owned)
        {
            mutex.Dispose();
            return null;
        }

        var openRequested = new EventWaitHandle(false, EventResetMode.AutoReset, EventName(scope));
        return new SingleInstance(mutex, openRequested);
    }

    /// <summary>Asks the Sprout that is already running to open its flyout.</summary>
    public static void SignalExisting(string scope)
    {
        // The running Sprout needs permission to come to the front. We were just launched by
        // the user, so we have it and can pass it on.
        NativeMethods.AllowSetForegroundWindow(NativeMethods.ASFW_ANY);

        if (EventWaitHandle.TryOpenExisting(EventName(scope), out var openRequested))
        {
            using (openRequested)
            {
                openRequested.Set();
            }
        }
    }

    /// <summary>Calls <paramref name="onOpenRequested"/> (on a thread-pool thread) for each second launch.</summary>
    public void Listen(Action onOpenRequested)
    {
        _wait?.Unregister(null);
        _wait = ThreadPool.RegisterWaitForSingleObject(
            _openRequested, (_, _) => onOpenRequested(), null, Timeout.Infinite, executeOnlyOnce: false);
    }

    public void Dispose()
    {
        _wait?.Unregister(null);
        _openRequested.Dispose();
        try
        {
            _mutex.ReleaseMutex();
        }
        catch (ApplicationException)
        {
            // Released from another thread than the one that took it: closing it is enough.
        }

        _mutex.Dispose();
    }

    private static string MutexName(string scope) => $@"Local\Sprout.{scope}.Instance";

    private static string EventName(string scope) => $@"Local\Sprout.{scope}.OpenFlyout";
}
