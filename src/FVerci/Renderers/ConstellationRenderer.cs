using SkiaSharp;
using Verci.Models;

namespace Verci.Renderers;

/// <summary>
/// Constellation lays the current lyric across the full canvas. Star links form
/// during the phrase entrance and settle away, leaving a quiet, readable chart.
/// </summary>
public sealed class ConstellationRenderer : ILyricRenderer
{
    private LyricLine? _cachedLine;
    private string _cachedTypefaceKey = string.Empty;
    private float _cachedWidth = -1f;
    private float _cachedHeight = -1f;
    private float _cachedBaseSize = -1f;
    private int _cachedLineIndex = -1;
    private Layout? _cachedLayout;
    private float _cachedGlowRadius = -1f;
    private SKMaskFilter? _glowFilter;
    private readonly SKPaint _faintLine = new() { IsAntialias = true, StrokeCap = SKStrokeCap.Round, Style = SKPaintStyle.Stroke };
    private readonly SKPaint _activeLine = new() { IsAntialias = true, StrokeCap = SKStrokeCap.Round, Style = SKPaintStyle.Stroke };
    private readonly SKPaint _glow = new() { IsAntialias = true };
    private readonly SKPaint _starPaint = new() { IsAntialias = true };
    private readonly SKPaint _labelPaint = new() { IsAntialias = true };
    private readonly SKPath _starPath = new();

    public readonly record struct WordPlacement(
        SKPoint Star,
        float TextX,
        float TextBaseline,
        SKRect LabelBounds);

    public sealed record Layout(float FontScale, IReadOnlyList<WordPlacement> Words);

