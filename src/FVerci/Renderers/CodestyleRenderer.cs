using System.Text;
using SkiaSharp;
using Verci.Models;

namespace Verci.Renderers;

/// <summary>
/// Codestyle & Codestyle Visual: grapheme-safe typewriter lyric code over a quiet
/// stack of blurred previous lines, with a cursor that stays solid while typing
/// and blinks at ~530 ms when idle.
/// </summary>
public sealed class CodestyleRenderer(bool withIcons) : ILyricRenderer
{
    // Tuned against reference Screen_Recording_2026-11-28_193130_1.mp4
    private const double GhostDriftMs = 260.0;
    private const double CursorBlinkPeriodSec = 0.53;

    private readonly SKPaint _activePaint = new() { IsAntialias = true };
    private readonly SKPaint _cursorPaint = new() { IsAntialias = false };
    private readonly SKPaint _ghostPaint = new() { IsAntialias = true };
    private float _cachedBlur1 = -1f;
    private SKMaskFilter? _blurFilter1;
    private float _cachedBlur2 = -1f;
    private SKMaskFilter? _blurFilter2;

    public void Render(SKCanvas canvas, RenderContext ctx)
    {
        int activeIdx = RendererHelpers.FindActiveLineIndex(ctx.Lines, ctx.Position);
        if (activeIdx < 0) return;

        var line = ctx.Lines[activeIdx];
        if (line.IsInstrumental || line.Words.Count == 0) return;

        using var typeface = RendererHelpers.ResolveTypeface(ctx.Typeface, preferMono: true);
        float maxTextWidth = Math.Max(1f, ctx.Width * 0.78f);
        float fontSize = Math.Max(8f, Math.Min(ctx.FontSize,
            Math.Min(ctx.Width * 0.052f, ctx.Height * 0.085f)));
        using (var probe = new SKFont(typeface, fontSize))
        {
            float widest = line.Words.Max(word => RendererHelpers.MeasureText(probe, FormatWord(word.Text)));
            fontSize = Math.Max(7f, fontSize * RendererHelpers.FitScale(widest, maxTextWidth));
        }
        using var font = new SKFont(typeface, fontSize);

        var positionAnchor = RendererHelpers.GetAnchorOrigin(ctx, Math.Min(36f, ctx.Width * 0.04f));
        // Codestyle's preview is centered regardless of the global overlay
        // anchor. Keep that same horizontal center in the full-screen overlay.
        var anchor = new SKPoint(ctx.Width * 0.5f, positionAnchor.Y);
        const bool centered = true;
        float baseline = anchor.Y + (ctx.OverlayPosition is OverlayPosition.MiddleCenter
            or OverlayPosition.MiddleLeft or OverlayPosition.MiddleRight ? fontSize * 1.65f : 0f);

        float entrance = RendererHelpers.EaseOutCubic(RendererHelpers.LineEntranceProgress(line, ctx.Position, GhostDriftMs));
        float ghostDrift = (1f - entrance) * fontSize * 0.42f;

        int previousLine = FindPreviousTextLine(ctx.Lines, activeIdx - 1);
        if (previousLine >= 0)
        {
            float blur1 = RendererHelpers.Lerp(1.6f, 3.8f, entrance);
            DrawGhostLine(canvas, ctx, ctx.Lines[previousLine], font,
                anchor, baseline - fontSize * 1.35f + ghostDrift, centered,
                RendererHelpers.Lerp(0.95f, 0.86f, entrance),
                (byte)Math.Round(RendererHelpers.Lerp(96f, 46f, entrance)),
                GetCachedBlur(ref _cachedBlur1, ref _blurFilter1, blur1), maxTextWidth);

            int olderLine = FindPreviousTextLine(ctx.Lines, previousLine - 1);
            if (olderLine >= 0)
            {
                float blur2 = RendererHelpers.Lerp(3.8f, 5.5f, entrance);
                DrawGhostLine(canvas, ctx, ctx.Lines[olderLine], font,
                    anchor, baseline - fontSize * 2.48f + ghostDrift, centered,
                    RendererHelpers.Lerp(0.84f, 0.76f, entrance),
                    (byte)Math.Round(RendererHelpers.Lerp(40f, 24f, entrance)),
                    GetCachedBlur(ref _cachedBlur2, ref _blurFilter2, blur2), maxTextWidth);
            }
        }

        string typed = BuildTypedLine(line, ctx.Position, out bool isTyping);
        if (typed.Length == 0) return;

        _activePaint.Color = ctx.LyricColor.WithAlpha((byte)Math.Round(RendererHelpers.Lerp(120f, 198f, entrance)));
        var rows = RendererHelpers.WrapWords(typed, font, maxTextWidth);
        if (rows.Count == 0) return;
        float rowHeight = fontSize * 1.22f;
        float firstBaseline = baseline - (rows.Count - 1) * rowHeight * 0.5f;
        float blockTop = firstBaseline - fontSize;
        float blockBottom = firstBaseline + (rows.Count - 1) * rowHeight + fontSize * 0.25f;
        float adjustY = blockTop < 6f ? 6f - blockTop : blockBottom > ctx.Height - 6f ? ctx.Height - 6f - blockBottom : 0f;
        firstBaseline += adjustY;
        float lastX = anchor.X;
        float lastWidth = 0f;
        for (int i = 0; i < rows.Count; i++)
        {
            string row = rows[i];
            float measured = RendererHelpers.MeasureText(font, row);
            float fit = RendererHelpers.FitScale(measured, maxTextWidth);
            float visualWidth = measured * fit;
            float x = GetAlignedX(ctx, anchor.X, visualWidth, centered);
            x = Math.Clamp(x, 2f, Math.Max(2f, ctx.Width - visualWidth - 2f));
            RendererHelpers.DrawFittedText(canvas, row, x, firstBaseline + i * rowHeight,
                maxTextWidth, font, _activePaint);
            if (i == rows.Count - 1) { lastX = x; lastWidth = visualWidth; }
        }

        // Solid while typing; blinks ~530 ms on/off when idle at the end of a word or line.
        bool cursorVisible = isTyping || ((int)(ctx.ElapsedSeconds / CursorBlinkPeriodSec) % 2) == 0;
        if (cursorVisible)
        {
            float cursorWidth = Math.Max(5f, fontSize * 0.52f);
            float cursorHeight = fontSize * 1.05f;
            float cursorX = Math.Clamp(lastX + lastWidth + Math.Max(3f, fontSize * 0.12f),
                0f, Math.Max(0f, ctx.Width - cursorWidth));
            float cursorTop = Math.Clamp(firstBaseline + (rows.Count - 1) * rowHeight - fontSize * 0.86f,
                0f, Math.Max(0f, ctx.Height - cursorHeight));
            _cursorPaint.Color = ctx.HighlightColor;
            canvas.DrawRect(new SKRect(cursorX, cursorTop, cursorX + cursorWidth,
                cursorTop + cursorHeight), _cursorPaint);
        }
    }

