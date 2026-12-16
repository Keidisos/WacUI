using System.IO;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Extensions.Logging;
using Microsoft.VisualBasic.FileIO;
using WacUI.Core.Dock;
using WacUI.Interop;

namespace WacUI.ViewModels;

/// <summary>
/// Stacks: folders kept in the Dock between the separator and the Recycle Bin (Downloads by
/// default). Each one watches its folder, shows its latest items piled up, and bounces when
/// a file arrives in it (a download that finished).
/// </summary>
public sealed partial class DockViewModel
{
    private static readonly Guid DownloadsFolderId = new("374DE290-123F-4565-9164-39C4925E467B");

    /// <summary>Changes are gathered: a download or a copy makes many of them.</summary>
    private static readonly TimeSpan StackRefreshDelay = TimeSpan.FromMilliseconds(400);

    private readonly List<DockStackItemViewModel> _stackItems = [];
    private readonly Dictionary<DockStackItemViewModel, StackWatch> _stackWatches = [];

    public IReadOnlyList<DockStackItemViewModel> Stacks => _stackItems;

    /// <summary>The contents of a stack were read again. UI thread.</summary>
    public event EventHandler<DockStackItemViewModel>? StackRefreshed;

    private void StartStacks()
    {
        if (_layout.Stacks is null)
        {
            _layout.Stacks = DockStacks.Defaults(ShellItems.KnownFolderPath(DownloadsFolderId)).ToList();
            _store.Save(_layout);
            _logger.LogInformation("Dock stacks set up: {Paths}", string.Join(", ", _layout.Stacks.Select(s => s.Path)));
        }

        _logger.LogInformation("Dock: {Count} stack(s)", _layout.Stacks.Count);
        SyncStacks();
    }

    /// <summary>One item per stack of the layout, the existing ones kept (same folder).</summary>
    private void SyncStacks()
    {
        var stacks = _layout.Stacks ?? [];
        var old = _stackItems.ToList();
        _stackItems.Clear();
        foreach (var stack in stacks)
        {
            var item = old.FirstOrDefault(i => SameFolder(i.Stack.Path, stack.Path));
            if (item is null)
            {
                item = new DockStackItemViewModel(stack);
                Watch(item);
                _ = RefreshStackAsync(item);
            }
            else
            {
                old.Remove(item);
                var resorted = item.Stack.Sort != stack.Sort;
                item.Stack = stack;
                if (resorted)
                {
                    _ = RefreshStackAsync(item);
                }
            }

            _stackItems.Add(item);
        }

        foreach (var gone in old)
        {
            if (_stackWatches.Remove(gone, out var watch))
            {
                watch.Dispose();
            }
        }
    }

    private static bool SameFolder(string a, string b) =>
        string.Equals(Path.TrimEndingDirectorySeparator(a), Path.TrimEndingDirectorySeparator(b), StringComparison.OrdinalIgnoreCase);

    // ----- Actions -----

    /// <summary>Adds <paramref name="folder"/> as a stack (before the other stacks, nearest the apps), unless it is one already.</summary>
    public bool AddStack(string folder)
    {
        if (!Directory.Exists(folder))
        {
            return false;
        }

        _layout.Stacks ??= [];
        if (_layout.Stacks.Any(s => SameFolder(s.Path, folder)))
        {
            _logger.LogInformation("{Folder} is already a stack of the Dock", folder);
            return false;
        }

        _layout.Stacks.Insert(0, new DockStack(folder));
        _store.Save(_layout);
        _logger.LogInformation("Added the stack {Folder} to the Dock", folder);
        SyncStacks();
        Rebuild();
        return true;
    }

    public void RemoveStack(DockStackItemViewModel item)
    {
        if (_layout.Stacks?.RemoveAll(s => SameFolder(s.Path, item.Stack.Path)) > 0)
        {
            _store.Save(_layout);
            _logger.LogInformation("Removed the stack {Folder} from the Dock", item.Stack.Path);
            SyncStacks();
            Rebuild();
        }
    }

    /// <summary>Changes how a stack sorts, shows or opens (its menu).</summary>
    public void UpdateStack(DockStackItemViewModel item, DockStack stack)
    {
        var index = _layout.Stacks?.FindIndex(s => SameFolder(s.Path, item.Stack.Path)) ?? -1;
        if (index < 0 || _layout.Stacks![index] == stack)
        {
            return;
        }

        _layout.Stacks[index] = stack;
        _store.Save(_layout);
        _logger.LogInformation("Stack {Folder}: sorted by {Sort}, shown as {Display}, opens as {View}", stack.Path, stack.Sort, stack.Display, stack.View);
        SyncStacks();
    }

    /// <summary>Opens a stack's folder in File Explorer.</summary>
    public void OpenStackFolder(DockStackItemViewModel item) => _launcher.Open(item.Stack.Path);

    /// <summary>Opens an item of a stack (file with its app, folder in File Explorer).</summary>
    public void OpenStackEntry(string path) => _launcher.Open(path);

