# Test Report

Date: 2026-11-30

## Latest run — r60

- Release x64 build passed with 0 warnings and 0 errors. The self-contained publish completed at `dist/Verci-win-x64-2026.11.30-r60`; `Verci.exe` (283,648 bytes), `Verci.dll` (418,304 bytes), and the merged `resources.pri` (887,512 bytes) are present. MakePri still prints PRI249 qualifier messages for localized resources; it completes the resource merge successfully. Restore used the local NuGet package cache.
- The offline regression runner passes 165 assertions. This includes Enhanced LRC and plain-LRC timing, English/Tamil shaping and raster output across all seven selectable fonts, distinct output for all 13 visible styles, Web's spider-and-web motif, Visual's icon/highlight progression, Fisheye Visual's icon mapping and focus, Map's place card and lyric bubbles, Constellation history graph, Native Design track-switch reset, tray policy, and coalesced SMTC refresh behavior.
- Native Design was decompiled from the preserved r56 `Verci.dll`, using its matching PDB for local names; its original compiled rendering behavior is restored in the source. Word visibility now leads by 100 ms while line-entry and word-pop animation calculations keep the original clock. The 30 fps check frames are under `.reference-audit/native-timing/r60-sequences/native-design`.

## Previous runs and renderer history — r57–r58

- r44 lays out Constellation as a compact star map with measured word labels, bounds checks, and pairwise collision checks. Plain LRC highlighting remains line-timed; only Enhanced LRC provides word-level timestamps.
- r46 adds the central spider visible in the supplied Web reference, five rings and at least seven strands, smaller word labels, and a timing emphasis that lets completed strands recede behind the current word.
- r47 gives kinetic styles a spatial center for plain LRC without pretending a word is timed; Enhanced LRC still moves focus at supplied word starts.
- The r47 portable executable opened from Explorer and remained visible through the launch check. Its startup log records `MainWindow activated`; Windows denied SMTC access in this restricted session, but initialization completed and the window stayed open. The reported few-seconds-after-launch disappearance was not reproduced.
- r48 enlarges Ship's lead word and increases vertical word spacing to better match the supplied frame.
- r49 separates the carousel's browsed style from the saved active style. The selected gallery card remains selected while browsing other hero previews; **Use style** applies the browsed style.
- r50 spreads Ship's timed words across more of the preview width. r51 repositions the base Native Design message thread into the reference's left-overlapping lane; r52 shifts the stack vertically to align more closely with reference frame 108.
- r53 aligns fresh-install defaults with the recording's opening state: Ship is the first browsed preview, Fisheye Visual is selected in the gallery, and SF Pro is the typeface. Existing JSON settings take precedence and are not rewritten.
- r54 aligns the first two built-in timed preview lines with the reference: “Streetlights hum when you walk in” and “Every clock in the city slows down.” The existing word-level start times remain explicit.
- r55 queues one follow-up media-session refresh when SMTC change events arrive during an in-flight refresh, avoiding dropped updates while track metadata or artwork is awaited.
- r57 replaces Web's radar-like drawing with the asymmetric hanging spider web in the clip; replaces the route-only Map with a Maps-style place card and timed blue lyric bubbles; makes Native Design's current message blue with previous messages gray; corrects clip 5 to Fisheye Visual with person, eye, and sparkle icons; and carries recent words across Constellation line transitions. Visual now draws its suitcase as a vector icon to avoid platform emoji substitution.
- All six clips were sampled at 4 fps, with selected transition windows inspected at 10 fps and selected source frames opened at full resolution. Static reference-lyric snapshots and 30 fps animated renderer sequences are available under `.reference-audit/deep-review/`; the offline runner regenerates them with `--render-audit <directory>` and `--render-sequences <directory>`.
- The r53 portable executable was opened from Explorer in the desktop session and its Verci window remained present through repeated accessibility/window checks. Its log records successful main-window activation and initialization. A later launch was routed to the existing window; the temporary second-instance process exited as designed. Earlier Close events in the user's log hid the window to the system tray. The few-seconds-after-launch disappearance was not reproduced on this path; check the tray if the window is closed with X.
- The final generated frames and 30 fps renderer sequences were reviewed qualitatively against the six references. The scenes now reproduce their defining structures and use lyric position/elapsed time for motion, but an identical-size/DPI pixel-diff has not been completed. Controlled live Spotify/Apple Music pause, seek, resume, and track-switch verification remains outstanding.

## Automated checks

