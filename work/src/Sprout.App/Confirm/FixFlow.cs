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
    private readonly string _plantName;
    private ConfirmWindow? _open;

    /// <param name="wantsDark">Asked each time a dialog opens, so it follows a theme change.</param>
    public FixFlow(IAppActions actions, Func<bool> wantsDark, string plantName)
    {
        _actions = actions;
        _wantsDark = wantsDark;
        _plantName = plantName;
    }

    /// <summary>Raised after a confirmed fix ran, with what came of it. Never raised for a cancel.</summary>
    public event Action<FixOffer, ActionResult>? Completed;

    public bool IsOpen => _open is not null;

    /// <summary>
    /// Asks about <paramref name="fix"/>. If a question is already on screen, that one comes
    /// to the front instead: it has to be answered or cancelled first.
    /// </summary>
    public void Request(FixOffer fix)
    {
        ArgumentNullException.ThrowIfNull(fix);
        if (_open is { } open)
        {
            open.BringToFront();
            return;
        }

        var viewModel = new ConfirmViewModel(fix, _actions, _plantName, Clipboard.SetText);
        viewModel.Completed += (done, result) => Completed?.Invoke(done, result);

        var window = new ConfirmWindow(viewModel, _wantsDark());
        window.Closed += (_, _) =>
        {
            if (ReferenceEquals(_open, window))
            {
                _open = null;
            }
        };

        _open = window;
        window.Open();
    }
}
