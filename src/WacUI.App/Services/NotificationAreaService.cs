using System.Collections.ObjectModel;
using System.IO;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using Microsoft.Extensions.Logging;
using WacUI.Core.Settings;
using WacUI.Core.TopBar;
using WacUI.Core.Tray;
using WacUI.Interop;

namespace WacUI.Services;

/// <summary>
/// The notification area (tray icons of apps running in the background), shown behind the
/// top bar's chevron. Icons arrive through <see cref="NotifyAreaHost"/>, on its own thread;
/// the list below is only touched on the UI thread and shared by every top bar.
/// </summary>
public sealed partial class NotificationAreaService : ObservableObject, IDisposable
{
    // Explorer may take the top position back repeatedly: ask the apps at most this often.
    private static readonly TimeSpan MinAskInterval = TimeSpan.FromSeconds(10);

    private const uint WM_MOUSEMOVE = 0x0200;
    private const uint WM_LBUTTONDOWN = 0x0201;
    private const uint WM_LBUTTONUP = 0x0202;
    private const uint WM_LBUTTONDBLCLK = 0x0203;
    private const uint WM_RBUTTONDOWN = 0x0204;
    private const uint WM_RBUTTONUP = 0x0205;
    private const uint WM_MBUTTONDOWN = 0x0207;
    private const uint WM_MBUTTONUP = 0x0208;
    private const uint WM_CONTEXTMENU = 0x007B;
    private const uint NIN_SELECT = 0x0400;

    private readonly TopBarSettings _settings;
    private readonly TopBarLayoutService _layout;
    private readonly ILogger<NotificationAreaService> _logger;
    private readonly TaskbarButtonsService _buttons;
    private TrayIconStore _store = new();
    private readonly Dictionary<long, TrayIconViewModel> _bySerial = [];
    private Dispatcher? _dispatcher;
    private NotifyAreaHost? _host;
    private DateTime _lastAskUtc = DateTime.MinValue;
    private string? _pendingAsk;

    [ObservableProperty]
    private bool _hasIcons;

    public NotificationAreaService(AppSettings settings, TopBarLayoutService layout, TaskbarButtonsService buttons, ILogger<NotificationAreaService> logger)
    {
        _buttons = buttons;
        _settings = settings.TopBar;
        _layout = layout;
        // Icons pinned to the bar leave the list behind the chevron.
        layout.Changed += (_, _) =>
        {
            foreach (var icon in Icons)
            {
                icon.IsPinned = layout.IsPinned(icon.PinId);
            }

            UpdateHasIcons();
        };
        _logger = logger;
    }

    /// <summary>Visible and hidden icons, in the order the apps added them. UI thread.</summary>
    public ObservableCollection<TrayIconViewModel> Icons { get; } = [];

    public bool IsEnabled => _settings.NotificationArea;

    /// <summary>Call once on the UI thread, after the bars are shown.</summary>
    public void Start()
    {
        if (!_settings.NotificationArea)
        {
            _logger.LogInformation("Notification area off (TopBar.NotificationArea)");
            return;
        }

        if (_host is not null)
        {
            return;
        }

        _dispatcher = Dispatcher.CurrentDispatcher;
        _store = new TrayIconStore();
        var host = new NotifyAreaHost(OnTrayData, OnHostLog, _buttons.Receive);
        host.Tick += OnTick;
        host.IconsLost += OnIconsLost;
        try
        {
            host.Start(TaskbarRect());
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Notification area not available");
            return;
        }

        _host = host;
        _lastAskUtc = DateTime.UtcNow;
        var asked = NotifyAreaHost.AskApplicationsForIcons();
        _logger.LogInformation("Notification area hosted (window 0x{Hwnd:X}, Explorer's taskbar 0x{Explorer:X}); {Count} windows asked for their icons",
            host.Handle, NotifyAreaHost.FindExplorerTray(), asked);
    }

    /// <summary>Where applications that ask for their icon's position place their pop-ups (screen pixels).</summary>
    public void SetIconAnchor(PixelRect rect)
    {
        if (_host is not null)
        {
            _host.IconAnchor = rect;
        }
    }

