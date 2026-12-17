using System.Windows.Media;
using Microsoft.Extensions.Logging;
using WacUI.Core.Dock;
using WacUI.Interop;

namespace WacUI.ViewModels;

/// <summary>
/// The Recycle Bin as a stack: its deleted items, newest first, shown above it on a click
/// (restore, delete for good). The bin is read when it opens, and again while it is open
/// when items enter or leave it.
/// </summary>
public sealed partial class DockViewModel
{
    private bool _trashStale = true;

    /// <summary>Items entered or left the Recycle Bin. UI thread.</summary>
    public event EventHandler? TrashChanged;

    private void StartTrashStack()
    {
        Trash.Stack = (_layout.Trash ?? DockTrashItemViewModel.Defaults) with { Path = DockTrashItemViewModel.FolderPath };
        _recycleBin.ContentsChanged += (_, _) =>
        {
            _trashStale = true;
            TrashChanged?.Invoke(this, EventArgs.Empty);
            if (Trash.Stack.Display == StackDisplay.Stack)
            {
                _ = RefreshTrashAsync(); // its icon shows the newest items
            }
        };
    }

    /// <summary>Reads the bin if it changed since its last read; raises <see cref="StackRefreshed"/> when read.</summary>
    /// <param name="force">Read it even if nothing was reported (the user asks to see it).</param>
    public async Task RefreshTrashAsync(bool force = false)
    {
        if (!_trashStale && !force)
        {
            return;
        }

        _trashStale = false;
        var version = ++Trash.Version;
        var sort = Trash.Stack.Sort;
        IReadOnlyList<RecycledItem> items;
        try
        {
            items = await _icons.RunAsync(ShellItems.EnumerateRecycleBin);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            _logger.LogWarning(ex, "Could not read the Recycle Bin");
            items = [];
        }

        if (version != Trash.Version)
        {
            return; // a newer read is on its way
        }

        var entries = items.Select(i => new StackEntry(
            i.File ?? $"::{Convert.ToBase64String(i.Id)}",
            i.Name,
            i.IsFolder,
            i.DeletedUtc,
            i.ModifiedUtc)
        { ShellId = i.Id }).ToList();
        var sorted = DockStacks.Sort(entries, sort);
        Trash.Contents = new StackContents(true, sorted.Take(DockStacks.MaxEntries).ToList(), sorted.Count);
        _logger.LogDebug("Recycle Bin read: {Count} item(s)", sorted.Count);
        StackRefreshed?.Invoke(this, Trash);
        await UpdateTrashLayersAsync(version);
    }

    /// <summary>Thumbnails of the newest deleted items for the bin's icon (Display = Stack).</summary>
    private async Task UpdateTrashLayersAsync(int version)
    {
        var layers = new List<ImageSource>(DockStacks.IconLayers);
        if (Trash.Stack.Display == StackDisplay.Stack)
        {
            foreach (var entry in Trash.Contents.Entries.Take(DockStacks.IconLayers))
            {
                if (await _icons.GetThumbnailAsync(entry.Path, _icons.IconPixels) is { } thumbnail)
                {
                    layers.Add(thumbnail);
                }
            }
        }

        if (version == Trash.Version)
        {
            Trash.Layers = layers;
        }
    }

    /// <summary>Changes how the Recycle Bin sorts or opens (its menu).</summary>
    public void UpdateTrashStack(DockStack stack)
    {
        stack = stack with { Path = DockTrashItemViewModel.FolderPath };
        if (Trash.Stack == stack)
        {
            return;
        }

        var resorted = Trash.Stack.Sort != stack.Sort;
        Trash.Stack = stack;
        _layout.Trash = stack;
        _store.Save(_layout);
        _logger.LogInformation("Recycle Bin: sorted by {Sort}, shown as {Display}, opens as {View}", stack.Sort, stack.Display, stack.View);
        if (resorted || stack.Display == StackDisplay.Stack)
        {
            // Read it all again: the first items may change, and the pile shows them.
            _ = RefreshTrashAsync(force: true);
        }
        else
        {
            Trash.Layers = [];
        }
    }
}
