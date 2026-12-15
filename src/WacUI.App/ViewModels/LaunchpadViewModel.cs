using System.Collections.ObjectModel;
using System.Windows.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using Microsoft.Extensions.Logging;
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
}

/// <summary>
/// Every application of the Start menu ("All apps": classic and Store apps), with search.
/// The list is read again in the background each time the Launchpad opens, so newly
/// installed apps show up; icons are kept between refreshes.
/// </summary>
public sealed partial class LaunchpadViewModel : ObservableObject
{
    private readonly ShellIconProvider _shell;
    private readonly AppLauncher _launcher;
    private readonly ILogger<LaunchpadViewModel> _logger;
    private readonly Dictionary<string, LaunchpadItemViewModel> _byId = new(StringComparer.OrdinalIgnoreCase);
    private IReadOnlyList<LaunchpadApp> _apps = [];
    private bool _refreshing;

    [ObservableProperty]
    private string _query = string.Empty;

    [ObservableProperty]
    private bool _isEmpty;

    public LaunchpadViewModel(ShellIconProvider shell, AppLauncher launcher, ILogger<LaunchpadViewModel> logger)
    {
        _shell = shell;
        _launcher = launcher;
        _logger = logger;
    }

    /// <summary>Apps matching <see cref="Query"/>, best matches first.</summary>
    public ObservableCollection<LaunchpadItemViewModel> Items { get; } = [];

    /// <summary>Call when the Launchpad opens: clears the search and refreshes the list.</summary>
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
            var started = Environment.TickCount64;
            var apps = await _shell.RunAsync(() => LaunchpadCatalog.Clean(
                ShellItems.EnumerateApps().Select(e => new LaunchpadApp(e.Name, e.Id))));
            if (!apps.SequenceEqual(_apps))
            {
                _apps = apps;
                ApplyFilter();
                _logger.LogInformation("Launchpad: {Count} apps ({Ms} ms)", apps.Count, Environment.TickCount64 - started);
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

    /// <summary>Enter in the search box: launches the best match.</summary>
    public bool LaunchFirst() => Items.Count > 0 && Launch(Items[0]);

    partial void OnQueryChanged(string value) => ApplyFilter();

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

    private async Task LoadIconAsync(LaunchpadItemViewModel item) =>
        item.Icon = await _shell.GetIconAsync(item.ParsingName);
}
