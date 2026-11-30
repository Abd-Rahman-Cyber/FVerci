using System.Diagnostics;
using Verci.Core;
using Verci.Models;
using Windows.Media.Control;
using Windows.Storage.Streams;

namespace Verci.Services;

public sealed record PlayerDiagnostic(
    string PlayerName,
    bool IsRunning,
    bool HasSession,
    bool IsActiveSource,
    string? DetectedTrack,
    string StatusMessage);

/// <summary>
/// Connects to Windows GlobalSystemMediaTransportControls (SMTC) to detect
/// Spotify and Apple Music playback, track metadata, album art, and 60fps interpolated position.
/// </summary>
public sealed class MediaSessionService : IDisposable
{
    private GlobalSystemMediaTransportControlsSessionManager? _manager;
    private GlobalSystemMediaTransportControlsSession? _activeSession;
    private TrackInfo? _currentTrack;
    private DateTime _lastAnchorUtc = DateTime.UtcNow;
    private TimeSpan _lastAnchorPosition = TimeSpan.Zero;
    private bool _isPlaying;
    private volatile bool _isDisposed;
    private string _lastTrackSignature = "";
    private readonly CoalescingRefreshGate _refreshGate = new();

    public TrackInfo? CurrentTrack => _currentTrack;
    public PlayerDiagnostic SpotifyStatus { get; private set; } = new("Spotify", false, false, false, null, "Not running");
    public PlayerDiagnostic AppleMusicStatus { get; private set; } = new("Apple Music", false, false, false, null, "Not running");

    public event Action<TrackInfo?>? TrackChanged;
    public event Action? DiagnosticsUpdated;

    public async Task InitializeAsync()
    {
        try
        {
            var manager = await GlobalSystemMediaTransportControlsSessionManager.RequestAsync();
            if (_isDisposed) return;
            _manager = manager;
            manager.SessionsChanged += OnSessionsChanged;
            manager.CurrentSessionChanged += OnCurrentSessionChanged;
            await RefreshAsync();
            AppLogger.Info("media: SMTC session manager initialized");
        }
        catch (Exception ex)
        {
            AppLogger.Error("media: failed to initialize SMTC", ex);
        }
    }

    public async Task RefreshAsync()
    {
        if (_isDisposed || _manager is null) return;
        // SMTC can raise a track/session notification while the previous refresh
        // is awaiting metadata or album art. Preserve one follow-up refresh so the
        // latest state is not lost when the current poll finishes.
        if (!_refreshGate.TryEnter()) return;

        try
        {
            var manager = _manager;
            if (_isDisposed || manager is null) return;
            var sessions = manager.GetSessions();
            bool spotifyRunning = IsProcessRunning("Spotify");
            bool appleRunning = IsProcessRunning("AppleMusic");

            GlobalSystemMediaTransportControlsSession? spotifySession = null;
            GlobalSystemMediaTransportControlsSession? appleSession = null;

            foreach (var s in sessions)
            {
                var id = s.SourceAppUserModelId ?? "";
                if (id.Contains("Spotify", StringComparison.OrdinalIgnoreCase))
                    spotifySession = s;
                else if (id.Contains("AppleMusic", StringComparison.OrdinalIgnoreCase) ||
                         id.Contains("AppleInc.AppleMusic", StringComparison.OrdinalIgnoreCase))
                    appleSession = s;
            }

            // Pick active playing session; if both play, prefer Spotify (matching original Verci behavior)
            GlobalSystemMediaTransportControlsSession? chosen = null;
            MediaSource chosenSource = MediaSource.None;

            bool spotifyPlaying = spotifySession?.GetPlaybackInfo()?.PlaybackStatus ==
                                  GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing;
            bool applePlaying = appleSession?.GetPlaybackInfo()?.PlaybackStatus ==
                                GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing;

            if (spotifyPlaying)
            {
                chosen = spotifySession;
                chosenSource = MediaSource.Spotify;
            }
            else if (applePlaying)
            {
                chosen = appleSession;
                chosenSource = MediaSource.AppleMusic;
            }
            else if (spotifySession is not null)
            {
                chosen = spotifySession;
                chosenSource = MediaSource.Spotify;
            }
            else if (appleSession is not null)
            {
                chosen = appleSession;
                chosenSource = MediaSource.AppleMusic;
            }

            if (_activeSession != chosen)
            {
                if (_activeSession is not null)
                {
                    _activeSession.MediaPropertiesChanged -= OnSessionChanged;
                    _activeSession.PlaybackInfoChanged -= OnSessionChanged;
                    _activeSession.TimelinePropertiesChanged -= OnSessionChanged;
                }

                _activeSession = chosen;
                if (_activeSession is not null)
                {
                    _activeSession.MediaPropertiesChanged += OnSessionChanged;
                    _activeSession.PlaybackInfoChanged += OnSessionChanged;
                    _activeSession.TimelinePropertiesChanged += OnSessionChanged;
                }
            }

            string? spotifyTrackStr = null;
            string? appleTrackStr = null;

            if (chosen is not null)
            {
                var props = await chosen.TryGetMediaPropertiesAsync();
                if (_isDisposed) return;
                var timeline = chosen.GetTimelineProperties();
                var playback = chosen.GetPlaybackInfo();

                string title = props?.Title?.Trim() ?? "";
                string artist = props?.Artist?.Trim() ?? "";
                string album = props?.AlbumTitle?.Trim() ?? "";

                if (chosenSource == MediaSource.Spotify && !string.IsNullOrEmpty(title))
                    spotifyTrackStr = $"{artist} — {title}";
                if (chosenSource == MediaSource.AppleMusic && !string.IsNullOrEmpty(title))
                    appleTrackStr = $"{artist} — {title}";

                bool playing = playback?.PlaybackStatus ==
                               GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing;
                _isPlaying = playing;

                // Update timeline anchor
                var rawPos = timeline.Position;
                if (timeline.LastUpdatedTime != DateTimeOffset.MinValue && playing)
                {
                    var elapsedSinceUpdate = DateTimeOffset.UtcNow - timeline.LastUpdatedTime;
                    if (elapsedSinceUpdate.TotalSeconds is >= 0 and < 300)
                        rawPos += elapsedSinceUpdate;
                }

                _lastAnchorPosition = rawPos;
                _lastAnchorUtc = DateTime.UtcNow;

                string sig = $"{chosenSource}|{artist}|{title}|{album}";
                if (sig != _lastTrackSignature && !string.IsNullOrEmpty(title))
                {
                    _lastTrackSignature = sig;
                    byte[]? artBytes = await ReadThumbnailAsync(props?.Thumbnail);

                    _currentTrack = new TrackInfo
                    {
                        Title = title,
                        Artist = artist,
                        Album = album,
                        AlbumArtBytes = artBytes,
                        Position = rawPos,
                        Duration = timeline.EndTime > TimeSpan.Zero ? timeline.EndTime : TimeSpan.FromMinutes(3.5),
                        IsPlaying = playing,
                        Source = chosenSource
                    };

                    AppLogger.Info($"media: track detected [{chosenSource}] {artist} - {title}");
                    TrackChanged?.Invoke(_currentTrack);
                }
                else if (_currentTrack is not null)
                {
                    _currentTrack.IsPlaying = playing;
                    _currentTrack.Position = rawPos;
                }
            }
            else if (_currentTrack is not null)
            {
                _lastTrackSignature = "";
                _currentTrack = null;
                _isPlaying = false;
                TrackChanged?.Invoke(null);
            }

            SpotifyStatus = new PlayerDiagnostic(
                "Spotify",
                spotifyRunning || spotifySession is not null,
                spotifySession is not null,
                chosenSource == MediaSource.Spotify,
                spotifyTrackStr,
                spotifySession is not null
                    ? (spotifyPlaying ? "Playing" : "Paused / Ready")
                    : (spotifyRunning ? "Running (no media session)" : "Not running"));

            AppleMusicStatus = new PlayerDiagnostic(
                "Apple Music",
                appleRunning || appleSession is not null,
                appleSession is not null,
                chosenSource == MediaSource.AppleMusic,
                appleTrackStr,
                appleSession is not null
                    ? (applePlaying ? "Playing" : "Paused / Ready")
                    : (appleRunning ? "Running (no media session)" : "Not running"));

            DiagnosticsUpdated?.Invoke();
        }
        catch (Exception ex)
        {
            AppLogger.Error("media: refresh error", ex);
        }
        finally
        {
            bool refreshPending = _refreshGate.ExitAndCheckPending();
            if (!_isDisposed && refreshPending)
                _ = RefreshAsync();
        }
    }