    public void Render(SKCanvas canvas, RenderContext ctx)
    {
        int activeLineIndex = RendererHelpers.FindActiveLineIndex(ctx.Lines, ctx.Position);
        if (activeLineIndex < 0) return;
        var line = ctx.Lines[activeLineIndex];
        if (line.IsInstrumental || line.Words.Count == 0) return;

        int activeWord = RendererHelpers.FindAnimatedWordIndex(line, ctx.Position);
        if (activeWord < 0) return;

        using var typeface = RendererHelpers.ResolveTypeface(ctx.Typeface);
        float baseSize = Math.Max(12f, Math.Min(ctx.FontSize * 0.68f,
            Math.Min(ctx.Width * 0.038f, ctx.Height * 0.075f)));
        var layout = GetLayout(line, typeface, baseSize, ctx.Width, ctx.Height, activeLineIndex);
        float fontSize = baseSize * layout.FontScale;
        using var labelFont = new SKFont(typeface, fontSize);
        float ageMs = Math.Max(0f, (float)(ctx.Position - line.StartTime).TotalMilliseconds);
        float sceneIn = RendererHelpers.EaseOutCubic(ageMs / 560f);
        float connectionFade = 1f - RendererHelpers.SmoothStep((ageMs - 850f) / 600f);

        _faintLine.Color = ctx.SecondaryColor.WithAlpha(66);
        _faintLine.StrokeWidth = Math.Max(0.8f, fontSize * 0.026f);
        _activeLine.Color = ctx.HighlightColor.WithAlpha(210);
        _activeLine.StrokeWidth = Math.Max(1.2f, fontSize * 0.045f);
        float glowRadius = Math.Max(3f, fontSize * 0.22f);
        if (_glowFilter is null || MathF.Abs(glowRadius - _cachedGlowRadius) > 0.4f)
        {
            _glowFilter?.Dispose();
            _cachedGlowRadius = glowRadius;
            _glowFilter = SKMaskFilter.CreateBlur(SKBlurStyle.Normal, glowRadius);
        }
        _glow.Color = ctx.HighlightColor.WithAlpha(115);
        _glow.MaskFilter = _glowFilter;

        canvas.Save();
        canvas.ClipRect(new SKRect(0f, 0f, ctx.Width, ctx.Height));

        // The route briefly forms as the line arrives. After that, only a few
        // quiet bridge strands remain; the canvas does not stay wired together.
        for (int i = 1; i < layout.Words.Count; i++)
        {
            float progress = RendererHelpers.AnimatedWordProgress(line, i, ctx.Position);
            if (progress <= 0f) continue;

            var previous = layout.Words[i - 1].Star;
            var current = layout.Words[i].Star;
            if (MathF.Abs(current.X - previous.X) > ctx.Width * 0.5f)
                continue;
            float edgeIn = RendererHelpers.EaseOutCubic(progress);
            bool sparseBridge = i % 4 == 0;
            float alpha = connectionFade * edgeIn * (sparseBridge ? 0.52f : 1f);
            if (alpha > 0.015f)
            {
                _faintLine.Color = ctx.SecondaryColor.WithAlpha((byte)Math.Round(alpha * (sparseBridge ? 86f : 118f)));
                canvas.DrawLine(previous, current, _faintLine);
            }

            if (i == activeWord && progress > 0f)
            {
                var tip = new SKPoint(RendererHelpers.Lerp(previous.X, current.X, progress),
                    RendererHelpers.Lerp(previous.Y, current.Y, progress));
                _activeLine.Color = ctx.HighlightColor.WithAlpha((byte)Math.Round(220f * sceneIn * connectionFade));
                canvas.DrawLine(previous, tip, _activeLine);
            }
        }

        for (int i = 0; i < layout.Words.Count; i++)
        {
            var placement = layout.Words[i];
            float progress = RendererHelpers.AnimatedWordProgress(line, i, ctx.Position);
            if (progress <= 0f) continue;

            bool current = i == activeWord;
            float popProgress = GetWordPopProgress(line, i, ctx.Position, progress);
            float popScale = RendererHelpers.Lerp(1.58f, 1f,
                RendererHelpers.EaseOutBack(popProgress, 1.18f));
            float alpha = RendererHelpers.Lerp(0.25f, 1f,
                RendererHelpers.EaseOutCubic(popProgress));
            float starSize = current ? 6.2f : progress > 0f ? 3.8f : 2.6f;

            canvas.Save();
            canvas.Translate(placement.Star.X, placement.Star.Y);
            canvas.Scale(popScale, popScale);
            canvas.Translate(-placement.Star.X, -placement.Star.Y);
            if (current)
            {
                float twinkle = RendererHelpers.Pulse(ctx.ElapsedSeconds, 1.7);
                canvas.DrawCircle(placement.Star, starSize * 1.85f, _glow);
                _faintLine.Color = ctx.LyricColor.WithAlpha((byte)Math.Round(RendererHelpers.Lerp(150f, 225f, twinkle)));
                _faintLine.StrokeWidth = 1.15f;
                canvas.DrawCircle(placement.Star, starSize * RendererHelpers.Lerp(1.65f, 1.95f, twinkle), _faintLine);
                DrawSparkleStar(canvas, placement.Star, starSize, _starPaint, _starPath,
                    ctx.LyricColor.WithAlpha(255));
            }
            else
            {
                byte nodeAlpha = (byte)Math.Round((progress > 0f ? 210f : 130f) * alpha);
                DrawSparkleStar(canvas, placement.Star, starSize, _starPaint, _starPath,
                    ctx.SecondaryColor.WithAlpha(nodeAlpha));
            }

            _labelPaint.Color = current
                ? ctx.LyricColor.WithAlpha((byte)Math.Round(255f * alpha))
                : progress > 0f
                    ? ctx.LyricColor.WithAlpha((byte)Math.Round(224f * alpha))
                    : ctx.SecondaryColor.WithAlpha((byte)Math.Round(154f * alpha));
            RendererHelpers.DrawFittedText(canvas, line.Words[i].Text, placement.TextX,
                placement.TextBaseline, placement.LabelBounds.Width, labelFont, _labelPaint);
            canvas.Restore();
        }
        canvas.Restore();
    }

    private static float GetWordPopProgress(LyricLine line, int wordIndex,
        TimeSpan position, float wordProgress)
    {
        var word = line.Words[wordIndex];
        double wordElapsedMs;
        if (word.HasExplicitTiming)
        {
            wordElapsedMs = (position - word.StartTime).TotalMilliseconds;
        }
        else
        {
            double lineDurationMs = (line.EndTime - line.StartTime).TotalMilliseconds;
            if (lineDurationMs <= 100.0)
                lineDurationMs = Math.Max(1400.0, line.Words.Count * 380.0);
            int totalGraphemes = line.Words.Sum(item => Math.Max(1,
                RendererHelpers.CountGraphemes(item.Text)));
            int wordGraphemes = Math.Max(1, RendererHelpers.CountGraphemes(word.Text));
            double estimatedWordDurationMs = lineDurationMs * wordGraphemes /
                Math.Max(1, totalGraphemes);
            wordElapsedMs = wordProgress * estimatedWordDurationMs;
        }

        return RendererHelpers.Clamp01((float)(wordElapsedMs / 220.0));
    }

