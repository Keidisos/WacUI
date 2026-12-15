namespace WacUI.Core.Tray;

/// <summary>A notification-area icon as WacUI knows it (immutable snapshot).</summary>
/// <param name="Serial">Identifier given by the store, stable for the icon's lifetime.</param>
/// <param name="Hwnd">Window that receives the icon's callback messages.</param>
/// <param name="Id">Application-defined icon id (uID).</param>
/// <param name="Guid">Icon GUID when the application identifies it that way.</param>
/// <param name="CallbackMessage">Message posted to <paramref name="Hwnd"/> on mouse events; 0 for none.</param>
/// <param name="Version">NOTIFYICON_VERSION set by the application (0, 3 or 4).</param>
/// <param name="Tip">Tooltip text.</param>
/// <param name="IsHidden">NIS_HIDDEN: registered but not shown.</param>
public sealed record TrayIcon(
    long Serial,
    nint Hwnd,
    uint Id,
    Guid? Guid,
    uint CallbackMessage,
    uint Version,
    string Tip,
    bool IsHidden)
{
    /// <summary>
    /// Explorer's own system icons (clock, volume, network, power...), GUIDs 7820AE7x-23E3-4229-82C1-E41CB67D5B9C:
    /// the top bar has its own indicators for them.
    /// </summary>
    public bool IsShellSystemIcon =>
        Guid is { } guid && guid.ToString("D").EndsWith("-23e3-4229-82c1-e41cb67d5b9c", StringComparison.Ordinal)
        && guid.ToString("D").StartsWith("7820ae7", StringComparison.Ordinal);
}

public enum TrayChangeKind
{
    Added,
    Updated,
    Removed,
}

/// <summary>What a message changed. <paramref name="IconChanged"/>: the message carries a new image.</summary>
public sealed record TrayChange(TrayChangeKind Kind, TrayIcon Icon, bool IconChanged);

/// <summary>
/// The notification-area icons, kept the way Explorer keeps them: an icon is identified by
/// its GUID when it has one, otherwise by its window and id. Thread-safe: messages arrive on
/// the tray window's thread, clicks come from the UI thread.
/// </summary>
public sealed class TrayIconStore
{
    private readonly object _gate = new();
    private readonly List<TrayIcon> _icons = [];
    private long _nextSerial = 1;

    public IReadOnlyList<TrayIcon> Snapshot()
    {
        lock (_gate)
        {
            return [.. _icons];
        }
    }

    /// <summary>
    /// Applies one Shell_NotifyIcon call. Returns what Shell_NotifyIcon should return to the
    /// application (as Explorer: changing an unknown icon fails) and the change to show, if any.
    /// Adding a known icon again starts it afresh: apps do so when asked for their icons
    /// again (TaskbarCreated), which WacUI does whenever some may have gone to Explorer only.
    /// </summary>
    public (bool Success, TrayChange? Change) Apply(in TrayMessage message)
    {
        lock (_gate)
        {
            var index = IndexOf(message);
            switch (message.Command)
            {
                case NotifyIconCommand.Add:
                {
                    var serial = index >= 0 ? _icons[index].Serial : _nextSerial++;
                    var icon = Update(new TrayIcon(serial, message.Hwnd, message.Id, message.Guid, 0, 0, string.Empty, false), message);
                    if (index >= 0)
                    {
                        _icons[index] = icon;
                        return (true, new TrayChange(TrayChangeKind.Updated, icon, true));
                    }

                    _icons.Add(icon);
                    return (true, new TrayChange(TrayChangeKind.Added, icon, true));
                }

                case NotifyIconCommand.Modify:
                {
                    if (index < 0)
                    {
                        return (false, null);
                    }

                    var icon = Update(_icons[index], message);
                    _icons[index] = icon;
                    return (true, new TrayChange(TrayChangeKind.Updated, icon, message.Flags.HasFlag(NotifyIconFlags.Icon)));
                }

                case NotifyIconCommand.Delete:
                {
                    if (index < 0)
                    {
                        return (false, null);
                    }

                    var icon = _icons[index];
                    _icons.RemoveAt(index);
                    return (true, new TrayChange(TrayChangeKind.Removed, icon, false));
                }

                case NotifyIconCommand.SetVersion:
                {
                    if (index < 0)
                    {
                        return (false, null);
                    }

                    var icon = _icons[index] with { Version = message.Version };
                    _icons[index] = icon;
                    return (true, new TrayChange(TrayChangeKind.Updated, icon, false));
                }

                default:
                    // NIM_SETFOCUS: keyboard focus back to the notification area; nothing to keep.
                    return (index >= 0, null);
            }
        }
    }

    /// <summary>Removes the icons whose window is gone (the application exited without deleting them).</summary>
    public IReadOnlyList<TrayIcon> RemoveWhere(Func<TrayIcon, bool> predicate)
    {
        lock (_gate)
        {
            var removed = _icons.Where(predicate).ToList();
            foreach (var icon in removed)
            {
                _icons.Remove(icon);
            }

            return removed;
        }
    }

    private int IndexOf(in TrayMessage message)
    {
        for (var i = 0; i < _icons.Count; i++)
        {
            var icon = _icons[i];
            var match = message.Guid is { } guid
                ? icon.Guid == guid
                : icon.Hwnd == message.Hwnd && icon.Id == message.Id;
            if (match)
            {
                return i;
            }
        }

        return -1;
    }

    private static TrayIcon Update(TrayIcon icon, in TrayMessage message)
    {
        var flags = message.Flags;
        return icon with
        {
            // A GUID icon may move to another window.
            Hwnd = message.Hwnd,
            Id = message.Id,
            CallbackMessage = flags.HasFlag(NotifyIconFlags.Message) ? message.CallbackMessage : icon.CallbackMessage,
            Tip = flags.HasFlag(NotifyIconFlags.Tip) ? message.Tip : icon.Tip,
            IsHidden = message.HiddenState ?? icon.IsHidden,
        };
    }
}
