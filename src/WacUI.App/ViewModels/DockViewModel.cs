using System.Collections.ObjectModel;
using System.IO;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using Microsoft.Extensions.Logging;
using WacUI.Core.Apps;
using WacUI.Core.Dock;
using WacUI.Core.Notifications;
using WacUI.Core.Settings;
using WacUI.Interop;
using WacUI.Services;

namespace WacUI.ViewModels;

/// <summary>Dock content and actions: pinned and running apps, separator, stacks, Recycle Bin.</summary>
public sealed partial class DockViewModel : ObservableObject
{
    private static readonly TimeSpan BounceTimeout = TimeSpan.FromSeconds(6);

    private readonly DockStore _store;
    private readonly RunningAppsService _running;
    private readonly ShellIconProvider _icons;
    private readonly AppLauncher _launcher;
    private readonly RecycleBinService _recycleBin;
    private int _trashIconVersion;
    private readonly AppNameResolver _names;
    private readonly INotificationService _notifications;
    private readonly TaskbarButtonsService _buttons;
    private readonly ToastWatcher _toasts;
    private readonly IDoNotDisturbService _doNotDisturb;
    private HashSet<uint>? _knownNotifications;
    private readonly Dictionary<Guid, string?> _knownFolders = [];
    private readonly ILogger<DockViewModel> _logger;
    private readonly DockSeparatorViewModel _separator = new();
    private DockLayout _layout = new();
    private IReadOnlyList<AppKey> _unpinnedOrder = [];

    public DockViewModel(
        DockStore store,
        AppSettings settings,
        RunningAppsService running,
        ShellIconProvider icons,
        AppLauncher launcher,
        RecycleBinService recycleBin,
        AppNameResolver names,
        INotificationService notifications,
        TaskbarButtonsService buttons,
        ToastWatcher toasts,
        IDoNotDisturbService doNotDisturb,
        ILogger<DockViewModel> logger)
    {
        _store = store;
        _running = running;
        _icons = icons;
        _launcher = launcher;
        _recycleBin = recycleBin;
        _names = names;
        _notifications = notifications;
        _buttons = buttons;
        _toasts = toasts;
        _doNotDisturb = doNotDisturb;
        _logger = logger;
        Settings = settings.Dock;
        ClampSizes();
    }

    /// <summary>The Dock settings changed (settings window): the Docks are rebuilt next.</summary>
    public void ApplySettings()
    {
        ClampSizes();
        OnPropertyChanged(nameof(IconSize));
        OnPropertyChanged(nameof(MagnifiedSize));
    }

    private void ClampSizes()
    {
        Settings.IconSize = Math.Clamp(Settings.IconSize, 24, 96);
        Settings.MagnifiedSize = Math.Clamp(Settings.MagnifiedSize, Settings.IconSize, 160);
    }

    public DockSettings Settings { get; }

    public double IconSize => Settings.IconSize;

    public double MagnifiedSize => Settings.Magnification ? Settings.MagnifiedSize : Settings.IconSize;

    public ObservableCollection<DockItemViewModel> Items { get; } = [];

    public DockTrashItemViewModel Trash { get; } = new();

    public DockLaunchpadItemViewModel Launchpad { get; } = new();

    /// <summary>Index in <see cref="Items"/> of the first pin (after the Launchpad button).</summary>
    public int FirstPinSlot => 1;

    public IEnumerable<DockAppItemViewModel> Apps => Items.OfType<DockAppItemViewModel>();

    private readonly Dictionary<object, int> _iconPixelRequests = [];

    public bool IsStarted { get; private set; }

