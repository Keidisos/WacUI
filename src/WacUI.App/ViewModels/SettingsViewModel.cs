using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;
using WacUI.Core;
using WacUI.Core.Clock;
using WacUI.Core.Settings;
using WacUI.Core.TopBar;
using WacUI.Services;
using WacUI.Themes;

namespace WacUI.ViewModels;

/// <summary>An item of the menu bar, shown or hidden from Settings.</summary>
public sealed partial class TopBarItemToggle(string id, string label, Action<string, bool> apply) : ObservableObject
{
    private bool _applying;

    [ObservableProperty]
    private bool _isShown;

    public string Id { get; } = id;

    public string Label { get; } = label;

    internal void Sync(bool shown)
    {
        _applying = true;
        IsShown = shown;
        _applying = false;
    }

    partial void OnIsShownChanged(bool value)
    {
        if (!_applying)
        {
            apply(Id, value);
        }
    }
}

/// <summary>A page of the settings window.</summary>
public sealed record SettingsSection(string Key, string Title, string Glyph);

/// <summary>
/// The settings window. Every change is applied on its own, a moment after the last edit
/// (sliders and typing do not rebuild the bars at each step).
/// </summary>
public sealed partial class SettingsViewModel : ObservableObject
{
    private static readonly TimeSpan ApplyDelay = TimeSpan.FromMilliseconds(400);

    private readonly SettingsService _service;
    private readonly AutoStartService _autoStart;
    private readonly AppLifetime _lifetime;
    private readonly AppPaths _paths;
    private readonly TopBarLayoutService _topBarLayout;
    private readonly ILogger<SettingsViewModel> _logger;
    private readonly DispatcherTimer _applyTimer;
    private bool _loading;

    // ----- General -----

    [ObservableProperty]
    private bool _startWithWindows;

    [ObservableProperty]
    private bool _hideWindowsTaskbar;

    // ----- Appearance -----

    [ObservableProperty]
    private int _blurIntensity;

    [ObservableProperty]
    private int _tintOpacity;

    // ----- Menu bar -----

    [ObservableProperty]
    private bool _topBarAutoHide;

    [ObservableProperty]
    private bool _topBarAllMonitors;

    [ObservableProperty]
    private bool _notificationArea;

    // ----- Clock -----

    [ObservableProperty]
    private bool _use24Hour;

    [ObservableProperty]
    private bool _showSeconds;

    [ObservableProperty]
    private bool _showWeekday;

