using SkiaSharp;
using Verci.Models;

namespace Verci.Renderers;

/// <summary>
/// Chooses one real lyric renderer for each line. The choice stays fixed while
/// the line animates, and adjacent lyric lines use different styles.
/// </summary>
public sealed class RandomStyleRenderer(Func<VisualStyle, ILyricRenderer> rendererForStyle) : ILyricRenderer
{
    private static readonly VisualStyle[] CandidateStyles =
    [
        VisualStyle.Ship,
        VisualStyle.Fisheye,
        VisualStyle.Codestyle,
        VisualStyle.Branches,
        VisualStyle.Constellation,
        VisualStyle.NativeDesign,
        VisualStyle.NativeDesignMap
    ];

    private readonly object _gate = new();
    private IReadOnlyList<LyricLine>? _scheduledLines;
    private VisualStyle[] _lineStyles = [];

    public void Render(SKCanvas canvas, RenderContext ctx)
    {
        int activeIndex = RendererHelpers.FindActiveLineIndex(ctx.Lines, ctx.Position);
        if (activeIndex < 0 || ctx.Lines[activeIndex].IsInstrumental)
            return;

        VisualStyle style;
        lock (_gate)
        {
            EnsureSchedule(ctx.Lines);
            style = _lineStyles[activeIndex];
        }

        rendererForStyle(style).Render(canvas, ctx);
    }

    private void EnsureSchedule(IReadOnlyList<LyricLine> lines)
    {
        if (ReferenceEquals(lines, _scheduledLines))
            return;

        var schedule = new VisualStyle[lines.Count];
        VisualStyle? previousStyle = null;
        for (int i = 0; i < lines.Count; i++)
        {
            if (lines[i].IsInstrumental)
            {
                schedule[i] = previousStyle ?? CandidateStyles[Random.Shared.Next(CandidateStyles.Length)];
                continue;
            }

            var availableStyles = previousStyle is VisualStyle previous
                ? CandidateStyles.Where(style => style != previous).ToArray()
                : CandidateStyles;
            var selected = availableStyles[Random.Shared.Next(availableStyles.Length)];
            schedule[i] = selected;
            previousStyle = selected;
        }

        _scheduledLines = lines;
        _lineStyles = schedule;
    }
}
