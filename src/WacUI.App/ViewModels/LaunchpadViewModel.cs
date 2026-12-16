using System.Collections.ObjectModel;
using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using Microsoft.Extensions.Logging;
using WacUI.Core.Dock;
using WacUI.Core.Launchpad;
using WacUI.Interop;
using WacUI.Services;

namespace WacUI.ViewModels;

public sealed partial class LaunchpadItemViewModel(LaunchpadApp app) : ObservableObject
{
    [ObservableProperty]
    private ImageSource? _icon;

    public LaunchpadApp App { get; } = app;

    public string Name => App.Name;

    public string Initial => string.IsNullOrEmpty(Name) ? "?" : Name[..1].ToUpperInvariant();

    public string ParsingName => ShellItems.AppsFolderPrefix + App.Id;

    /// <summary>The cached icon shown (file and extraction stamp), to reload it only when it changes.</summary>
    internal (string? File, long Stamp) IconSource { get; set; }
}

/// <summary>
/// Every application of the Start menu ("All apps": classic and Store apps), with search.
/// The list and the icons come from the cache that the helper process prepares
/// (<see cref="LaunchpadCatalogService"/>): the Launchpad opens at once with what is on disk,
/// and the helper runs in the background to pick up apps installed or removed since.
/// Extracting icons here would load the Windows XAML stack into WacUI for good (+60 MB).
/// </summary>
public sealed partial class LaunchpadViewModel : ObservableObject
{
    /// <summary>Size of the tile icons, in DIP (LaunchpadWindow.xaml).</summary>
    public const double IconDip = 44;

    /// <summary>Catalogs older than this are refreshed shortly after WacUI starts.</summary>
    private static readonly TimeSpan PrepareMaxAge = TimeSpan.FromHours(12);

    private readonly LaunchpadCatalogService _catalog;
    private readonly ShellIconProvider _shell;
    private readonly AppLauncher _launcher;
    private readonly DockViewModel _dock;
    private readonly DialogService _dialogs;
    private readonly ILogger<LaunchpadViewModel> _logger;
    private readonly Dictionary<string, LaunchpadItemViewModel> _byId = new(StringComparer.OrdinalIgnoreCase);
    private Dictionary<string, LaunchpadCacheEntry> _entries = new(StringComparer.OrdinalIgnoreCase);
    private IReadOnlyList<LaunchpadApp> _apps = [];
    private DateTime _loadedCatalog;
    private bool _inProcess;
    private bool _refreshing;

    [ObservableProperty]
    private string _query = string.Empty;

    [ObservableProperty]
    private bool _isEmpty;

    public LaunchpadViewModel(
        LaunchpadCatalogService catalog,
        ShellIconProvider shell,
        AppLauncher launcher,
        DockViewModel dock,
        DialogService dialogs,
        ILogger<LaunchpadViewModel> logger)
    {
        _catalog = catalog;
        _shell = shell;
        _launcher = launcher;
        _dock = dock;
        _dialogs = dialogs;
        _logger = logger;
    }

    /// <summary>Apps matching <see cref="Query"/>, best matches first.</summary>
    public ObservableCollection<LaunchpadItemViewModel> Items { get; } = [];

    /// <summary>Icon size for the screens connected now: the largest scale decides.</summary>
    private static int IconPixels =>
        LaunchpadCache.IconPixelsFor(IconDip, Monitors.GetAll().Select(m => m.Dpi / 96.0).DefaultIfEmpty(1).Max());

    /// <summary>
    /// Shortly after start-up: refreshes the catalog in the background if it is missing, old or
    /// made for another screen scale, so the first opening is complete. Loads nothing in memory.
    /// </summary>
    public async Task PrepareAsync()
    {
        var pixels = IconPixels;
        var cached = await _catalog.LoadAsync();
        if (cached is null || cached.IconPixels != pixels || DateTime.UtcNow - cached.CreatedUtc > PrepareMaxAge)
        {
            _logger.LogInformation("Launchpad catalog: preparing ({State})", cached is null ? "none yet" : "old or other size");
            await _catalog.RefreshAsync(pixels);
        }
    }

