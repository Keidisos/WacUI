using Microsoft.Extensions.Logging;
using Windows.Media.Control;
using Windows.Storage.Streams;

namespace WacUI.Core.Media;

/// <summary>What is playing (the session Windows shows in its own media controls).</summary>
public sealed record MediaState(
    bool HasSession,
    string Title,
    string Artist,
    string? AppId,
    bool IsPlaying,
    bool CanPlayPause,
    bool CanPrevious,
    bool CanNext,
    byte[]? Thumbnail)
{
    public static MediaState None { get; } = new(false, string.Empty, string.Empty, null, false, false, false, false, null);
}

public interface IMediaService
{
    MediaState Current { get; }

    /// <summary>Raised on a thread-pool thread.</summary>
    event EventHandler<MediaState>? Changed;

    Task InitializeAsync();

    Task PlayPauseAsync();

    Task PreviousAsync();

    Task NextAsync();
}

/// <summary>
/// Now playing, from the documented Global System Media Transport Controls (the same source as
/// the media flyout of Windows): every app that reports its playback to Windows (browsers,
/// Spotify, Media Player…). Event-driven, no polling.
/// </summary>
public sealed class MediaService(ILogger<MediaService> logger) : IMediaService, IDisposable
{
    private readonly object _gate = new();
    private readonly SemaphoreSlim _reading = new(1, 1);
    private GlobalSystemMediaTransportControlsSessionManager? _manager;
    private GlobalSystemMediaTransportControlsSession? _session;
    private MediaState _current = MediaState.None;
    private bool _initialized;
    private int _retries;

    public MediaState Current
    {
        get { lock (_gate) { return _current; } }
    }

    public event EventHandler<MediaState>? Changed;

    public async Task InitializeAsync()
    {
        lock (_gate)
        {
            if (_initialized)
            {
                return;
            }

            _initialized = true;
        }

        try
        {
            _manager = await GlobalSystemMediaTransportControlsSessionManager.RequestAsync();
            _manager.CurrentSessionChanged += OnSessionChanged;
            await FollowAsync(_manager.GetCurrentSession()).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Media: transport controls unavailable");
        }
    }

    public Task PlayPauseAsync() => SendAsync(s => s.TryTogglePlayPauseAsync().AsTask());

    public Task PreviousAsync() => SendAsync(s => s.TrySkipPreviousAsync().AsTask());

    public Task NextAsync() => SendAsync(s => s.TrySkipNextAsync().AsTask());

    public void Dispose()
    {
        if (_manager is not null)
        {
            _manager.CurrentSessionChanged -= OnSessionChanged;
        }

        Unfollow();
    }

    private async Task SendAsync(Func<GlobalSystemMediaTransportControlsSession, Task<bool>> command)
    {
        var session = _session;
        if (session is null)
        {
            return;
        }

        try
        {
            await command(session).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            logger.LogDebug(ex, "Media: command failed");
        }
    }

    private async void OnSessionChanged(GlobalSystemMediaTransportControlsSessionManager sender, CurrentSessionChangedEventArgs args)
    {
        try
        {
            await FollowAsync(sender.GetCurrentSession()).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            logger.LogDebug(ex, "Media: session change failed");
        }
    }

    private async Task FollowAsync(GlobalSystemMediaTransportControlsSession? session)
    {
        Unfollow();
        _session = session;
        if (session is not null)
        {
            session.MediaPropertiesChanged += OnMediaPropertiesChanged;
            session.PlaybackInfoChanged += OnPlaybackInfoChanged;
            logger.LogInformation("Media: following {App}", session.SourceAppUserModelId);
        }

        await ReadAsync(withThumbnail: true).ConfigureAwait(false);
    }

    private void Unfollow()
    {
        if (_session is { } old)
        {
            old.MediaPropertiesChanged -= OnMediaPropertiesChanged;
            old.PlaybackInfoChanged -= OnPlaybackInfoChanged;
            _session = null;
        }
    }

    private async void OnMediaPropertiesChanged(GlobalSystemMediaTransportControlsSession sender, MediaPropertiesChangedEventArgs args)
    {
        try
        {
            await ReadAsync(withThumbnail: true).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            logger.LogDebug(ex, "Media: reading the track failed");
        }
    }

    private async void OnPlaybackInfoChanged(GlobalSystemMediaTransportControlsSession sender, PlaybackInfoChangedEventArgs args)
    {
        try
        {
            await ReadAsync(withThumbnail: false).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            logger.LogDebug(ex, "Media: reading the playback state failed");
        }
    }

    private async Task ReadAsync(bool withThumbnail)
    {
        await _reading.WaitAsync().ConfigureAwait(false);
        try
        {
            var session = _session;
            MediaState state;
            if (session is null)
            {
                state = MediaState.None;
            }
            else
            {
                var playback = session.GetPlaybackInfo();
                var controls = playback?.Controls;
                GlobalSystemMediaTransportControlsSessionMediaProperties? properties;
                try
                {
                    properties = await session.TryGetMediaPropertiesAsync();
                }
                catch (System.Runtime.InteropServices.COMException ex)
                {
                    // A session that has just appeared may not be ready yet (ERROR_NOT_READY): try again shortly.
                    logger.LogDebug("Media: track not ready ({Code:X8}), retrying", ex.HResult);
                    if (++_retries <= 5)
                    {
                        _ = RetryAsync();
                    }

                    return;
                }

                _retries = 0;
                var thumbnail = withThumbnail
                    ? await ReadThumbnailAsync(properties?.Thumbnail).ConfigureAwait(false)
                    : Current.Thumbnail;
                state = new MediaState(
                    HasSession: !string.IsNullOrEmpty(properties?.Title),
                    Title: properties?.Title ?? string.Empty,
                    Artist: properties?.Artist ?? string.Empty,
                    AppId: session.SourceAppUserModelId,
                    IsPlaying: playback?.PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing,
                    CanPlayPause: controls?.IsPlayPauseToggleEnabled ?? false,
                    CanPrevious: controls?.IsPreviousEnabled ?? false,
                    CanNext: controls?.IsNextEnabled ?? false,
                    Thumbnail: thumbnail);
            }

            lock (_gate)
            {
                if (state.HasSession == _current.HasSession && state.Title == _current.Title && state.Artist == _current.Artist
                    && state.IsPlaying == _current.IsPlaying && state.CanPlayPause == _current.CanPlayPause
                    && state.CanPrevious == _current.CanPrevious && state.CanNext == _current.CanNext
                    && ReferenceEquals(state.Thumbnail, _current.Thumbnail))
                {
                    return;
                }

                _current = state;
            }

            Changed?.Invoke(this, state);
        }
        finally
        {
            _reading.Release();
        }
    }

    private async Task RetryAsync()
    {
        await Task.Delay(500).ConfigureAwait(false);
        try
        {
            await ReadAsync(withThumbnail: true).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            logger.LogDebug(ex, "Media: reading the track failed");
        }
    }

    private static async Task<byte[]?> ReadThumbnailAsync(IRandomAccessStreamReference? reference)
    {
        if (reference is null)
        {
            return null;
        }

        try
        {
            using var stream = await reference.OpenReadAsync();
            if (stream.Size == 0 || stream.Size > 8 * 1024 * 1024)
            {
                return null;
            }

            using var reader = new DataReader(stream);
            await reader.LoadAsync((uint)stream.Size);
            var bytes = new byte[stream.Size];
            reader.ReadBytes(bytes);
            return bytes;
        }
        catch (Exception)
        {
            return null;
        }
    }
}
