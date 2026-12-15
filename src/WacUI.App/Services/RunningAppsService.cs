using System.Windows.Threading;
using Microsoft.Extensions.Logging;
using WacUI.Core.Dock;
using WacUI.Interop;

namespace WacUI.Services;

/// <summary>
/// Applications with open windows, refreshed from window events (no polling). Bursts of events
/// are coalesced, and enumeration runs off the UI thread.
/// </summary>
public sealed class RunningAppsService : IDisposable
{
    private static readonly TimeSpan Coalesce = TimeSpan.FromMilliseconds(120);

    private readonly ILogger<RunningAppsService> _logger;
    private readonly DispatcherTimer _timer;
    private readonly WindowEventsHook _hook;
    private HashSet<nint> _known = [];
    private (string App, nint Handle, string Title, bool Minimized)[] _signature = [];
    private bool _refreshing;
    private bool _again;

    public RunningAppsService(WindowEventsHook hook, ILogger<RunningAppsService> logger)
    {
        _hook = hook;
        _logger = logger;
        _timer = new DispatcherTimer(DispatcherPriority.Background) { Interval = Coalesce };
        _timer.Tick += (_, _) =>
        {
            _timer.Stop();
            _ = RefreshAsync();
        };
    }

    public IReadOnlyList<RunningApp> Current { get; private set; } = [];

    /// <summary>Raised on the UI thread.</summary>
    public event EventHandler<IReadOnlyList<RunningApp>>? Changed;

    /// <summary>Call on the UI thread (the WinEvent hooks need its message loop).</summary>
    public void Start()
    {
        _hook.WindowChanged += OnWindowChanged;
        _ = RefreshAsync();
    }

    /// <summary>Fresh, synchronous snapshot (used on click so the action matches the screen).</summary>
    public IReadOnlyList<RunningApp> Snapshot()
    {
        var apps = DockLogic.Group(TopLevelWindows.Enumerate());
        Publish(apps);
        return apps;
    }

    public void RequestRefresh()
    {
        _timer.Stop();
        _timer.Start();
    }

    private void OnWindowChanged(nint hwnd, WindowEventKind kind)
    {
        // Moves and resizes do not change the list.
        if (kind == WindowEventKind.Layout)
        {
            return;
        }

        // Destroy events for windows we never listed are noise (tooltips, menus...).
        if (!TopLevelWindows.Exists(hwnd) && !_known.Contains(hwnd))
        {
            return;
        }

        RequestRefresh();
    }

    private async Task RefreshAsync()
    {
        if (_refreshing)
        {
            _again = true;
            return;
        }

        _refreshing = true;
        try
        {
            do
            {
                _again = false;
                var apps = await Task.Run(() => DockLogic.Group(TopLevelWindows.Enumerate()));
                Publish(apps);
            }
            while (_again);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Could not enumerate windows");
        }
        finally
        {
            _refreshing = false;
        }
    }

    private void Publish(IReadOnlyList<RunningApp> apps)
    {
        var signature = apps
            .SelectMany(a => a.Windows.Select(w => (a.Key.ToString(), w.Handle, w.Title, w.IsMinimized)))
            .ToArray();
        var changed = !signature.SequenceEqual(_signature);
        _signature = signature;
        _known = signature.Select(s => s.Handle).ToHashSet();
        Current = apps;
        if (changed)
        {
            Changed?.Invoke(this, apps);
        }
    }

    public void Dispose()
    {
        _timer.Stop();
        _hook.WindowChanged -= OnWindowChanged;
    }
}
