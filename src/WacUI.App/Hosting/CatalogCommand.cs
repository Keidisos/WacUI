using System.Diagnostics;
using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using WacUI.Core;
using WacUI.Core.Launchpad;
using WacUI.Interop;

namespace WacUI.Hosting;

/// <summary>
/// <c>WacUI.exe --catalog=&lt;pixels&gt;</c>: the short-lived helper that prepares the Launchpad.
/// It reads the Start menu apps, extracts the icons that are missing or old as PNG files and
/// writes catalog.json, then exits. Extracting Store app icons loads the Windows XAML stack
/// (about 45 DLLs) that is never unloaded: done here, that memory goes away with the process.
/// Started by <see cref="Services.LaunchpadCatalogService"/>; touches neither the taskbar nor the bars.
/// </summary>
internal static class CatalogCommand
{
    public const string Argument = "--catalog";

    /// <summary>Only one helper at a time writes the cache.</summary>
    private const string MutexName = @"Local\WacUI.Catalog";

    public static bool IsRequested(string[] args) => FindArgument(args) is not null;

    /// <summary>Must run on an STA thread (Program.Main): some shell extensions require it.</summary>
    public static int Run(string[] args, AppPaths paths, Serilog.ILogger log)
    {
        try
        {
            var pixels = ParsePixels(FindArgument(args)!);
            using var mutex = new Mutex(initiallyOwned: false, MutexName);
            try
            {
                if (!mutex.WaitOne(TimeSpan.Zero))
                {
                    log.Information("Catalog: another helper is already running");
                    return 3;
                }
            }
            catch (AbandonedMutexException)
            {
                // The previous helper died: the mutex is ours now.
            }

            try
            {
                Build(paths.LaunchpadCacheDirectory, pixels, log);
                return 0;
            }
            finally
            {
                mutex.ReleaseMutex();
            }
        }
        catch (Exception ex)
        {
            // Never the crash handlers of the shell: this process does not own the taskbar.
            log.Error(ex, "Catalog: failed");
            return 1;
        }
    }

    private static void Build(string directory, int pixels, Serilog.ILogger log)
    {
        var started = Stopwatch.StartNew();
        Directory.CreateDirectory(directory);
        var previous = LaunchpadCache.TryRead(directory);
        var known = previous?.Apps
            .Where(a => a.Icon is not null)
            .GroupBy(a => a.Icon!, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.First().IconStamp, StringComparer.OrdinalIgnoreCase)
            ?? [];

        var apps = LaunchpadCatalog.Clean(ShellItems.EnumerateApps().Select(e => new LaunchpadApp(e.Name, e.Id)));
        var enumerated = started.ElapsedMilliseconds;

        var now = DateTime.UtcNow;
        var extracted = 0;
        var entries = new List<LaunchpadCacheEntry>(apps.Count);
        foreach (var app in apps)
        {
            var file = LaunchpadCache.IconFileName(app.Id, pixels);
            var path = Path.Combine(directory, file);
            if (known.TryGetValue(file, out var stamp) && !LaunchpadCache.IsIconStale(stamp, now) && File.Exists(path))
            {
                entries.Add(new LaunchpadCacheEntry(app.Name, app.Id, file, stamp));
                continue;
            }

            if (TryWriteIcon(ShellItems.AppsFolderPrefix + app.Id, pixels, path))
            {
                extracted++;
                entries.Add(new LaunchpadCacheEntry(app.Name, app.Id, file, now.Ticks));
            }
            else
            {
                entries.Add(new LaunchpadCacheEntry(app.Name, app.Id));
            }
        }

        var catalog = new LaunchpadCacheFile(LaunchpadCacheFile.CurrentVersion, pixels, now, entries);
        LaunchpadCache.Write(directory, catalog);
        var removed = RemoveUnused(directory, catalog);

        log.Information("Catalog: {Count} apps, {Extracted} icons extracted at {Pixels} px, {Removed} files removed ({Enumerated} ms to list, {Ms} ms in all)",
            entries.Count, extracted, pixels, removed, enumerated, started.ElapsedMilliseconds);
    }

    private static bool TryWriteIcon(string parsingName, int pixels, string path)
    {
        var image = ShellItems.TryGetImage(parsingName, pixels);
        if (image is null)
        {
            return false;
        }

        var bitmap = BitmapSource.Create(image.Width, image.Height, 96, 96, PixelFormats.Bgra32, null, image.Pixels, image.Width * 4);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        var tmp = path + ".tmp";
        using (var stream = File.Create(tmp))
        {
            encoder.Save(stream);
        }

        File.Move(tmp, path, overwrite: true);
        return true;
    }

    private static int RemoveUnused(string directory, LaunchpadCacheFile catalog)
    {
        var removed = 0;
        var names = Directory.EnumerateFiles(directory).Select(Path.GetFileName).OfType<string>();
        foreach (var name in LaunchpadCache.UnusedFiles(names, catalog))
        {
            try
            {
                File.Delete(Path.Combine(directory, name));
                removed++;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // Still open somewhere: removed next time.
            }
        }

        return removed;
    }

    private static string? FindArgument(string[] args) =>
        args.FirstOrDefault(a => a.Equals(Argument, StringComparison.OrdinalIgnoreCase)
            || a.StartsWith(Argument + "=", StringComparison.OrdinalIgnoreCase));

    private static int ParsePixels(string argument)
    {
        var value = argument.Split('=', 2).ElementAtOrDefault(1);
        return int.TryParse(value, out var px) && px is >= 16 and <= 512 ? px : 64;
    }
}
