using Microsoft.Extensions.Logging;
using Windows.UI.Notifications;
using Windows.UI.Notifications.Management;

namespace WacUI.Core.Notifications;

public interface INotificationService
{
    NotificationAccess Access { get; }

    /// <summary>Current notifications (an immutable snapshot, replaced on each change).</summary>
    IReadOnlyList<NotificationItem> Items { get; }

    /// <summary>Notifications arrived since the panel was last opened.</summary>
    bool HasUnseen { get; }

    /// <summary>Raised on any thread when the notifications, the access or <see cref="HasUnseen"/> change.</summary>
    event EventHandler? Changed;

    /// <summary>Starts reading the notifications; later calls (one per top bar) share the first.</summary>
    Task StartAsync();

    Task RefreshAsync();

    /// <summary>The panel was opened: what it shows is no longer new.</summary>
    void MarkSeen();

    void Remove(uint id);

    void Clear();
}

/// <summary>
/// Reads the Windows notification center with UserNotificationListener (documented; allowed
/// for desktop apps by Settings > Privacy > Notifications). Windows only tells packaged apps
/// when a notification arrives, so the list is read again every 15 s (one call, the new
/// notifications only are decoded) and whenever the panel opens.
/// </summary>
public sealed class NotificationService(ILogger<NotificationService> logger) : INotificationService, IDisposable
{
    private static readonly TimeSpan PollInterval = TimeSpan.FromSeconds(15);

    private readonly CancellationTokenSource _stop = new();
    private readonly SemaphoreSlim _refreshing = new(1, 1);
    private UserNotificationListener? _listener;
    private Task? _start;
    private DateTimeOffset _lastSeen = DateTimeOffset.MinValue;
    private bool _readFailed;

    public NotificationAccess Access { get; private set; }

    public IReadOnlyList<NotificationItem> Items { get; private set; } = [];

    public bool HasUnseen => NotificationText.HasUnseen(Items, _lastSeen);

    public event EventHandler? Changed;

    public Task StartAsync() => _start ??= StartCoreAsync();

    private async Task StartCoreAsync()
    {
        try
        {
            _listener = UserNotificationListener.Current;
            var status = _listener.GetAccessStatus();
            if (status == UserNotificationListenerAccessStatus.Unspecified)
            {
                status = await _listener.RequestAccessAsync();
            }

            Access = ToAccess(status);
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Notification center unavailable");
            Access = NotificationAccess.Unavailable;
            Changed?.Invoke(this, EventArgs.Empty);
            return;
        }

        logger.LogInformation("Notification access: {Access}", Access);
        await RefreshAsync();
        _ = PollAsync();
    }

    private async Task PollAsync()
    {
        using var timer = new PeriodicTimer(PollInterval);
        try
        {
            while (await timer.WaitForNextTickAsync(_stop.Token).ConfigureAwait(false))
            {
                await RefreshAsync().ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException)
        {
        }
    }

    public async Task RefreshAsync()
    {
        if (_listener is null || !await _refreshing.WaitAsync(0).ConfigureAwait(false))
        {
            return;
        }

        try
        {
            // Access can be granted or withdrawn in Settings while WacUI runs.
            var access = ToAccess(_listener.GetAccessStatus());
            var changed = access != Access;
            Access = access;

            IReadOnlyList<NotificationItem> items = [];
            if (access == NotificationAccess.Allowed)
            {
                var toasts = await _listener.GetNotificationsAsync(NotificationKinds.Toast).AsTask().ConfigureAwait(false);
                var known = Items.ToDictionary(i => i.Id);
                items = toasts.Select(t => known.TryGetValue(t.Id, out var item) ? item : Read(t)).ToList();
                _readFailed = false;
            }

            if (changed || !items.Select(i => i.Id).SequenceEqual(Items.Select(i => i.Id)))
            {
                Items = items;
                logger.LogDebug("Notifications: {Count}", items.Count);
                Changed?.Invoke(this, EventArgs.Empty);
            }
        }
        catch (Exception ex)
        {
            if (!_readFailed)
            {
                logger.LogWarning(ex, "Could not read the notifications");
                _readFailed = true;
            }
        }
        finally
        {
            _refreshing.Release();
        }
    }

    public void MarkSeen()
    {
        var hadUnseen = HasUnseen;
        _lastSeen = Items.Count == 0 ? DateTimeOffset.Now : Items.Max(i => i.Created);
        if (hadUnseen)
        {
            Changed?.Invoke(this, EventArgs.Empty);
        }
    }

    public void Remove(uint id) => Remove([id]);

    /// <summary>
    /// One by one: ClearNotifications fails for an unpackaged app (0x80070490, "element not
    /// found", like NotificationChanged), RemoveNotification works.
    /// </summary>
    public void Clear() => Remove(Items.Select(i => i.Id).ToList());

    private void Remove(IReadOnlyCollection<uint> ids)
    {
        var removed = new HashSet<uint>();
        foreach (var id in ids)
        {
            try
            {
                _listener?.RemoveNotification(id);
                removed.Add(id);
            }
            catch (Exception ex)
            {
                logger.LogWarning(ex, "Could not remove notification {Id}", id);
            }
        }

        // Only what Windows really removed leaves the list.
        Items = Items.Where(i => !removed.Contains(i.Id)).ToList();
        logger.LogDebug("Notifications removed: {Removed} of {Asked}", removed.Count, ids.Count);
        Changed?.Invoke(this, EventArgs.Empty);
    }

    public void Dispose()
    {
        _stop.Cancel();
        _stop.Dispose();
    }

    private NotificationItem Read(UserNotification toast)
    {
        string appName;
        string? appId = null;
        try
        {
            appName = toast.AppInfo.DisplayInfo.DisplayName;
            appId = toast.AppInfo.AppUserModelId;
        }
        catch (Exception ex)
        {
            logger.LogDebug(ex, "Notification {Id}: app unknown", toast.Id);
            appName = "Application";
        }

        var binding = toast.Notification?.Visual?.GetBinding(KnownNotificationBindings.ToastGeneric);
        var (title, body) = NotificationText.Split(binding?.GetTextElements().Select(t => t.Text) ?? []);
        return new NotificationItem(toast.Id, appName, string.IsNullOrEmpty(appId) ? null : appId, title, body, toast.CreationTime);
    }

    private static NotificationAccess ToAccess(UserNotificationListenerAccessStatus status) => status switch
    {
        UserNotificationListenerAccessStatus.Allowed => NotificationAccess.Allowed,
        UserNotificationListenerAccessStatus.Denied => NotificationAccess.Denied,
        _ => NotificationAccess.Unknown,
    };
}
