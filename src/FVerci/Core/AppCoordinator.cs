using SkiaSharp;
using System.Diagnostics;
using Verci.Models;
using Verci.Renderers;
using Verci.Services;
using Verci.Views;

namespace Verci.Core;

/// <summary>
/// Central application coordinator: owns media session, lyrics fetching, album palette
/// extraction, preview mode playback, and multi-monitor overlay windows.
/// </summary>
public sealed class AppCoordinator : IDisposable
{
    public SettingsService Settings { get; } = new();
    public MediaSessionService Media { get; } = new();
    public LyricsService Lyrics { get; } = new();

    private readonly Dictionary<VisualStyle, ILyricRenderer> _renderers = new()
    {
        [VisualStyle.Codestyle] = new CodestyleRenderer(withIcons: false),
        [VisualStyle.CodestyleVisual] = new CodestyleRenderer(withIcons: true),
        [VisualStyle.Branches] = new BranchesRenderer(),
        [VisualStyle.Constellation] = new ConstellationRenderer(),
        [VisualStyle.AppleDesign] = new AppleDesignRenderer(),
        [VisualStyle.NativeDesign] = new NativeDesignRenderer(),
        [VisualStyle.NativeDesignMap] = new NativeDesignMapRenderer(),
        [VisualStyle.Ship] = new ShipRenderer(),
        [VisualStyle.KineticType] = new KineticTypeRenderer(),
        [VisualStyle.Fisheye] = new FisheyeRenderer(),
        [VisualStyle.Visual] = new VisualRenderer(),
        [VisualStyle.FisheyeVisual] = new FisheyeRenderer(withIcons: true)
    };

    private readonly List<OverlayWindow> _overlayWindows = [];
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private CancellationTokenSource? _lyricsCts;
    private string _overlayConfigurationSignature = "";

    private List<LyricLine> _liveLines = [];
    private AlbumPalette _albumPalette = ColorExtractorService.ExtractPalette(null);

    private readonly TrackInfo _previewTrack;
    private readonly List<LyricLine> _previewLines;
    private DateTime _previewStartedUtc = DateTime.UtcNow;

    public bool IsPreviewMode { get; private set; }
    public string LyricsStatusText { get; private set; } = "Waiting for music...";
    public string LyricsSourceText { get; private set; } = "—";
    public bool HasSyncedLyrics => (IsPreviewMode ? _previewLines.Count : _liveLines.Count) > 0;
    public IReadOnlyList<LyricLine> CurrentLines => IsPreviewMode ? _previewLines : _liveLines;

    public event Action? StateChanged;

    public AppCoordinator()
    {
        _renderers[VisualStyle.Random] = new RandomStyleRenderer(GetRenderer);
        (_previewTrack, _previewLines) = LyricsService.GetPreviewTrack();
    }

    public async Task InitializeAsync()
    {
        Settings.Load();
        _overlayConfigurationSignature = CreateOverlayConfigurationSignature();
        UpdatePowerState();

        Media.TrackChanged += OnTrackChanged;
        Media.DiagnosticsUpdated += OnMediaDiagnosticsUpdated;
        Settings.SettingsChanged += OnSettingsChanged;

        // Bring up the overlay independently of SMTC. The player session manager can
        // take several seconds to answer on a cold Windows session, so it must not
        // hold the main window hostage during startup.
        SyncOverlayWindows();
        await Media.InitializeAsync();
    }

    public void SetPreviewMode(bool enabled)
    {
        IsPreviewMode = enabled;
        if (enabled)
            _previewStartedUtc = DateTime.UtcNow;
        StateChanged?.Invoke();
    }

    public async Task RetryLyricsAsync()
    {
        if (Media.CurrentTrack is null) return;
        await LoadLyricsForTrackAsync(Media.CurrentTrack, bypassCache: true);
    }

    public RenderContext BuildRenderContext(float width, float height, bool usePreviewWhenIdle = false)
    {
        var s = Settings.Current;
        IReadOnlyList<LyricLine> lines;
        TimeSpan pos;
        bool preview = IsPreviewMode || (usePreviewWhenIdle && _liveLines.Count == 0);

        if (preview)
        {
            lines = _previewLines;
            double totalMs = _previewTrack.Duration.TotalMilliseconds;
            double elapsedMs = (DateTime.UtcNow - _previewStartedUtc).TotalMilliseconds % totalMs;
            pos = TimeSpan.FromMilliseconds(elapsedMs);
        }
        else
        {
            lines = _liveLines;
            var track = Media.CurrentTrack;
            int offsetMs = track is not null ? Settings.GetSongOffsetMs(track.Artist, track.Title) : 0;
            pos = Media.GetInterpolatedPosition() + TimeSpan.FromMilliseconds(offsetMs);
            if (pos < TimeSpan.Zero) pos = TimeSpan.Zero;
        }

        // The home-screen canvas is a style preview. Keep it visually populated before the
        // first live lyric arrives (or during an instrumental lead-in); the desktop overlay
        // does not request this fallback and remains synchronized only to the live track.
        if (usePreviewWhenIdle && !preview && !RendererHelpers.HasStartedLyricAt(lines, pos))
        {
            preview = true;
            lines = _previewLines;
            double totalMs = _previewTrack.Duration.TotalMilliseconds;
            double elapsedMs = (DateTime.UtcNow - _previewStartedUtc).TotalMilliseconds % totalMs;
            pos = TimeSpan.FromMilliseconds(elapsedMs);
        }

        SKColor lyricColor, highlightColor, secondaryColor;
        if (s.MatchAlbumCover && !IsPreviewMode && Media.CurrentTrack?.AlbumArtBytes is not null)
        {
            lyricColor = _albumPalette.LyricColor;
            highlightColor = _albumPalette.HighlightColor;
            secondaryColor = _albumPalette.SecondaryColor;
        }
        else
        {
            lyricColor = ParseColor(s.LyricColor, SKColors.White);
            highlightColor = ParseColor(s.HighlightColor, SKColor.Parse("#FF5F57"));
            secondaryColor = ParseColor(s.SecondaryColor, SKColor.Parse("#8E8E98"));
        }

        return new RenderContext
        {
            Lines = lines,
            Position = pos,
            Width = width,
            Height = height,
            LyricColor = lyricColor,
            HighlightColor = highlightColor,
            SecondaryColor = secondaryColor,
            Typeface = s.Typeface,
            FontSize = (float)s.FontSize,
            OverlayPosition = s.OverlayPosition,
            ElapsedSeconds = _clock.Elapsed.TotalSeconds,
            IsPreview = preview
        };
    }

