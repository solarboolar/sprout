using System.Windows;
using Sprout.Core.Actions;

namespace Sprout.App.Confirm;

/// <summary>
/// The single door every fix goes through, wherever it was offered (the flyout now;
/// notifications and the report later): show the confirm dialog, and let only that dialog
/// hand the fix to <see cref="IAppActions"/>. One dialog at a time, so two fixes never run
/// side by side and a question is never hidden behind another.
/// </summary>
internal sealed class FixFlow
{
    private readonly IAppActions _actions;
    private readonly Func<bool> _wantsDark;
    private ConfirmWindow? _open;

    /// <param name="wantsDark">Asked each time a dialog opens, so it follows a theme change.</param>
    public FixFlow(IAppActions actions, Func<bool> wantsDark, string plantName)
    {
        _actions = actions;
        _wantsDark = wantsDark;
        PlantName = plantName;
    }

    /// <summary>The name the dialog asks in. A dialog already on screen keeps the name it opened with.</summary>
    public string PlantName { get; set; }

    /// <summary>Raised after a confirmed fix ran, with what came of it. Never raised for a cancel.</summary>
    public event Action<FixOffer, ActionResult>? Completed;

    /// <summary>Raised when the dialog has gone away, however it ended.</summary>
    public event Action? Closed;

    public bool IsOpen => _open is not null;

    /// <summary>
    /// Asks about <paramref name="fix"/>. If a question is already on screen, that one comes
    /// to the front instead: it has to be answered or cancelled first.
    /// </summary>
    /// <param name="near">The window the fix was asked for in, or 0. The dialog opens on that window's screen.</param>
    public void Request(FixOffer fix, nint near = 0)
    {
        ArgumentNullException.ThrowIfNull(fix);
        if (_open is { } open)
        {
            open.BringToFront();
            return;
        }

        var viewModel = new ConfirmViewModel(fix, _actions, PlantName, Clipboard.SetText);
        viewModel.Completed += (done, result) => Completed?.Invoke(done, result);

        var window = new ConfirmWindow(viewModel, _wantsDark(), near);
        window.Closed += (_, _) =>
        {
            if (ReferenceEquals(_open, window))
            {
                _open = null;
            }

            Closed?.Invoke();
        };

        _open = window;
        window.Open();
    }
}