    private void DrawGhostLine(SKCanvas canvas, RenderContext ctx, LyricLine line, SKFont baseFont,
        SKPoint anchor, float baseline, bool centered, float sizeScale, byte alpha,
        SKMaskFilter blurFilter, float maxTextWidth)
    {
        if (line.IsInstrumental) return;

        using var font = new SKFont(baseFont.Typeface, baseFont.Size * sizeScale);
        string text = string.Join(" ", line.Words.Select(word => FormatWord(word.Text)));
        _ghostPaint.Color = ctx.SecondaryColor.WithAlpha(alpha);
        _ghostPaint.MaskFilter = blurFilter;
        var rows = RendererHelpers.WrapWords(text, font, maxTextWidth);
        int visibleRows = Math.Min(rows.Count, 2);
        float firstBaseline = baseline - (visibleRows - 1) * font.Size * 1.12f;
        for (int i = 0; i < visibleRows; i++)
        {
            float width = RendererHelpers.MeasureText(font, rows[i]);
            float fit = RendererHelpers.FitScale(width, maxTextWidth);
            float x = GetAlignedX(ctx, anchor.X, width * fit, centered);
            x = Math.Clamp(x, 2f, Math.Max(2f, ctx.Width - width * fit - 2f));
            RendererHelpers.DrawFittedText(canvas, rows[i], x, firstBaseline + i * font.Size * 1.12f,
                maxTextWidth, font, _ghostPaint);
        }
    }