    [ObservableProperty]
    private bool _showDate;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasCustomFormat))]
    private string _customFormat = string.Empty;

    [ObservableProperty]
    private string _clockPreview = string.Empty;

    [ObservableProperty]
    private string _customFormatError = string.Empty;

    // ----- Dock -----

    [ObservableProperty]
    private int _dockIconSize;

    [ObservableProperty]
    private bool _dockMagnification;

    [ObservableProperty]
    private int _dockMagnifiedSize;

    [ObservableProperty]
    private bool _dockAutoHide;

    [ObservableProperty]
    private bool _dockAllMonitors;

    [ObservableProperty]
    private bool _dockWindowPreviews;

    [ObservableProperty]
    private bool _dockBadges;

    // ----- Window -----

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsGeneral), nameof(IsAppearance), nameof(IsMenuBar), nameof(IsClock), nameof(IsDock), nameof(IsAbout))]
    private SettingsSection _selectedSection;

    [ObservableProperty]
    private string _statusText = string.Empty;

    public SettingsViewModel(
        SettingsService service,
        AutoStartService autoStart,
        AppLifetime lifetime,
        AppPaths paths,
        TopBarLayoutService topBarLayout,
        ILogger<SettingsViewModel> logger)
    {
        _service = service;
        _autoStart = autoStart;
        _lifetime = lifetime;
        _paths = paths;
        _topBarLayout = topBarLayout;
        _logger = logger;
        _applyTimer = new DispatcherTimer { Interval = ApplyDelay };
        _applyTimer.Tick += (_, _) =>
        {
            _applyTimer.Stop();
            Apply();
        };

        Sections =
        [
            new("general", "Général", ""),
            new("appearance", "Apparence", "\uE771"),
            new("menubar", "Barre de menus", ""),
            new("clock", "Horloge", ""),
            new("dock", "Dock", ""),
            new("about", "WacUI", ""),
        ];
        TopBarItemToggles =
        [
            new(TopBarItems.AppName, "Nom de l'application active", ShowTopBarItem),
            new(TopBarItems.Tray, "Flèche des icônes en arrière-plan", ShowTopBarItem),
            new(TopBarItems.ControlCenter, "Centre de contrôle", ShowTopBarItem),
            new(TopBarItems.Network, "Réseau", ShowTopBarItem),
            new(TopBarItems.Bluetooth, "Bluetooth", ShowTopBarItem),
            new(TopBarItems.Sound, "Son", ShowTopBarItem),
            new(TopBarItems.Battery, "Batterie", ShowTopBarItem),
            new(TopBarItems.Clock, "Horloge", ShowTopBarItem),
            new(TopBarItems.Notifications, "Notifications", ShowTopBarItem),
            new(TopBarItems.Power, "Alimentation", ShowTopBarItem),
        ];
        SyncTopBarItems();
        _topBarLayout.Changed += OnTopBarLayoutChanged;
        _selectedSection = Sections[0];
        Load(_service.Snapshot());
    }

    public IReadOnlyList<SettingsSection> Sections { get; }

    /// <summary>The items of the menu bar that can be hidden (the WacUI menu always stays).</summary>
    public IReadOnlyList<TopBarItemToggle> TopBarItemToggles { get; }

    public bool IsGeneral => SelectedSection.Key == "general";

    public bool IsAppearance => SelectedSection.Key == "appearance";

    public bool IsMenuBar => SelectedSection.Key == "menubar";

    /// <summary>The Windows material is drawn (transparency effects on): the appearance settings apply.</summary>
    public bool GlassAvailable => Glass.IsEnabled;

    public bool IsClock => SelectedSection.Key == "clock";

    public bool IsDock => SelectedSection.Key == "dock";

    public bool IsAbout => SelectedSection.Key == "about";

    /// <summary>A custom format replaces the clock options.</summary>
    public bool HasCustomFormat => !string.IsNullOrWhiteSpace(CustomFormat);

    public string Version => $"Version {AppInfo.DisplayVersion}";

    public string SettingsFile => _paths.SettingsFile;

    public string LogsDirectory => _paths.LogsDirectory;

    /// <summary>The window is closing: stop following the shared menu bar layout.</summary>
    public void Detach() => _topBarLayout.Changed -= OnTopBarLayoutChanged;

    /// <summary>Applies a pending change at once (window closing).</summary>
    public void Flush()
    {
        if (_applyTimer.IsEnabled)
        {
            _applyTimer.Stop();
            Apply();
        }
    }

    protected override void OnPropertyChanged(PropertyChangedEventArgs e)
    {
        base.OnPropertyChanged(e);
        if (_loading)
        {
            return;
        }

        switch (e.PropertyName)
        {
            case nameof(StartWithWindows):
                // The registry is its own store: written at once.
                if (!_autoStart.Set(StartWithWindows))
                {
                    StatusText = "Impossible de modifier le démarrage automatique.";
                }

                return;
            case nameof(BlurIntensity) or nameof(TintOpacity):
                // Seen at once on the bars and the Dock; saved a moment after the slider stops.
                _service.PreviewAppearance(BlurIntensity, TintOpacity);
                break;
            case nameof(DockIconSize) when DockMagnifiedSize < DockIconSize:
                DockMagnifiedSize = DockIconSize;
                break;
            case nameof(SelectedSection) or nameof(StatusText) or nameof(ClockPreview) or nameof(CustomFormatError)
                or nameof(HasCustomFormat) or nameof(IsGeneral) or nameof(IsAppearance) or nameof(IsMenuBar) or nameof(IsClock)
                or nameof(IsDock) or nameof(IsAbout):
                return;
        }

        UpdateClockPreview();
        _applyTimer.Stop();
        _applyTimer.Start();
    }

    private void Load(AppSettings settings)
    {
        _loading = true;
        try
        {
            StartWithWindows = _autoStart.IsEnabled;
            HideWindowsTaskbar = settings.Taskbar.HideWindowsTaskbar;
            BlurIntensity = settings.Appearance.BlurIntensity;
            TintOpacity = settings.Appearance.TintOpacity;
            TopBarAutoHide = settings.TopBar.AutoHide;
            TopBarAllMonitors = settings.TopBar.AllMonitors;
            NotificationArea = settings.TopBar.NotificationArea;
            Use24Hour = settings.Clock.Use24Hour;
            ShowSeconds = settings.Clock.ShowSeconds;
            ShowWeekday = settings.Clock.ShowWeekday;
            ShowDate = settings.Clock.ShowDate;
            CustomFormat = settings.Clock.CustomFormat ?? string.Empty;
            DockIconSize = settings.Dock.IconSize;
            DockMagnification = settings.Dock.Magnification;
            DockMagnifiedSize = settings.Dock.MagnifiedSize;
            DockAutoHide = settings.Dock.AutoHide;
            DockAllMonitors = settings.Dock.AllMonitors;
            DockWindowPreviews = settings.Dock.WindowPreviews;
            DockBadges = settings.Dock.Badges;
        }
        finally
        {
            _loading = false;
        }

        UpdateClockPreview();
    }

    private AppSettings Build()
    {
        var settings = _service.Snapshot();
        settings.Taskbar.HideWindowsTaskbar = HideWindowsTaskbar;
        settings.Appearance.BlurIntensity = AppearanceSettings.Clamp(BlurIntensity);
        settings.Appearance.TintOpacity = AppearanceSettings.Clamp(TintOpacity);
        settings.TopBar.AutoHide = TopBarAutoHide;
        settings.TopBar.AllMonitors = TopBarAllMonitors;
        settings.TopBar.NotificationArea = NotificationArea;
        settings.Clock = BuildClock();
        settings.Dock.IconSize = DockIconSize;
        settings.Dock.Magnification = DockMagnification;
        settings.Dock.MagnifiedSize = Math.Max(DockMagnifiedSize, DockIconSize);
        settings.Dock.AutoHide = DockAutoHide;
        settings.Dock.AllMonitors = DockAllMonitors;
        settings.Dock.WindowPreviews = DockWindowPreviews;
        settings.Dock.Badges = DockBadges;
        return settings;
    }

    private ClockSettings BuildClock() => new()
    {
        Use24Hour = Use24Hour,
        ShowSeconds = ShowSeconds,
        ShowWeekday = ShowWeekday,
        ShowDate = ShowDate,
        CustomFormat = string.IsNullOrWhiteSpace(CustomFormat) ? null : CustomFormat.Trim(),
    };

    private void UpdateClockPreview()
    {
        var clock = BuildClock();
        var now = DateTime.Now;
        CustomFormatError = string.Empty;
        if (clock.CustomFormat is { } format)
        {
            try
            {
                _ = now.ToString(format, CultureInfo.CurrentCulture);
            }
            catch (FormatException)
            {
                CustomFormatError = "Format non valide : l'horloge utilise les options ci-dessus.";
            }
        }

        ClockPreview = ClockFormatter.Format(now, clock, CultureInfo.CurrentCulture);
    }

    private void Apply()
    {
        try
        {
            _service.Apply(Build());
            StatusText = string.Empty;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Could not apply the settings");
            StatusText = "Les réglages n'ont pas pu être appliqués (voir les journaux).";
        }
    }

    [RelayCommand]
    private void RestartWacUI()
    {
        Flush();
        _lifetime.Restart("the settings window");
    }

    [RelayCommand]
    private void QuitWacUI()
    {
        Flush();
        _lifetime.Quit("the settings window");
    }

    [RelayCommand]
    private void OpenSettingsFile() => OpenInShell(_paths.SettingsFile, select: true);

    [RelayCommand]
    private void OpenLogs() => OpenInShell(_paths.LogsDirectory, select: false);

    private void ShowTopBarItem(string id, bool shown)
    {
        var layout = _topBarLayout.Layout;
        _topBarLayout.Update(shown ? TopBarLayouts.Show(layout, id) : TopBarLayouts.Hide(layout, id));
    }

    private void OnTopBarLayoutChanged(object? sender, EventArgs e) => SyncTopBarItems();

    private void SyncTopBarItems()
    {
        var hidden = _topBarLayout.Layout.Hidden;
        foreach (var toggle in TopBarItemToggles)
        {
            toggle.Sync(!hidden.Contains(toggle.Id));
        }
    }

    [RelayCommand]
    private void ResetTopBarLayout()
    {
        _topBarLayout.Reset();
        StatusText = "Disposition de la barre de menus rétablie.";
    }

    [RelayCommand]
    private void ResetDefaults()
    {
        _applyTimer.Stop();
        var defaults = new AppSettings();
        Load(defaults);
        _service.Apply(defaults);
        StatusText = "Réglages par défaut rétablis.";
        _logger.LogInformation("Settings reset to the defaults");
    }

    private void OpenInShell(string path, bool select)
    {
        try
        {
            // Explorer shows the file selected in its folder, or opens the folder.
            var arguments = select ? $"/select,\"{path}\"" : $"\"{path}\"";
            // Full path: never an explorer.exe found elsewhere first.
            var explorer = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe");
            Process.Start(new ProcessStartInfo(explorer, arguments) { UseShellExecute = true })?.Dispose();
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Could not open {Path}", path);
        }

        if (!File.Exists(path) && !Directory.Exists(path))
        {
            StatusText = $"Introuvable : {path}";
        }
    }
}
