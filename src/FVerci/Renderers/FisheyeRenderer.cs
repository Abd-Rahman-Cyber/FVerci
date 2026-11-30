using SkiaSharp;

namespace Verci.Renderers;

/// <summary>
/// Fisheye & Fisheye Visual: tight vertical word stack bulging through a lens
/// (compressed vertical scale away from center, smooth slot-advance scroll, bottom clip/fade).
/// </summary>
public sealed class FisheyeRenderer(bool withIcons = false) : ILyricRenderer
{
    // Tuned against reference Fisheye / Fisheye Visual clips
    private const float LensCompressionK = 0.14f;
    private const float SlotAdvanceMs = 260f;

    private readonly SKPaint _lensGlow = new() { IsAntialias = true };
    private readonly SKPaint _wordPaint = new() { IsAntialias = true };
    private readonly SKPaint _iconPaint = new() { IsAntialias = true };
    private float _cachedBlur = -1f;
    private SKMaskFilter? _blurFilter;

    public void Render(SKCanvas canvas, RenderContext ctx)
    {
        int lineIndex = RendererHelpers.FindActiveLineIndex(ctx.Lines, ctx.Position);
        if (lineIndex < 0) return;
        var line = ctx.Lines[lineIndex];
        if (line.IsInstrumental || line.Words.Count == 0) return;

        int activeWord = RendererHelpers.FindAnimatedWordIndex(line, ctx.Position);
        float activeProgress = RendererHelpers.AnimatedWordProgress(line, activeWord, ctx.Position);
        // Smooth slot scroll across the first ~260 ms of each word advance
        double wordElapsedMs = line.Words[activeWord].HasExplicitTiming
            ? (ctx.Position - line.Words[activeWord].StartTime).TotalMilliseconds
            : activeProgress * SlotAdvanceMs;
        float slotSlide = RendererHelpers.EaseOutCubic(
            RendererHelpers.Clamp01((float)(wordElapsedMs / SlotAdvanceMs)));
        float focalPos = activeWord - (1f - slotSlide) * (activeWord > 0 ? 1f : 0f);

        using var typeface = RendererHelpers.ResolveTypeface(ctx.Typeface);
        float baseFontSize = Math.Max(9f, Math.Min(ctx.FontSize,
            Math.Min(ctx.Width * 0.075f, ctx.Height * 0.13f)));
        float fontSize = baseFontSize * 1.12f;
        using var font = new SKFont(typeface, fontSize);
        using var iconTypeface = withIcons
            ? SKTypeface.FromFamilyName("Segoe UI Emoji", SKFontStyle.Normal)
              ?? SKTypeface.FromFamilyName("Segoe UI Symbol", SKFontStyle.Normal)
              ?? typeface
            : null;
        using var iconFont = iconTypeface is not null ? new SKFont(iconTypeface, fontSize * 0.70f) : null;

        float centerX = ctx.Width * 0.5f;
        float centerY = ctx.Height * 0.5f;

        float blurRadius = Math.Max(5f, fontSize * 0.4f);
        if (_blurFilter is null || MathF.Abs(_cachedBlur - blurRadius) > 0.5f)
        {
            _blurFilter?.Dispose();
            _cachedBlur = blurRadius;
            _blurFilter = SKMaskFilter.CreateBlur(SKBlurStyle.Normal, blurRadius);
        }
        _lensGlow.Color = ctx.HighlightColor.WithAlpha(28);
        _lensGlow.MaskFilter = _blurFilter;
        canvas.DrawOval(new SKRect(
            centerX - Math.Min(ctx.Width * 0.47f, fontSize * 5.0f),
            centerY - Math.Min(ctx.Height * 0.42f, fontSize * 3.9f),
            centerX + Math.Min(ctx.Width * 0.47f, fontSize * 5.0f),
            centerY + Math.Min(ctx.Height * 0.42f, fontSize * 3.9f)), _lensGlow);

        // Clip bottom edge slightly so the incoming next word peeks from the bottom of the lens
        float clipBottom = Math.Min(ctx.Height, centerY + fontSize * 3.6f);
        canvas.Save();
        canvas.ClipRect(new SKRect(0f, 0f, ctx.Width, clipBottom));

        int first = Math.Max(0, activeWord - 1);
        int last = Math.Min(line.Words.Count - 1, activeWord + 1);
        for (int i = first; i <= last; i++)
        {
            var word = line.Words[i];
            float d = i - focalPos;
            float absD = MathF.Abs(d);
            float progress = RendererHelpers.AnimatedWordProgress(line, i, ctx.Position);

            // Lens bulge: tallest at center, squashed vertically toward top/bottom edges
            // The active word swells dramatically through the lens. Its neighbors
            // remain legible at the top and bottom, with the vertical curve squeezed
            // toward the rim as in the source monitor capture.
            float baseScale = absD < 0.5f
                ? Math.Min(RendererHelpers.Lerp(2.35f, 2.8f, activeProgress), ctx.Height * 0.31f / fontSize)
                : Math.Max(0.76f, 1.08f - absD * 0.15f);
            float scaleY = baseScale * Math.Max(0.62f, 1f - LensCompressionK * d * d);
            float scaleX = baseScale * (1f + absD * 0.10f);
            float slotStep = Math.Min(fontSize * 2.65f, ctx.Height * 0.31f);
            float y = centerY + d * slotStep;
            y = RendererHelpers.ClampCenter(y, fontSize * scaleY * 0.58f, 0f, ctx.Height);
            float x = centerX + MathF.Sign(-d) * d * d * fontSize * 0.08f;

            string icon = withIcons ? RendererHelpers.FindWordIcon(word.Text) : string.Empty;
            float wordWidth = RendererHelpers.MeasureText(font, word.Text);
            float iconWidth = icon.Length > 0 && iconFont is not null
                ? RendererHelpers.MeasureText(iconFont, icon)
                : 0f;
            float iconGap = iconWidth > 0f ? fontSize * 0.16f : 0f;
            float groupWidth = wordWidth + iconWidth + iconGap;
            scaleX = Math.Min(scaleX, ctx.Width * 0.82f / Math.Max(1f, groupWidth));
            x = RendererHelpers.ClampCenter(x, groupWidth * scaleX * 0.5f + 4f, 0f, ctx.Width);

            byte alpha = (byte)Math.Clamp(255f - absD * 82f - (d > 0.6f ? 40f : 0f), 72f, 255f);
            SKColor color = progress >= 1f
                ? ctx.LyricColor.WithAlpha(alpha)
                : progress > 0f
                    ? RendererHelpers.LerpColor(ctx.SecondaryColor, ctx.HighlightColor, RendererHelpers.EaseOutCubic(progress)).WithAlpha(alpha)
                    : ctx.SecondaryColor.WithAlpha(alpha);
            _wordPaint.Color = color;

            canvas.Save();
            canvas.Translate(x, y);
            if (absD > 0.35f)
                canvas.RotateDegrees(MathF.Sign(d) * 2.2f);
            canvas.Scale(scaleX, scaleY);
            float left = -groupWidth / 2f;
            RendererHelpers.DrawText(canvas, word.Text, left, 0, font, _wordPaint);
            if (iconWidth > 0f && iconFont is not null)
            {
                _iconPaint.Color = color;
                float iconCenter = left + wordWidth + iconGap + iconWidth * 0.5f;
                if (DrawSemanticIcon(canvas, icon, iconCenter, 0f,
                    fontSize * 0.32f, _iconPaint))
                {
                    // The vector icon follows the magnified word through the lens.
                }
                else
                {
                    RendererHelpers.DrawText(canvas, icon,
                        left + wordWidth + iconGap, 0, iconFont, _iconPaint);
                }
            }
            canvas.Restore();
        }

        canvas.Restore();
    }

