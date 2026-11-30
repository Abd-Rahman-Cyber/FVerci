using SkiaSharp;
using Verci.Models;

namespace Verci.Renderers;

/// <summary>
/// Branches lays long lines across responsive rows. Each row grows as a curved
/// stem; timed words light their own twig and node as the lyric moves forward.
/// </summary>
public sealed class BranchesRenderer : ILyricRenderer
{
    public void Render(SKCanvas canvas, RenderContext ctx)
    {
        int activeIdx = RendererHelpers.FindActiveLineIndex(ctx.Lines, ctx.Position);
        if (activeIdx < 0) return;
        var line = ctx.Lines[activeIdx];
        int count = line.Words.Count;
        if (line.IsInstrumental || count == 0) return;

        using var typeface = RendererHelpers.ResolveTypeface(ctx.Typeface);
        float fontSize = Math.Max(9f, Math.Min(ctx.FontSize * 0.92f,
            Math.Min(ctx.Width * 0.05f, ctx.Height * 0.085f)));
        using (var probe = new SKFont(typeface, fontSize))
        {
            float widest = line.Words.Max(word => RendererHelpers.MeasureText(probe, word.Text));
            fontSize *= RendererHelpers.FitScale(widest, ctx.Width * 0.3f);
        }
        fontSize = Math.Max(7f, fontSize);
        using var font = new SKFont(typeface, fontSize);

        float spanWidth = Math.Max(1f, ctx.Width * 0.88f);
        float marginX = (ctx.Width - spanWidth) * 0.5f;
        float widestWord = line.Words.Max(word => RendererHelpers.MeasureText(font, word.Text));
        float preferredCell = Math.Max(fontSize * 5.2f, widestWord * 1.4f);
        int perRow = Math.Clamp((int)(spanWidth / preferredCell), 2, 8);
        int rowCount = (count + perRow - 1) / perRow;
        float rowGap = Math.Min(fontSize * 3.4f,
            ctx.Height * 0.76f / Math.Max(1, rowCount));
        if (rowCount > 1)
            fontSize = Math.Max(8f, Math.Min(fontSize, rowGap * 0.38f));
        using var rowFont = new SKFont(typeface, fontSize);

        using var dimLinePaint = new SKPaint
        {
            IsAntialias = true,
            Color = ctx.SecondaryColor.WithAlpha(83),
            StrokeWidth = Math.Max(1.2f, fontSize * 0.055f),
            StrokeCap = SKStrokeCap.Round,
            Style = SKPaintStyle.Stroke
        };
        using var activeLinePaint = new SKPaint
        {
            IsAntialias = true,
            Color = ctx.HighlightColor.WithAlpha(218),
            StrokeWidth = Math.Max(1.7f, fontSize * 0.08f),
            StrokeCap = SKStrokeCap.Round,
            Style = SKPaintStyle.Stroke
        };
        using var wordPaint = new SKPaint { IsAntialias = true };
        using var nodeGlowPaint = new SKPaint
        {
            IsAntialias = true,
            Color = ctx.HighlightColor.WithAlpha(125),
            MaskFilter = SKMaskFilter.CreateBlur(SKBlurStyle.Normal, Math.Max(3f, fontSize * 0.23f))
        };

        float groupHeight = Math.Max(fontSize * 2.0f, (rowCount - 1) * rowGap + fontSize * 2f);
        float firstStemY = RendererHelpers.ClampCenter(ctx.Height * 0.5f - groupHeight * 0.5f + fontSize,
            fontSize * 0.4f, 0f, ctx.Height);
        canvas.Save();
        canvas.ClipRect(new SKRect(0f, 0f, ctx.Width, ctx.Height));
        for (int row = 0; row < rowCount; row++)
        {
            int start = row * perRow;
            int rowWords = Math.Min(perRow, count - start);
            float rowSpan = rowWords > 1 ? spanWidth : 0f;
            float step = rowWords > 1 ? rowSpan / (rowWords - 1f) : 0f;
            float stemY = firstStemY + row * rowGap;
            var nodes = new SKPoint[rowWords];
            for (int i = 0; i < rowWords; i++)
            {
                float fraction = rowWords > 1 ? i / (float)(rowWords - 1) : 0.5f;
                int wordIndex = start + i;
                float x = rowWords > 1 ? marginX + fraction * rowSpan : ctx.Width * 0.5f;
                float xWobble = (Chaos(activeIdx, wordIndex, 0) - 0.5f)
                    * Math.Min(step * 0.64f, fontSize * 2.2f);
                float yWobble = (Chaos(activeIdx, wordIndex, 1) - 0.5f)
                    * Math.Min(fontSize * 1.65f, rowGap * 0.46f);
                x = Math.Clamp(x + xWobble, marginX, ctx.Width - marginX);
                float y = stemY + yWobble;
                nodes[i] = new SKPoint(x, y);
            }

            using var stem = new SKPath();
            stem.MoveTo(nodes[0]);
            for (int i = 0; i < nodes.Length - 1; i++)
            {
                var a = nodes[i];
                var b = nodes[i + 1];
                float dx = b.X - a.X;
                float bend = (Chaos(activeIdx, start + i, 2) - 0.5f) * fontSize * 1.3f;
                stem.CubicTo(a.X + dx * 0.34f, a.Y + bend,
                    b.X - dx * 0.34f, b.Y - bend, b.X, b.Y);
            }
            canvas.DrawPath(stem, dimLinePaint);

            float headPosition = 0f;
            for (int i = 0; i < rowWords; i++)
            {
                float progress = RendererHelpers.AnimatedWordProgress(line, start + i, ctx.Position);
                if (progress >= 1f) headPosition = i + 1f;
                else if (progress > 0f) { headPosition = i + progress; break; }
                else break;
            }
            if (rowWords > 1 && headPosition > 0f)
            {
                using var measure = new SKPathMeasure(stem, false);
                using var lit = new SKPath();
                float fraction = Math.Clamp(headPosition / (rowWords - 1f), 0f, 1f);
                if (measure.Length > 0f && measure.GetSegment(0f, measure.Length * fraction, lit, true))
                    canvas.DrawPath(lit, activeLinePaint);
            }

            for (int i = 0; i < rowWords; i++)
            {
                int wordIndex = start + i;
                var word = line.Words[wordIndex];
                float progress = RendererHelpers.AnimatedWordProgress(line, wordIndex, ctx.Position);
                bool lit = progress > 0f;
                if (!lit) continue;
                float grow = RendererHelpers.EaseOutCubic(progress);
                var node = nodes[i];
                float branchLength = Math.Min(fontSize * RendererHelpers.Lerp(0.85f, 1.9f,
                        Chaos(activeIdx, wordIndex, 3)), Math.Min(rowGap * 0.58f, ctx.Height * 0.14f));
                bool above = Chaos(activeIdx, wordIndex, 4) > 0.5f;
                float sign = above ? -1f : 1f;
                float side = (above ? 1f : -1f)
                    * Math.Min(fontSize * RendererHelpers.Lerp(0.3f, 1.2f, Chaos(activeIdx, wordIndex, 5)),
                        Math.Max(2f, step * 0.12f));
                var tip = new SKPoint(node.X + side, RendererHelpers.ClampCenter(
                    node.Y + sign * branchLength, fontSize * 0.45f, 0f, ctx.Height));

                float wordAgeMs = GetWordAgeMs(line, wordIndex, ctx.Position, progress);
                float shakeEnvelope = 1f - RendererHelpers.EaseOutCubic(
                    RendererHelpers.Clamp01(wordAgeMs / 260f));
                float shakePhase = wordAgeMs * 0.064f + Chaos(activeIdx, wordIndex, 6) * MathF.Tau;
                float shakeX = MathF.Sin(shakePhase) * fontSize * 0.24f * shakeEnvelope;
                float shakeY = MathF.Cos(shakePhase * 0.83f) * fontSize * 0.14f * shakeEnvelope;
                tip = new SKPoint(tip.X + shakeX, RendererHelpers.ClampCenter(
                    tip.Y + shakeY, fontSize * 0.45f, 0f, ctx.Height));

                using var twig = new SKPath();
                twig.MoveTo(node);
                twig.CubicTo(node.X + side * 0.22f, node.Y + sign * branchLength * 0.48f,
                    tip.X - side * 0.25f, tip.Y - sign * branchLength * 0.32f, tip.X, tip.Y);
                canvas.DrawPath(twig, dimLinePaint);
                if (grow > 0.01f)
                {
                    using var measure = new SKPathMeasure(twig, false);
                    using var partial = new SKPath();
                    if (measure.Length > 0f && measure.GetSegment(0f, measure.Length * grow, partial, true))
                        canvas.DrawPath(partial, activeLinePaint);
                }

                if (progress < 1f)
                    canvas.DrawCircle(tip, RendererHelpers.Lerp(4f, 7f,
                        RendererHelpers.Pulse(ctx.ElapsedSeconds, 1.4)), nodeGlowPaint);
                canvas.DrawCircle(node, RendererHelpers.Lerp(3f, 4.6f, grow), activeLinePaint);
                canvas.DrawCircle(tip, RendererHelpers.Lerp(1.8f, 3.4f, grow), activeLinePaint);

                float labelWidth = Math.Max(30f, Math.Min(ctx.Width * 0.32f, step > 0f ? step * 0.92f : spanWidth * 0.72f));
                float textWidth = RendererHelpers.MeasureText(rowFont, word.Text);
                float fit = RendererHelpers.FitScale(textWidth, labelWidth);
                float labelCenterX = RendererHelpers.ClampCenter(tip.X, textWidth * fit * 0.5f + 3f, 0f, ctx.Width);
                float baseline = above ? tip.Y - fontSize * 0.25f : tip.Y + fontSize * 1.1f;
                baseline = Math.Clamp(baseline, fontSize, Math.Max(fontSize, ctx.Height - 3f));
                wordPaint.Color = progress >= 1f
                    ? ctx.LyricColor
                    : RendererHelpers.LerpColor(ctx.HighlightColor, ctx.LyricColor, grow * 0.35f);
                canvas.Save();
                canvas.Translate(shakeX, shakeY);
                RendererHelpers.DrawFittedText(canvas, word.Text, labelCenterX - textWidth * fit * 0.5f,
                    baseline, labelWidth, rowFont, wordPaint);
                canvas.Restore();
            }
        }
        canvas.Restore();
    }

    private static float Chaos(int lineIndex, int wordIndex, int channel)
    {
        float seed = (lineIndex + 1) * 127.1f + (wordIndex + 1) * 311.7f + (channel + 1) * 74.7f;
        float value = MathF.Sin(seed) * 43758.547f;
        return value - MathF.Floor(value);
    }

    private static float GetWordAgeMs(LyricLine line, int wordIndex, TimeSpan position, float progress)
    {
        var word = line.Words[wordIndex];
        if (word.HasExplicitTiming)
            return Math.Max(0f, (float)(position - word.StartTime).TotalMilliseconds);

        double durationMs = (line.EndTime - line.StartTime).TotalMilliseconds;
        if (durationMs <= 100.0)
            durationMs = Math.Max(1400.0, line.Words.Count * 380.0);
        int totalGraphemes = line.Words.Sum(item => Math.Max(1,
            RendererHelpers.CountGraphemes(item.Text)));
        int wordGraphemes = Math.Max(1, RendererHelpers.CountGraphemes(word.Text));
        double estimatedDurationMs = durationMs * wordGraphemes / Math.Max(1, totalGraphemes);
        return (float)(progress * estimatedDurationMs);
    }
}
