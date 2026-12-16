using System.Collections.ObjectModel;
using System.Globalization;
using System.Windows;
using System.Windows.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WacUI.Core.Notifications;
using WacUI.Services;

namespace WacUI.ViewModels;

/// <summary>
/// Bell of the top bar and its panel: the Windows notifications grouped by app. A dot on the
/// bell marks notifications arrived since the panel was last opened.
/// </summary>
public sealed partial class NotificationsViewModel : ObservableObject, IDisposable
{
    private readonly INotificationService _notifications;
    private readonly ShellIconProvider _icons;
    private readonly AppLauncher _launcher;
    private readonly SettingsLauncher _settings;
    private readonly Action _unsubscribe;

    [ObservableProperty]
    private bool _isOpen;

    [ObservableProperty]
    private bool _hasUnseen;

    [ObservableProperty]
    private bool _isEmpty = true;

    [ObservableProperty]
    private bool _isDenied;

    public NotificationsViewModel(INotificationService notifications, ShellIconProvider icons, AppLauncher launcher, SettingsLauncher settings)
    {
        _notifications = notifications;
        _icons = icons;
        _launcher = launcher;
        _settings = settings;
        EventHandler onChanged = (_, _) => Application.Current?.Dispatcher.BeginInvoke(Apply);
        notifications.Changed += onChanged;
        _unsubscribe = () => notifications.Changed -= onChanged;
    }

    public ObservableCollection<NotificationGroupViewModel> Groups { get; } = [];

    public string Tooltip => HasUnseen ? "Notifications : nouvelles notifications" : "Notifications";

    public void Dispose() => _unsubscribe();

    /// <summary>Call once on the UI thread (the first top bar starts the shared reader).</summary>
    public async Task InitializeAsync()
    {
        await _notifications.StartAsync();
        Apply();
    }

    partial void OnHasUnseenChanged(bool value) => OnPropertyChanged(nameof(Tooltip));

    partial void OnIsOpenChanged(bool value)
    {
        if (value)
        {
            _notifications.MarkSeen();
            Apply();
            _ = _notifications.RefreshAsync();
        }
    }

    [RelayCommand]
    private void Open(NotificationItemViewModel item)
    {
        IsOpen = false;
        // As in the Windows notification center: the app opens and the notification goes.
        if (item.Item.AppId is { } appId)
        {
            _launcher.Open($@"shell:AppsFolder\{appId}");
        }

        _notifications.Remove(item.Item.Id);
    }

    [RelayCommand]
    private void Dismiss(NotificationItemViewModel item) => _notifications.Remove(item.Item.Id);

    [RelayCommand]
    private void DismissGroup(NotificationGroupViewModel group)
    {
        foreach (var item in group.Items)
        {
            _notifications.Remove(item.Item.Id);
        }
    }

    [RelayCommand]
    private void ClearAll() => _notifications.Clear();

    [RelayCommand]
    private void OpenSettings()
    {
        IsOpen = false;
        _settings.Open(IsDenied ? SettingsLauncher.NotificationsPrivacy : SettingsLauncher.Notifications);
    }

    private void Apply()
    {
        HasUnseen = _notifications.HasUnseen;
        IsDenied = _notifications.Access == NotificationAccess.Denied;
        IsEmpty = _notifications.Items.Count == 0;
        if (!IsOpen)
        {
            return; // the list is built when the panel opens
        }

        // Rebuilt each time (a few items): the relative times are up to date at each opening.
        var now = DateTimeOffset.Now;
        var culture = CultureInfo.CurrentCulture;
        Groups.Clear();
        foreach (var group in NotificationText.Group(_notifications.Items))
        {
            var items = group.Items.Select(i => new NotificationItemViewModel(i, NotificationText.RelativeTime(i.Created, now, culture))).ToList();
            var vm = new NotificationGroupViewModel(group.AppName, items);
            Groups.Add(vm);
            if (group.AppId is { } appId)
            {
                _ = LoadIconAsync(vm, appId);
            }
        }
    }

    private async Task LoadIconAsync(NotificationGroupViewModel group, string appId) =>
        group.Icon = await _icons.GetIconAsync($@"shell:AppsFolder\{appId}");
}

public sealed partial class NotificationGroupViewModel(string appName, IReadOnlyList<NotificationItemViewModel> items) : ObservableObject
{
    [ObservableProperty]
    private ImageSource? _icon;

    public string AppName { get; } = appName;

    public IReadOnlyList<NotificationItemViewModel> Items { get; } = items;
}

public sealed class NotificationItemViewModel(NotificationItem item, string time)
{
    public NotificationItem Item { get; } = item;

    public string Title => Item.Title.Length > 0 ? Item.Title : Item.AppName;

    public string Body => Item.Body;

    public bool HasBody => Item.Body.Length > 0;

    public string Time { get; } = time;
}
