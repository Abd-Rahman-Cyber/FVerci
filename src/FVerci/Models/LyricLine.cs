namespace Verci.Models;

/// <summary>
/// A single line of lyrics with per-word timing data.
/// </summary>
public sealed class LyricLine
{
    public TimeSpan StartTime { get; init; }
    public TimeSpan EndTime { get; init; }
    public bool HasWordTiming { get; init; }
    public List<LyricWord> Words { get; init; } = [];
    public string Text => string.Join(" ", Words.Select(w => w.Text));
    public bool IsInstrumental => Words.Count == 0;
}

/// <summary>
/// A single word within a lyric line with per-word timing.
/// </summary>
public sealed class LyricWord
{
    public string Text { get; init; } = "";
    public TimeSpan StartTime { get; init; }
    public TimeSpan EndTime { get; init; }
    /// <summary>
    /// True when the lyric source supplied this word's timestamp. Plain LRC has
    /// only line timestamps and must switch the whole line at once.
    /// </summary>
    public bool HasExplicitTiming { get; init; } = true;
}
