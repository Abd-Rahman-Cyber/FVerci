using SkiaSharp;

namespace Verci.Renderers;

/// <summary>
/// Kinetic Type keeps the sung word at the center of a drifting three-column
/// field. The surrounding words move around it without leaving the lyric canvas.
/// </summary>
public sealed class KineticTypeRenderer : ILyricRenderer
{
    public void Render(SKCanvas canvas, RenderContext ctx)
    {
        int lineIndex = RendererHelpers.FindActiveLineIndex(ctx.Lines, ctx.Position);
        if (lineIndex < 0) return;
        var line = ctx.Lines[lineIndex];
        if (line.IsInstrumental || line.Words.Count == 0) return;

        int activeWord = RendererHelpers.FindFocalWordIndex(line, ctx.Position);
        if (activeWord < 0) return;

        using var typeface = RendererHelpers.ResolveTypeface(ctx.Typeface);
        float fontSize = Math.Max(10f, Math.Min(ctx.FontSize * 0.74f,
            Math.Min(ctx.Width * 0.095f, ctx.Height * 0.14f)));
        using var font = new SKFont(typeface, fontSize);

        float time = (float)ctx.ElapsedSeconds;
        int first = Math.Max(0, activeWord - 4);
        int last = Math.Min(line.Words.Count - 1, activeWord + 4);
        float cellWidth = Math.Max(1f, Math.Min(ctx.Width * 0.29f, ctx.Width / 3f - 14f));
        float columnGap = ctx.Width / 3f;
        float rowStep = Math.Min(ctx.Height * 0.2f, fontSize * 2.35f);
        float gridCenterY = ctx.Height * 0.5f;

        using var paint = new SKPaint { IsAntialias = true };
        for (int i = first; i <= last; i++)
        {
            var word = line.Words[i];
            int slot = i - activeWord + 4;
            int column = slot % 3;
            int row = slot / 3;
            float progress = RendererHelpers.RendererWordProgress(line, i, ctx.Position);
            float phase = time * 0.75f + slot * 1.17f + lineIndex * 0.33f;
            float centerX = (column + 0.5f) * columnGap
                + MathF.Sin(phase) * Math.Min(18f, ctx.Width * 0.018f);
            float centerY = gridCenterY + (row - 1) * rowStep
                + MathF.Sin(phase * 0.72f) * Math.Min(11f, ctx.Height * 0.018f);

            bool isActive = i == activeWord;
            float scale = isActive ? 1.18f : (progress > 0f ? 0.94f : 0.82f);
            float rotation = isActive ? 0f : MathF.Sin(phase * 0.5f) * 3.4f;
            float width = RendererHelpers.MeasureText(font, word.Text) * scale;
            float fit = RendererHelpers.FitScale(width, cellWidth, 0.45f);
            centerX = RendererHelpers.ClampCenter(centerX, width * fit * 0.5f + 5f, 0f, ctx.Width);
            centerY = RendererHelpers.ClampCenter(centerY, fontSize * scale * 0.6f, 0f, ctx.Height);

            byte alpha = isActive ? (byte)255 : progress > 0f ? (byte)216 : (byte)152;
            paint.Color = isActive
                ? ctx.HighlightColor.WithAlpha(alpha)
                : progress > 0f ? ctx.LyricColor.WithAlpha(alpha) : ctx.SecondaryColor.WithAlpha(alpha);

            canvas.Save();
            canvas.Translate(centerX, centerY);
            canvas.RotateDegrees(rotation);
            canvas.Scale(scale * fit, scale);
            RendererHelpers.DrawText(canvas, word.Text, -RendererHelpers.MeasureText(font, word.Text) * 0.5f,
                fontSize * 0.34f, font, paint);
            canvas.Restore();
        }
    }
}
