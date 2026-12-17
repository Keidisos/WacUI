using System.IO;
using System.Security.Principal;
using System.Windows.Threading;
using Microsoft.Extensions.Logging;
using Microsoft.VisualBasic.FileIO;
using WacUI.Interop;

namespace WacUI.Services;

/// <summary>
/// Recycle Bin state (empty/full) watched through the per-user $Recycle.Bin folders of each
/// fixed drive (no polling), plus open, empty and "move to Recycle Bin".
/// </summary>
public sealed class RecycleBinService : IDisposable
{
    private readonly ILogger<RecycleBinService> _logger;
    private readonly List<FileSystemWatcher> _watchers = [];
    private readonly DispatcherTimer _timer;

    public RecycleBinService(ILogger<RecycleBinService> logger)
    {
        _logger = logger;
        _timer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(300) };
        _timer.Tick += (_, _) =>
        {
            _timer.Stop();
            Refresh();
        };
    }

    public bool IsEmpty { get; private set; } = true;

    /// <summary>Raised on the UI thread when the bin switches between empty and full.</summary>
    public event EventHandler<bool>? Changed;

    /// <summary>Raised on the UI thread when items may have entered or left the bin.</summary>
    public event EventHandler? ContentsChanged;

    /// <summary>Call on the UI thread.</summary>
    public void Start()
    {
        var sid = WindowsIdentity.GetCurrent().User?.Value;
        if (sid is not null)
        {
            foreach (var drive in DriveInfo.GetDrives().Where(d => d.DriveType == DriveType.Fixed && d.IsReady))
            {
                var folder = Path.Combine(drive.RootDirectory.FullName, "$Recycle.Bin", sid);
                if (!Directory.Exists(folder))
                {
                    continue;
                }

                try
                {
                    var watcher = new FileSystemWatcher(folder)
                    {
                        NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName,
                        IncludeSubdirectories = false,
                    };
                    watcher.Created += OnFolderChanged;
                    watcher.Deleted += OnFolderChanged;
                    watcher.Renamed += OnFolderChanged;
                    watcher.EnableRaisingEvents = true;
                    _watchers.Add(watcher);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
                {
                    _logger.LogDebug(ex, "Cannot watch {Folder}", folder);
                }
            }
        }

        _logger.LogInformation("Recycle Bin: watching {Count} drive(s)", _watchers.Count);
        Refresh();
    }

    public void Open(AppLauncher launcher) => launcher.Open("shell:RecycleBinFolder");

    /// <summary>Empties the bin with Windows' own confirmation.</summary>
    public void Empty(nint owner)
    {
        if (RecycleBinInterop.Empty(owner))
        {
            _logger.LogInformation("Recycle Bin emptied");
        }

        Refresh();
    }

    /// <summary>Moves files/folders to the Recycle Bin (undoable), with Windows' progress and error dialogs.</summary>
    public void Recycle(IEnumerable<string> paths)
    {
        foreach (var path in paths)
        {
            try
            {
                if (Directory.Exists(path))
                {
                    FileSystem.DeleteDirectory(path, UIOption.OnlyErrorDialogs, RecycleOption.SendToRecycleBin);
                }
                else if (File.Exists(path))
                {
                    FileSystem.DeleteFile(path, UIOption.OnlyErrorDialogs, RecycleOption.SendToRecycleBin);
                }

                _logger.LogInformation("Moved to the Recycle Bin: {Path}", path);
            }
            catch (OperationCanceledException)
            {
                _logger.LogInformation("Recycling {Path} cancelled", path);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
            {
                _logger.LogWarning(ex, "Could not recycle {Path}", path);
            }
        }

        Refresh();
    }

    private void OnFolderChanged(object sender, FileSystemEventArgs e) =>
        _timer.Dispatcher.BeginInvoke(() =>
        {
            _timer.Stop();
            _timer.Start();
        });

    private void Refresh()
    {
        var count = RecycleBinInterop.TryGetItemCount();
        var empty = count is null or 0;
        ContentsChanged?.Invoke(this, EventArgs.Empty);
        if (empty == IsEmpty)
        {
            return;
        }

        IsEmpty = empty;
        _logger.LogInformation("Recycle Bin is now {State}", empty ? "empty" : "full");
        Changed?.Invoke(this, empty);
    }

    public void Dispose()
    {
        _timer.Stop();
        foreach (var watcher in _watchers)
        {
            watcher.Dispose();
        }
    }
}
