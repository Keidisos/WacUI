using System.IO;
using System.Windows.Threading;
using Microsoft.Extensions.Logging;
using WacUI.Core.Notifications;
using WacUI.Interop;

namespace WacUI.Services;

/// <summary>
/// Reads the notification center as soon as a toast pops up, instead of at the next 15 s poll
/// (Windows only notifies packaged apps of new notifications). A toast is a window of the
/// shell experience host that gets uncloaked: the window events hook already reports that.
/// </summary>
public sealed class ToastWatcher(WindowEventsHook hook, INotificationService notifications, ILogger<ToastWatcher> logger)
{
    private const string ToastHost = "ShellExperienceHost.exe";

    // The notification is listed a moment after its toast shows.
    private static readonly TimeSpan ReadDelay = TimeSpan.FromMilliseconds(400);

    private readonly Dictionary<uint, bool> _isToastHost = [];
    private DispatcherTimer? _timer;

    /// <summary>Call once on the UI thread.</summary>
    public void Start()
    {
        if (_timer is not null)
        {
            return;
        }

        _timer = new DispatcherTimer { Interval = ReadDelay };
        _timer.Tick += (_, _) =>
        {
            _timer.Stop();
            _ = notifications.RefreshAsync();
        };
        hook.Uncloaked += OnUncloaked;
    }

    private void OnUncloaked(nint hwnd)
    {
        var pid = WindowInfo.GetProcessId(hwnd);
        if (pid == 0)
        {
            return;
        }

        if (!_isToastHost.TryGetValue(pid, out var isHost))
        {
            isHost = string.Equals(Path.GetFileName(WindowInfo.GetProcessPath(pid)), ToastHost, StringComparison.OrdinalIgnoreCase);
            _isToastHost[pid] = isHost;
        }

        if (isHost && _timer is { IsEnabled: false })
        {
            logger.LogDebug("Shell window uncloaked (toast?): reading the notifications");
            _timer.Start();
        }
    }
}
