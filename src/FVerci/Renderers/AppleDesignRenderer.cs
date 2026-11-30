using SkiaSharp;
using Verci.Models;

namespace Verci.Renderers;

/// <summary>
/// Apple Design compatibility renderer: lyric lines arrive as a compact,
/// adaptive message thread with a softly highlighted active bubble.
/// </summary>
public sealed class AppleDesignRenderer : ILyricRenderer
{
    private sealed record BubbleLayout(int Index, List<string> PlainRows,
        List<List<int>> WordRows, float Width, float Height);

    public void Render(SKCanvas canvas, RenderContext ctx)
    {
        int activeIdx = RendererHelpers.FindActiveLineIndex(ctx.Lines, ctx.Position);
        if (activeIdx < 0) return;

        int startIdx = Math.Max(0, activeIdx - 1);
        int endIdx = Math.Min(ctx.Lines.Count - 1, activeIdx + 1);
        using var typeface = RendererHelpers.ResolveTypeface(ctx.Typeface);

        float fontSize = Math.Max(9f, Math.Min(ctx.FontSize * 0.82f,
            Math.Min(ctx.Width * 0.052f, ctx.Height * 0.09f)));
        using var font = new SKFont(typeface, fontSize);
        float maxTextWidth = Math.Max(1f, ctx.Width * 0.76f);
        float padX = Math.Min(18f, ctx.Width * 0.045f);
        float padY = Math.Min(10f, ctx.Height * 0.035f);
        float rowHeight = fontSize * 1.18f;

        var bubbles = new List<BubbleLayout>(3);
        for (int idx = startIdx; idx <= endIdx; idx++)
        {
            var line = ctx.Lines[idx];
            if (line.IsInstrumental || line.Words.Count == 0) continue;

            bool isActive = idx == activeIdx;
            List<string> plainRows = isActive ? [] : RendererHelpers.WrapWords(line.Text, font, maxTextWidth);
            List<List<int>> wordRows = isActive ? WrapWordIndices(line, font, maxTextWidth) : [];
            int rowCount = isActive ? wordRows.Count : plainRows.Count;
            float widestRow = 0f;
            if (isActive)
            {
                foreach (var row in wordRows)
                    widestRow = Math.Max(widestRow, MeasureWords(line, row, font));
            }
            else if (plainRows.Count > 0)
            {
                widestRow = plainRows.Max(row => RendererHelpers.MeasureText(font, row));
            }

            float bubbleWidth = Math.Min(ctx.Width - 16f, widestRow + padX * 2f);
            bubbleWidth = Math.Max(Math.Min(ctx.Width - 16f, 48f), bubbleWidth);
            float bubbleHeight = rowCount * rowHeight + padY * 2f;
            bubbles.Add(new BubbleLayout(idx, plainRows, wordRows, bubbleWidth, bubbleHeight));
        }
        if (bubbles.Count == 0) return;

        float spacing = Math.Min(10f, ctx.Height * 0.025f);
        float groupHeight = bubbles.Sum(item => item.Height) + spacing * (bubbles.Count - 1);
        var anchor = RendererHelpers.GetAnchorOrigin(ctx, Math.Min(32f, ctx.Width * 0.045f));
        float topY = ctx.OverlayPosition switch
        {
            OverlayPosition.TopLeft or OverlayPosition.TopCenter or OverlayPosition.TopRight => anchor.Y,
            OverlayPosition.MiddleLeft or OverlayPosition.MiddleCenter or OverlayPosition.MiddleRight
                => (ctx.Height - groupHeight) * 0.5f,
            _ => anchor.Y - groupHeight
        };
        topY = Math.Clamp(topY, 4f, Math.Max(4f, ctx.Height - groupHeight - 4f));
        float entrance = RendererHelpers.EaseOutCubic(
            RendererHelpers.LineEntranceProgress(ctx.Lines[activeIdx], ctx.Position, 260.0));

        using var activeBubble = new SKPaint { IsAntialias = true };
        using var inactiveBubble = new SKPaint { IsAntialias = true, Color = new SKColor(20, 20, 24, 145) };
        using var border = new SKPaint
        {
            IsAntialias = true,
            Color = ctx.HighlightColor.WithAlpha((byte)Math.Round(112f * entrance)),
            Style = SKPaintStyle.Stroke,
            StrokeWidth = 1.25f
        };
        using var textPaint = new SKPaint { IsAntialias = true };

        canvas.Save();
        canvas.ClipRect(new SKRect(0f, 0f, ctx.Width, ctx.Height));
        float y = topY;
        foreach (var bubble in bubbles)
        {
            var line = ctx.Lines[bubble.Index];
            bool isActive = bubble.Index == activeIdx;
            float alpha = isActive ? RendererHelpers.Lerp(0.72f, 0.94f, entrance) : 0.78f;
            float rowY = y + (isActive ? (1f - entrance) * fontSize * 0.28f : 0f);
            float bx = ctx.OverlayPosition switch
            {
                OverlayPosition.TopLeft or OverlayPosition.MiddleLeft or OverlayPosition.BottomLeft => 12f,
                OverlayPosition.TopRight or OverlayPosition.MiddleRight or OverlayPosition.BottomRight
                    => ctx.Width - bubble.Width - 12f,
                _ => (ctx.Width - bubble.Width) * 0.5f
            };
            bx = Math.Clamp(bx, 4f, Math.Max(4f, ctx.Width - bubble.Width - 4f));
            var rect = new SKRect(bx, rowY, bx + bubble.Width, rowY + bubble.Height);
            activeBubble.Color = new SKColor(28, 28, 34, (byte)Math.Round(215f * alpha));
            canvas.DrawRoundRect(rect, 18f, 18f, isActive ? activeBubble : inactiveBubble);
            if (isActive) canvas.DrawRoundRect(rect, 18f, 18f, border);

            float firstBaseline = rowY + padY + fontSize * 0.82f;
            if (!isActive)
            {
                textPaint.Color = ctx.SecondaryColor.WithAlpha(188);
                for (int row = 0; row < bubble.PlainRows.Count; row++)
                {
                    string text = bubble.PlainRows[row];
                    float textWidth = RendererHelpers.MeasureText(font, text);
                    RendererHelpers.DrawFittedText(canvas, text, bx + (bubble.Width - textWidth) * 0.5f,
                        firstBaseline + row * rowHeight, bubble.Width - padX * 1.2f, font, textPaint);
                }
            }
            else
            {
                int focalWord = RendererHelpers.FindFocalWordIndex(line, ctx.Position);
                for (int row = 0; row < bubble.WordRows.Count; row++)
                {
                    var indices = bubble.WordRows[row];
                    float lineWidth = MeasureWords(line, indices, font);
                    float x = bx + (bubble.Width - lineWidth) * 0.5f;
                    foreach (int wordIndex in indices)
                    {
                        var word = line.Words[wordIndex];
                        float wordWidth = RendererHelpers.MeasureText(font, word.Text);
                        float progress = RendererHelpers.RendererWordProgress(line, wordIndex, ctx.Position);
                        textPaint.Color = wordIndex == focalWord
                            ? ctx.HighlightColor.WithAlpha(255)
                            : progress >= 1f ? ctx.LyricColor : ctx.SecondaryColor.WithAlpha(190);
                        RendererHelpers.DrawFittedText(canvas, word.Text, x,
                            firstBaseline + row * rowHeight, bubble.Width - padX * 1.2f, font, textPaint);
                        x += wordWidth + RendererHelpers.MeasureText(font, " ");
                    }
                }
            }

            y += bubble.Height + spacing;
        }
        canvas.Restore();
    }

    private static List<List<int>> WrapWordIndices(LyricLine line, SKFont font, float maxWidth)
    {
        var rows = new List<List<int>> { new() };
        float rowWidth = 0f;
        float space = RendererHelpers.MeasureText(font, " ");
        for (int i = 0; i < line.Words.Count; i++)
        {
            float width = RendererHelpers.MeasureText(font, line.Words[i].Text);
            float addition = width + (rows[^1].Count == 0 ? 0f : space);
            if (rows[^1].Count > 0 && rowWidth + addition > maxWidth)
            {
                rows.Add(new List<int>());
                rowWidth = 0f;
                addition = width;
            }
            rows[^1].Add(i);
            rowWidth += addition;
        }
        return rows;
    }

    private static float MeasureWords(LyricLine line, IReadOnlyList<int> indices, SKFont font)
    {
        float width = 0f;
        float space = RendererHelpers.MeasureText(font, " ");
        for (int i = 0; i < indices.Count; i++)
        {
            if (i > 0) width += space;
            width += RendererHelpers.MeasureText(font, line.Words[indices[i]].Text);
        }
        return width;
    }
}