    private Layout GetLayout(LyricLine line, SKTypeface typeface, float fontSize,
        float width, float height, int lineIndex)
    {
        string typefaceKey = $"{typeface.FamilyName}|{typeface.FontWeight}|{typeface.FontWidth}|{typeface.FontSlant}";
        if (_cachedLayout is not null && ReferenceEquals(_cachedLine, line)
            && _cachedTypefaceKey == typefaceKey && MathF.Abs(_cachedWidth - width) < 0.1f
            && MathF.Abs(_cachedHeight - height) < 0.1f && MathF.Abs(_cachedBaseSize - fontSize) < 0.1f
            && _cachedLineIndex == lineIndex)
            return _cachedLayout;

        using var font = new SKFont(typeface, fontSize);
        float[] widths = new float[line.Words.Count];
        for (int i = 0; i < widths.Length; i++)
            widths[i] = RendererHelpers.MeasureText(font, line.Words[i].Text);
        _cachedLayout = BuildLayout(widths, width, height, fontSize, width * 0.5f, height * 0.5f, lineIndex);
        _cachedLine = line;
        _cachedTypefaceKey = typefaceKey;
        _cachedWidth = width;
        _cachedHeight = height;
        _cachedBaseSize = fontSize;
        _cachedLineIndex = lineIndex;
        return _cachedLayout;
    }

    private static void DrawSparkleStar(SKCanvas canvas, SKPoint center, float radius,
        SKPaint paint, SKPath star, SKColor color)
    {
        paint.Color = color;
        star.Reset();
        float inner = radius * 0.25f;
        star.MoveTo(center.X, center.Y - radius);
        star.LineTo(center.X + inner, center.Y - inner);
        star.LineTo(center.X + radius, center.Y);
        star.LineTo(center.X + inner, center.Y + inner);
        star.LineTo(center.X, center.Y + radius);
        star.LineTo(center.X - inner, center.Y + inner);
        star.LineTo(center.X - radius, center.Y);
        star.LineTo(center.X - inner, center.Y - inner);
        star.Close();
        canvas.DrawPath(star, paint);
    }

    /// <summary>Interpolates both star and label bounds for a stable lyric transition.</summary>
    public static Layout InterpolateLayout(Layout? previous, Layout target,
        float progress, float initialOffsetY = 0f)
    {
        float t = RendererHelpers.SmoothStep(progress);
        var placements = new WordPlacement[target.Words.Count];
        for (int i = 0; i < placements.Length; i++)
        {
            var to = target.Words[i];
            SKPoint from = previous is { Words.Count: > 0 }
                ? previous.Words[Math.Min(i, previous.Words.Count - 1)].Star
                : new SKPoint(to.Star.X, to.Star.Y + initialOffsetY);
            var star = new SKPoint(RendererHelpers.Lerp(from.X, to.Star.X, t),
                RendererHelpers.Lerp(from.Y, to.Star.Y, t));
            float dx = star.X - to.Star.X;
            float dy = star.Y - to.Star.Y;
            placements[i] = new WordPlacement(star, to.TextX + dx, to.TextBaseline + dy,
                new SKRect(to.LabelBounds.Left + dx, to.LabelBounds.Top + dy,
                    to.LabelBounds.Right + dx, to.LabelBounds.Bottom + dy));
        }
        float scale = previous is { FontScale: > 0f }
            ? RendererHelpers.Lerp(previous.FontScale, target.FontScale, t)
            : target.FontScale;
        return new Layout(scale, placements);
    }