    /// <summary>A click on an icon, forwarded to its app like Explorer does. Screen point in pixels.</summary>
    public void Click(TrayIconViewModel icon, MouseButton button, bool doubleClick, Point screen)
    {
        if (!IsAlive(icon))
        {
            return;
        }

        var sent = button switch
        {
            MouseButton.Left when doubleClick => Post(icon, screen, WM_LBUTTONDBLCLK, WM_LBUTTONUP),
            MouseButton.Left => Post(icon, screen, WM_LBUTTONDOWN, WM_LBUTTONUP)
                && (icon.Icon.Version < 3 || Post(icon, screen, NIN_SELECT)),
            MouseButton.Right => Post(icon, screen, WM_RBUTTONDOWN, WM_RBUTTONUP)
                && (icon.Icon.Version < 3 || Post(icon, screen, WM_CONTEXTMENU)),
            MouseButton.Middle => Post(icon, screen, WM_MBUTTONDOWN, WM_MBUTTONUP),
            _ => true,
        };
        _logger.LogDebug("Tray icon {Button}{Double} click: {Tip} (version {Version}, sent: {Sent})",
            button, doubleClick ? " double" : string.Empty, icon.Tip, icon.Icon.Version, sent);
    }

    /// <summary>The pointer moves over an icon (apps refresh their tooltip on it).</summary>
    public void Hover(TrayIconViewModel icon, Point screen) => Post(icon, screen, WM_MOUSEMOVE);

    /// <summary>Gives the notification area back to Explorer and empties the list. UI thread.</summary>
    public void Stop()
    {
        var host = _host;
        if (host is null)
        {
            return;
        }

        _host = null;
        host.Dispose();
        _bySerial.Clear();
        Icons.Clear();
        UpdateHasIcons();
        _logger.LogInformation("Notification area given back to Explorer");
    }

    /// <summary>Starts or stops according to <see cref="TopBarSettings.NotificationArea"/>. UI thread.</summary>
    public void Apply()
    {
        if (_settings.NotificationArea)
        {
            Start();
        }
        else
        {
            Stop();
        }
    }

    public void Dispose()
    {
        var host = _host;
        _host = null;
        host?.Dispose();
    }

    private static bool Post(TrayIconViewModel vm, Point screen, params uint[] messages)
    {
        var icon = vm.Icon;
        var x = (int)Math.Round(screen.X);
        var y = (int)Math.Round(screen.Y);
        foreach (var message in messages)
        {
            if (!NotifyAreaHost.PostIconMessage(icon.Hwnd, icon.CallbackMessage, icon.Id, icon.Version, message, x, y))
            {
                return false;
            }
        }

        return true;
    }

    private bool IsAlive(TrayIconViewModel vm)
    {
        if (NotifyAreaHost.IsWindow(vm.Icon.Hwnd))
        {
            return true;
        }

        // The app exited without removing its icon: drop it, as Explorer does on hover.
        foreach (var icon in _store.RemoveWhere(i => i.Serial == vm.Serial))
        {
            Remove(icon.Serial);
        }

        _logger.LogInformation("Tray icon of a closed app removed: {Tip}", vm.Tip);
        return false;
    }

    // ----- Host thread -----

    private bool OnTrayData(ReadOnlySpan<byte> data)
    {
        if (!TrayMessage.TryParse(data, out var message))
        {
            return false;
        }

        var (success, change) = _store.Apply(message);
        if (change is null)
        {
            return success;
        }

        // The app may destroy its icon as soon as this call returns: copy it now.
        var image = change.IconChanged && message.Flags.HasFlag(NotifyIconFlags.Icon) ? NotifyAreaHost.CopyIcon(message.Icon) : 0;
        if (change.Kind != TrayChangeKind.Updated)
        {
            _logger.LogDebug("Tray icon {Kind}: {Tip} ({Process}, id {Id}{Guid})", change.Kind, change.Icon.Tip,
                ProcessName(change.Icon.Hwnd), change.Icon.Id, change.Icon.Guid is { } g ? $", {g}" : string.Empty);
        }

        _dispatcher!.BeginInvoke(() => Show(change, image));
        return success;
    }

    private void OnTick()
    {
        if (_pendingAsk is { } reason && DateTime.UtcNow - _lastAskUtc >= MinAskInterval)
        {
            AskAgain(reason);
        }

        RemoveDeadIcons();
    }

    private void RemoveDeadIcons()
    {
        var removed = _store.RemoveWhere(i => !NotifyAreaHost.IsWindow(i.Hwnd));
        if (removed.Count == 0)
        {
            return;
        }

        _logger.LogInformation("{Count} tray icon(s) of closed apps removed", removed.Count);
        _dispatcher!.BeginInvoke(() =>
        {
            foreach (var icon in removed)
            {
                Remove(icon.Serial);
            }
        });
    }

    // Some icon changes may have gone to Explorer only: the apps add their icons again (the
    // known ones are just refreshed). Not more often than MinAskInterval: later, on a tick.
    private void OnIconsLost(string reason)
    {
        if (DateTime.UtcNow - _lastAskUtc < MinAskInterval)
        {
            _pendingAsk = reason;
            _logger.LogDebug("Notification area: {Reason}, apps will be asked again shortly", reason);
            return;
        }

        AskAgain(reason);
    }

