using System.Collections.Concurrent;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Extensions.Logging;
using WacUI.Interop;

namespace WacUI.Services;

/// <summary>
/// High-resolution shell icons and display names, produced on one dedicated STA thread
/// (some shell extensions require it) and cached in memory as frozen bitmaps.
/// </summary>
public sealed class ShellIconProvider : IDisposable
{
    /// <summary>
    /// Pixel size requested from the shell. The Dock sets it to its magnified size at the screen
    /// scale: a source close to the drawn size keeps per-frame scaling cheap (magnification).
    /// </summary>
    public int IconPixels { get; private set; } = 256;

    private readonly ILogger<ShellIconProvider> _logger;
    private readonly BlockingCollection<Action> _queue = new();
    private readonly ConcurrentDictionary<string, BitmapSource?> _icons = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, string?> _names = new(StringComparer.OrdinalIgnoreCase);
    private readonly Thread _thread;

    public ShellIconProvider(ILogger<ShellIconProvider> logger)
    {
        _logger = logger;
        _thread = new Thread(Run) { IsBackground = true, Name = "WacUI shell icons" };
        _thread.SetApartmentState(ApartmentState.STA);
        _thread.Start();
    }

    /// <summary>First icon that the shell can produce among <paramref name="candidates"/> (parsing names).</summary>
    public Task<ImageSource?> GetIconAsync(params string?[] candidates) =>
        Enqueue<ImageSource?>(() =>
        {
            foreach (var candidate in candidates)
            {
                if (string.IsNullOrWhiteSpace(candidate))
                {
                    continue;
                }

                var icon = _icons.GetOrAdd(candidate, Load);
                if (icon is not null)
                {
                    return icon;
                }
            }

            return null;
        });

    /// <summary>The Recycle Bin's empty or full icon, whatever File Explorer shows for it now.</summary>
    public Task<ImageSource?> GetRecycleBinIconAsync(bool empty) =>
        Enqueue<ImageSource?>(() => _icons.GetOrAdd(empty ? "wacui:recyclebin-empty" : "wacui:recyclebin-full", _ =>
        {
            var icon = ShellItems.TryExtractRecycleBinIcon(empty, IconPixels);
            if (icon == 0)
            {
                return null;
            }

            try
            {
                var bitmap = System.Windows.Interop.Imaging.CreateBitmapSourceFromHIcon(icon, System.Windows.Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
                bitmap.Freeze();
                return bitmap;
            }
            finally
            {
                ShellItems.DestroyIcon(icon);
            }
        }));

    public Task<string?> GetDisplayNameAsync(string parsingName) =>
        Enqueue(() => _names.GetOrAdd(parsingName, ShellItems.TryGetDisplayName));

    /// <summary>Runs shell work (e.g. enumerating the Start menu) on the STA shell thread.</summary>
    public Task<T> RunAsync<T>(Func<T> work) => Enqueue(work);

    /// <summary>
    /// Changes the requested size (the Dock moved to a screen with another scale) and drops the
    /// cached icons. Queued on the shell thread, so requests made after this call get the new size.
    /// </summary>
    public Task<bool> SetIconPixelsAsync(int pixels) =>
        Enqueue(() =>
        {
            if (pixels == IconPixels)
            {
                return false;
            }
            IconPixels = pixels;
            _icons.Clear();
            return true;
        });

    /// <summary>
    /// A file's thumbnail (or its icon) at <paramref name="pixels"/>, for stacks. Not cached: a
    /// folder's contents change and can be many. Skipped once <paramref name="cancel"/> is set (the
    /// stack closed before its turn came).
    /// </summary>
    public Task<ImageSource?> GetThumbnailAsync(string path, int pixels, CancellationToken cancel = default) =>
        Enqueue<ImageSource?>(() => cancel.IsCancellationRequested ? null : ToBitmap(ShellItems.TryGetImage(path, pixels, thumbnail: true)));

    /// <summary>Forgets a cached icon (e.g. the Recycle Bin switching between empty and full).</summary>
    public void Invalidate(string parsingName) => _icons.TryRemove(parsingName, out _);

    public void Dispose() => _queue.CompleteAdding();

    private BitmapSource? Load(string parsingName)
    {
        var image = ShellItems.TryGetImage(parsingName, IconPixels);
        if (image is null)
        {
            _logger.LogDebug("No icon for {Name}", parsingName);
            return null;
        }

        return ToBitmap(image);
    }

    private static BitmapSource? ToBitmap(ShellImage? image)
    {
        if (image is null)
        {
            return null;
        }

        var bitmap = BitmapSource.Create(image.Width, image.Height, 96, 96, PixelFormats.Bgra32, null, image.Pixels, image.Width * 4);
        bitmap.Freeze();
        return bitmap;
    }

    private Task<T> Enqueue<T>(Func<T> work)
    {
        var tcs = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        try
        {
            _queue.Add(() =>
            {
                try
                {
                    tcs.SetResult(work());
                }
                catch (Exception ex)
                {
                    _logger.LogWarning(ex, "Shell icon request failed");
                    tcs.SetResult(default!);
                }
            });
        }
        catch (InvalidOperationException)
        {
            tcs.SetResult(default!); // shutting down
        }

        return tcs.Task;
    }

    private void Run()
    {
        foreach (var work in _queue.GetConsumingEnumerable())
        {
            work();
        }
    }
}