    /// <summary>Call when the Launchpad opens: clears the search, shows the cached list and refreshes it.</summary>
    public async Task OpenAsync()
    {
        Query = string.Empty;
        if (_refreshing)
        {
            return;
        }

        _refreshing = true;
        try
        {
            if (_apps.Count == 0)
            {
                await ReloadAsync();
            }

            if (await _catalog.RefreshAsync(IconPixels))
            {
                await ReloadAsync();
            }

            if (_apps.Count == 0)
            {
                // No catalog at all (the helper failed): read the apps here, as a last resort.
                await LoadInProcessAsync();
            }
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Could not read the Start menu apps");
        }
        finally
        {
            _refreshing = false;
        }
    }

    public bool Launch(LaunchpadItemViewModel item)
    {
        _logger.LogInformation("Launchpad: launching {Name} ({Id})", item.Name, item.App.Id);
        return _launcher.Open(item.ParsingName);
    }

    // ----- Context menu -----

    /// <summary>
    /// What the catalog knows about an app (target, shortcut, package). Without a catalog (apps
    /// read in process), only what the id tells.
    /// </summary>
    public LaunchpadCacheEntry Details(LaunchpadItemViewModel item) =>
        _entries.TryGetValue(item.App.Id, out var entry)
            ? entry
            : new LaunchpadCacheEntry(item.Name, item.App.Id, Package: LaunchpadActions.PackageFamilyOf(item.App.Id));

    /// <summary>The Dock pin for the app, or null when the Dock could not recognise its windows.</summary>
    public PinnedApp? PinFor(LaunchpadItemViewModel item) => LaunchpadActions.PinFor(Details(item));

    public bool IsInDock(LaunchpadItemViewModel item) => PinFor(item) is { } pin && _dock.IsPinned(pin.Key);

    public void ToggleDock(LaunchpadItemViewModel item)
    {
        if (PinFor(item) is not { } pin)
        {
            return;
        }

        if (_dock.IsPinned(pin.Key))
        {
            _dock.Unpin(pin.Key);
        }
        else
        {
            _dock.Pin(pin);
        }
    }

    public bool CanRunAsAdministrator(LaunchpadItemViewModel item) => LaunchpadActions.ElevationTarget(Details(item), out _) is not null;

    public bool RunAsAdministrator(LaunchpadItemViewModel item)
    {
        var target = LaunchpadActions.ElevationTarget(Details(item), out var arguments);
        return target is not null && _launcher.RunAsAdministrator(target, arguments);
    }

    public bool CanOpenFileLocation(LaunchpadItemViewModel item) => LaunchpadActions.FileLocation(Details(item)) is not null;

    public bool OpenFileLocation(LaunchpadItemViewModel item)
    {
        var path = LaunchpadActions.FileLocation(Details(item));
        if (path is null)
        {
            return false;
        }

        var shown = ShellItems.SelectInExplorer(path);
        _logger.LogInformation("Launchpad: file location of {Name}: {Path} ({Result})", item.Name, path, shown ? "shown" : "not found");
        return shown;
    }

    public bool CanUninstall(LaunchpadItemViewModel item) =>
        LaunchpadActions.CanUninstall(Details(item), Environment.GetFolderPath(Environment.SpecialFolder.Windows));

    /// <summary>
    /// As the Start menu does: a Store app is removed here, after a confirmation (documented
    /// PackageManager API, for this user, no administrator rights); a classic program is
    /// uninstalled from Settings › Apps › Installed apps, where its own uninstaller runs.
    /// </summary>
    public async Task UninstallAsync(LaunchpadItemViewModel item)
    {
        var details = Details(item);
        if (details.Package is not { } family)
        {
            _logger.LogInformation("Launchpad: uninstall {Name} from Settings", item.Name);
            _launcher.Open("ms-settings:appsfeatures");
            return;
        }

        if (!_dialogs.ConfirmUninstall(item.Name))
        {
            _logger.LogInformation("Launchpad: uninstall of {Name} cancelled", item.Name);
            return;
        }

        _logger.LogInformation("Launchpad: uninstalling {Name} ({Family})", item.Name, family);
        try
        {
            var manager = new Windows.Management.Deployment.PackageManager();
            var packages = manager.FindPackagesForUser(string.Empty, family).ToList();
            foreach (var package in packages)
            {
                await manager.RemovePackageAsync(package.Id.FullName).AsTask();
            }

            _logger.LogInformation("Launchpad: {Name} uninstalled ({Count} package(s))", item.Name, packages.Count);
            _apps = _apps.Where(a => !string.Equals(a.Id, item.App.Id, StringComparison.OrdinalIgnoreCase)).ToArray();
            ApplyFilter();
        }
        catch (Exception ex)
        {
            // Windows says why (in use, part of Windows, policy…): show it rather than nothing.
            _logger.LogWarning(ex, "Launchpad: could not uninstall {Name}", item.Name);
            _dialogs.ShowError($"Impossible de désinstaller « {item.Name} »", ex.Message);
        }
    }

