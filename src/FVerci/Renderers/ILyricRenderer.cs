using SkiaSharp;
using HarfBuzzSharp;
using System.Collections.Concurrent;
using System.Globalization;
using System.Runtime.InteropServices;
using Verci.Models;

namespace Verci.Renderers;

public sealed class RenderContext
{
    public required IReadOnlyList<LyricLine> Lines { get; init; }
    public required TimeSpan Position { get; init; }
    public required float Width { get; init; }
    public required float Height { get; init; }
    public required SKColor LyricColor { get; init; }
    public required SKColor HighlightColor { get; init; }
    public required SKColor SecondaryColor { get; init; }
    public required LyricTypeface Typeface { get; init; }
    public required float FontSize { get; init; }
    public required OverlayPosition OverlayPosition { get; init; }
    public required double ElapsedSeconds { get; init; }
    public bool IsPreview { get; init; }
}

public interface ILyricRenderer
{
    void Render(SKCanvas canvas, RenderContext ctx);
}

public static class RendererHelpers
{
    private sealed record ShapedRun(ushort[] Glyphs, SKPoint[] Positions, float Width, bool UsesTamilFallback);
    private sealed class ShapingFont
    {
        private readonly Blob _blob;
        private readonly Face _face;
        public HarfBuzzSharp.Font Font { get; }

        public ShapingFont(SKTypeface typeface)
        {
            using var stream = typeface.OpenStream(out int ttcIndex);
            if (stream is null || !stream.HasLength || stream.Length <= 0 || stream.Length > 32 * 1024 * 1024)
                throw new InvalidOperationException("The selected typeface could not be opened for shaping.");

            byte[] fontBytes = new byte[checked((int)stream.Length)];
            byte[] readBuffer = new byte[Math.Min(8192, fontBytes.Length)];
            int totalRead = 0;
            while (totalRead < fontBytes.Length)
            {
                int requested = Math.Min(readBuffer.Length, fontBytes.Length - totalRead);
                int read = stream.Read(readBuffer, requested);
                if (read <= 0) break;
                System.Buffer.BlockCopy(readBuffer, 0, fontBytes, totalRead, read);
                totalRead += read;
            }
            if (totalRead != fontBytes.Length)
                throw new InvalidOperationException("The selected typeface could not be read completely.");

            // Blob.FromStream can hand HarfBuzz a pointer into a temporary pinned array.
            // HarfBuzz retains that pointer after the call, so a later GC can move the bytes
            // and crash hb_shape_full. Pin while creating a duplicate; HarfBuzz then owns its
            // native copy for the lifetime of the Blob.
            var pinnedFontBytes = GCHandle.Alloc(fontBytes, GCHandleType.Pinned);
            try
            {
                _blob = new Blob(pinnedFontBytes.AddrOfPinnedObject(), fontBytes.Length, MemoryMode.Duplicate);
            }
            finally
            {
                pinnedFontBytes.Free();
            }
            _face = new Face(_blob, (uint)ttcIndex)
            {
                Index = ttcIndex,
                UnitsPerEm = typeface.UnitsPerEm
            };
            Font = new HarfBuzzSharp.Font(_face);
            Font.SetScale(512, 512);
            Font.SetFunctionsOpenType();
        }
    }

    private static readonly ConcurrentDictionary<string, ShapedRun> ShapeCache = new(StringComparer.Ordinal);
    private static readonly ConcurrentDictionary<string, ShapingFont> ShapingFonts = new(StringComparer.Ordinal);
    private static readonly object ShapingLock = new();
    private static readonly SKFontStyle SemiBoldStyle = new(SKFontStyleWeight.SemiBold, SKFontStyleWidth.Normal, SKFontStyleSlant.Upright);

    public static float MeasureText(SKFont font, string text)
    {
        if (string.IsNullOrEmpty(text)) return 0f;
        try { return GetShapedRun(font, text).Width; }
        catch
        {
            using var paint = new SKPaint { Typeface = font.Typeface, TextSize = font.Size };
            return paint.MeasureText(text);
        }
    }

