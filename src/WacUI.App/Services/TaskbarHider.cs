using System.Windows.Threading;
using Microsoft.Extensions.Logging;
using WacUI.Core.Settings;
using WacUI.Core.Taskbar;
using WacUI.Interop;

namespace WacUI.Services;

/// <summary>
/// Keeps the Windows taskbar hidden while WacUI runs (setting Taskbar.HideWindowsTaskbar):
/// hides it at start-up, and again when Explorer restarts (TaskbarCreated) or shows it on its
/// own. It never fights Explorer in a loop: past a few re-hides in a short time it gives up
/// for a while. Restoring is <see cref="TaskbarGuard"/>'s job (exit, crash, session end).
/// </summary>
public sealed class TaskbarHider
{
    private static readonly TimeSpan Coalesce = TimeSpan.FromMilliseconds(300);
    private static readonly TimeSpan BurstWindow = TimeSpan.FromSeconds(30);
    private const int MaxReappliesPerBurst = 10;

    private readonly TaskbarGuard _guard;
    private readonly WindowEventsHook _hook;
    private readonly TaskbarSettings _settings;
    private readonly ILogger<TaskbarHider> _logger;
    private readonly DispatcherTimer _timer;
    private readonly Queue<DateTime> _recent = new();
    private string _reason = string.Empty;
    private bool _watching;

    public TaskbarHider(TaskbarGuard guard, WindowEventsHook hook, AppSettings settings, ILogger<TaskbarHider> logger)
    {
        _guard = guard;
        _hook = hook;
        _settings = settings.Taskbar;
        _logger = logger;
        _timer = new DispatcherTimer(DispatcherPriority.Normal) { Interval = Coalesce };
        _timer.Tick += (_, _) =>
        {
            _timer.Stop();
            Reapply();
        };
    }

    /// <summary>Call on the UI thread once the bars are shown.</summary>
    public void Start() => Apply();

    /// <summary>Hides or shows the taskbar according to the setting (also after a change in the settings window).</summary>
    public void Apply()
    {
        if (!_settings.HideWindowsTaskbar)
        {
            if (_watching)
            {
                _hook.WindowChanged -= OnWindowChanged;
                _watching = false;
            }

            // Hiding turned off (or off from the start: undo what a crashed run may have left behind).
            _guard.Restore();
            _logger.LogInformation("Windows taskbar left visible (Taskbar.HideWindowsTaskbar is off)");
            return;
        }

        _guard.Hide();
        if (!_watching)
        {
            _hook.WindowChanged += OnWindowChanged;
            _watching = true;
        }
    }

    /// <summary>Explorer (re)created its taskbar: hide the new one.</summary>
    public void OnTaskbarCreated() => Request("Explorer restarted");

    private void OnWindowChanged(nint hwnd, WindowEventKind kind)
    {
        if (kind == WindowEventKind.Structure && _guard.IsHidden
            && TaskbarWindows.IsTaskbarClass(WindowInfo.GetClassName(hwnd)) && TopLevelWindows.IsVisible(hwnd))
        {
            Request("taskbar shown again");
        }
    }

    private void Request(string reason)
    {
        if (!_guard.IsHidden)
        {
            return;
        }

        _reason = reason;
        _timer.Stop();
        _timer.Start();
    }

    private void Reapply()
    {
        var now = DateTime.UtcNow;
        while (_recent.Count > 0 && now - _recent.Peek() > BurstWindow)
        {
            _recent.Dequeue();
        }

        if (_recent.Count >= MaxReappliesPerBurst)
        {
            _logger.LogWarning("Explorer keeps showing the taskbar: not hiding it again for now ({Reason})", _reason);
            return;
        }

        _recent.Enqueue(now);
        _guard.Reapply(_reason);
    }
}