    /// <summary>Enter in the search box: launches the best match.</summary>
    public bool LaunchFirst() => Items.Count > 0 && Launch(Items[0]);

    partial void OnQueryChanged(string value) => ApplyFilter();

    /// <summary>Shows the catalog on disk, if it is newer than the one shown.</summary>
    private async Task ReloadAsync()
    {
        var catalog = await _catalog.LoadAsync();
        if (catalog is null || catalog.CreatedUtc == _loadedCatalog)
        {
            return;
        }

        _loadedCatalog = catalog.CreatedUtc;
        _inProcess = false;
        _entries = catalog.Apps
            .GroupBy(a => a.Id, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);

        // Already cleaned and sorted by the helper.
        var apps = catalog.Apps.Select(a => a.App).ToArray();
        if (!apps.SequenceEqual(_apps))
        {
            _apps = apps;
            ApplyFilter();
            _logger.LogInformation("Launchpad: {Count} apps from the catalog of {Created:u}", apps.Length, catalog.CreatedUtc);
        }

        // Icons extracted again since they were loaded (app updates, another size).
        foreach (var item in _byId.Values)
        {
            _ = LoadIconAsync(item);
        }
    }

    private async Task LoadInProcessAsync()
    {
        var started = Environment.TickCount64;
        var apps = await _shell.RunAsync(() => LaunchpadCatalog.Clean(
            ShellItems.EnumerateApps().Select(e => new LaunchpadApp(e.Name, e.Id))));
        _inProcess = true;
        _apps = apps;
        ApplyFilter();
        _logger.LogWarning("Launchpad: no catalog, {Count} apps read in process ({Ms} ms)", apps.Count, Environment.TickCount64 - started);
    }

    private void ApplyFilter()
    {
        var matches = LaunchpadCatalog.Search(_apps, Query);
        Items.Clear();
        foreach (var app in matches)
        {
            Items.Add(ItemFor(app));
        }

        IsEmpty = Items.Count == 0 && Query.Trim().Length > 0;
    }

    private LaunchpadItemViewModel ItemFor(LaunchpadApp app)
    {
        if (_byId.TryGetValue(app.Id, out var item) && item.Name == app.Name)
        {
            return item;
        }

        item = new LaunchpadItemViewModel(app);
        _byId[app.Id] = item;
        _ = LoadIconAsync(item);
        return item;
    }

    private async Task LoadIconAsync(LaunchpadItemViewModel item)
    {
        if (_inProcess)
        {
            item.Icon = await _shell.GetIconAsync(item.ParsingName);
            return;
        }

        if (!_entries.TryGetValue(item.App.Id, out var entry))
        {
            return; // removed from the Start menu: the tile goes away with the list
        }

        var source = (entry.Icon, entry.IconStamp);
        if (source == item.IconSource)
        {
            return;
        }

        item.IconSource = source;
        var path = entry.Icon is null ? null : Path.Combine(_catalog.Directory, entry.Icon);
        var icon = path is null ? null : await Task.Run(() => LoadPng(path));
        if (item.IconSource == source)
        {
            item.Icon = icon;
        }
    }

    private ImageSource? LoadPng(string path)
    {
        try
        {
            var image = new BitmapImage();
            image.BeginInit();
            image.CacheOption = BitmapCacheOption.OnLoad; // reads the file now and closes it
            image.CreateOptions = BitmapCreateOptions.IgnoreImageCache;
            image.UriSource = new Uri(path);
            image.EndInit();
            image.Freeze();
            return image;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException or FileFormatException)
        {
            _logger.LogDebug(ex, "Could not read the cached icon {Path}", path);
            return null;
        }
    }
}
