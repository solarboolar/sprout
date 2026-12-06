using Sprout.App.Interop;

namespace Sprout.App;

/// <summary>
/// Makes sure one Sprout runs per signed-in user. A second launch does not start a second
/// tray icon: it asks the first one to open its flyout, then exits.
/// </summary>
internal sealed class SingleInstance : IDisposable
{
    /// <summary>The scope of the real Sprout.</summary>
    public const string LiveScope = "Live";

    /// <summary>The scope of simulate mode, which may run beside the real one.</summary>
    public const string SimulateScope = "Simulate";

    private readonly Mutex _mutex;
    private readonly EventWaitHandle _openRequested;
    private readonly EventWaitHandle _quitRequested;
    private RegisteredWaitHandle? _wait;
    private RegisteredWaitHandle? _quitWait;

    private SingleInstance(Mutex mutex, EventWaitHandle openRequested, EventWaitHandle quitRequested)
    {
        _mutex = mutex;
        _openRequested = openRequested;
        _quitRequested = quitRequested;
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
        var quitRequested = new EventWaitHandle(false, EventResetMode.AutoReset, QuitEventName(scope));
        return new SingleInstance(mutex, openRequested, quitRequested);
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

    /// <summary>
    /// Asks the Sprout running in this scope to quit, and waits until it has let go. True when
    /// none is running any more (or none was); false when it was still there after
    /// <paramref name="timeout"/>.
    /// </summary>
    public static bool RequestQuit(string scope, TimeSpan timeout)
    {
        if (!Mutex.TryOpenExisting(MutexName(scope), out var mutex))
        {
            return true; // nothing is running
        }

        using (mutex)
        {
            if (EventWaitHandle.TryOpenExisting(QuitEventName(scope), out var quitRequested))
            {
                using (quitRequested)
                {
                    quitRequested.Set();
                }
            }

            // The running Sprout releases the mutex as the last thing it does. A Sprout that
            // can't hear the request keeps holding it, and the wait says so.
            try
            {
                if (!mutex.WaitOne(timeout))
                {
                    return false;
                }
            }
            catch (AbandonedMutexException)
            {
                // It ended without cleaning up. Gone all the same, and the mutex is ours.
            }

            mutex.ReleaseMutex();
            return true;
        }
    }

    /// <summary>
    /// Calls <paramref name="onOpenRequested"/> for each second launch, and
    /// <paramref name="onQuitRequested"/> when another Sprout.exe asks this one to quit
    /// (both on a thread-pool thread).
    /// </summary>
    public void Listen(Action onOpenRequested, Action? onQuitRequested = null)
    {
        _wait?.Unregister(null);
        _wait = ThreadPool.RegisterWaitForSingleObject(
            _openRequested, (_, _) => onOpenRequested(), null, Timeout.Infinite, executeOnlyOnce: false);

        _quitWait?.Unregister(null);
        _quitWait = onQuitRequested is null
            ? null
            : ThreadPool.RegisterWaitForSingleObject(
                _quitRequested, (_, _) => onQuitRequested(), null, Timeout.Infinite, executeOnlyOnce: false);
    }

    public void Dispose()
    {
        _wait?.Unregister(null);
        _quitWait?.Unregister(null);
        _openRequested.Dispose();
        _quitRequested.Dispose();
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

    private static string QuitEventName(string scope) => $@"Local\Sprout.{scope}.Quit";
}
