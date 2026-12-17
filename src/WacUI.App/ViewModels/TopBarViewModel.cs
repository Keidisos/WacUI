using System.Globalization;
using System.Windows;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;
using WacUI.Core.Clock;
using WacUI.Core.Session;
using WacUI.Core.Settings;
using WacUI.Services;

namespace WacUI.ViewModels;

public sealed partial class TopBarViewModel : ObservableObject, IDisposable
{
    private readonly ClockService _clock;
    private readonly ClockSettings _clockSettings;
    private readonly ForegroundAppService _foreground;
    private readonly ISessionActions _sessionActions;
    private readonly DialogService _dialogs;
    private readonly AppLifetime _lifetime;
    private readonly AppLauncher _launcher;
    private readonly ILogger<TopBarViewModel> _logger;
    private readonly Action _unsubscribe;

    [ObservableProperty]
    private string _activeAppName = string.Empty;

    [ObservableProperty]
    private string _clockText = string.Empty;

    [ObservableProperty]
    private string _clockTooltip = string.Empty;

    [ObservableProperty]
    private bool _isMenuOpen;

    [ObservableProperty]
    private bool _isCalendarOpen;

    [ObservableProperty]
    private bool _isTrayOpen;

    [ObservableProperty]
    private bool _isPowerOpen;

    public TopBarViewModel(
        ClockService clock,
        AppSettings settings,
        ForegroundAppService foreground,
        ISessionActions sessionActions,
        DialogService dialogs,
        AppLifetime lifetime,
        CalendarViewModel calendar,
        BluetoothViewModel bluetooth,
        NetworkViewModel network,
        SoundViewModel sound,
        BatteryViewModel battery,
        NotificationAreaService tray,
        NotificationsViewModel notifications,
        ControlCenterViewModel controlCenter,
        SettingsLauncher settingsLauncher,
        AppLauncher launcher,
        ILogger<TopBarViewModel> logger)
    {
        _clock = clock;
        _clockSettings = settings.Clock;
        _foreground = foreground;
        _sessionActions = sessionActions;
        _dialogs = dialogs;
        _lifetime = lifetime;
        _launcher = launcher;
        _logger = logger;
        Calendar = calendar;
        Bluetooth = bluetooth;
        Network = network;
        Sound = sound;
        Battery = battery;
        Tray = tray;
        Notifications = notifications;
        ControlCenter = controlCenter;

        // One drop-down at a time, as in the macOS menu bar.
        Bluetooth.PropertyChanged += (_, e) => OnPanelChanged(e, nameof(BluetoothViewModel.IsOpen), Bluetooth.IsOpen, Bluetooth);
        Network.PropertyChanged += (_, e) => OnPanelChanged(e, nameof(NetworkViewModel.IsOpen), Network.IsOpen, Network);
        Sound.PropertyChanged += (_, e) => OnPanelChanged(e, nameof(SoundViewModel.IsOpen), Sound.IsOpen, Sound);
        Battery.PropertyChanged += (_, e) => OnPanelChanged(e, nameof(BatteryViewModel.IsOpen), Battery.IsOpen, Battery);
        Notifications.PropertyChanged += (_, e) => OnPanelChanged(e, nameof(NotificationsViewModel.IsOpen), Notifications.IsOpen, Notifications);
        ControlCenter.PropertyChanged += (_, e) => OnPanelChanged(e, nameof(ControlCenterViewModel.IsOpen), ControlCenter.IsOpen, ControlCenter);

        EventHandler<DateTimeOffset> onTick = (_, now) => OnUiThread(() => UpdateClock(now));
        EventHandler<string> onForeground = (_, name) => ActiveAppName = name;
        // An icon's app showing its window or menu closes the list, as on the taskbar.
        EventHandler onActivated = (_, _) => IsTrayOpen = false;
        // The last icon pinned to the bar (or gone) leaves nothing to list.
        System.ComponentModel.PropertyChangedEventHandler onTrayChanged = (_, e) =>
        {
            if (e.PropertyName == nameof(NotificationAreaService.HasIcons) && !Tray.HasIcons)
            {
                IsTrayOpen = false;
            }
        };
        _clock.Tick += onTick;
        _foreground.Changed += onForeground;
        _foreground.WindowActivated += onActivated;
        Tray.PropertyChanged += onTrayChanged;
        // A link to Windows Settings in any panel: the panel has done its job.
        EventHandler onSettingsOpened = (_, _) => OnUiThread(CloseAllPopups);
        settingsLauncher.Opened += onSettingsOpened;
        _unsubscribe = () =>
        {
            _clock.Tick -= onTick;
            _foreground.Changed -= onForeground;
            _foreground.WindowActivated -= onActivated;
            Tray.PropertyChanged -= onTrayChanged;
            settingsLauncher.Opened -= onSettingsOpened;
        };
    }

    public CalendarViewModel Calendar { get; }

    public BluetoothViewModel Bluetooth { get; }

    public NetworkViewModel Network { get; }

    public SoundViewModel Sound { get; }

    public BatteryViewModel Battery { get; }

    /// <summary>Notification-area icons (shared by every top bar).</summary>
    public NotificationAreaService Tray { get; }