    private void AskAgain(string reason)
    {
        _pendingAsk = null;
        _lastAskUtc = DateTime.UtcNow;
        var asked = NotifyAreaHost.AskApplicationsForIcons();
        _logger.LogInformation("Notification area: {Reason}; {Count} windows asked for their icons again", reason, asked);
    }

    private void OnHostLog(string message, Exception? error)
    {
        if (error is null)
        {
            _logger.LogInformation("{Message}", message);
        }
        else
        {
            _logger.LogError(error, "{Message}", message);
        }
    }

    // ----- UI thread -----

    private void Show(TrayChange change, nint image)
    {
        try
        {
            TrayIconViewModel? vm;
            switch (change.Kind)
            {
                case TrayChangeKind.Added:
                    vm = new TrayIconViewModel(change.Icon, TopBarItems.TrayPin(TopBarItems.TrayKey(change.Icon.Guid, ProcessName(change.Icon.Hwnd), change.Icon.Id)));
                    vm.IsPinned = _layout.IsPinned(vm.PinId);
                    _bySerial[change.Icon.Serial] = vm;
                    Icons.Add(vm);
                    break;
                case TrayChangeKind.Updated when _bySerial.TryGetValue(change.Icon.Serial, out vm):
                    vm.Update(change.Icon);
                    break;
                case TrayChangeKind.Removed:
                    Remove(change.Icon.Serial);
                    return;
                default:
                    return;
            }

            if (change.IconChanged)
            {
                vm.Image = ToImage(image);
            }

            UpdateHasIcons();
        }
        finally
        {
            NotifyAreaHost.DestroyIcon(image);
        }
    }

    private void Remove(long serial)
    {
        if (_bySerial.Remove(serial, out var vm))
        {
            Icons.Remove(vm);
            UpdateHasIcons();
        }
    }

    private void UpdateHasIcons() => HasIcons = Icons.Any(i => i.IsInList);

    /// <summary>The running icon pinned to the bar as <paramref name="pinId"/>, if any.</summary>
    public TrayIconViewModel? FindPinned(string pinId) => Icons.FirstOrDefault(i => i.PinId == pinId);

    private ImageSource? ToImage(nint icon)
    {
        if (icon == 0)
        {
            return null;
        }

        try
        {
            var image = Imaging.CreateBitmapSourceFromHIcon(icon, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
            image.Freeze();
            return image;
        }
        catch (Exception ex)
        {
            _logger.LogDebug(ex, "Unreadable tray icon image");
            return null;
        }
    }

    private static string ProcessName(nint hwnd)
    {
        var path = WindowInfo.GetProcessPath(WindowInfo.GetProcessId(hwnd));
        return string.IsNullOrEmpty(path) ? "?" : Path.GetFileName(path);
    }

    // The rectangle apps see as the taskbar's: the top bar on the primary monitor.
    private static PixelRect TaskbarRect()
    {
        var primary = Monitors.GetAll().FirstOrDefault(m => m.IsPrimary);
        if (primary is null)
        {
            return new PixelRect(0, 0, 0, 0);
        }

        var thickness = (int)Math.Round(Views.TopBarWindow.BarHeight * primary.Dpi / 96.0);
        return new PixelRect(primary.Bounds.Left, primary.Bounds.Top, primary.Bounds.Right, primary.Bounds.Top + thickness);
    }
}

/// <summary>One icon of the notification area.</summary>
public sealed partial class TrayIconViewModel : ObservableObject
{
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsVisible), nameof(IsInList))]
    private ImageSource? _image;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasTip))]
    private string _tip = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsVisible), nameof(IsInList))]
    private bool _isHidden;

    /// <summary>Pinned to the top bar: shown there instead of in the list.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsInList))]
    private bool _isPinned;

    public TrayIconViewModel(TrayIcon icon, string pinId)
    {
        PinId = pinId;
        Icon = icon;
        Update(icon);
    }

    public TrayIcon Icon { get; private set; }

    public long Serial => Icon.Serial;

    public bool HasTip => Tip.Length > 0;

    /// <summary>Shown in the list: not hidden by its app, with an image, not one of Explorer's system icons.</summary>
    public bool IsVisible => !IsHidden && Image is not null && !Icon.IsShellSystemIcon;

    /// <summary>Shown in the list behind the chevron (visible and not pinned to the bar).</summary>
    public bool IsInList => IsVisible && !IsPinned;

    /// <summary>Id of this icon in the top bar layout (stable across restarts).</summary>
    public string PinId { get; }

    public void Update(TrayIcon icon)
    {
        Icon = icon;
        Tip = icon.Tip;
        IsHidden = icon.IsHidden;
    }
}