    /// <summary>Shapes each lyric segment with HarfBuzz before drawing its glyphs through Skia.</summary>
    public static void DrawText(SKCanvas canvas, string text, float x, float y, SKFont font, SKPaint paint)
    {
        if (string.IsNullOrEmpty(text)) return;
        try
        {
            var run = GetShapedRun(font, text);
            using var builder = new SKTextBlobBuilder();
            using var fallbackTypeface = run.UsesTamilFallback ? SKTypeface.FromFamilyName("Nirmala UI") : null;
            using var fallbackFont = fallbackTypeface is not null ? new SKFont(fallbackTypeface, font.Size) : null;
            builder.AddPositionedRun(run.Glyphs, fallbackFont ?? font, run.Positions);
            using var blob = builder.Build();
            if (blob is not null) canvas.DrawText(blob, x, y, paint);
        }
        catch
        {
            canvas.DrawText(text, x, y, font, paint);
        }
    }

    public static int GetShapedGlyphCount(SKFont font, string text) => GetShapedRun(font, text).Glyphs.Length;

    private static ShapedRun GetShapedRun(SKFont font, string text)
    {
        var typeface = font.Typeface;
        bool usesTamilFallback = text.Any(ch => ch is >= '\u0B80' and <= '\u0BFF') && !font.ContainsGlyphs(text);
        using var fallbackTypeface = usesTamilFallback ? SKTypeface.FromFamilyName("Nirmala UI") : null;
        var shapingTypeface = fallbackTypeface ?? typeface;
        string key = $"{shapingTypeface.FamilyName}|{typeface.FontWeight}|{typeface.FontSlant}|{font.Size:R}|{text}";
        if (ShapeCache.TryGetValue(key, out var cached)) return cached;

        string shapingFontKey = $"{shapingTypeface.FamilyName}|{shapingTypeface.FontWeight}|{shapingTypeface.FontWidth}|{shapingTypeface.FontSlant}";
        const int shapingScale = 512;
        ushort[] glyphs;
        SKPoint[] points;
        float width;
        lock (ShapingLock)
        {
            var shapingFont = ShapingFonts.GetOrAdd(shapingFontKey, _ => new ShapingFont(shapingTypeface));
            using var buffer = new HarfBuzzSharp.Buffer();
            buffer.AddUtf8(text);
            buffer.GuessSegmentProperties();
            // Let HarfBuzz choose the available OpenType shaper from this font's tables.
            shapingFont.Font.Shape(buffer, Array.Empty<Feature>());

            var infos = buffer.GetGlyphInfoSpan();
            var positions = buffer.GetGlyphPositionSpan();
            int count = Math.Min(infos.Length, positions.Length);
            glyphs = new ushort[count];
            points = new SKPoint[count];
            float textScale = font.Size / shapingScale;
            float cursorX = 0f;
            for (int i = 0; i < count; i++)
            {
                glyphs[i] = (ushort)Math.Min(ushort.MaxValue, infos[i].Codepoint);
                points[i] = new SKPoint(
                    cursorX + positions[i].XOffset * textScale,
                    -positions[i].YOffset * textScale);
                cursorX += positions[i].XAdvance * textScale;
            }
            width = Math.Abs(cursorX);
        }

        var shaped = new ShapedRun(glyphs, points, width, fallbackTypeface is not null);
        if (ShapeCache.Count >= 2048)
        {
            foreach (var oldKey in ShapeCache.Keys.Take(256)) ShapeCache.TryRemove(oldKey, out _);
        }
        return ShapeCache.GetOrAdd(key, shaped);
    }