    public ILyricRenderer GetRenderer(VisualStyle style)
        => _renderers.TryGetValue(style, out var renderer)
            ? renderer
            : _renderers[VisualStyle.Codestyle];

    public ILyricRenderer GetActiveRenderer() => GetRenderer(Settings.Current.VisualStyle);

    public void SyncOverlayWindows()
    {
        foreach (var w in _overlayWindows)
        {
            try { w.Close(); } catch { }
        }
        _overlayWindows.Clear();

        if (!Settings.Current.OverlayEnabled) return;

        var displays = DisplayHelper.GetDisplays();
        foreach (var d in displays)
        {
            if (Settings.Current.EnabledDisplayIds.Contains(d.DeviceName))
            {
                var overlay = new OverlayWindow(this, d);
                overlay.Activate();
                _overlayWindows.Add(overlay);
                AppLogger.Info($"Display overlay created for {d.FriendlyName}");
            }
        }
    }

    private void OnSettingsChanged()
    {
        UpdatePowerState();
        var signature = CreateOverlayConfigurationSignature();
        if (!string.Equals(signature, _overlayConfigurationSignature, StringComparison.Ordinal))
        {
            _overlayConfigurationSignature = signature;
            SyncOverlayWindows();
        }
        StateChanged?.Invoke();
    }

    private string CreateOverlayConfigurationSignature()
    {
        var s = Settings.Current;
        var displays = string.Join("|", s.EnabledDisplayIds.OrderBy(id => id, StringComparer.OrdinalIgnoreCase));
        return $"{s.OverlayEnabled}:{s.AlwaysOnTop}:{s.OverlayOpacity:R}:{displays}";
    }

    private void OnTrackChanged(TrackInfo? track)
    {
        UpdatePowerState();
        if (track is null)
        {
            // A player can stop or close while a lyric request is still in flight.
            // Cancel it before clearing state so its completion cannot repopulate the
            // diagnostics with lyrics for a track that is no longer current.
            _lyricsCts?.Cancel();
            _lyricsCts = null;
            _liveLines = [];
            _albumPalette = ColorExtractorService.ExtractPalette(null);
            LyricsStatusText = "No active media";
            LyricsSourceText = "—";
            StateChanged?.Invoke();
            return;
        }

        // Do not carry the previous track's lyrics into the new track's status panel
        // while LRCLIB / NetEase is resolving this track.
        _liveLines = [];
        LyricsSourceText = "—";
        _albumPalette = ColorExtractorService.ExtractPalette(track.AlbumArtBytes);
        _ = LoadLyricsForTrackAsync(track, bypassCache: false);
    }

    private void OnMediaDiagnosticsUpdated() => UpdatePowerState();

    private void UpdatePowerState()
        => PowerHelper.SetKeepScreenAwake(Settings.Current.KeepScreenAwake && Media.CurrentTrack?.IsPlaying == true);

    private async Task LoadLyricsForTrackAsync(TrackInfo track, bool bypassCache)
    {
        _lyricsCts?.Cancel();
        _lyricsCts = new CancellationTokenSource();
        var ct = _lyricsCts.Token;

        LyricsStatusText = "Searching synced lyrics...";
        StateChanged?.Invoke();

        try
        {
            var result = await Lyrics.GetLyricsAsync(track, bypassCache, ct);
            if (ct.IsCancellationRequested) return;

            _liveLines = result.Lines;
            LyricsStatusText = result.StatusText;
            LyricsSourceText = result.Source;
            StateChanged?.Invoke();
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            if (ct.IsCancellationRequested) return;
            _liveLines = [];
            LyricsSourceText = "None";
            LyricsStatusText = "Lyrics lookup failed";
            AppLogger.Error("lyrics: unexpected lookup failure", ex);
            StateChanged?.Invoke();
        }
    }

    private static SKColor ParseColor(string hex, SKColor fallback)
        => SKColor.TryParse(hex, out var parsed) ? parsed : fallback;

    public void Dispose()
    {
        Media.TrackChanged -= OnTrackChanged;
        Media.DiagnosticsUpdated -= OnMediaDiagnosticsUpdated;
        Settings.SettingsChanged -= OnSettingsChanged;
        _lyricsCts?.Cancel();
        foreach (var w in _overlayWindows)
        {
            try { w.Close(); } catch { }
        }
        _overlayWindows.Clear();
        PowerHelper.SetKeepScreenAwake(false);
        Media.Dispose();
    }
}
