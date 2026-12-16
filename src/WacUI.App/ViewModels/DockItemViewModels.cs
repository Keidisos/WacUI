using System.Windows.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using WacUI.Core.Dock;

namespace WacUI.ViewModels;

/// <summary>Anything shown in the Dock (apps, separator, Recycle Bin).</summary>
public abstract partial class DockItemViewModel : ObservableObject
{
    [ObservableProperty]
    private string _name = string.Empty;

    [ObservableProperty]
    private ImageSource? _icon;

    /// <summary>First letter, drawn while the icon loads or when the shell has none.</summary>
    public string Initial => string.IsNullOrEmpty(Name) ? "?" : Name[..1].ToUpperInvariant();

    partial void OnNameChanged(string value) => OnPropertyChanged(nameof(Initial));
}

public sealed partial class DockAppItemViewModel : DockItemViewModel
{
    [ObservableProperty]
    private bool _isRunning;

    [ObservableProperty]
    private bool _isPinned;

    /// <summary>Bouncing while the app starts.</summary>
    [ObservableProperty]
    private bool _isLaunching;

    /// <summary>Being dragged off the Dock: dropping it now removes it.</summary>
    [ObservableProperty]
    private bool _isDraggedOff;

    /// <summary>Number of its notifications in the notification center ("" for none, "99+").</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasBadge))]
    private string _badge = string.Empty;

    /// <summary>Progress shown on its taskbar button.</summary>
    [ObservableProperty]
    private TaskbarProgress _progress;

    /// <summary>Overlay icon shown on its taskbar button (status, unread count...).</summary>
    [ObservableProperty]
    private ImageSource? _overlay;

    public bool HasBadge => Badge.Length > 0;

    public DockAppItemViewModel(DockApp app)
    {
        Key = app.Key;
        Update(app);
    }

    public AppKey Key { get; private set; }

    public PinnedApp? Pin { get; private set; }

    /// <summary>Its windows, when running (a new value each time they change).</summary>
    [ObservableProperty]
    private RunningApp? _running;

    /// <summary>Parsing names to try, in order, for the icon.</summary>
    public string?[] IconCandidates { get; private set; } = [];

    public void Update(DockApp app)
    {
        Key = app.Key;
        Pin = app.Pin;
        Running = app.Running;
        IsPinned = app.IsPinned;
        IsRunning = app.IsRunning;
        if (IsRunning)
        {
            IsLaunching = false;
        }

        var aumidItem = app.Key.AppUserModelId is { } aumid ? $@"shell:AppsFolder\{aumid}" : null;
        IconCandidates = Pin is not null
            ? [Pin.LaunchPath, aumidItem, Pin.TargetPath]
            : [aumidItem, app.Key.ExePath];
    }
}

public sealed class DockSeparatorViewModel : DockItemViewModel;

public sealed partial class DockTrashItemViewModel : DockItemViewModel
{
    [ObservableProperty]
    private bool _isEmpty = true;

    public DockTrashItemViewModel()
    {
        Name = "Corbeille";
    }
}

/// <summary>Opens the Launchpad (first Dock item, before the pins).</summary>
public sealed class DockLaunchpadItemViewModel : DockItemViewModel
{
    public DockLaunchpadItemViewModel()
    {
        Name = "Launchpad";
    }
}
