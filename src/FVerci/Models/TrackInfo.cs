using Windows.Media.Control;

namespace Verci.Models;

/// <summary>
/// Information about the currently playing track, sourced from SMTC.
/// </summary>
public sealed class TrackInfo
{
    public string Title { get; init; } = "";
    public string Artist { get; init; } = "";
    public string Album { get; init; } = "";
    public byte[]? AlbumArtBytes { get; init; }
    public TimeSpan Position { get; set; }
    public TimeSpan Duration { get; init; }
    public bool IsPlaying { get; set; }
    public MediaSource Source { get; init; }
}

public enum MediaSource
{
    None,
    Spotify,
    AppleMusic
}
