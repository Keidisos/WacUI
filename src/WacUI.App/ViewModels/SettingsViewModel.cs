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
using WacUI.Services;

namespace WacUI.ViewModels;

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

    // ----- Window -----

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsGeneral), nameof(IsMenuBar), nameof(IsClock), nameof(IsDock), nameof(IsAbout))]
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
            new("menubar", "Barre de menus", ""),
            new("clock", "Horloge", ""),
            new("dock", "Dock", ""),
            new("about", "WacUI", ""),
        ];
        _selectedSection = Sections[0];
        Load(_service.Snapshot());
    }

    public IReadOnlyList<SettingsSection> Sections { get; }

    public bool IsGeneral => SelectedSection.Key == "general";

    public bool IsMenuBar => SelectedSection.Key == "menubar";

    public bool IsClock => SelectedSection.Key == "clock";

    public bool IsDock => SelectedSection.Key == "dock";

    public bool IsAbout => SelectedSection.Key == "about";

    /// <summary>A custom format replaces the clock options.</summary>
    public bool HasCustomFormat => !string.IsNullOrWhiteSpace(CustomFormat);

    public string Version => $"Version {AppInfo.DisplayVersion}";

    public string SettingsFile => _paths.SettingsFile;

    public string LogsDirectory => _paths.LogsDirectory;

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
            case nameof(DockIconSize) when DockMagnifiedSize < DockIconSize:
                DockMagnifiedSize = DockIconSize;
                break;
            case nameof(SelectedSection) or nameof(StatusText) or nameof(ClockPreview) or nameof(CustomFormatError)
                or nameof(HasCustomFormat) or nameof(IsGeneral) or nameof(IsMenuBar) or nameof(IsClock)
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
        settings.TopBar.AutoHide = TopBarAutoHide;
        settings.TopBar.AllMonitors = TopBarAllMonitors;
        settings.TopBar.NotificationArea = NotificationArea;
        settings.Clock = BuildClock();
        settings.Dock.IconSize = DockIconSize;
        settings.Dock.Magnification = DockMagnification;
        settings.Dock.MagnifiedSize = Math.Max(DockMagnifiedSize, DockIconSize);
        settings.Dock.AutoHide = DockAutoHide;
        settings.Dock.AllMonitors = DockAllMonitors;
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
            Process.Start(new ProcessStartInfo("explorer.exe", arguments) { UseShellExecute = true });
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
