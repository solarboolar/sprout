using Windows.Data.Xml.Dom;
using Windows.UI.Notifications;

namespace Sprout.App.Nudges;

/// <summary>
/// Windows notifications ("toasts"). Everything Windows-notification-specific is in this one
/// class, and nothing creates it until the first notification is due, so a Sprout that never
/// nudges never loads any of it.
/// <para>
/// Button presses come back through each notification's own events, which Windows delivers
/// for as long as this process holds on to the notification. So Sprout keeps the ones it has
/// shown, and takes them all down when it closes: a nudge is never left behind with buttons
/// nobody is listening to.
/// </para>
/// </summary>
internal sealed class WindowsToastSender : IToastSender
{
    private const string Group = "sprout";

    /// <summary>A shortcut written a moment ago is not known to the notification system yet.</summary>
    private static readonly TimeSpan NewShortcutSettle = TimeSpan.FromSeconds(4);

    private readonly ToastIdentity _identity;
    private readonly object _gate = new();
    private readonly Dictionary<string, ToastNotification> _live = new(StringComparer.Ordinal);
    private Task _queue = Task.CompletedTask;
    private ToastNotifier? _notifier;
    private bool _shownAny;
    private int _failures;

    public WindowsToastSender(ToastIdentity identity) => _identity = identity;

    public event Action<string, ToastAction>? Activated;

    public void Show(ToastRequest request) => Enqueue(() => ShowNow(request));

    public void Remove(string tag) => Enqueue(() => RemoveNow(tag));

    public void RemoveAll() => Enqueue(RemoveAllNow);

    public void Dispose()
    {
        RemoveAll();
        Task queue;
        lock (_gate)
        {
            queue = _queue;
        }

        // Closing down: give Windows a moment to take the notifications away, but never hang on it.
        queue.Wait(TimeSpan.FromSeconds(2));
    }

    /// <summary>One at a time, in order, off the UI thread.</summary>
    private void Enqueue(Action work)
    {
        lock (_gate)
        {
            _queue = _queue.ContinueWith(
                _ =>
                {
                    try
                    {
                        work();
                    }
                    catch (Exception e)
                    {
                        // Notifications are a nicety: log the first few failures and carry on.
                        if (Interlocked.Increment(ref _failures) <= 3)
                        {
                            AppLog.Write("A notification could not be shown or removed", e);
                        }
                    }
                },
                CancellationToken.None,
                TaskContinuationOptions.None,
                TaskScheduler.Default);
        }
    }

    private void ShowNow(ToastRequest request)
    {
        _identity.EnsureRegistered();
        if (_identity.WrittenAt is { } written && written + NewShortcutSettle - DateTimeOffset.Now is var wait && wait > TimeSpan.Zero)
        {
            Thread.Sleep(wait);
        }

        var xml = new XmlDocument();
        xml.LoadXml(ToastXml.Build(request));

        var toast = new ToastNotification(xml) { Tag = request.Tag, Group = Group };
        if (request.ExpiresAfter is { } life && life > TimeSpan.Zero)
        {
            toast.ExpirationTime = DateTimeOffset.Now + life;
        }

        toast.Activated += OnActivated;
        toast.Dismissed += OnDismissed;
        toast.Failed += OnFailed;

        _notifier ??= ToastNotificationManager.CreateToastNotifier(_identity.AppId);
        _notifier.Show(toast);
        _shownAny = true;
        lock (_live)
        {
            _live[request.Tag] = toast;
        }
    }

    private void RemoveNow(string tag)
    {
        bool known;
        lock (_live)
        {
            known = _live.Remove(tag);
        }

        if (known)
        {
            ToastNotificationManager.History.Remove(tag, Group, _identity.AppId);
        }
    }

    private void RemoveAllNow()
    {
        lock (_live)
        {
            _live.Clear();
        }

        if (_shownAny)
        {
            ToastNotificationManager.History.Clear(_identity.AppId);
        }
    }

    private void OnActivated(ToastNotification sender, object args)
    {
        Forget(sender);
        if (args is ToastActivatedEventArgs activated && ToastXml.TryParse(activated.Arguments, out var action, out var tag))
        {
            Activated?.Invoke(tag, action);
        }
    }

    private void OnDismissed(ToastNotification sender, ToastDismissedEventArgs args)
    {
        // Timed out: it moved to the notification centre and its buttons still work, so keep it.
        // Closed by the user: it is gone.
        if (args.Reason == ToastDismissalReason.UserCanceled)
        {
            Forget(sender);
        }
    }

    private void OnFailed(ToastNotification sender, ToastFailedEventArgs args)
    {
        Forget(sender);
        if (Interlocked.Increment(ref _failures) <= 3)
        {
            AppLog.Write("Windows could not show a notification", args.ErrorCode);
        }
    }

    private void Forget(ToastNotification toast)
    {
        lock (_live)
        {
            if (_live.TryGetValue(toast.Tag, out var current) && ReferenceEquals(current, toast))
            {
                _live.Remove(toast.Tag);
            }
        }
    }
}