    private string BuildTypedLine(LyricLine line, TimeSpan position, out bool isTyping)
    {
        var result = new StringBuilder();
        isTyping = false;
        int functionWord = PickFunctionWord(line);
        for (int i = 0; i < line.Words.Count; i++)
        {
            var word = line.Words[i];
            float progress = RendererHelpers.AnimatedWordProgress(line, i, position);
            if (progress <= 0f) break;

            if (progress < 1f) isTyping = true;
            int totalGraphemes = Math.Max(1, RendererHelpers.CountGraphemes(word.Text));
            int visibleGraphemes = progress >= 1f
                ? totalGraphemes
                : Math.Max(1, (int)Math.Ceiling(totalGraphemes * progress));

            string visiblePrefix = RendererHelpers.GetGraphemePrefix(word.Text, visibleGraphemes);
            string visibleWord = withIcons
                ? FormatWordPrefix(word.Text, visiblePrefix)
                : visiblePrefix;
            if (i == functionWord && progress >= 1f)
                visibleWord += "()";

            if (result.Length > 0) result.Append(' ');
            result.Append(visibleWord);
        }
        if (result.Length > 0)
            result.Append(';');
        return result.ToString();
    }

    private static int PickFunctionWord(LyricLine line)
    {
        if (line.Words.Count == 0) return -1;

        // Stable per lyric line, so the code decoration looks random without
        // changing position from frame to frame while the line is typed.
        uint hash = 2166136261;
        foreach (char character in line.Text)
            hash = (hash ^ character) * 16777619;
        return (int)(hash % (uint)line.Words.Count);
    }

    private string FormatWord(string word)
    {
        if (!withIcons) return word;
        string icon = RendererHelpers.FindWordIcon(word);
        return icon.Length > 0 ? icon + " " + word : word;
    }

    private static string FormatWordPrefix(string fullWord, string visiblePrefix)
    {
        string icon = RendererHelpers.FindWordIcon(fullWord);
        return icon.Length > 0 ? icon + " " + visiblePrefix : visiblePrefix;
    }

    private static SKMaskFilter GetCachedBlur(ref float cachedRadius, ref SKMaskFilter? filter, float radius)
    {
        float rounded = MathF.Round(radius * 2f) / 2f;
        if (filter is null || MathF.Abs(cachedRadius - rounded) > 0.2f)
        {
            filter?.Dispose();
            cachedRadius = rounded;
            filter = SKMaskFilter.CreateBlur(SKBlurStyle.Normal, Math.Max(0.5f, rounded));
        }
        return filter;
    }

    private static int FindPreviousTextLine(IReadOnlyList<LyricLine> lines, int index)
    {
        for (int i = index; i >= 0; i--)
            if (!lines[i].IsInstrumental) return i;
        return -1;
    }

    private static float GetAlignedX(RenderContext ctx, float anchorX, float width, bool centered)
    {
        if (centered) return anchorX - width * 0.5f;
        return ctx.OverlayPosition is OverlayPosition.TopRight or OverlayPosition.MiddleRight or OverlayPosition.BottomRight
            ? anchorX - width
            : anchorX;
    }
}
