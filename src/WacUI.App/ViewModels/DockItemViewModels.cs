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

    /// <summary>Bouncing to draw attention (a notification came from the app, a download finished in a stack).</summary>
    [ObservableProperty]
    private bool _isAttention;

    private System.Windows.Threading.DispatcherTimer? _attentionTimer;

    /// <summary>Length of the attention bounce (two bounces after the Dock has slid in).</summary>
    public static readonly TimeSpan AttentionDuration = TimeSpan.FromMilliseconds(1700);

    /// <summary>Plays the attention bounce (again if it is still playing). UI thread.</summary>
    public void Attract()
    {
        IsAttention = false;
        IsAttention = true;
        if (_attentionTimer is null)
        {
            _attentionTimer = new System.Windows.Threading.DispatcherTimer { Interval = AttentionDuration };
            _attentionTimer.Tick += (_, _) =>
            {
                _attentionTimer.Stop();
                IsAttention = false;
            };
        }

        _attentionTimer.Stop();
        _attentionTimer.Start();
    }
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

/// <summary>What a stack's popup shows: a folder kept in the Dock, or the Recycle Bin.</summary>
public interface IDockStack
{
    string Name { get; }

    /// <summary>Its options (path, sort, display, view).</summary>
    DockStack Stack { get; }

    StackContents Contents { get; }

    /// <summary>The Recycle Bin: its items are restored or deleted, not opened.</summary>
    bool IsRecycleBin { get; }
}

/// <summary>
/// Anything shown as a stack: its options, its sorted contents, and its newest items piled up
/// on its Dock icon (Display = Stack), or its own icon.
/// </summary>
public abstract partial class DockPileItemViewModel : DockItemViewModel, IDockStack
{
    /// <summary>Its options as saved (path, sort, display, view).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowsLayers))]
    private DockStack _stack;

    /// <summary>Its contents, sorted (the first <see cref="DockStacks.MaxEntries"/>).</summary>
    [ObservableProperty]
    private StackContents _contents;

    /// <summary>Thumbnails of its first items, the first one on top (Display = Stack).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowsLayers))]
    private IReadOnlyList<ImageSource> _layers = [];

    protected DockPileItemViewModel(DockStack stack, StackContents contents)
    {
        _stack = stack;
        _contents = contents;
    }

    public abstract bool IsRecycleBin { get; }

    /// <summary>Piled-up items rather than its own icon (an empty stack shows its icon).</summary>
    public bool ShowsLayers => Stack.Display == StackDisplay.Stack && Layers.Count > 0;

    /// <summary>Counts the reads of its contents: only the latest one is shown.</summary>
    internal int Version { get; set; }

    /// <summary>The newest item, on top of the pile.</summary>
    public ImageSource? TopLayer => Layers.Count > 0 ? Layers[0] : null;

    public ImageSource? MiddleLayer => Layers.Count > 1 ? Layers[1] : null;

    public ImageSource? BottomLayer => Layers.Count > 2 ? Layers[2] : null;

    partial void OnLayersChanged(IReadOnlyList<ImageSource> value)
    {
        OnPropertyChanged(nameof(TopLayer));
        OnPropertyChanged(nameof(MiddleLayer));
        OnPropertyChanged(nameof(BottomLayer));
    }
}

/// <summary>
/// The Recycle Bin, at the end of the Dock: a stack of the deleted items, as on macOS. Its
/// icon is the bin's (empty or full), or its newest deleted items piled up (Display = Stack).
/// </summary>
public sealed partial class DockTrashItemViewModel : DockPileItemViewModel
{
    public const string FolderPath = "shell:RecycleBinFolder";

    /// <summary>Its options before the user changes them: the bin's own icon.</summary>
    public static readonly DockStack Defaults = new(FolderPath, Display: StackDisplay.Folder);

    [ObservableProperty]
    private bool _isEmpty = true;

    public DockTrashItemViewModel()
        : base(Defaults, new StackContents(true, [], 0))
    {
        Name = "Corbeille";
    }

    public override bool IsRecycleBin => true;
}

/// <summary>
/// A folder kept in the Dock (a "stack"), right of the separator: its newest items piled up,
/// or the folder's icon, and its contents shown above it on a click.
/// </summary>
public sealed class DockStackItemViewModel : DockPileItemViewModel
{
    public DockStackItemViewModel(DockStack stack)
        : base(stack, StackContents.Missing)
    {
        Name = System.IO.Path.GetFileName(stack.Path.TrimEnd('\\', '/')) is { Length: > 0 } name ? name : stack.Path;
    }

    public override bool IsRecycleBin => false;
}
/// <summary>Opens the Launchpad (first Dock item, before the pins).</summary>
public sealed class DockLaunchpadItemViewModel : DockItemViewModel
{
    public DockLaunchpadItemViewModel()
    {
        Name = "Launchpad";
    }
}