    /// <summary>Places every lyric word across a broad, collision-avoiding chart.</summary>
    public static Layout BuildLayout(IReadOnlyList<float> measuredWidths, float width,
        float height, float fontSize, float centerX, float centerY, int lineIndex)
    {
        int count = measuredWidths.Count;
        if (count == 0) return new Layout(1f, []);

        float marginX = Math.Max(12f, Math.Min(fontSize * 1.3f, width * 0.08f));
        float chartWidth = Math.Max(1f, width - marginX * 2f);
        int columns = Math.Clamp((int)(chartWidth / Math.Max(52f, fontSize * 6.2f)), 3, 12);
        columns = Math.Min(columns, count);
        int rows = (count + columns - 1) / columns;
        float chartCenterY = Math.Clamp(centerY, height * 0.36f, height * 0.58f);

        float cellWidth = columns > 1 ? chartWidth / (columns - 1f) : chartWidth * 0.7f;
        float maxLabelWidth = columns > 1
            ? Math.Max(26f, Math.Min(chartWidth * 0.48f, cellWidth * 0.96f))
            : chartWidth * 0.72f;
        var sortedWidths = measuredWidths.OrderBy(w => w).ToArray();
        float representativeWord = sortedWidths[(int)((sortedWidths.Length - 1) * 0.8)];
        float fontScale = representativeWord > maxLabelWidth ? maxLabelWidth / representativeWord : 1f;
        fontScale = Math.Max(fontScale, Math.Min(1f, 10f / Math.Max(1f, fontSize)));
        float scaledSize = Math.Max(7f, fontSize * fontScale);
        float labelHeight = scaledSize * 1.22f;
        float laneStep = Math.Max(labelHeight, scaledSize * 1.85f);
        var placements = new List<WordPlacement>(count);

        for (int i = 0; i < count; i++)
        {
            int row = i / columns;
            int column = i % columns;
            int wordsInRow = Math.Min(columns, count - row * columns);
            float rowWidth = wordsInRow > 1 ? chartWidth : 0f;
            float xProgress = wordsInRow > 1 ? column / (float)(wordsInRow - 1) : 0.5f;
            float x = wordsInRow > 1 ? width * 0.5f - rowWidth * 0.5f + xProgress * rowWidth : width * 0.5f;
            float rowCenter = rows > 1
                ? height * (0.23f + row * 0.54f / (rows - 1f))
                : chartCenterY;
            float phase = (lineIndex + 1) * 0.73f + i * 1.61f;
            float sweep = rows == 1 ? (xProgress - 0.5f) * height * 0.55f : 0f;
            float y = rowCenter + sweep + MathF.Sin(phase) * Math.Min(height * 0.035f, scaledSize * 1.3f);
            y = RendererHelpers.ClampCenter(y, 5f, 0f, height);

            float textWidth = measuredWidths[i] * fontScale;
            float left = RendererHelpers.ClampCenter(x, textWidth * 0.5f + 2f, marginX, width - marginX);
            float preferred = i % 2 == 0 ? -1f : 1f;
            float[] offsets = [preferred, -preferred, preferred * 2f, -preferred * 2f,
                preferred * 3f, -preferred * 3f];
            SKRect bounds = default;
            float baseline = y;
            bool found = false;
            foreach (float offset in offsets)
            {
                float candidate = y + offset * laneStep;
                var candidateBounds = new SKRect(left - textWidth * 0.5f,
                    candidate - scaledSize, left + textWidth * 0.5f,
                    candidate + scaledSize * 0.24f);
                if (candidateBounds.Top < 4f || candidateBounds.Bottom > height - 4f) continue;
                bool overlaps = placements.Any(existing =>
                    candidateBounds.Left < existing.LabelBounds.Right && candidateBounds.Right > existing.LabelBounds.Left &&
                    candidateBounds.Top < existing.LabelBounds.Bottom && candidateBounds.Bottom > existing.LabelBounds.Top);
                if (overlaps) continue;
                baseline = candidate;
                bounds = candidateBounds;
                found = true;
                break;
            }

            if (!found)
            {
                baseline = Math.Clamp(y + preferred * laneStep, scaledSize + 2f,
                    Math.Max(scaledSize + 2f, height - scaledSize * 0.25f - 2f));
                bounds = new SKRect(left - textWidth * 0.5f, baseline - scaledSize,
                    left + textWidth * 0.5f, baseline + scaledSize * 0.24f);
            }

            placements.Add(new WordPlacement(new SKPoint(x, y), left - textWidth * 0.5f,
                baseline, bounds));
        }

        return new Layout(fontScale, placements);
    }
}