    /// <summary>Call on the UI thread once the Dock window exists.</summary>
    /// <param name="iconPixels">Icon size to ask the shell for (magnified size at the screen scale).</param>
    public void Start(int iconPixels)
    {
        IsStarted = true;
        _ = _icons.SetIconPixelsAsync(iconPixels);
        _layout = _store.Load();
        if (!_layout.TaskbarImported)
        {
            var imported = TaskbarPins.Import(TaskbarPins.Folder, ShellItems.TryReadLink);
            _layout.Pinned.AddRange(imported.Where(p => !_layout.Pinned.Any(q => q.Key.Matches(p.Key))));
            _layout.TaskbarImported = true;
            _store.Save(_layout);
            _logger.LogInformation("Imported {Count} taskbar pin(s): {Names}", imported.Count, string.Join(", ", imported.Select(p => p.Name)));
        }

        _logger.LogInformation("Dock: {Count} pinned app(s) from {Path}", _layout.Pinned.Count, _store.FilePath);

        _running.Changed += (_, _) => Rebuild();
        _buttons.Changed += (_, _) => UpdateBadges();
        var dispatcher = Dispatcher.CurrentDispatcher;
        _notifications.Changed += (_, _) => dispatcher.BeginInvoke(OnNotificationsChanged);
        _ = _notifications.StartAsync();
        _toasts.Start();
        _recycleBin.Changed += (_, empty) => UpdateTrash(empty);
        StartTrashStack();
        _running.Start();
        _recycleBin.Start();
        UpdateTrash(_recycleBin.IsEmpty);
        StartStacks();
        Rebuild();
    }

    /// <summary>
    /// Icon size one Dock window needs (its magnified size at its monitor's scale). The icons are
    /// shared by every Dock: they are loaded at the largest size asked for, and reloaded when it
    /// changes (scale change, monitor plugged in) so they stay sharp.
    /// </summary>
    public void RequestIconPixels(object dock, int iconPixels)
    {
        _iconPixelRequests[dock] = iconPixels;
        SetIconPixels(_iconPixelRequests.Values.Max());
    }

    public void ReleaseIconPixels(object dock)
    {
        if (_iconPixelRequests.Remove(dock) && _iconPixelRequests.Count > 0)
        {
            SetIconPixels(_iconPixelRequests.Values.Max());
        }
    }

    private async void SetIconPixels(int iconPixels)
    {
        if (!await _icons.SetIconPixelsAsync(iconPixels))
        {
            return;
        }

        _logger.LogInformation("Dock icons reloaded at {Pixels} px", iconPixels);
        foreach (var vm in Apps.ToList())
        {
            vm.Icon = await _icons.GetIconAsync(vm.IconCandidates);
        }
        UpdateTrash(Trash.IsEmpty);
        if (Trash.Stack.Display == StackDisplay.Stack)
        {
            _ = RefreshTrashAsync(force: true);
        }

        foreach (var stack in _stackItems)
        {
            _icons.Invalidate(stack.Stack.Path);
            _ = RefreshStackAsync(stack, icon: true);
        }
    }

    // ----- Actions -----

    public void Click(DockAppItemViewModel item)
    {
        // Fresh window list: the action must match what is on screen right now.
        _running.Snapshot();
        var action = DockLogic.OnClick(item.Running, WindowInfo.GetForegroundWindow());
        _logger.LogDebug("Dock click on {Name}: {Action}", item.Name, action.Kind);
        switch (action.Kind)
        {
            case DockClickKind.Launch:
                Launch(item);
                break;
            case DockClickKind.Activate:
                if (!TopLevelWindows.Activate(action.Window))
                {
                    _logger.LogInformation("Windows refused to bring {Name} to the foreground", item.Name);
                }

                break;
            case DockClickKind.Minimize:
                TopLevelWindows.Minimize(action.Window);
                break;
        }
    }

    public void Launch(DockAppItemViewModel item)
    {
        var ok = item.Pin is not null ? _launcher.Launch(item.Pin) : _launcher.Launch(item.Key);
        if (!ok || item.IsRunning)
        {
            return;
        }

        // Bounce until a window shows up (Update clears it) or the timeout.
        item.IsLaunching = true;
        var timer = new DispatcherTimer { Interval = BounceTimeout };
        timer.Tick += (_, _) =>
        {
            timer.Stop();
            item.IsLaunching = false;
        };
        timer.Start();
    }

    public void CloseWindows(DockAppItemViewModel item)
    {
        foreach (var window in item.Running?.Windows ?? [])
        {
            TopLevelWindows.Close(window.Handle);
        }

        _logger.LogInformation("Close requested for {Name} ({Count} window(s))", item.Name, item.Running?.Windows.Count ?? 0);
    }

