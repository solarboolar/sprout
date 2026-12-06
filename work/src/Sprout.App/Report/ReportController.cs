using System.Diagnostics;
using System.IO;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Win32;
using Sprout.App.Health;
using Sprout.Core.Actions;
using Sprout.Core.Growth;
using Sprout.Core.Moods;

namespace Sprout.App.Report;

/// <summary>
/// Opens the report window and keeps it fed. Everything slow (the history database, the
/// ports, folder sizes) is read on background threads and handed to the window when it is
/// ready, so the window opens at once and never freezes. While the window is closed this
/// does nothing at all: no timer, no reads, no memory held.
/// </summary>
/// <remarks>
/// It never runs a fix. A fix button raises <see cref="FixRequested"/>, and the app sends
/// that through the same confirm dialog as every other fix (CLAUDE.md, hard rule 1).
/// </remarks>
internal sealed class ReportController
{
    /// <summary>While open: the quick parts are read again this often.</summary>
    private static readonly TimeSpan RefreshEvery = TimeSpan.FromMinutes(1);

    /// <summary>The history is a bigger read; every few refreshes is plenty for a week-long view.</summary>
    private const int HistoryEveryRefreshes = 5;

    private readonly IReportData _data;
    private string _plantName;
    private readonly IProtectedProcessPolicy _policy;
    private readonly Func<GrowthStage, Mood, ImageSource?>? _spriteFor;
    private readonly Func<bool> _wantsDark;
    private readonly Func<ImageSource?> _icon;
    private readonly Dispatcher _dispatcher;
    private DispatcherTimer? _timer;
    private ReportWindow? _window;
    private ReportViewModel? _viewModel;
    private CancellationTokenSource? _cancel;
    private int _refreshes;
    private bool _measuring;
    private bool _measureAgain;
    private bool _measureAgainFresh;

    public ReportController(
        IReportData data,
        string plantName,
        IProtectedProcessPolicy policy,
        Func<bool> wantsDark,
        Func<GrowthStage, Mood, ImageSource?>? spriteFor = null,
        Func<ImageSource?>? icon = null)
    {
        _data = data;
        _plantName = plantName;
        _policy = policy;
        _wantsDark = wantsDark;
        _spriteFor = spriteFor;
        _icon = icon ?? (() => null);
        _dispatcher = Dispatcher.CurrentDispatcher;
    }

    /// <summary>A fix button was pressed in the report. The second value is the report window, so the dialog opens on its screen.</summary>
    public event Action<FixOffer, nint>? FixRequested;

    public event Action<bool>? OpenChanged;

    public bool IsOpen => _window is not null;

    /// <summary>True while the report is the window being used (not just open somewhere behind).</summary>
    public bool IsActive => _window?.IsActive == true;

    /// <summary>The view model of the open report, or null. For tests.</summary>
    internal ReportViewModel? ViewModel => _viewModel;

    /// <summary>Opens the report, or brings it to the front when it is already open.</summary>
    /// <param name="latest">The most recent reading, so the live parts aren't empty for the first seconds.</param>
    public void Open(HealthUpdate? latest)
    {
        if (_window is { } open)
        {
            open.BringToFront();
            return;
        }

        var viewModel = new ReportViewModel(_plantName, _policy, _spriteFor) { IsSimulated = _data.IsSimulated };
        if (latest is not null)
        {
            viewModel.ApplyLive(latest);
        }

        viewModel.FixRequested += fix => FixRequested?.Invoke(fix, _window?.Handle ?? 0);
        viewModel.OpenFolderRequested += OpenFolder;
        viewModel.RefreshRequested += () => Load(fresh: true);
        viewModel.AddFolderRequested += AddFolder;
        viewModel.RemoveFolderRequested += RemoveFolder;

        var window = new ReportWindow(viewModel, _wantsDark, _icon());
        window.Closed += (_, _) => OnClosed(window);

        _viewModel = viewModel;
        _window = window;
        _cancel = new CancellationTokenSource();
        _refreshes = 0;

        window.Open();
        Load(fresh: false);

        _timer ??= new DispatcherTimer(RefreshEvery, DispatcherPriority.Background, (_, _) => OnTimer(), _dispatcher);
        _timer.Start();
        OpenChanged?.Invoke(true);
    }

    public void Close() => _window?.Close();

    /// <summary>The plant got a new name in Settings.</summary>
    public void Rename(string plantName)
    {
        _plantName = plantName;
        if (_viewModel is { } viewModel)
        {
            viewModel.Rename(plantName);
            _window?.ShowTitle(viewModel.Title);
        }
    }

    /// <summary>The appearance setting changed: an open report follows at once.</summary>
    public void FollowTheme() => _window?.FollowTheme();

    /// <summary>
    /// Something the report shows was changed in Settings (the folders to search, or the
    /// never-quit list): an open report reads it again.
    /// </summary>
    public void Reload()
    {
        if (_viewModel is not null)
        {
            Load(fresh: false);
        }
    }

    /// <summary>A new reading: the header and the "right now" table follow it while the report is open.</summary>
    public void OnHealth(HealthUpdate update) => _viewModel?.ApplyLive(update);

    /// <summary>A fix just ran: what it changed (a server gone, an emptier bin, a new line in the log) should show.</summary>
    public void AfterFix(FixOffer fix)
    {
        _data.NoteFix(fix);
        if (_viewModel is null)
        {
            return;
        }

        LoadHistory();
        LoadPorts();
        Measure(fresh: false); // only what the fix touched is measured again
    }