    public static SKTypeface ResolveTypeface(LyricTypeface typeface, bool preferMono = false)
    {
        if (preferMono || typeface == LyricTypeface.Monospace)
            return SKTypeface.FromFamilyName("Cascadia Code", SKFontStyle.Normal)
                   ?? SKTypeface.FromFamilyName("Consolas", SKFontStyle.Normal);

        return typeface switch
        {
            LyricTypeface.Grotesque => SKTypeface.FromFamilyName("Segoe UI Variable Text", SemiBoldStyle)
                                       ?? SKTypeface.FromFamilyName("Segoe UI", SemiBoldStyle),
            LyricTypeface.Geometric => SKTypeface.FromFamilyName("Century Gothic", SKFontStyle.Bold)
                                       ?? SKTypeface.FromFamilyName("Bahnschrift", SemiBoldStyle),
            LyricTypeface.Futura => SKTypeface.FromFamilyName("Bahnschrift", SemiBoldStyle),
            LyricTypeface.Rounded => SKTypeface.FromFamilyName("Segoe UI", SKFontStyle.Bold),
            LyricTypeface.Serif => SKTypeface.FromFamilyName("Georgia", SKFontStyle.Normal),
            LyricTypeface.Didone => SKTypeface.FromFamilyName("Playfair Display", SKFontStyle.Normal)
                                    ?? SKTypeface.FromFamilyName("Bodoni MT", SKFontStyle.Normal)
                                    ?? SKTypeface.FromFamilyName("Georgia", SKFontStyle.Bold),
            LyricTypeface.SfPro => SKTypeface.FromFamilyName("Segoe UI Variable Text", SemiBoldStyle)
                                   ?? SKTypeface.FromFamilyName("Segoe UI", SemiBoldStyle),
            LyricTypeface.SfRounded => SKTypeface.FromFamilyName("Arial Rounded MT Bold", SemiBoldStyle)
                                       ?? SKTypeface.FromFamilyName("Segoe UI", SemiBoldStyle),
            LyricTypeface.NewYork => SKTypeface.FromFamilyName("Palatino Linotype", SKFontStyle.Normal)
                                     ?? SKTypeface.FromFamilyName("Georgia", SKFontStyle.Normal),
            LyricTypeface.HelveticaNeue => SKTypeface.FromFamilyName("Arial", SemiBoldStyle)
                                           ?? SKTypeface.FromFamilyName("Segoe UI", SemiBoldStyle),
            LyricTypeface.AvenirNext => SKTypeface.FromFamilyName("Century Gothic", SemiBoldStyle)
                                        ?? SKTypeface.FromFamilyName("Bahnschrift", SemiBoldStyle),
            LyricTypeface.Didot => SKTypeface.FromFamilyName("Bodoni MT", SKFontStyle.Normal)
                                   ?? SKTypeface.FromFamilyName("Georgia", SKFontStyle.Bold),
            LyricTypeface.SegoeUiVariable => SKTypeface.FromFamilyName("Segoe UI Variable Text", SemiBoldStyle)
                                             ?? SKTypeface.FromFamilyName("Segoe UI", SemiBoldStyle),
            LyricTypeface.Nunito => SKTypeface.FromFamilyName("Nunito", SemiBoldStyle)
                                    ?? SKTypeface.FromFamilyName("Segoe UI", SemiBoldStyle),
            LyricTypeface.Georgia => SKTypeface.FromFamilyName("Georgia", SKFontStyle.Normal),
            LyricTypeface.Arial => SKTypeface.FromFamilyName("Arial", SemiBoldStyle)
                                   ?? SKTypeface.FromFamilyName("Segoe UI", SemiBoldStyle),
            LyricTypeface.Mulish => SKTypeface.FromFamilyName("Mulish", SemiBoldStyle)
                                    ?? SKTypeface.FromFamilyName("Segoe UI", SemiBoldStyle),
            LyricTypeface.Jost => SKTypeface.FromFamilyName("Jost", SemiBoldStyle)
                                  ?? SKTypeface.FromFamilyName("Segoe UI", SemiBoldStyle),
            LyricTypeface.BodoniModa => SKTypeface.FromFamilyName("Bodoni Moda", SKFontStyle.Normal)
                                        ?? SKTypeface.FromFamilyName("Bodoni MT", SKFontStyle.Normal)
                                        ?? SKTypeface.FromFamilyName("Georgia", SKFontStyle.Bold),
            _ => SKTypeface.FromFamilyName("Segoe UI", SemiBoldStyle)
        };
    }

    public static int FindActiveLineIndex(IReadOnlyList<LyricLine> lines, TimeSpan pos)
    {
        int active = -1;
        for (int i = 0; i < lines.Count; i++)
        {
            if (pos >= lines[i].StartTime)
                active = i;
            else
                break;
        }
        return active;
    }

    public static bool HasStartedLyricAt(IReadOnlyList<LyricLine> lines, TimeSpan pos)
    {
        int activeIndex = FindActiveLineIndex(lines, pos);
        if (activeIndex < 0) return false;

        var activeLine = lines[activeIndex];
        return !activeLine.IsInstrumental && activeLine.Words.Any(word => pos >= word.StartTime);
    }

