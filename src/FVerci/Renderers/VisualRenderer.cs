using SkiaSharp;

namespace Verci.Renderers;

/// <summary>
/// Visual: centered vertical word stack with smooth slot-advance motion and
/// an icon that fades and scales in beside matched words.
/// </summary>
public sealed class VisualRenderer : ILyricRenderer
{
    private const float SlotAdvanceMs = 240f;

    private readonly SKPaint _glow = new() { IsAntialias = true };
    private readonly SKPaint _activeWordChip = new() { IsAntialias = true };
    private readonly SKPaint _wordPaint = new() { IsAntialias = true };
    private readonly SKPaint _iconPaint = new() { IsAntialias = true };
    private readonly SKPaint _iconDetailPaint = new() { IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeCap = SKStrokeCap.Round };
    private float _cachedBlur = -1f;
    private SKMaskFilter? _blurFilter;

    public void Render(SKCanvas canvas, RenderContext ctx)
    {
        int lineIndex = RendererHelpers.FindActiveLineIndex(ctx.Lines, ctx.Position);
        if (lineIndex < 0) return;
        var line = ctx.Lines[lineIndex];
        if (line.IsInstrumental || line.Words.Count == 0) return;

        int active = RendererHelpers.FindFocalWordIndex(line, ctx.Position);
        double wordElapsedMs = (ctx.Position - line.Words[active].StartTime).TotalMilliseconds;
        float slotSlide = line.HasWordTiming
            ? RendererHelpers.EaseOutCubic(RendererHelpers.Clamp01((float)(wordElapsedMs / SlotAdvanceMs)))
            : 1f;
        float focalPos = active - (1f - slotSlide) * (active > 0 ? 1f : 0f);

        using var typeface = RendererHelpers.ResolveTypeface(ctx.Typeface);
        float fontSize = Math.Max(9f, Math.Min(ctx.FontSize * 0.86f,
            Math.Min(ctx.Width * 0.065f, ctx.Height * 0.11f)));
        using var font = new SKFont(typeface, fontSize);
        using var iconFont = new SKFont(
            SKTypeface.FromFamilyName("Segoe UI Emoji")
            ?? SKTypeface.FromFamilyName("Segoe UI Symbol")
            ?? typeface,
            fontSize * 0.76f);

        float blurRadius = Math.Max(4f, fontSize * 0.36f);
        if (_blurFilter is null || MathF.Abs(_cachedBlur - blurRadius) > 0.5f)
        {
            _blurFilter?.Dispose();
            _cachedBlur = blurRadius;
            _blurFilter = SKMaskFilter.CreateBlur(SKBlurStyle.Normal, blurRadius);
        }
        _glow.Color = ctx.HighlightColor.WithAlpha(65);
        _glow.MaskFilter = _blurFilter;

        float centerX = ctx.Width * 0.5f;
        float centerY = ctx.Height * 0.5f;
        float slotGap = Math.Min(fontSize * 1.42f, ctx.Height * 0.16f);
        // Keep the whole short phrase visible above the active word. The reference
        // keeps four lines in view for the “he / 'bout / his / business” beat.
        int first = Math.Max(0, active - 3);
        int last = Math.Min(line.Words.Count - 1, active + 2);
        canvas.Save();
        canvas.ClipRect(new SKRect(0f, 0f, ctx.Width, ctx.Height));
        for (int i = first; i <= last; i++)
        {
            var word = line.Words[i];
            float d = i - focalPos;
            float absD = MathF.Abs(d);
            float p = RendererHelpers.RendererWordProgress(line, i, ctx.Position);
            float scale = absD < 0.5f
                ? RendererHelpers.Lerp(1.18f, 1f, absD * 2f)
                : Math.Max(0.70f, 1f - absD * 0.12f);

            string icon = RendererHelpers.FindWordIcon(word.Text);
            float textWidth = RendererHelpers.MeasureText(font, word.Text);
            float iconTextWidth = icon.Length > 0 ? RendererHelpers.MeasureText(iconFont, icon) : 0f;
            float iconGap = iconTextWidth > 0f ? fontSize * 0.22f : 0f;
            float groupWidth = textWidth + iconGap + iconTextWidth;
            float y = centerY + d * slotGap;
            y = RendererHelpers.ClampCenter(y, fontSize * 0.62f, 0f, ctx.Height);
            byte alpha = (byte)Math.Clamp(248f - absD * 52f, 80f, 248f);
            float activeReveal = line.HasWordTiming
                ? p
                : RendererHelpers.LineEntranceProgress(line, ctx.Position, 220.0);
            float chipProgress = i == active
                ? RendererHelpers.EaseOutCubic(Math.Min(1f, activeReveal * (line.HasWordTiming ? 3.8f : 2.8f)))
                : 0f;

            SKColor color = p is > 0f and < 1f
                ? RendererHelpers.LerpColor(ctx.SecondaryColor, ctx.HighlightColor, RendererHelpers.EaseOutCubic(p)).WithAlpha(alpha)
                : p >= 1f ? ctx.LyricColor.WithAlpha(alpha) : ctx.SecondaryColor.WithAlpha(alpha);
            if (i == active && chipProgress > 0.05f)
                color = ctx.LyricColor.WithAlpha(alpha);
            _wordPaint.Color = color;

            float fitX = RendererHelpers.FitScale(groupWidth * scale, ctx.Width * 0.86f);
            float wordX = -groupWidth * 0.5f;

            canvas.Save();
            canvas.Translate(centerX, y);
            canvas.Scale(scale * fitX, scale);
            if (i == active && chipProgress > 0f)
            {
                float horizontalPad = fontSize * 0.2f;
                var chip = new SKRect(
                    wordX - horizontalPad,
                    -fontSize * 0.68f,
                    wordX + textWidth + horizontalPad,
                    fontSize * 0.18f);
                _activeWordChip.Color = ctx.HighlightColor.WithAlpha((byte)Math.Round(216f * chipProgress));
                canvas.DrawRoundRect(chip, 5f, 5f, _activeWordChip);
            }
            if (i == active)
                RendererHelpers.DrawText(canvas, word.Text, wordX, 2f, font, _glow);
            RendererHelpers.DrawText(canvas, word.Text, wordX, 0f, font, _wordPaint);
            if (iconTextWidth > 0f)
            {
                float iconPop = p > 0f ? RendererHelpers.EaseOutBack(Math.Min(1f, p * 2.5f), 1.1f) : 0.75f;
                byte iconAlpha = (byte)Math.Round(alpha * (p > 0f ? 1f : 0.45f));
                _iconPaint.Color = ctx.HighlightColor.WithAlpha(iconAlpha);
                canvas.Save();
                float iconCenter = wordX + textWidth + iconGap + iconTextWidth * 0.5f;
                canvas.Translate(iconCenter, 0f);
                canvas.Scale(iconPop, iconPop);
                if (icon == "💼")
                    DrawBriefcase(canvas, fontSize * 0.56f, _iconPaint, _iconDetailPaint);
                else
                    RendererHelpers.DrawText(canvas, icon, -iconTextWidth * 0.5f, 0f, iconFont, _iconPaint);
                canvas.Restore();
            }
            canvas.Restore();
        }
        canvas.Restore();
    }

    private static void DrawBriefcase(SKCanvas canvas, float size, SKPaint fill, SKPaint detail)
    {
        var body = new SKRect(-size * 0.5f, -size * 0.22f, size * 0.5f, size * 0.34f);
        canvas.DrawRoundRect(body, size * 0.08f, size * 0.08f, fill);
        detail.Color = fill.Color.WithAlpha((byte)Math.Round(fill.Color.Alpha * 0.8f));
        detail.StrokeWidth = Math.Max(1f, size * 0.09f);
        using var handle = new SKPath();
        handle.MoveTo(-size * 0.2f, -size * 0.2f);
        handle.LineTo(-size * 0.2f, -size * 0.38f);
        handle.QuadTo(-size * 0.2f, -size * 0.48f, -size * 0.08f, -size * 0.48f);
        handle.LineTo(size * 0.08f, -size * 0.48f);
        handle.QuadTo(size * 0.2f, -size * 0.48f, size * 0.2f, -size * 0.38f);
        handle.LineTo(size * 0.2f, -size * 0.2f);
        canvas.DrawPath(handle, detail);
        canvas.DrawLine(0f, -size * 0.22f, 0f, size * 0.04f, detail);
    }
}
