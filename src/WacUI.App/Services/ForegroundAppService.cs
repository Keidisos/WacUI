using Microsoft.Extensions.Logging;
using WacUI.Core.Apps;
using WacUI.Interop;

namespace WacUI.Services;

/// <summary>Name of the application in the foreground, shown in bold in the menu bar.</summary>
public sealed class ForegroundAppService : IDisposable
{
    private readonly AppNameResolver _resolver;
    private readonly ILogger<ForegroundAppService> _logger;
    private ForegroundWindowHook? _hook;

    public ForegroundAppService(AppNameResolver resolver, ILogger<ForegroundAppService> logger)
    {
        _resolver = resolver;
        _logger = logger;
    }

    public string CurrentName { get; private set; } = string.Empty;

    /// <summary>Raised on the UI thread.</summary>
    public event EventHandler<string>? Changed;

    /// <summary>Another application's window came to the foreground (even one of the same app). UI thread.</summary>
    public event EventHandler? WindowActivated;

    /// <summary>
    /// Call on the UI thread (the WinEvent hook needs its message loop). Each top bar calls it;
    /// only the first call installs the hook.
    /// </summary>
    public void Start()
    {
        if (_hook is not null)
        {
            return;
        }
        _hook = new ForegroundWindowHook();
        _hook.ForegroundChanged += OnForegroundChanged;

        var current = WindowInfo.GetForegroundWindow();
        if (current != 0 && WindowInfo.GetProcessId(current) != (uint)Environment.ProcessId)
        {
            OnForegroundChanged(current);
        }
    }

    private void OnForegroundChanged(nint hwnd)
    {
        WindowActivated?.Invoke(this, EventArgs.Empty);
        try
        {
            var path = WindowInfo.GetProcessPath(WindowInfo.GetProcessId(hwnd));
            var name = _resolver.Resolve(path, WindowInfo.GetTitle(hwnd));
            if (string.IsNullOrEmpty(name) || name == CurrentName)
            {
                return;
            }
            CurrentName = name;
            _logger.LogDebug("Foreground app: {Name} ({Path})", name, path);
            Changed?.Invoke(this, name);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Could not resolve the foreground application");
        }
    }

    public void Dispose()
    {
        _hook?.Dispose();
        _hook = null;
    }
}