    /// <summary>
    /// Finds the lyric word that should sit at a style's visual focus. Enhanced
    /// LRC follows its supplied word starts; plain LRC centers the line because
    /// it contains no evidence for an active word.
    /// </summary>
    public static int FindFocalWordIndex(LyricLine line, TimeSpan pos)
    {
        if (line.Words.Count == 0) return -1;
        if (!line.HasWordTiming) return line.Words.Count / 2;

        int active = 0;
        for (int i = 0; i < line.Words.Count; i++)
        {
            if (pos < line.Words[i].StartTime) break;
            active = i;
        }
        return active;
    }

    /// <summary>
    /// Finds the word currently moving through a renderer's focal slot. Enhanced
    /// LRC uses its exact word timestamps; plain LRC advances through the line
    /// proportionally to each word's grapheme length so no words remain stranded
    /// outside a style's visible word window.
    /// </summary>
    public static int FindAnimatedWordIndex(LyricLine line, TimeSpan pos)
    {
        if (line.Words.Count == 0) return -1;
        if (line.HasWordTiming) return FindFocalWordIndex(line, pos);
        if (pos <= line.StartTime) return 0;

        double durationMs = (line.EndTime - line.StartTime).TotalMilliseconds;
        if (durationMs <= 100.0)
            durationMs = Math.Max(1400.0, line.Words.Count * 380.0);

        int totalGraphemes = line.Words.Sum(word => Math.Max(1, CountGraphemes(word.Text)));
        double elapsedMs = Math.Clamp((pos - line.StartTime).TotalMilliseconds, 0.0, durationMs);
        double targetGrapheme = elapsedMs / durationMs * Math.Max(1, totalGraphemes);
        int passedGraphemes = 0;
        for (int i = 0; i < line.Words.Count; i++)
        {
            int wordGraphemes = Math.Max(1, CountGraphemes(line.Words[i].Text));
            if (targetGrapheme < passedGraphemes + wordGraphemes || i == line.Words.Count - 1)
                return i;
            passedGraphemes += wordGraphemes;
        }
        return line.Words.Count - 1;
    }

    /// <summary>
    /// Uses exact Enhanced LRC word progress when present and a proportional
    /// line-time estimate for plain LRC visual typing and word motion.
    /// </summary>
    public static float AnimatedWordProgress(LyricLine line, int wordIndex, TimeSpan pos)
    {
        if (wordIndex < 0 || wordIndex >= line.Words.Count) return 0f;
        var word = line.Words[wordIndex];
        return word.HasExplicitTiming
            ? WordProgress(word, pos)
            : WordProgress(line, wordIndex, pos);
    }

    public static float WordProgress(LyricWord word, TimeSpan pos)
    {
        // Plain LRC only specifies the line start. Treat its words as one line-level
        // event instead of inventing word progress across the line's full duration.
        if (!word.HasExplicitTiming)
            return pos >= word.StartTime ? 1f : 0f;

        if (pos <= word.StartTime) return 0f;
        if (pos >= word.EndTime) return 1f;
        var span = (word.EndTime - word.StartTime).TotalMilliseconds;
        if (span <= 1) return 1f;
        return (float)((pos - word.StartTime).TotalMilliseconds / span);
    }

    public static SKPoint GetAnchorOrigin(RenderContext ctx, float margin = 36f)
    {
        float x = ctx.OverlayPosition switch
        {
            OverlayPosition.TopLeft or OverlayPosition.MiddleLeft or OverlayPosition.BottomLeft => margin,
            OverlayPosition.TopRight or OverlayPosition.MiddleRight or OverlayPosition.BottomRight => ctx.Width - margin,
            _ => ctx.Width / 2f
        };
        float y = ctx.OverlayPosition switch
        {
            OverlayPosition.TopLeft or OverlayPosition.TopCenter or OverlayPosition.TopRight => margin + ctx.FontSize,
            OverlayPosition.MiddleLeft or OverlayPosition.MiddleCenter or OverlayPosition.MiddleRight => ctx.Height / 2f,
            _ => ctx.Height - margin - ctx.FontSize * 0.6f
        };
        return new SKPoint(x, y);
    }

    public static float Clamp01(float t) => Math.Clamp(t, 0f, 1f);

    public static float Lerp(float a, float b, float t) => a + (b - a) * Clamp01(t);

    public static float EaseOutCubic(float t)
    {
        float u = 1f - Clamp01(t);
        return 1f - u * u * u;
    }

