using System.Diagnostics;
using Microsoft.Extensions.Logging;
using WacUI.Core;
using WacUI.Core.Launchpad;
using WacUI.Hosting;
using WacUI.Interop;

namespace WacUI.Services;

/// <summary>
/// The Launchpad catalog on disk and the helper process that refreshes it
/// (<see cref="CatalogCommand"/>). Use from the UI thread.
/// </summary>
public sealed class LaunchpadCatalogService(AppPaths paths, ILogger<LaunchpadCatalogService> logger) : IDisposable
{
    /// <summary>Opening the Launchpad again within this delay does not start another helper.</summary>
    private static readonly TimeSpan MinInterval = TimeSpan.FromSeconds(30);

    /// <summary>A helper still running after this is stuck (a hung shell extension): it is stopped.</summary>
    private static readonly TimeSpan HelperTimeout = TimeSpan.FromSeconds(90);

    private Task<bool>? _running;
    private Process? _process;
    private long _lastRunTick = long.MinValue / 2;
    private int _lastPixels;

    public string Directory => paths.LaunchpadCacheDirectory;

    /// <summary>The catalog written by the last helper, or null (none yet, or unreadable).</summary>
    public Task<LaunchpadCacheFile?> LoadAsync() => Task.Run(() => LaunchpadCache.TryRead(Directory));

    /// <summary>
    /// Runs the helper (icons at <paramref name="pixels"/>) unless it ran less than 30 s ago at the
    /// same size; joins the helper already running. True when a new catalog may have been written.
    /// </summary>
    public Task<bool> RefreshAsync(int pixels)
    {
        if (_running is { IsCompleted: false })
        {
            return _running;
        }

        var now = Environment.TickCount64;
        if (pixels == _lastPixels && now - _lastRunTick < MinInterval.TotalMilliseconds)
        {
            return Task.FromResult(false);
        }

        _lastPixels = pixels;
        _lastRunTick = now;
        return _running = RunHelperAsync(pixels);
    }

    public void Dispose()
    {
        // Normally the helper exits on its own in a few seconds; never leave a stuck one behind.
        try
        {
            if (_process is { HasExited: false })
            {
                _process.Kill();
            }
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception)
        {
        }
    }

    private async Task<bool> RunHelperAsync(int pixels)
    {
        var exe = Environment.ProcessPath;
        if (exe is null)
        {
            logger.LogWarning("Launchpad catalog: the executable path is unknown");
            return false;
        }

        var started = Stopwatch.StartNew();
        try
        {
            using var process = HelperProcess.Start(exe, $"{CatalogCommand.Argument}={pixels}");
            if (process is null)
            {
                return true; // already done
            }

            _process = process;
            using var timeout = new CancellationTokenSource(HelperTimeout);
            try
            {
                await process.WaitForExitAsync(timeout.Token);
            }
            catch (OperationCanceledException)
            {
                logger.LogWarning("Launchpad catalog: the helper (PID {Pid}) is stuck, stopping it", process.Id);
                process.Kill();
                return false;
            }
            finally
            {
                _process = null;
            }

            logger.LogDebug("Launchpad catalog: helper exited with {Code} after {Ms} ms", process.ExitCode, started.ElapsedMilliseconds);
            return process.ExitCode == 0;
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            logger.LogWarning(ex, "Launchpad catalog: could not run the helper");
            return false;
        }
    }
}