    public TimeSpan GetInterpolatedPosition()
    {
        if (_currentTrack is null) return TimeSpan.Zero;
        if (!_isPlaying) return _lastAnchorPosition;
        var pos = _lastAnchorPosition + (DateTime.UtcNow - _lastAnchorUtc);
        if (_currentTrack.Duration > TimeSpan.Zero && pos > _currentTrack.Duration)
            return _currentTrack.Duration;
        return pos < TimeSpan.Zero ? TimeSpan.Zero : pos;
    }

    public async Task TogglePlayPauseAsync()
    {
        if (_activeSession is not null)
            await _activeSession.TryTogglePlayPauseAsync();
    }

    public async Task NextTrackAsync()
    {
        if (_activeSession is not null)
            await _activeSession.TrySkipNextAsync();
    }

    public async Task PreviousTrackAsync()
    {
        if (_activeSession is not null)
            await _activeSession.TrySkipPreviousAsync();
    }

    private void OnSessionChanged(GlobalSystemMediaTransportControlsSession sender, object args)
        => _ = RefreshAsync();

    private void OnSessionsChanged(GlobalSystemMediaTransportControlsSessionManager sender, SessionsChangedEventArgs args)
        => _ = RefreshAsync();

    private void OnCurrentSessionChanged(GlobalSystemMediaTransportControlsSessionManager sender, CurrentSessionChangedEventArgs args)
        => _ = RefreshAsync();

    private static bool IsProcessRunning(string processName)
    {
        var processes = Process.GetProcessesByName(processName);
        try
        {
            return processes.Length > 0;
        }
        finally
        {
            foreach (var process in processes)
                process.Dispose();
        }
    }

    private static async Task<byte[]?> ReadThumbnailAsync(IRandomAccessStreamReference? thumbRef)
    {
        if (thumbRef is null) return null;
        try
        {
            using var stream = await thumbRef.OpenReadAsync();
            using var netStream = stream.AsStreamForRead();
            using var ms = new MemoryStream();
            await netStream.CopyToAsync(ms);
            return ms.ToArray();
        }
        catch
        {
            return null;
        }
    }

    public void Dispose()
    {
        if (_isDisposed) return;
        _isDisposed = true;

        if (_manager is not null)
        {
            _manager.SessionsChanged -= OnSessionsChanged;
            _manager.CurrentSessionChanged -= OnCurrentSessionChanged;
        }

        if (_activeSession is not null)
        {
            _activeSession.MediaPropertiesChanged -= OnSessionChanged;
            _activeSession.PlaybackInfoChanged -= OnSessionChanged;
            _activeSession.TimelinePropertiesChanged -= OnSessionChanged;
        }

        _activeSession = null;
        _manager = null;
        // Do not dispose the semaphore while an event-triggered refresh may still
        // be unwinding through its finally block and releasing it.
    }
}