- Release x64 build: r39 passed with 0 warnings and 0 errors. Self-contained x64 publish passed to `dist/Verci-win-x64-2026.11.29-r39`; the merged `resources.pri` and executable were generated successfully using cached packages with `--no-restore`.
- Offline parser, renderer, tray-policy, and shaping runner: passed 60 assertions covering lyric parsing, all 15 renderer implementations, seven font mappings, English/Tamil glyph shaping, 120 Codestyle preview frames, font shaping after forced garbage collection, preview lead-in fallback, block-cursor and previous-line output, and tray close/quit policy.
- Desktop launch: r31 opened from its portable folder with Codestyle selected. Its full-size preview showed the active typed line and a dim previous-line band; the Native Design Map selection was restored after inspection. The separate r29 check confirmed that closing to tray and relaunching the same executable restores the existing window.
- Player diagnostics: r33 detected the live Spotify session, current track, and synchronized lyrics. The panel reported “timed line by line,” and the Native Design Map preview advanced with playback while the panel was dismissed. The r33 header now uses distinct Spotify and Apple Music marks instead of two identical music-note glyphs.
- Track-state handling: clearing playback cancels an in-flight lyric fetch, and a newly detected track starts with empty lyric/source state so the prior track cannot be shown as a successful lookup. Unexpected lookup exceptions are logged and presented as a failed lookup instead of escaping the background task.
- Root cause fixed: HarfBuzz retained a pointer into temporarily pinned managed font bytes. Font data is now pinned while HarfBuzz duplicates it into native-owned storage, preventing GC from invalidating the shaping font.
- SMTC service lifecycle review: manager and active-session event handlers now detach on disposal, in-flight refreshes stop after disposal, and process probe handles are disposed. This is a source-level hardening change; live SMTC behavior remains unverified.
- Startup hardening: the main window is created and activated before waiting for Windows SMTC discovery. A launch probe of the prior build remained alive without a visible Verci window while initialization was pending. The r35 desktop launch displayed the Verci window immediately and remained open during several minutes of settings and gallery inspection.
- r39 desktop launch: opened the packaged executable from its output folder. The window appeared and remained open through the UI checks; the lyric preview continued animating. This directly rechecked the reported few-seconds-after-launch disappearance.
- Settings UI: tested the Didot preview and restored SF Pro; reset size from 150% to 100%, then set the reference value to 109%; set a custom lyric colour and reset the colours; and switched album-cover matching off to match the supplied settings screenshot.
- Player status: checked Spotify and Apple Music diagnostic states with no active Windows media session. Fixed the player-pill interaction so switching from Spotify to Apple Music updates the open checklist instead of closing it; verified the Apple Music header and status explanation in r39.

Run the parser checks with:

```powershell
dotnet run --project tests\FVerci.RegressionTests\FVerci.RegressionTests.csproj -c Release --no-restore
```

The r57 regression run used cached packages with `--no-restore` and passed all 165 assertions. The r57 Release x64 build had 0 warnings and 0 errors, and its self-contained publish completed. Renderer checks covered Tamil raster output across the seven fonts, all 13 visible styles, and the reference-driven Visual, Web, Map, Fisheye Visual, Native Design, and Constellation changes from that release.

## Manual checks and gaps

- The supplied video was sampled at one-second intervals across its 2:12 duration. It shows lyric examples for the Kinetic Type, Motion Scenes, and Native Design families, then settings and player-status panels. The supplied screenshots were checked for style taxonomy, player checklist, and Aesthetics/Font/Size panel content.
- The r33 home screen and Spotify status panel were inspected at desktop size. The running track was detected and its line-timed lyrics rendered in the preview; Native Design Map was the saved style. A separate r31 check confirms the Codestyle stacked-line/cursor preview. The r35 and r39 desktop checks confirmed the visible window appears promptly and remains open. The r39 stage, controls, settings popovers, and player checklist were visually inspected against the supplied references. r44's Constellation labels no longer overlap, though they remain faint. r46's Web preview now includes a visible central spider and word-timed strands; this remains an approximation pending same-size pixel comparison. r49/r52 carousel browsing leaves the active gallery selection unchanged until **Use style** is clicked. The r52 hero preview and settings popover were visually checked against frames 011 and 108. No pixel-diff comparison at an identical window size and DPI has been completed.
- Earlier checks exposed the Screen, Aesthetics, and color picker panels. The status panel reported a Spotify track and timed lyrics during the available desktop session. Independent word-by-word timing comparison, Apple Music playback, multi-monitor placement, overlay click-through, and sleep prevention remain unverified.

See [LIMITATIONS.md](LIMITATIONS.md) for known fidelity and feature gaps.
