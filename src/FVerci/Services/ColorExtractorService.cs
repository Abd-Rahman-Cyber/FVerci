using SkiaSharp;
using Verci.Core;

namespace Verci.Services;

public sealed record AlbumPalette(SKColor LyricColor, SKColor HighlightColor, SKColor SecondaryColor);

/// <summary>
/// Extracts a high-contrast, vibrant color palette from album artwork ("Match the album cover").
/// </summary>
public static class ColorExtractorService
{
    public static AlbumPalette ExtractPalette(byte[]? imageBytes)
    {
        var fallback = new AlbumPalette(
            SKColors.White,
            SKColor.Parse("#FF5F57"),
            SKColor.Parse("#9A9AA6"));

        if (imageBytes is null || imageBytes.Length == 0)
            return fallback;

        try
        {
            using var stream = new MemoryStream(imageBytes);
            using var bitmap = SKBitmap.Decode(stream);
            if (bitmap is null || bitmap.Width == 0 || bitmap.Height == 0)
                return fallback;

            // Downsample to 24x24 for fast quantization
            using var small = bitmap.Resize(new SKImageInfo(24, 24), SKFilterQuality.Low);
            if (small is null) return fallback;

            var candidates = new List<(SKColor Color, float Score)>();
            for (int y = 0; y < small.Height; y++)
            {
                for (int x = 0; x < small.Width; x++)
                {
                    var c = small.GetPixel(x, y);
                    if (c.Alpha < 128) continue;

                    c.ToHsl(out _, out float s, out float l);
                    // Prefer vibrant, readable colors (not near-black or washed-out white)
                    if (l < 22f || l > 88f) continue;
                    float score = (s / 100f) * (1f - Math.Abs(l - 58f) / 60f);
                    candidates.Add((c, score));
                }
            }

            if (candidates.Count == 0)
                return fallback;

            var best = candidates.OrderByDescending(x => x.Score).First().Color;
            best.ToHsl(out float h, out float sat, out float lum);

            // Ensure highlight is bright & legible against dark desktop/glass backgrounds
            var highlight = SKColor.FromHsl(h, Math.Max(sat, 62f), Math.Clamp(lum, 58f, 76f));
            var lyric = SKColor.FromHsl(h, Math.Min(sat, 18f), 96f);
            var secondary = SKColor.FromHsl(h, Math.Min(sat, 25f), 62f);

            return new AlbumPalette(lyric, highlight, secondary);
        }
        catch (Exception ex)
        {
            AppLogger.Error("color: failed to extract album palette", ex);
            return fallback;
        }
    }
}
