using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Verci.Core;
using Verci.Models;

namespace Verci.Services;

public sealed record LyricsFetchResult(
    bool Found,
    string Source,
    bool IsInstrumental,
    List<LyricLine> Lines,
    string StatusText);

/// <summary>
/// Fetches and caches time-synced lyrics from lrclib.net and NetEase Cloud Music,
/// preserves line-level LRC timing and Enhanced LRC word timing, and provides a built-in
/// Preview Mode track for testing styles without an active media player.
/// </summary>
public sealed partial class LyricsService
{
    private readonly HttpClient _http;
    private readonly string _cacheDir;

    [GeneratedRegex(@"\[(\d{1,3}):(\d{2})(?:\.(\d{1,3}))?\]")]
    private static partial Regex LrcTimestampRegex();

    [GeneratedRegex(@"<(\d{1,3}):(\d{2})(?:\.(\d{1,3}))?>\s*([^<]+)")]
    private static partial Regex EnhancedWordRegex();

    public LyricsService()
    {
        _http = new HttpClient { Timeout = TimeSpan.FromSeconds(12) };
        _http.DefaultRequestHeaders.UserAgent.ParseAdd("VerciRecreation/2.0.1 (Windows; Desktop Lyrics)");

        _cacheDir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "Verci", "cache");
        Directory.CreateDirectory(_cacheDir);
    }

    public async Task<LyricsFetchResult> GetLyricsAsync(TrackInfo track, bool bypassCache = false, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(track.Title))
            return new LyricsFetchResult(false, "None", false, [], "No track detected");

        var cachePath = GetCachePath(track.Artist, track.Title);
        if (!bypassCache && File.Exists(cachePath))
        {
            try
            {
                var cachedJson = await File.ReadAllTextAsync(cachePath, ct);
                var cached = JsonSerializer.Deserialize<CachedLyrics>(cachedJson);
                if (cached is not null)
                {
                    AppLogger.Info($"lyrics: cache hit ({track.Artist} - {track.Title})");
                    var lines = ParseLrc(cached.SyncedLrc, track.Duration);
                return new LyricsFetchResult(
                        lines.Count > 0 || cached.Instrumental,
                        $"{cached.Source} (cached)",
                        cached.Instrumental,
                        lines,
                    cached.Instrumental ? "Listed as an instrumental" : DescribeTiming(lines, $"Lyrics found ({cached.Source}, cached)"));
                }
            }
            catch { /* ignore corrupt cache */ }
        }

        // 1. Try LRCLIB exact match
        var lrcResult = await TryFetchLrcLibAsync(track, ct);
        if (lrcResult is not null)
        {
            await SaveCacheAsync(cachePath, lrcResult, ct);
            var lines = ParseLrc(lrcResult.SyncedLrc, track.Duration);
            return new LyricsFetchResult(
                lines.Count > 0 || lrcResult.Instrumental,
                "lrclib.net",
                lrcResult.Instrumental,
                lines,
                lrcResult.Instrumental ? "Listed as an instrumental" : DescribeTiming(lines, "Lyrics found (lrclib.net)"));
        }

        // 2. Fallback to NetEase Cloud Music
        var ncmResult = await TryFetchNetEaseAsync(track, ct);
        if (ncmResult is not null)
        {
            await SaveCacheAsync(cachePath, ncmResult, ct);
            var lines = ParseLrc(ncmResult.SyncedLrc, track.Duration);
            return new LyricsFetchResult(
                lines.Count > 0,
                "NetEase Music",
                false,
                lines,
                DescribeTiming(lines, "Lyrics found (NetEase Music)"));
        }

        AppLogger.Warn($"lyrics: none found for {track.Artist} - {track.Title}");
        return new LyricsFetchResult(false, "None", false, [], "No synced lyrics found");
    }

    private async Task<CachedLyrics?> TryFetchLrcLibAsync(TrackInfo track, CancellationToken ct)
    {
        try
        {
            var artist = Uri.EscapeDataString(track.Artist);
            var title = Uri.EscapeDataString(track.Title);
            var album = Uri.EscapeDataString(track.Album);
            var durSec = (int)Math.Round(track.Duration.TotalSeconds);

            var getUrl = $"https://lrclib.net/api/get?track_name={title}&artist_name={artist}" +
                         (string.IsNullOrEmpty(album) ? "" : $"&album_name={album}") +
                         (durSec > 10 ? $"&duration={durSec}" : "");

            AppLogger.Info($"lyrics: request to lrclib.net/api/get for '{track.Title}'");
            var resp = await _http.GetAsync(getUrl, ct);
            if (resp.IsSuccessStatusCode)
            {
                using var doc = await JsonDocument.ParseAsync(await resp.Content.ReadAsStreamAsync(ct), cancellationToken: ct);
                var parsed = ExtractFromLrcLibJson(doc.RootElement);
                if (parsed is not null) return parsed;
            }

            // Fallback to /api/search
            var searchUrl = $"https://lrclib.net/api/search?track_name={title}&artist_name={artist}";
            var sResp = await _http.GetAsync(searchUrl, ct);
            if (sResp.IsSuccessStatusCode)
            {
                using var doc = await JsonDocument.ParseAsync(await sResp.Content.ReadAsStreamAsync(ct), cancellationToken: ct);
                if (doc.RootElement.ValueKind == JsonValueKind.Array)
                {
                    foreach (var item in doc.RootElement.EnumerateArray())
                    {
                        var parsed = ExtractFromLrcLibJson(item);
                        if (parsed is not null) return parsed;
                    }
                }
            }
        }
        catch (Exception ex)
        {
            AppLogger.Error("lyrics: lrclib lookup threw", ex);
        }

        return null;
    }

    private static CachedLyrics? ExtractFromLrcLibJson(JsonElement el)
    {
        bool instrumental = el.TryGetProperty("instrumental", out var inst) && inst.ValueKind == JsonValueKind.True;
        string? synced = el.TryGetProperty("syncedLyrics", out var sy) && sy.ValueKind == JsonValueKind.String
            ? sy.GetString()
            : null;

        if (instrumental)
            return new CachedLyrics("lrclib.net", "", true);

        if (!string.IsNullOrWhiteSpace(synced))
            return new CachedLyrics("lrclib.net", synced, false);

        return null;
    }

    private async Task<CachedLyrics?> TryFetchNetEaseAsync(TrackInfo track, CancellationToken ct)
    {
        try
        {
            var q = Uri.EscapeDataString($"{track.Artist} {track.Title}".Trim());
            var searchUrl = $"https://music.163.com/api/search/get/web?csrf_token=&s={q}&type=1&offset=0&total=true&limit=5";
            var req = new HttpRequestMessage(HttpMethod.Get, searchUrl);
            req.Headers.Referrer = new Uri("https://music.163.com/");

            var resp = await _http.SendAsync(req, ct);
            if (!resp.IsSuccessStatusCode) return null;

            using var doc = await JsonDocument.ParseAsync(await resp.Content.ReadAsStreamAsync(ct), cancellationToken: ct);
            if (!doc.RootElement.TryGetProperty("result", out var res) ||
                !res.TryGetProperty("songs", out var songs) ||
                songs.ValueKind != JsonValueKind.Array)
                return null;

            foreach (var song in songs.EnumerateArray())
            {
                if (!song.TryGetProperty("id", out var idEl)) continue;
                long id = idEl.GetInt64();
                var lyricUrl = $"https://music.163.com/api/song/lyric?id={id}&lv=1&kv=1&tv=-1";
                var lReq = new HttpRequestMessage(HttpMethod.Get, lyricUrl);
                lReq.Headers.Referrer = new Uri("https://music.163.com/");
                var lResp = await _http.SendAsync(lReq, ct);
                if (!lResp.IsSuccessStatusCode) continue;

                using var lDoc = await JsonDocument.ParseAsync(await lResp.Content.ReadAsStreamAsync(ct), cancellationToken: ct);
                if (lDoc.RootElement.TryGetProperty("lrc", out var lrc) &&
                    lrc.TryGetProperty("lyric", out var lyricText) &&
                    lyricText.ValueKind == JsonValueKind.String)
                {
                    var raw = lyricText.GetString();
                    if (!string.IsNullOrWhiteSpace(raw) && ContainsTimedLyrics(raw))
                        return new CachedLyrics("NetEase Music", raw, false);
                }
            }
        }
        catch (Exception ex)
        {
            AppLogger.Error("lyrics: netease lookup threw", ex);
        }

        return null;
    }

    public static List<LyricLine> ParseLrc(string lrc, TimeSpan trackDuration)
    {
        if (string.IsNullOrWhiteSpace(lrc)) return [];

        var rawLines = new List<(TimeSpan Time, string Text)>();
        foreach (var raw in lrc.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries))
        {
            var trimmed = raw.Trim();
            var timestamps = LrcTimestampRegex().Matches(trimmed);
            if (timestamps.Count == 0) continue;

            var text = LrcTimestampRegex().Replace(trimmed, "").Trim();
            foreach (Match timestamp in timestamps)
            {
                int min = int.Parse(timestamp.Groups[1].Value);
                int sec = int.Parse(timestamp.Groups[2].Value);
                string msStr = timestamp.Groups[3].Success ? timestamp.Groups[3].Value.PadRight(3, '0')[..3] : "0";
                int ms = int.Parse(msStr);
                rawLines.Add((new TimeSpan(0, 0, min, sec, ms), text));
            }
        }

        rawLines.Sort((a, b) => a.Time.CompareTo(b.Time));
        var result = new List<LyricLine>(rawLines.Count);

        for (int i = 0; i < rawLines.Count; i++)
        {
            var start = rawLines[i].Time;
            var end = (i + 1 < rawLines.Count)
                ? rawLines[i + 1].Time
                : (trackDuration > start ? trackDuration : start + TimeSpan.FromSeconds(4));

            if (end <= start) end = start + TimeSpan.FromSeconds(3.5);
            var words = new List<LyricWord>();
            var text = rawLines[i].Text;
            bool hasWordTiming = false;

            // Check for Enhanced LRC (<mm:ss.xx> word)
            var enhMatches = EnhancedWordRegex().Matches(text);
            if (enhMatches.Count > 0)
            {
                hasWordTiming = true;
                for (int w = 0; w < enhMatches.Count; w++)
                {
                    var wm = enhMatches[w];
                    int wMin = int.Parse(wm.Groups[1].Value);
                    int wSec = int.Parse(wm.Groups[2].Value);
                    string wMsStr = wm.Groups[3].Success ? wm.Groups[3].Value.PadRight(3, '0')[..3] : "0";
                    var wStart = new TimeSpan(0, 0, wMin, wSec, int.Parse(wMsStr));
                    var wEnd = w + 1 < enhMatches.Count
                        ? ParseSimpleTimestamp(enhMatches[w + 1])
                        : end;
                    if (wEnd <= wStart) wEnd = wStart + TimeSpan.FromMilliseconds(350);

                    foreach (var token in wm.Groups[4].Value.Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries))
                    {
                        words.Add(new LyricWord
                        {
                            Text = token,
                            StartTime = wStart,
                            EndTime = wEnd,
                            HasExplicitTiming = true
                        });
                    }
                }
            }
            else if (!string.IsNullOrWhiteSpace(text))
            {
                var tokens = text.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                foreach (var token in tokens)
                {
                    words.Add(new LyricWord
                    {
                        Text = token,
                        StartTime = start,
                        EndTime = end,
                        HasExplicitTiming = false
                    });
                }
            }

            result.Add(new LyricLine
            {
                StartTime = start,
                EndTime = end,
                HasWordTiming = hasWordTiming,
                Words = words
            });
        }

        return result;
    }

    private static string DescribeTiming(IReadOnlyList<LyricLine> lines, string prefix)
    {
        if (lines.Count == 0) return prefix;
        bool anyWordTimed = lines.Any(line => line.HasWordTiming);
        bool allWordTimed = lines.All(line => line.HasWordTiming);
        return allWordTimed ? $"{prefix}; timed word by word"
            : anyWordTimed ? $"{prefix}; mixed line and word timing"
            : $"{prefix}; timed line by line";
    }

    public static bool ContainsTimedLyrics(string? lyrics)
        => !string.IsNullOrWhiteSpace(lyrics) &&
           lyrics.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries)
               .Any(line => LrcTimestampRegex().IsMatch(line));

    private static TimeSpan ParseSimpleTimestamp(Match wm)
    {
        int wMin = int.Parse(wm.Groups[1].Value);
        int wSec = int.Parse(wm.Groups[2].Value);
        string wMsStr = wm.Groups[3].Success ? wm.Groups[3].Value.PadRight(3, '0')[..3] : "0";
        return new TimeSpan(0, 0, wMin, wSec, int.Parse(wMsStr));
    }

    public static (TrackInfo Track, List<LyricLine> Lines) GetPreviewTrack()
    {
        var previewLrc = """
            [00:00.20]<00:00.20>Streetlights <00:00.72>hum <00:01.05>when <00:01.35>you <00:01.58>walk <00:01.96>in
            [00:04.10]<00:04.10>Every <00:04.48>clock <00:04.86>in <00:05.08>the <00:05.34>city <00:05.86>slows <00:06.26>down
            [00:08.30]<00:08.30>Code <00:08.60>and <00:08.90>constellations <00:09.35>spinning <00:09.70>in <00:10.00>the <00:10.30>night
            [00:12.40]<00:12.40>Every <00:12.75>beat <00:13.05>alive <00:13.40>with <00:13.70>a <00:13.95>neon <00:14.30>light
            [00:16.50]<00:16.50>Branches <00:16.90>reaching <00:17.25>out <00:17.55>as <00:17.80>the <00:18.05>melody <00:18.50>grows
            [00:20.60]<00:20.60>Time <00:20.95>stands <00:21.30>still <00:21.65>where <00:22.00>the <00:22.20>music <00:22.60>flows
            """;

        var track = new TrackInfo
        {
            Title = "Midnight Frame (Preview)",
            Artist = "Verci Demo",
            Album = "Preview Session",
            Duration = TimeSpan.FromSeconds(25),
            IsPlaying = true,
            Source = MediaSource.Spotify
        };

        return (track, ParseLrc(previewLrc, track.Duration));
    }

    private string GetCachePath(string artist, string title)
    {
        var raw = $"{artist.Trim().ToLowerInvariant()}::{title.Trim().ToLowerInvariant()}";
        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(raw)))[..16];
        return Path.Combine(_cacheDir, $"{hash}.json");
    }

    private static async Task SaveCacheAsync(string path, CachedLyrics data, CancellationToken ct)
    {
        try
        {
            await File.WriteAllTextAsync(path, JsonSerializer.Serialize(data), ct);
        }
        catch { /* ignore cache write failures */ }
    }

    private sealed record CachedLyrics(string Source, string SyncedLrc, bool Instrumental);
}