    private static bool DrawSemanticIcon(SKCanvas canvas, string icon,
        float centerX, float baseline, float size, SKPaint fill)
    {
        if (icon == "👤")
        {
            canvas.DrawCircle(centerX, baseline - size * 0.34f, size * 0.22f, fill);
            using var shoulders = new SKPath();
            shoulders.MoveTo(centerX - size * 0.42f, baseline + size * 0.36f);
            shoulders.QuadTo(centerX - size * 0.35f, baseline - size * 0.12f,
                centerX, baseline - size * 0.12f);
            shoulders.QuadTo(centerX + size * 0.35f, baseline - size * 0.12f,
                centerX + size * 0.42f, baseline + size * 0.36f);
            shoulders.Close();
            canvas.DrawPath(shoulders, fill);
            return true;
        }

        if (icon == "◉")
        {
            using var almond = new SKPath();
            almond.MoveTo(centerX - size * 0.58f, baseline);
            almond.QuadTo(centerX, baseline - size * 0.54f, centerX + size * 0.58f, baseline);
            almond.QuadTo(centerX, baseline + size * 0.54f, centerX - size * 0.58f, baseline);
            almond.Close();
            using var outline = new SKPaint
            {
                IsAntialias = true,
                Color = fill.Color,
                StrokeWidth = Math.Max(1f, size * 0.095f),
                Style = SKPaintStyle.Stroke
            };
            canvas.DrawPath(almond, outline);
            canvas.DrawCircle(centerX, baseline, size * 0.22f, fill);
            canvas.DrawCircle(centerX, baseline, size * 0.09f, outline);
            return true;
        }

        if (icon == "✦")
        {
            using var sparkle = new SKPath();
            sparkle.MoveTo(centerX, baseline - size * 0.58f);
            sparkle.LineTo(centerX + size * 0.16f, baseline - size * 0.15f);
            sparkle.LineTo(centerX + size * 0.58f, baseline);
            sparkle.LineTo(centerX + size * 0.16f, baseline + size * 0.15f);
            sparkle.LineTo(centerX, baseline + size * 0.58f);
            sparkle.LineTo(centerX - size * 0.16f, baseline + size * 0.15f);
            sparkle.LineTo(centerX - size * 0.58f, baseline);
            sparkle.LineTo(centerX - size * 0.16f, baseline - size * 0.15f);
            sparkle.Close();
            canvas.DrawPath(sparkle, fill);
            return true;
        }

        return false;
    }
}