    public static float EaseOutBack(float t, float overshoot = 1.4f)
    {
        float x = Clamp01(t) - 1f;
        return 1f + (overshoot + 1f) * x * x * x + overshoot * x * x;
    }

    public static float SmoothStep(float t)
    {
        float x = Clamp01(t);
        return x * x * (3f - 2f * x);
    }

    public static SKColor LerpColor(SKColor a, SKColor b, float t)
    {
        float k = Clamp01(t);
        return new SKColor(
            (byte)Math.Round(a.Red + (b.Red - a.Red) * k),
            (byte)Math.Round(a.Green + (b.Green - a.Green) * k),
            (byte)Math.Round(a.Blue + (b.Blue - a.Blue) * k),
            (byte)Math.Round(a.Alpha + (b.Alpha - a.Alpha) * k));
    }

    public static float LineEntranceProgress(LyricLine line, TimeSpan pos, double durationMs = 260.0)
    {
        if (durationMs <= 0) return 1f;
        double elapsed = (pos - line.StartTime).TotalMilliseconds;
        return Clamp01((float)(elapsed / durationMs));
    }

    public static float Pulse(double elapsedSeconds, double hz = 1.2)
        => 0.5f + 0.5f * MathF.Sin((float)(elapsedSeconds * hz * Math.PI * 2.0));

    /// <summary>
    /// Computes normalized [0..1] word progress, spreading words across the line duration
    /// when the lyric source only provides line-level timestamps (Plain LRC).
    /// </summary>
    public static float WordProgress(LyricLine line, int wordIndex, TimeSpan pos)
    {
        if (wordIndex < 0 || wordIndex >= line.Words.Count) return 0f;
        var word = line.Words[wordIndex];
        if (word.HasExplicitTiming)
            return WordProgress(word, pos);

        if (pos < line.StartTime) return 0f;
        double lineMs = (line.EndTime - line.StartTime).TotalMilliseconds;
        if (lineMs <= 100) lineMs = Math.Max(1400.0, line.Words.Count * 380.0);

        int totalGraphemes = 0;
        int precedingGraphemes = 0;
        int currentGraphemes = 1;
        for (int i = 0; i < line.Words.Count; i++)
        {
            int g = Math.Max(1, CountGraphemes(line.Words[i].Text));
            if (i < wordIndex) precedingGraphemes += g;
            else if (i == wordIndex) currentGraphemes = g;
            totalGraphemes += g;
        }

        double startFrac = precedingGraphemes / (double)Math.Max(1, totalGraphemes);
        double endFrac = (precedingGraphemes + currentGraphemes) / (double)Math.Max(1, totalGraphemes);
        double elapsedFrac = (pos - line.StartTime).TotalMilliseconds / lineMs;
        if (elapsedFrac <= startFrac) return 0f;
        if (elapsedFrac >= endFrac) return 1f;
        return Clamp01((float)((elapsedFrac - startFrac) / Math.Max(0.001, endFrac - startFrac)));
    }

    /// <summary>
    /// Progress for renderers that need word highlighting. Plain LRC has no
    /// word-level evidence, so all its words become visible with the line.
    /// Keep WordProgress(LyricLine, ...) intact for the legacy Native Design
    /// renderer, whose established reveal animation uses its synthetic spread.
    /// </summary>
    public static float RendererWordProgress(LyricLine line, int wordIndex, TimeSpan pos)
    {
        if (wordIndex < 0 || wordIndex >= line.Words.Count) return 0f;
        var word = line.Words[wordIndex];
        return word.HasExplicitTiming
            ? WordProgress(word, pos)
            : pos >= line.StartTime ? 1f : 0f;
    }

    /// <summary>Wraps at lyric word boundaries using the same HarfBuzz metrics as DrawText.</summary>
    public static List<string> WrapWords(string text, SKFont font, float maxWidth)
    {
        var rows = new List<string>();
        if (string.IsNullOrWhiteSpace(text)) return rows;

        maxWidth = Math.Max(1f, maxWidth);
        var row = new System.Text.StringBuilder();
        foreach (string token in text.Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            if (row.Length == 0)
            {
                row.Append(token);
                continue;
            }

            string candidate = string.Concat(row.ToString(), " ", token);
            if (MeasureText(font, candidate) <= maxWidth)
            {
                row.Append(' ').Append(token);
            }
            else
            {
                rows.Add(row.ToString());
                row.Clear();
                row.Append(token);
            }
        }

        if (row.Length > 0) rows.Add(row.ToString());
        return rows;
    }