    public NotificationsViewModel Notifications { get; }

    public ControlCenterViewModel ControlCenter { get; }

    /// <summary>Call on the UI thread once the window exists.</summary>
    public void Start()
    {
        UpdateClock(_clock.Now);
        _clock.Start(_clockSettings.ShowSeconds);
        _foreground.Start();
        ActiveAppName = _foreground.CurrentName;
        _ = Network.InitializeAsync();
        _ = Bluetooth.InitializeAsync();
        _ = Notifications.InitializeAsync();
        _ = ControlCenter.InitializeAsync();
    }

    partial void OnIsTrayOpenChanged(bool value)
    {
        if (value)
        {
            CloseAllExcept(Tray);
        }
    }

    partial void OnIsMenuOpenChanged(bool value)
    {
        if (value)
        {
            CloseAllExcept(this);
            IsCalendarOpen = false;
            IsPowerOpen = false;
        }
    }

    private void OnPanelChanged(System.ComponentModel.PropertyChangedEventArgs e, string property, bool isOpen, object panel)
    {
        if (e.PropertyName == property && isOpen)
        {
            CloseAllExcept(panel);
        }
    }

    /// <summary>Closes the status panels other than <paramref name="keep"/> (and the menu/calendar unless keep is this).</summary>
    private void CloseAllExcept(object keep)
    {
        if (keep != this)
        {
            IsMenuOpen = false;
            IsCalendarOpen = false;
            IsPowerOpen = false;
        }

        if (keep != Bluetooth)
        {
            Bluetooth.IsOpen = false;
        }

        if (keep != Network)
        {
            Network.IsOpen = false;
        }

        if (keep != Sound)
        {
            Sound.IsOpen = false;
        }

        if (keep != Battery)
        {
            Battery.IsOpen = false;
        }

        if (keep != Tray)
        {
            IsTrayOpen = false;
        }

        if (keep != Notifications)
        {
            Notifications.IsOpen = false;
        }

        if (keep != ControlCenter)
        {
            ControlCenter.IsOpen = false;
        }
    }

    public void CloseAllPopups()
    {
        IsMenuOpen = false;
        IsCalendarOpen = false;
        IsPowerOpen = false;
        Bluetooth.IsOpen = false;
        Network.IsOpen = false;
        Sound.IsOpen = false;
        Battery.IsOpen = false;
        IsTrayOpen = false;
        Notifications.IsOpen = false;
        ControlCenter.IsOpen = false;
    }

    partial void OnIsCalendarOpenChanged(bool value)
    {
        if (value)
        {
            CloseAllExcept(this);
            IsMenuOpen = false;
            IsPowerOpen = false;
            Calendar.ShowToday();
        }
    }

    partial void OnIsPowerOpenChanged(bool value)
    {
        if (value)
        {
            CloseAllExcept(this);
            IsMenuOpen = false;
            IsCalendarOpen = false;
        }
    }

    [RelayCommand]
    private void ShowAbout()
    {
        IsMenuOpen = false;
        _dialogs.ShowAbout();
    }

    private bool CanRunSessionAction(SessionAction action) => _sessionActions.IsAvailable(action);

    [RelayCommand(CanExecute = nameof(CanRunSessionAction))]
    private void RunSessionAction(SessionAction action)
    {
        IsMenuOpen = false;
        IsPowerOpen = false;
        if (SessionActionInfo.RequiresConfirmation(action) && !_dialogs.ConfirmSessionAction(action))
        {
            _logger.LogInformation("Session action {Action} cancelled by the user", action);
            return;
        }
        _sessionActions.Execute(action);
    }

    [RelayCommand]
    private void OpenSettings()
    {
        IsMenuOpen = false;
        _dialogs.ShowSettings();
    }

    /// <summary>
    /// From the bar's context menu. Task Manager asks for elevation itself when Windows wants
    /// it; WacUI stays unelevated, and a cancelled prompt is only logged.
    /// </summary>
    [RelayCommand]
    private void OpenTaskManager() => _launcher.Open(System.IO.Path.Combine(Environment.SystemDirectory, "Taskmgr.exe"));

    [RelayCommand]
    private void RestartWacUI()
    {
        IsMenuOpen = false;
        _lifetime.Restart("the WacUI menu");
    }

    [RelayCommand]
    private void Quit()
    {
        IsMenuOpen = false;
        _lifetime.Quit("the WacUI menu");
    }

    private void UpdateClock(DateTimeOffset now)
    {
        var culture = CultureInfo.CurrentCulture;
        ClockText = ClockFormatter.Format(now.DateTime, _clockSettings, culture);
        var full = now.DateTime.ToString("D", culture);
        ClockTooltip = full.Length > 0 ? char.ToUpper(full[0], culture) + full[1..] : full;
    }

    private static void OnUiThread(Action action) =>
        Application.Current?.Dispatcher.BeginInvoke(action);

    /// <summary>
    /// Stops following the shared services. The services themselves are singletons, disposed
    /// with the host; the panels are disposed with the bar's DI scope.
    /// </summary>
    public void Dispose() => _unsubscribe();
}
