using SkiaSharp;

namespace Verci.Renderers;

/// <summary>
/// Ship lets a short word train land on a gently drifting perspective wall.
/// Its five-word window and broad active-word treatment preserve the reference
/// composition while adapting to long tokens and smaller overlay windows.
/// </summary>
public sealed class ShipRenderer : ILyricRenderer
{
    private const float WordLandMs = 250f;
    private static readonly float[] WordScatter = [0.22f, -0.58f, -0.28f, 0.30f, -0.46f, 0.48f, -0.18f];

    private readonly SKPaint _boxPaint = new() { IsAntialias = true };
    private readonly SKPaint _glowPaint = new() { IsAntialias = true };
    private readonly SKPaint _wordPaint = new() { IsAntialias = true };
    private float _cachedBlur = -1f;
    private SKMaskFilter? _blurFilter;

    public void Render(SKCanvas canvas, RenderContext ctx)
    {
        int lineIndex = RendererHelpers.FindActiveLineIndex(ctx.Lines, ctx.Position);
        if (lineIndex < 0) return;
        var line = ctx.Lines[lineIndex];
        if (line.IsInstrumental || line.Words.Count == 0) return;

        int active = RendererHelpers.FindAnimatedWordIndex(line, ctx.Position);
        if (active < 0) return;
        float activeProgress = RendererHelpers.AnimatedWordProgress(line, active, ctx.Position);
        int first = Math.Max(0, active - 2);
        int last = Math.Min(line.Words.Count - 1, active + 2);

        using var typeface = RendererHelpers.ResolveTypeface(ctx.Typeface);
        float fontSize = Math.Max(9f, Math.Min(ctx.FontSize * 1.58f, ctx.Height * 0.105f));
        using (var probe = new SKFont(typeface, fontSize))
        {
            float widest = 0f;
            for (int i = first; i <= last; i++)
                widest = Math.Max(widest, RendererHelpers.MeasureText(probe, line.Words[i].Text));
            float fit = RendererHelpers.FitScale(widest, ctx.Width * 0.82f);
            fontSize = Math.Max(8f, fontSize * fit);
        }
        using var font = new SKFont(typeface, fontSize);

        float blurRadius = Math.Max(3f, fontSize * 0.25f);
        if (_blurFilter is null || MathF.Abs(_cachedBlur - blurRadius) > 0.5f)
        {
            _blurFilter?.Dispose();
            _cachedBlur = blurRadius;
            _blurFilter = SKMaskFilter.CreateBlur(SKBlurStyle.Normal, blurRadius);
        }
        _glowPaint.Color = ctx.HighlightColor.WithAlpha(60);
        _glowPaint.MaskFilter = _blurFilter;

        float cx = ctx.Width * 0.52f;
        float cy = ctx.Height * 0.5f;
        float driftX = MathF.Sin((float)ctx.ElapsedSeconds * 0.48f) * fontSize * 0.16f;
        float driftY = MathF.Cos((float)ctx.ElapsedSeconds * 0.39f) * fontSize * 0.10f;
        float rotXDeg = MathF.Sin((float)ctx.ElapsedSeconds * 0.41f) * 3.2f;
        float rotYDeg = MathF.Cos((float)ctx.ElapsedSeconds * 0.34f) * 4.2f;
        var wallMatrix = BuildPerspectiveWallMatrix(cx + driftX, cy + driftY, rotXDeg, rotYDeg, 1100f);

        canvas.Save();
        canvas.ClipRect(new SKRect(0f, 0f, ctx.Width, ctx.Height));
        canvas.Concat(ref wallMatrix);

        float stepY = Math.Min(fontSize * 2.0f, ctx.Height * 0.17f);
        for (int i = first; i <= last; i++)
        {
            int distance = i - active;
            var word = line.Words[i];
            float progress = RendererHelpers.AnimatedWordProgress(line, i, ctx.Position);
            double wordElapsedMs = word.HasExplicitTiming
                ? (ctx.Position - word.StartTime).TotalMilliseconds
                : activeProgress * WordLandMs;
            float landT = distance == 0
                ? RendererHelpers.EaseOutCubic(RendererHelpers.Clamp01((float)(wordElapsedMs / WordLandMs)))
                : 1f;
            float sizeScale = distance == 0 ? 1.14f : Math.Max(0.66f, 1.02f - Math.Abs(distance) * 0.16f);
            float landScale = distance == 0 ? RendererHelpers.Lerp(1.18f, 1f, landT) : 1f;
            float scale = sizeScale * landScale;
            float y = cy + distance * stepY;
            float x = cx + WordScatter[(i - first) % WordScatter.Length] * ctx.Width * 0.12f;

            float measured = RendererHelpers.MeasureText(font, word.Text);
            float fitX = RendererHelpers.FitScale(measured * scale, ctx.Width * 0.84f);
            float halfW = measured * scale * fitX * 0.5f;
            x = RendererHelpers.ClampCenter(x, halfW + 12f, 0f, ctx.Width);
            y = RendererHelpers.ClampCenter(y, fontSize * scale * 0.9f, 0f, ctx.Height);

            float distanceAlpha = distance == 0 ? landT : distance < 0 ? 0.78f : 0.52f;
            byte alpha = (byte)Math.Clamp(245f * distanceAlpha, 38f, 245f);
            _wordPaint.Color = distance == 0
                ? ctx.LyricColor.WithAlpha(alpha)
                : (progress >= 1f ? ctx.LyricColor : ctx.SecondaryColor).WithAlpha(alpha);

            canvas.Save();
            canvas.Translate(x, y);
            canvas.Scale(scale * fitX, scale);
            if (distance == 0)
            {
                float padX = fontSize * 0.28f;
                float padY = fontSize * 0.18f;
                var boxRect = new SKRect(-measured * 0.5f - padX, -fontSize * 1.10f - padY,
                    measured * 0.5f + padX, fontSize * 0.27f + padY);
                _boxPaint.Color = ctx.HighlightColor.WithAlpha((byte)Math.Round(48f * landT));
                canvas.DrawRoundRect(boxRect, 10f, 10f, _boxPaint);
                RendererHelpers.DrawText(canvas, word.Text, -measured * 0.5f, 2f, font, _glowPaint);
            }
            RendererHelpers.DrawText(canvas, word.Text, -measured * 0.5f, 0f, font, _wordPaint);
            canvas.Restore();
        }

        canvas.Restore();
    }

    private static SKMatrix BuildPerspectiveWallMatrix(float originX, float originY,
        float rotXDeg, float rotYDeg, float depth)
    {
        var m44 = SKMatrix44.CreateIdentity();
        m44.PostConcat(SKMatrix44.CreateRotationDegrees(1f, 0f, 0f, rotXDeg));
        m44.PostConcat(SKMatrix44.CreateRotationDegrees(0f, 1f, 0f, rotYDeg));
        var perspective = SKMatrix44.CreateIdentity();
        perspective[3, 2] = -1f / depth;
        m44.PostConcat(perspective);
        var m2d = m44.Matrix;
        var pre = SKMatrix.CreateTranslation(-originX, -originY);
        var post = SKMatrix.CreateTranslation(originX, originY);
        return SKMatrix.Concat(post, SKMatrix.Concat(m2d, pre));
    }
}
