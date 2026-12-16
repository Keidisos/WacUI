using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Microsoft.Extensions.Logging;
using WacUI.Core.Dock;
using WacUI.Interop;

namespace WacUI.Services;

/// <summary>
/// What applications show on their taskbar buttons (ITaskbarList3 progress bars and overlay
/// icons), per window, for the Dock's badges. The calls arrive through the notification area's
/// host (<see cref="NotifyAreaHost"/>), on its thread; the state lives on the UI thread.
/// </summary>
public sealed class TaskbarButtonsService(ILogger<TaskbarButtonsService> logger)
{
    private readonly Dictionary<nint, ButtonState> _buttons = [];
    private readonly Dispatcher _dispatcher = Application.Current?.Dispatcher ?? Dispatcher.CurrentDispatcher;

    /// <summary>A progress or an overlay icon changed. UI thread.</summary>
    public event EventHandler? Changed;

    /// <summary>One ITaskbarList3 call, on the host thread.</summary>
    public void Receive(TaskbarListMessage message)
    {
        try
        {
            _dispatcher.BeginInvoke(() => Apply(message));
        }
        catch (Exception ex) when (ex is InvalidOperationException or TaskCanceledException)
        {
            // Shutting down.
            if (message.Kind == TaskbarListKind.OverlayIcon)
            {
                NotifyAreaHost.DestroyIcon(message.Value);
            }
        }
    }

    /// <summary>The progress of an app, from its windows.</summary>
    public TaskbarProgress ProgressFor(IEnumerable<nint> windows) =>
        TaskbarProgress.Combine(windows.Select(w => _buttons.TryGetValue(w, out var state) ? state.Progress : default));

    /// <summary>The overlay icon of an app: its most recent window's that has one.</summary>
    public ImageSource? OverlayFor(IEnumerable<nint> windows) =>
        windows.Select(w => _buttons.TryGetValue(w, out var state) ? state.Overlay : null).FirstOrDefault(o => o is not null);

    /// <summary>Forgets the windows that were closed. UI thread.</summary>
    public void Prune()
    {
        var gone = _buttons.Keys.Where(w => !TopLevelWindows.Exists(w)).ToList();
        foreach (var window in gone)
        {
            _buttons.Remove(window);
        }

        if (gone.Count > 0)
        {
            Changed?.Invoke(this, EventArgs.Empty);
        }
    }

    private void Apply(TaskbarListMessage message)
    {
        var state = _buttons.TryGetValue(message.Window, out var known) ? known : new ButtonState();
        var before = (state.Progress.State, state.Overlay);
        switch (message.Kind)
        {
            case TaskbarListKind.ProgressValue:
                // A value shows the bar (as on the taskbar) when there was none or it was indeterminate.
                var value = Math.Clamp(message.Value / (double)TaskbarListMessage.ProgressMax, 0, 1);
                var shown = state.Progress.State is TaskbarProgressState.None or TaskbarProgressState.Indeterminate
                    ? TaskbarProgressState.Normal
                    : state.Progress.State;
                state.Progress = new TaskbarProgress(shown, value);
                break;
            case TaskbarListKind.ProgressState:
                var flags = TaskbarProgress.StateFromFlags(message.Value);
                state.Progress = new TaskbarProgress(flags, flags == TaskbarProgressState.None ? 0 : state.Progress.Value);
                break;
            case TaskbarListKind.OverlayIcon:
                state.Overlay = ToImage(message.Value);
                NotifyAreaHost.DestroyIcon(message.Value);
                break;
        }

        // Values come many times a second: only state and icon changes are logged.
        if (before != (state.Progress.State, state.Overlay))
        {
            logger.LogDebug("Taskbar button 0x{Window:X} ({Title}): progress {State}, overlay icon {Overlay}",
                message.Window, WindowInfo.GetTitle(message.Window), state.Progress.State, state.Overlay is not null);
        }

        if (state.IsEmpty)
        {
            _buttons.Remove(message.Window);
        }
        else
        {
            _buttons[message.Window] = state;
        }

        Changed?.Invoke(this, EventArgs.Empty);
    }

    private ImageSource? ToImage(nint icon)
    {
        if (icon == 0)
        {
            return null;
        }

        try
        {
            var image = Imaging.CreateBitmapSourceFromHIcon(icon, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
            image.Freeze();
            return image;
        }
        catch (Exception ex)
        {
            logger.LogDebug(ex, "Unreadable overlay icon");
            return null;
        }
    }

    private sealed class ButtonState
    {
        public TaskbarProgress Progress { get; set; }

        public ImageSource? Overlay { get; set; }

        public bool IsEmpty => !Progress.IsVisible && Overlay is null;
    }
}
