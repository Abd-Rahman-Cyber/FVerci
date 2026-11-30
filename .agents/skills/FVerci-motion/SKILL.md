---
name: fverci-motion
description: Guidelines for maintaining and enhancing lyric animations in FVerci Recreation using the existing WinUI 3 + SkiaSharp + HarfBuzz architecture without introducing external frameworks or breaking lyric sync.
---

# FVerci Motion Skill

Use this skill when modifying or polishing lyric animations in FVerci Recreation.

## Constraints
1. Keep all rendering inside ILyricRenderer.Render(SKCanvas, RenderContext) using SkiaSharp and RendererHelpers.
2. Do not add external animation packages, WPF APIs, or parallel render loops.
3. Reuse ctx.Position for song-synced progress (WordProgress, LineEntranceProgress) and ctx.ElapsedSeconds for continuous idle motion (Pulse).
4. Always support both Enhanced LRC (word-timed) and Plain LRC (line-timed) gracefully.
5. Verify changes with dotnet publish and the offline regression project at tests\FVerci.RegressionTests\FVerci.RegressionTests.csproj.