    private void OnClosed(ReportWindow window)
    {
        if (!ReferenceEquals(window, _window))
        {
            return;
        }

        _timer?.Stop();
        _cancel?.Cancel();
        _cancel?.Dispose();
        _cancel = null;
        _window = null;
        _viewModel = null;
        _measuring = false;
        _measureAgain = false;
        _measureAgainFresh = false;
        OpenChanged?.Invoke(false);
    }

    private void OnTimer()
    {
        LoadPorts();
        Measure(fresh: false); // the data source decides what is old enough to measure again
        if (++_refreshes % HistoryEveryRefreshes == 0)
        {
            LoadHistory();
        }
    }

    private void Load(bool fresh)
    {
        LoadHistory();
        LoadPorts();
        Measure(fresh);
    }

    private void LoadHistory() => InBackground(() => _data.History(), (viewModel, digest) => viewModel.ShowHistory(digest));

    private void LoadPorts() => InBackground(() => _data.Ports(), (viewModel, ports) => viewModel.ShowPorts(ports));

    /// <summary>Reads something off the UI thread and shows it, unless the report was closed meanwhile.</summary>
    private void InBackground<T>(Func<T> read, Action<ReportViewModel, T> show)
    {
        if (_viewModel is not { } viewModel)
        {
            return;
        }

        Task.Run(() =>
        {
            try
            {
                var result = read();
                _dispatcher.BeginInvoke(() =>
                {
                    if (ReferenceEquals(viewModel, _viewModel))
                    {
                        show(viewModel, result);
                    }
                });
            }
            catch (Exception e) when (e is not OutOfMemoryException)
            {
                AppLog.Write("A part of the report could not be read", e);
            }
        });
    }

    /// <summary>
    /// Space and leftovers: the folder walks. One at a time, on a thread of its own at the
    /// lowest priority, and cancelled the moment the report closes.
    /// </summary>
    private void Measure(bool fresh)
    {
        if (_viewModel is not { } viewModel || _cancel is not { } cancel)
        {
            return;
        }

        if (_measuring)
        {
            // Asked again while measuring (Refresh, a fix, a changed folder list): go round once more afterwards.
            _measureAgain = true;
            _measureAgainFresh |= fresh;
            return;
        }

        _measuring = true;
        if (fresh)
        {
            viewModel.SetMeasuring(true);
        }

        var token = cancel.Token;
        var thread = new Thread(() =>
        {
            try
            {
                var space = _data.Space(fresh, token);
                Post(viewModel, () => viewModel.ShowSpace(space));
                var leftovers = _data.Leftovers(fresh, token);
                Post(viewModel, () => viewModel.ShowLeftovers(leftovers));
            }
            catch (OperationCanceledException)
            {
                // The report was closed.
            }
            catch (Exception e) when (e is not OutOfMemoryException)
            {
                AppLog.Write("Folders could not be measured", e);
            }
            finally
            {
                Post(viewModel, () =>
                {
                    _measuring = false;
                    viewModel.SetMeasuring(false);
                    if (_measureAgain)
                    {
                        var again = _measureAgainFresh;
                        _measureAgain = false;
                        _measureAgainFresh = false;
                        Measure(again);
                    }
                });
            }
        })
        {
            IsBackground = true,
            Priority = ThreadPriority.Lowest,
            Name = "Sprout report: folder sizes",
        };
        thread.Start();
    }

    private void Post(ReportViewModel viewModel, Action action) => _dispatcher.BeginInvoke(() =>
    {
        if (ReferenceEquals(viewModel, _viewModel))
        {
            action();
        }
    });

    /// <summary>Shows a folder in File Explorer. Looking is all Sprout does with folders.</summary>
    private void OpenFolder(string folder)
    {
        if (_data.IsSimulated)
        {
            _viewModel?.ShowNotice("That folder is made up for simulate mode, so there is nothing to open.");
            return;
        }

        try
        {
            if (!Directory.Exists(folder))
            {
                _viewModel?.ShowNotice($"{folder} isn't there any more.");
                return;
            }

            Process.Start(new ProcessStartInfo { FileName = folder, UseShellExecute = true, Verb = "open" })?.Dispose();
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or IOException or InvalidOperationException)
        {
            AppLog.Write("A folder could not be opened", e);
            _viewModel?.ShowNotice("Windows couldn't open that folder.");
        }
    }

    private void AddFolder()
    {
        if (_data.IsSimulated || _viewModel?.Leftovers is not { } leftovers)
        {
            return;
        }

        var dialog = new OpenFolderDialog
        {
            Title = "Choose a folder to search for developer leftovers",
            Multiselect = false,
        };
        if (dialog.ShowDialog(_window) != true || string.IsNullOrWhiteSpace(dialog.FolderName))
        {
            return;
        }

        _data.SetScanFolders([.. leftovers.ScanFolders, dialog.FolderName]);
        Measure(fresh: true);
    }

    private void RemoveFolder(string folder)
    {
        if (_data.IsSimulated || _viewModel?.Leftovers is not { } leftovers)
        {
            return;
        }

        _data.SetScanFolders([.. leftovers.ScanFolders.Where(kept => !string.Equals(kept, folder, StringComparison.OrdinalIgnoreCase))]);
        Measure(fresh: true);
    }
}
