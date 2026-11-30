# Motion System

Lyrics render through the existing WinUI 3 canvas using SkiaSharp and HarfBuzz. Each renderer receives a RenderContext derived from the current track and lyric position.

## Timing
- Enhanced LRC uses word timestamps for word-level visibility and highlighting.
- Plain LRC uses line timestamps and presents the line as a single timed unit.
- Transitions derive from the playback position so they remain synchronized when the playback position changes.
- Renderers use the shared position and elapsed-time values rather than starting independent animation loops.

## Styles
- Ship and Fisheye use kinetic word layouts.
- Visual and Fisheye Visual add lyric-associated icons.
- Codestyle presents the lyrics as typed code.
- Branches and Constellation reveal song-timed paths and nodes.
- Native Design and Native Design Map present the lyrics as phone-style messages.
- Random chooses an eligible style for each lyric line.

Source rendering helpers are in src/FVerci/Renderers/ILyricRenderer.cs. The offline regression project is tests/FVerci.RegressionTests.