    public static float FitScale(float measuredWidth, float maxWidth, float minimum = 0.5f)
    {
        if (measuredWidth <= 0f) return 1f;
        // The requested minimum is a readability preference only; a very long
        // token must still shrink far enough to stay inside the viewport.
        _ = minimum;
        return Math.Clamp(maxWidth / measuredWidth, 0.01f, 1f);
    }

    /// <summary>Draws one shaped row while keeping it inside its allotted width.</summary>
    public static void DrawFittedText(SKCanvas canvas, string text, float x, float baseline,
        float maxWidth, SKFont font, SKPaint paint, float minimumScale = 0.5f)
    {
        if (string.IsNullOrEmpty(text)) return;
        float width = MeasureText(font, text);
        float scale = FitScale(width, maxWidth, minimumScale);
        canvas.Save();
        canvas.Translate(x, baseline);
        canvas.Scale(scale, 1f);
        DrawText(canvas, text, 0f, 0f, font, paint);
        canvas.Restore();
    }

    public static float ClampCenter(float position, float halfExtent, float minimum, float maximum)
    {
        if (maximum - minimum <= halfExtent * 2f)
            return (minimum + maximum) * 0.5f;
        return Math.Clamp(position, minimum + halfExtent, maximum - halfExtent);
    }

    public static int CountGraphemes(string text)
    {
        if (string.IsNullOrEmpty(text)) return 0;
        return new StringInfo(text).LengthInTextElements;
    }

    public static string GetGraphemePrefix(string text, int graphemeCount)
    {
        if (string.IsNullOrEmpty(text) || graphemeCount <= 0) return string.Empty;
        var info = new StringInfo(text);
        if (graphemeCount >= info.LengthInTextElements) return text;
        return info.SubstringByTextElements(0, graphemeCount);
    }

    /// <summary>
    /// Steps a damped harmonic spring by dt (clamped to 50 ms) for smooth presentation values.
    /// </summary>
    public static void StepSpring(ref float value, ref float velocity, float target,
        float stiffness, float dampingRatio, float dt)
    {
        dt = Math.Clamp(dt, 0f, 0.05f);
        if (dt <= 0f) return;
        float omega = MathF.Sqrt(Math.Max(1f, stiffness));
        float force = -stiffness * (value - target) - 2f * dampingRatio * omega * velocity;
        velocity += force * dt;
        value += velocity * dt;
        if (MathF.Abs(value - target) < 0.05f && MathF.Abs(velocity) < 0.5f)
        {
            value = target;
            velocity = 0f;
        }
    }

    private static readonly Dictionary<string, string> SharedWordIcons = new(StringComparer.OrdinalIgnoreCase)
    {
        ["light"] = "✦", ["lights"] = "✦", ["star"] = "✦", ["stars"] = "✦",
        ["night"] = "☾", ["moon"] = "☾", ["midnight"] = "☾",
        ["rain"] = "☂", ["sky"] = "☁", ["cloud"] = "☁",
        ["heart"] = "♥", ["love"] = "♥", ["fire"] = "🔥", ["flame"] = "🔥", ["neon"] = "◈",
        ["music"] = "♪", ["song"] = "♪", ["melody"] = "♫", ["beat"] = "◉", ["dance"] = "🔥",
        ["business"] = "💼",
        ["girl"] = "👤", ["you"] = "👤", ["look"] = "◉", ["eye"] = "◉",
        ["beautiful"] = "✦",
        ["time"] = "◷", ["code"] = "⌘", ["city"] = "▦", ["street"] = "▦", ["streetlights"] = "▦",
        ["frame"] = "▣", ["plane"] = "✈", ["paper"] = "📰", ["hear"] = "👂", ["water"] = "≋", ["sea"] = "≋"
    };

    public static string FindWordIcon(string rawWord)
    {
        if (string.IsNullOrWhiteSpace(rawWord)) return string.Empty;
        string clean = rawWord.Trim(',', '.', '!', '?', ';', ':', '(', ')', '"', '\'');
        return SharedWordIcons.TryGetValue(clean, out var icon) ? icon : string.Empty;
    }
}