    /// <summary>
    /// Files dropped on a stack go into its folder, moved or copied as File Explorer would
    /// (moved on the same drive, Ctrl copies, Shift moves), with Windows' progress, conflict
    /// and error dialogs. Items already in the folder are left alone.
    /// </summary>
    public void DropIntoStack(DockStackItemViewModel item, IEnumerable<string> paths, bool ctrl, bool shift)
    {
        var folder = item.Stack.Path;
        foreach (var path in paths)
        {
            var target = Path.Combine(folder, Path.GetFileName(Path.TrimEndingDirectorySeparator(path)));
            if (SameFolder(Path.GetDirectoryName(Path.TrimEndingDirectorySeparator(path)) ?? string.Empty, folder)
                || SameFolder(path, folder))
            {
                continue;
            }

            var move = DockStacks.DropMoves(path, folder, ctrl, shift);
            try
            {
                if (Directory.Exists(path))
                {
                    if (move)
                    {
                        FileSystem.MoveDirectory(path, target, UIOption.AllDialogs);
                    }
                    else
                    {
                        FileSystem.CopyDirectory(path, target, UIOption.AllDialogs);
                    }
                }
                else if (File.Exists(path))
                {
                    if (move)
                    {
                        FileSystem.MoveFile(path, target, UIOption.AllDialogs);
                    }
                    else
                    {
                        FileSystem.CopyFile(path, target, UIOption.AllDialogs);
                    }
                }

                _logger.LogInformation("{Action} {Path} into the stack {Folder}", move ? "Moved" : "Copied", path, folder);
            }
            catch (OperationCanceledException)
            {
                _logger.LogInformation("Dropping {Path} into {Folder} cancelled", path, folder);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException or ArgumentException)
            {
                _logger.LogWarning(ex, "Could not drop {Path} into {Folder}", path, folder);
            }
        }
    }

    // ----- Contents -----

    private void Watch(DockStackItemViewModel item)
    {
        var watch = new StackWatch(item, StackRefreshDelay, arrived =>
        {
            _ = RefreshStackAsync(item);
            if (arrived)
            {
                _logger.LogInformation("New item in the stack {Name}: it bounces", item.Name);
                item.Attract();
            }
        });
        _stackWatches[item] = watch;
        if (!watch.TryStart(item.Stack.Path))
        {
            _logger.LogWarning("Cannot watch the stack folder {Folder}", item.Stack.Path);
        }
    }

    /// <summary>Reads the folder again: contents, piled thumbnails, icon and name.</summary>
    /// <param name="icon">Load the folder's icon again (new icon size).</param>
    private async Task RefreshStackAsync(DockStackItemViewModel item, bool icon = false)
    {
        var version = ++item.Version;
        var stack = item.Stack;
        var contents = await Task.Run(() => DockStacks.Read(stack.Path, stack.Sort));
        if (version != item.Version)
        {
            return; // a newer read is on its way
        }

        item.Contents = contents;
        StackRefreshed?.Invoke(this, item);

        if (icon || item.Icon is null)
        {
            item.Icon = await _icons.GetIconAsync(stack.Path);
            if (await _icons.GetDisplayNameAsync(stack.Path) is { Length: > 0 } name)
            {
                item.Name = name; // "Téléchargements"
            }
        }

        var layers = new List<ImageSource>(DockStacks.IconLayers);
        foreach (var entry in contents.Entries.Take(DockStacks.IconLayers))
        {
            if (await _icons.GetThumbnailAsync(entry.Path, _icons.IconPixels) is { } thumbnail)
            {
                layers.Add(thumbnail);
            }
        }

        if (version == item.Version)
        {
            item.Layers = layers;
        }
    }

    /// <summary>Watches a stack's folder; changes are gathered and reported on the UI thread.</summary>
    private sealed class StackWatch : IDisposable
    {
        private readonly DispatcherTimer _timer;
        private readonly Action<bool> _changed;
        private FileSystemWatcher? _watcher;
        private bool _arrived;

        public StackWatch(DockStackItemViewModel item, TimeSpan delay, Action<bool> changed)
        {
            _changed = changed;
            _timer = new DispatcherTimer { Interval = delay };
            _timer.Tick += (_, _) =>
            {
                _timer.Stop();
                var arrived = _arrived;
                _arrived = false;
                _changed(arrived);
            };
        }

        public bool TryStart(string folder)
        {
            try
            {
                // Names only: a download writing its file would raise a stream of changes.
                _watcher = new FileSystemWatcher(folder)
                {
                    NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName,
                    IncludeSubdirectories = false,
                };
                _watcher.Created += (_, e) => OnChange(e.FullPath, e.Name);
                _watcher.Renamed += (_, e) => OnChange(e.FullPath, e.Name);
                _watcher.Deleted += (_, _) => OnChange(null, null);
                _watcher.Error += (_, _) => OnChange(null, null);
                _watcher.EnableRaisingEvents = true;
                return true;
            }
            catch (Exception ex) when (ex is ArgumentException or IOException or UnauthorizedAccessException)
            {
                _watcher?.Dispose();
                _watcher = null;
                return false;
            }
        }

        // Watcher thread: a new name that is a finished file (not a partial download) counts as an arrival.
        private void OnChange(string? path, string? name)
        {
            var arrived = false;
            if (path is not null && name is not null)
            {
                try
                {
                    arrived = DockStacks.IsArrival(name, File.GetAttributes(path));
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    // Already gone (a temporary file).
                }
            }

            _timer.Dispatcher.BeginInvoke(() =>
            {
                _arrived |= arrived;
                _timer.Stop();
                _timer.Start();
            });
        }

        public void Dispose()
        {
            _watcher?.Dispose();
            _watcher = null;
            _timer.Stop();
        }
    }
}