    /// <summary>The processes "End task" would end for this app now (none: the command is not offered).</summary>
    public IReadOnlyList<uint> EndTaskTargets(DockAppItemViewModel item) =>
        EndTask.SelectProcesses(
            (item.Running?.Windows ?? []).Select(w => TopLevelWindows.GetAppProcessId(w.Handle)).Select(pid => (pid, WindowInfo.GetProcessPath(pid))),
            (uint)Environment.ProcessId);

    /// <summary>
    /// "End task", as on the Windows taskbar: ends the app's processes at once (unsaved work is
    /// lost). They are read again here, at the click, so an id freed since the menu opened is
    /// never used. An elevated app cannot be ended from WacUI, which is not.
    /// </summary>
    public void EndTaskOf(DockAppItemViewModel item)
    {
        var targets = EndTaskTargets(item);
        var ended = 0;
        foreach (var pid in targets)
        {
            try
            {
                using var process = System.Diagnostics.Process.GetProcessById((int)pid);
                process.Kill();
                ended++;
            }
            catch (ArgumentException)
            {
                ended++; // already gone
            }
            catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException or NotSupportedException)
            {
                _logger.LogWarning(ex, "End task: could not end process {Pid} of {Name}", pid, item.Name);
            }
        }

        _logger.LogInformation("End task for {Name}: {Ended} of {Count} process(es) ended", item.Name, ended, targets.Count);
    }

    /// <summary>Keeps a running app in the Dock. With <paramref name="save"/> false the pin is provisional (drag in progress).</summary>
    public void Pin(DockAppItemViewModel item, int? index = null, bool save = true)
    {
        if (item.IsPinned || item.Running is null)
        {
            return;
        }

        var key = item.Key;
        var launch = key.AppUserModelId is not null && (key.ExePath is null || key.ExePath.Contains(@"\WindowsApps\", StringComparison.OrdinalIgnoreCase))
            ? $@"shell:AppsFolder\{key.AppUserModelId}"
            : key.ExePath ?? $@"shell:AppsFolder\{key.AppUserModelId}";
        AddPin(new PinnedApp(item.Name, launch, null, key.ExePath, key.AppUserModelId), index, save);
    }

    /// <summary>Pins a dropped .exe or .lnk file. Returns false for other files.</summary>
    public bool PinFile(string path, int? index = null)
    {
        var extension = Path.GetExtension(path);
        PinnedApp? pin = extension.ToLowerInvariant() switch
        {
            ".lnk" => TaskbarPins.FromShortcut(path, ShellItems.TryReadLink(path)),
            ".exe" => TaskbarPins.FromExecutable(path, _names.Resolve(path, null)),
            _ => null,
        };

        if (pin is null || pin.Key.IsEmpty)
        {
            return false;
        }

        if (_layout.Pinned.Any(p => p.Key.Matches(pin.Key)))
        {
            _logger.LogInformation("{Name} is already in the Dock", pin.Name);
            return true;
        }

        AddPin(pin, index);
        return true;
    }

    /// <summary>True when an app recognised by <paramref name="key"/> is pinned to the Dock.</summary>
    public bool IsPinned(AppKey key) => _layout.Pinned.Any(p => p.Key.Matches(key));

    /// <summary>Keeps an app in the Dock, after the other pins (Launchpad menu). Nothing if it is there already.</summary>
    public void Pin(PinnedApp pin)
    {
        if (pin.Key.IsEmpty || IsPinned(pin.Key))
        {
            return;
        }

        AddPin(pin, null);
    }

    /// <summary>Removes the pin of the app recognised by <paramref name="key"/> (Launchpad menu).</summary>
    public void Unpin(AppKey key)
    {
        var pin = _layout.Pinned.FirstOrDefault(p => p.Key.Matches(key));
        if (pin is null)
        {
            return;
        }

        _layout.Pinned.Remove(pin);
        _store.Save(_layout);
        _logger.LogInformation("Removed {Name} from the Dock", pin.Name);
        Rebuild();
    }

    public void Unpin(DockAppItemViewModel item)
    {
        if (item.Pin is null)
        {
            return;
        }

        _layout.Pinned.Remove(item.Pin);
        _store.Save(_layout);
        _logger.LogInformation("Removed {Name} from the Dock", item.Name);
        Rebuild();
    }

    /// <summary>Index of a pinned item among the pins, or -1.</summary>
    public int PinIndex(DockAppItemViewModel item) => item.Pin is null ? -1 : _layout.Pinned.IndexOf(item.Pin);

    public int PinCount => _layout.Pinned.Count;

    /// <summary>Live reordering while dragging (saved by <see cref="SavePins"/>).</summary>
    public void MovePin(int from, int to)
    {
        if (from == to)
        {
            return;
        }

        _layout.Pinned = DockLogic.Move(_layout.Pinned, from, to).ToList();
        Rebuild();
    }

    public void RestorePins(IReadOnlyList<PinnedApp> pins)
    {
        _layout.Pinned = pins.ToList();
        Rebuild();
    }

    public IReadOnlyList<PinnedApp> PinsSnapshot() => _layout.Pinned.ToArray();

    public void SavePins()
    {
        _store.Save(_layout);
        _logger.LogInformation("Dock order saved: {Names}", string.Join(", ", _layout.Pinned.Select(p => p.Name)));
    }

    /// <summary>Removes a pin dragged off the Dock, from the order it had before the drag.</summary>
    public void RemoveDraggedPin(DockAppItemViewModel item, IReadOnlyList<PinnedApp> original)
    {
        _layout.Pinned = original.Where(p => item.Pin is null || !p.Key.Matches(item.Pin.Key)).ToList();
        _store.Save(_layout);
        _logger.LogInformation("Removed {Name} from the Dock (dragged off)", item.Name);
        Rebuild();
    }

    /// <summary>Resting slots of the Dock row (icon or separator), for sizing the window.</summary>
    public IReadOnlyList<bool> SlotKinds() => Items.Select(i => i is not DockSeparatorViewModel).ToArray();

    public void NewWindow(DockAppItemViewModel item) => Launch(item);

    public void OpenTrash() => _recycleBin.Open(_launcher);

    public void EmptyTrash(nint owner) => _recycleBin.Empty(owner);

    public void Recycle(IEnumerable<string> paths) => _recycleBin.Recycle(paths);

    // ----- Content -----

    private bool IsPinned(PinnedApp pin) => _layout.Pinned.Any(p => ReferenceEquals(p, pin));

    private void AddPin(PinnedApp pin, int? index, bool save = true)
    {
        var at = Math.Clamp(index ?? _layout.Pinned.Count, 0, _layout.Pinned.Count);
        _layout.Pinned.Insert(at, pin);
        if (save)
        {
            _store.Save(_layout);
            _logger.LogInformation("Added {Name} to the Dock ({Launch})", pin.Name, pin.LaunchPath);
        }

        Rebuild();
    }

    private void Rebuild()
    {
        var merged = DockLogic.Merge(_layout.Pinned, _running.Current, _unpinnedOrder);
        _unpinnedOrder = merged.Where(a => !a.IsPinned).Select(a => a.Key).ToArray();

        var existing = Apps.ToList();
        var desired = new List<DockItemViewModel>(merged.Count + 3);
        desired.Add(Launchpad);
        foreach (var app in merged)
        {
            // Reuse the view model (and its icon): same pin, else the same app whose pin state
            // just changed (pinned or unpinned while running), so a dragged item stays the same object.
            var vm = (app.Pin is null ? null : existing.FirstOrDefault(e => ReferenceEquals(e.Pin, app.Pin)))
                ?? existing.FirstOrDefault(e => (e.Pin is null || !IsPinned(e.Pin)) && e.Key.Matches(app.Key));
            if (vm is null)
            {
                vm = new DockAppItemViewModel(app);
                vm.Name = NameFor(app);
                _ = LoadAsync(vm, app);
            }
            else
            {
                existing.Remove(vm);
                vm.Update(app);
                if (app.Pin is not null)
                {
                    vm.Name = app.Pin.Name;
                }
            }

            desired.Add(vm);
        }

        desired.Add(_separator);
        desired.AddRange(_stackItems);
        desired.Add(Trash);
        Sync(desired);
        _buttons.Prune();
        UpdateBadges();
    }

    /// <summary>
    /// Badges of every app: its notifications in the notification center, and the progress and
    /// overlay icon of its taskbar buttons. Off with <see cref="DockSettings.Badges"/>. UI thread.
    /// </summary>
    public void UpdateBadges()
    {
        var on = Settings.Badges;
        var sources = on
            ? _notifications.Items.Select(n => NotificationBadges.KeyFor(n.AppId, KnownFolder)).ToList()
            : [];
        foreach (var app in Apps)
        {
            var windows = app.Running?.Windows.Select(w => w.Handle).ToList() ?? [];
            app.Badge = on ? NotificationBadges.Text(NotificationBadges.CountFor(app.Key, sources)) : string.Empty;
            app.Progress = on ? _buttons.ProgressFor(windows) : default;
            app.Overlay = on ? _buttons.OverlayFor(windows) : null;
        }
    }

    /// <summary>An app of the Dock just got a notification: its Docks show and it bounces. UI thread.</summary>
    public event EventHandler<DockAppItemViewModel>? AttentionRequested;

    // New notifications (not the ones already there at start-up) make their app bounce, unless
    // Do Not Disturb hides the toasts.
    private void OnNotificationsChanged()
    {
        UpdateBadges();
        var items = _notifications.Items;
        var known = _knownNotifications;
        _knownNotifications = items.Select(n => n.Id).ToHashSet();
        if (known is null || !Settings.Badges || _doNotDisturb.IsOn)
        {
            return;
        }

        var sources = items.Where(n => !known.Contains(n.Id))
            .Select(n => NotificationBadges.KeyFor(n.AppId, KnownFolder))
            .ToList();
        if (sources.Count == 0)
        {
            return;
        }

        foreach (var app in Apps.Where(a => NotificationBadges.CountFor(a.Key, sources) > 0).ToList())
        {
            _logger.LogInformation("New notification from {Name}: it bounces in the Dock", app.Name);
            app.Attract();
            AttentionRequested?.Invoke(this, app);
        }
    }

    private string? KnownFolder(Guid id)
    {
        if (!_knownFolders.TryGetValue(id, out var path))
        {
            path = ShellItems.KnownFolderPath(id);
            _knownFolders[id] = path;
        }

        return path;
    }

    private void Sync(List<DockItemViewModel> desired)
    {
        for (var i = 0; i < desired.Count; i++)
        {
            if (i < Items.Count && ReferenceEquals(Items[i], desired[i]))
            {
                continue;
            }

            var current = Items.IndexOf(desired[i]);
            if (current >= 0)
            {
                Items.Move(current, i);
            }
            else
            {
                Items.Insert(i, desired[i]);
            }
        }

        while (Items.Count > desired.Count)
        {
            Items.RemoveAt(Items.Count - 1);
        }
    }

    private string NameFor(DockApp app)
    {
        if (app.Pin is not null)
        {
            return app.Pin.Name;
        }

        var main = app.Running?.Main;
        return _names.Resolve(main?.ProcessPath, main?.Title);
    }

    private async Task LoadAsync(DockAppItemViewModel vm, DockApp app)
    {
        vm.Icon = await _icons.GetIconAsync(vm.IconCandidates);

        // Packaged apps (Terminal, Store apps): the Start menu name beats the exe description.
        if (app.Pin is null && app.Key.AppUserModelId is { } aumid
            && await _icons.GetDisplayNameAsync($@"shell:AppsFolder\{aumid}") is { Length: > 0 } name)
        {
            vm.Name = name;
        }
    }

    /// <summary>
    /// The bin's icon, empty or full, chosen from the bin's real state: File Explorer does not
    /// always switch the bin's own icon (restoring the last item by dragging it out keeps it full).
    /// </summary>
    private async void UpdateTrash(bool empty)
    {
        Trash.IsEmpty = empty;
        var version = ++_trashIconVersion;
        var icon = await _icons.GetRecycleBinIconAsync(empty) ?? await _icons.GetIconAsync(ShellItems.RecycleBin);
        if (version == _trashIconVersion)
        {
            Trash.Icon = icon;
        }
    }
}
