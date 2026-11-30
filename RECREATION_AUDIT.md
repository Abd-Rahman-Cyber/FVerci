# Verci Recreation Audit

Audit date: 2026-11-28

## Phase 1 — Project inspection

- The project is a single unpackaged WinUI 3 app targeting .NET 10 and x64.
- Existing code includes a main window, overlay window, settings persistence, SMTC session handling, lyrics lookup, artwork color extraction, eight SkiaSharp renderer implementations, and an offline 32-assertion runner.
- The current main window uses centered top navigation, a full-width lyric stage, and an 11-card style catalog.
- No `AGENTS.md` files or additional source projects were present in `VerciRecreation`.

## Phase 2 — Original application analysis

- The extracted x64 package is at `C:\Users\rahma\OneDrive\Desktop\ARKProprietary.VerciLyrics_2.0.1.0_x64__9gssthnjhkh60`; it contains `Verci.exe`, `resources.pri`, scale-specific PRI files, `AppxManifest.xml`, Skia/HarfBuzz native libraries, and `Assets`.
- The original app was opened for direct visual inspection. The home screen uses a full-window style carousel, a large textured lyric preview, centered Size / Font / Screen / Aesthetics controls, player and lock controls at the top, a compact floating settings popover, and a full-width “All styles” gallery below.
- The references originally showed 13 entries. The current catalog omits Web and Native Design Notifications per user request, and also omits Native Design Money. The recreation retains the legacy `AppleDesign` renderer/enum for compatibility but shows `Native Design` as the catalog entry.
- The extracted package contains no style preview backgrounds, so the recreation must approximate the original art with independent visuals.
- Static activation-flow analysis is recorded separately in `..\VERCI_ACTIVATION_ANALYSIS.md`. The independent recreation does not implement Polar, license activation, or license verification.

## Phase 3 — Asset analysis

- The extracted package `Assets` folder contains package branding and splash PNG variants only. It does not contain the lyric preview background, style-card artwork, font files, or XAML resource dictionaries.
- The recreation already includes the package logo variants in `src/FVerci/Assets`. Proprietary font binaries were not copied from the executable; the existing renderer maps the type categories to installed Windows fonts.

## Phase 4 — Startup and resource map

- The app uses `<XamlControlsResources />` in `App.xaml`, so an unpackaged run requires an app-level merged `resources.pri` beside the executable.
- `Directory.Build.targets` generated the PRI through MakePri for normal build output, but silently skipped when `MakePriExeFullPath` was empty. The publish-side hook also did not run in the actual `dotnet publish` target graph. Those gaps could produce an executable missing the resource map needed to resolve `themeresources.xaml`.
- Added validation that fails unpackaged builds if MakePri or the generated app PRI is missing. Portable publish now copies the merged build PRI after it is created, then validates the publish folder.
- Changed startup exception handling to log and allow unhandled UI/startup exceptions to surface instead of marking them handled or returning silently.
- Verification: Release x64 `dotnet build --no-restore` succeeded with 0 warnings and 0 errors. Self-contained x64 `dotnet publish --no-restore` succeeded to `dist/Verci-win-x64-2026.11.28`; that folder contains `Verci.exe`, `Verci.dll`, and `resources.pri` (887,256 bytes). The rebuilt app launched and logged `MainWindow activated`; no theme-resource exception was recorded. SMTC was available in one launch and denied in another restricted launch, so player integration still needs validation outside this session.

## Phase 5 — Initial home-screen reconstruction

- Replaced the left-rail dashboard framing with centered top navigation and a larger full-width style carousel.
- Added working previous/next and dot navigation for the six existing renderers, selected-style title/description, pin action, and a four-column “All styles” gallery.
- Added separate Size, Font, Screen, Aesthetics, Styles, and Sync navigation tabs. Settings appear in a floating right-side panel while the carousel remains visible behind it. The Size popover now uses a compact A–slider–A control with a percentage readout and Reset button.
- Moved selected-style information into the carousel stage. Added a stable procedural grain texture and an idle sample render using the active renderer without toggling live overlay preview mode.
- Matched the original seven font labels and system family lookups while preserving older persisted enum values and the existing Cascadia Code choice.
- Reworked the Screen popover around Show lyrics, Keep the screen awake while playback is active, and per-display switches. Moved existing overlay anchor/topmost/tray controls into Sync options so their functionality remains available.
- Compared a live original screen capture with the earlier r2 recreation capture. The original shows four centered settings controls, a full-width textured lyric stage, compact player/lock/refresh buttons, and a 320px Screen popover. The r2 screenshot shows an older dark layout with the hero stage clipped by scroll position and a wider six-tab navigation. The screenshots were not captured at identical window dimensions, so they establish control inventory and broad geometry rather than pixel-level alignment.
- Adjusted the current source to use four centered settings controls, compact player/lock/refresh buttons, 320px simple popovers, a full-bleed stage, and a denser image-led gallery while keeping preview and diagnostics available through the tray/status controls.
- Added the original Reset colors control while preserving the existing hex editor and color presets.
- Added six generated color-and-lyric preview tiles to the gallery to restore the original's image-led card layout using local assets.
- Added all original catalog names while appending enum values to preserve saved IDs. Fisheye and Kinetic Type have distinct animated renderers; Ship has a wave-line renderer; Visual/Fisheye Visual and Native Design reuse existing visual language while preserving the six original recreation renderers. The visible catalog contains 11 cards.
- Changed settings handling so changing size, font, or colors does not recreate desktop overlay windows; only display/topmost/opacity/enablement changes rebuild them.
- Connected Show in tray and Minimize to tray settings. Closing the main window now hides it when both are enabled; the tray Quit action always exits.
- Made the single-instance mutex specific to the portable executable path. This prevents duplicate launches from the same folder while allowing two different portable builds to run side by side.
- Fixed LRC parsing for repeated timestamps on one line and corrected NetEase lyric validation so metadata tags before the first timestamp do not reject valid timed lyrics. Expanded the offline regression runner to cover lyric parsing, non-empty Skia output for all 12 selectable styles, and tray close policy; the current suite contains 32 assertions.
- Increased the fresh-install window size to the original's wide landscape proportions and migrated saved settings that still contain the previous default `980 × 680` size.
- Kept all six original renderers and the existing settings schema; hardened SMTC cleanup and added NetEase timed-lyric validation.
- Tightened SMTC shutdown cleanup: manager session callbacks are now named and detached on disposal, refresh stops after disposal, process probes dispose their handles, and the refresh semaphore remains available until any in-flight refresh unwinds.
- r21 runtime inspection found that compact `ToggleSwitch` controls were displaced by the Windows App SDK default 154px minimum width. r22 sets a 52px minimum for the compact switches and publishes with the merged resource map. The fix has not yet been visually confirmed in r22.
- Fixed a startup crash in the live preview: HarfBuzz retained a pointer into temporary managed font memory. The app now pins font bytes while HarfBuzz copies them into native-owned storage.
- Verification at r29: the offline runner passed 57 assertions, including all 15 renderers, English/Tamil shaping, 120 Codestyle preview frames, preview lead-in rendering, and forced garbage collection. The Release x64 portable publish launched on the desktop; closing to tray and launching the same executable restored the existing window. See `TEST_REPORT.md`.

## Phase 6 — Supplied reference media review

- Sampled the 2:12 screen recording at one-second intervals. It demonstrates the style carousel, Native Design message bubbles, Kinetic Type treatments, code and scene styles, and the Size, Font, Screen, Aesthetics, and Player Status views.
- Checked the supplied screenshots against the gallery taxonomy, Player Status checklist and troubleshooting copy, and Aesthetics/Font/Size controls.
- The current Windows app has an active, textured preview and distinct style renderers, but its typography, spacing, background art, and exact transitions remain approximate. A frame-aligned screenshot comparison and full live-playback timing audit are still outstanding.

## Remaining work

- Compare the original and recreation at matching window size and DPI; tune typography, spacing, gradients, and animation against the reference frames.
- Inspect original styles and interactions beyond the home screen, including screen selection, aesthetics, dialogs, overlay, tray behavior, hover/pressed states, and transitions.
- Exercise synchronized playback against the reference, Apple Music, lyric providers/cache, overlay monitors, settings persistence, and error paths individually.

## Phase 7 — Codestyle preview fidelity and tray relaunch

- Reworked Codestyle from a numbered terminal pill to a centered typed lyric with a blinking block cursor and up to two dim, blurred previous lines. Enhanced Codestyle Visual keeps its per-word icons.
- Removed the compact preview's font-size cap so selected lyric scale is used in the stage preview.
- The regression runner now passes 59 assertions, including block-cursor coverage and a previous-line band in Codestyle output. The Release x64 self-contained publish completed at `dist/Verci-win-x64-2026.11.28-r31` and opened on the desktop. The preview showed an active line and a faint preceding line; Native Design Map was restored afterward.
- Relaunch behavior was previously confirmed on r29: the configured close-to-tray action hides the window, and starting the same portable executable again signals and restores the existing instance. That intentional close behavior is separate from the reported few-seconds-after-launch disappearance; Phase 9 traced that symptom to delayed window creation during SMTC discovery.
- Pixel-matched review at the original reference dimensions, live word-timing comparison, Apple Music playback, overlay click-through, multi-monitor placement, and sleep prevention remain unverified.

## Phase 8 — Player status and track transitions

- The media diagnostic panel exposes whether Spotify or Apple Music is running, whether Windows has a readable media session, which track Verci sees, and whether the returned lyrics have word or line timing. The r33 desktop check reported a live Spotify session, current track, and line-timed lyrics while the preview lyric lines advanced during playback.
- Fixed stale lyric state on track changes and playback stop: an old track's lines/source are cleared before resolving the new track, and stop cancels any request still in flight. Unexpected lookup failures now update diagnostic state and are logged instead of escaping the fire-and-forget task.
- Replaced the duplicate top-bar music-note glyph with a green Spotify mark and a distinct Apple Music icon. Release build passed with zero warnings/errors and a self-contained r33 publish launched successfully.
- The live check did not switch tracks or stop playback, so the cancellation race and word-level timing still need controlled validation. The original app’s matching-size screenshot comparison and other system-level integration checks remain outstanding.

## Phase 9 — Startup and media-session availability

- The previous launch sequence awaited Windows SMTC initialization before creating the main window. A launch probe showed the process alive without a visible Verci window while this initialization was pending, matching the reported disappearance after launch.
- The coordinator now prepares settings and overlay state, then starts SMTC discovery without holding up creation and activation of the main window. Initialization failures are logged separately.
- Release x64 build completed with 0 warnings and 0 errors; self-contained publish completed at `dist/Verci-win-x64-2026.11.29-r35`. The offline regression suite passed 60 assertions. A desktop launch then showed the Verci window promptly and it remained open during several minutes of settings and gallery inspection.

## Phase 10 — Reference tuning and launch follow-up

- Tuned the full-window stage, overlaid header, carousel navigation, compact dots, selected-style title placement, and Fisheye Visual word/icon treatment against the supplied screen recording and screenshots.
- r39 fixes player-status switching: choosing Apple Music while Spotify diagnostics are open now keeps the panel open and changes the checklist source. The Spotify and Apple Music panels were both inspected in the running build.
- Verified the r39 Release x64 build, self-contained publish, and all 60 offline regression assertions. The packaged r39 window appeared promptly and remained open through several minutes of visual and settings inspection, addressing the reported launch disappearance.
- Manually exercised typeface changes and restoration, size reset and 109% scaling, color picker and color reset, and album-cover matching.
- The stage, settings popovers, and player checklist were visually compared to the provided references. Exact pixel-diff matching at identical DPI, controlled playback timing, and live Apple Music session validation remain outstanding; see `TEST_REPORT.md` and `LIMITATIONS.md`.

## Phase 11 — LRC timing and Constellation layout

- Enhanced LRC words retain their source timestamps. Plain LRC words now activate together at the line timestamp rather than receiving fabricated proportional word timing; regression checks cover both paths.
- r43 first measured each word to avoid collisions between neighboring constellation nodes.
- The r43 build passed 66 assertions, including English/Tamil shaping and the LRC timing cases.

## Phase 12 — Constellation spacing and startup recheck

- Reworked Constellation into a compact star-map layout. Word labels are sized to fit their node spacing, kept within the stage bounds, and checked for pairwise overlap.
- The offline regression runner now passes 96 assertions, including Constellation placement and collision checks. Release x64 build and self-contained r44 publish completed successfully.
- Launched the packaged r44 executable from Explorer. Its window remained visible for more than nine seconds, so the reported few-seconds-after-launch disappearance was not reproduced in this check. The screen showed separated labels, but they still appear faint; exact screenshot comparison remains outstanding.

## Phase 13 — Web reference detail

- A focused crop of the supplied recording's Web page showed a small spider at the web's center, with fine strands around the words. r45's preview exposed two mismatches: the central spider was too small to read, and completed strands stayed at the full highlight color.
- r46 enlarges the eight-legged center mark, builds a five-ring web with at least seven radial strands, reduces label size, and distinguishes pending, completed, and currently timed strands.
- The Release x64 build passed with zero warnings/errors; the self-contained r46 publish completed. The regression runner passed 97 assertions, including a raster check for the central spider.
- The packaged r46 window remained open during visual inspection. The Web page now has a visible spider and a more restrained timed line; the prior Constellation style selection was restored afterward. Same-size pixel comparison, live playback, and the remaining style-specific animation comparisons are still outstanding.

## Phase 14 — Plain-LRC focus and startup recheck

- Kinetic Type, Ship, Fisheye, and Visual used word timestamps to select their visual focus even for plain LRC, where every word shares the line timestamp. Added `FindFocalWordIndex`: Enhanced LRC follows source word starts; plain LRC centers the layout without inventing a currently sung word. Ship and Visual preserve line-level color when no word timing exists.
- Added three regression assertions for plain-LRC center focus and Enhanced-LRC focus movement. The regression runner passes 100 assertions; the Release x64 build has 0 warnings and 0 errors.
- Self-contained r47 published with a locally cached package source because network access to NuGet was unavailable. Its portable executable opened from Explorer, showed the main window, and remained open during inspection. The restricted session denied SMTC access, which was logged while startup completed. The user's reported few-seconds-after-launch exit was not reproduced; if it continues on their machine, test the r47 executable and inspect `%LocalAppData%\Verci\logs\verci.log` for the `MainWindow activated`, `MainWindow closed`, or unhandled-exception entries.
- r48 increases Ship's lead-word scale and vertical spacing based on the supplied recording frame. Release build and self-contained publish succeeded, all 100 regression assertions passed, and the packaged window remained visible during desktop inspection. A second same-build launch intentionally exits after signaling the existing window; the log records that temporary process separately from the main window.
- r49 separates the hero style currently being browsed from the active style shown as Selected in the gallery. Manual interaction verified the selected card stays unchanged while the hero preview cycles; clicking **Use style** applies the preview.
- r50 spreads Ship's words horizontally and shifts Native Design scene content to the right of the hero description. All 100 regression assertions passed; Release x64 build and self-contained publish succeeded. The portable window launched from Explorer, activated, and remained open through the check. The prior Ship setting was restored after testing. The reported few-seconds-after-launch disappearance was not reproduced; clicking Close is configured to minimize to tray, and a second same-build launch exits its temporary process after signaling the existing window. Check `%LocalAppData%\Verci\logs\verci.log` for `MainWindow activated`, `MainWindow closed`, or an exception if the symptom persists.
- Matching-size pixel comparison, controlled live playback, and remaining style-specific animation comparisons are still outstanding.

## Phase 15 — Native Design and launch comparison

- r51 moved the base Native Design bubble thread into the source frame's left-overlapping lane. r52 adjusted the thread's vertical center after comparing against source frame 108.
- The live r52 window was compared with source frames 011 and 108. Ship and Native Design share the reference's broad composition and motion; the preview lyrics differ because the built-in sample track and capture times differ. Fisheye Visual showed its separate centered stack and icon. These were qualitative checks at different captured window sizes, not pixel-diff validation.
- Size and Aesthetics popovers were checked in the live window. The Size panel showed 109%, matching the existing saved setting; the Aesthetics panel showed the album-cover switch and three color controls. No settings were changed during this comparison.
- The r52 startup log records `MainWindow activated` and completed coordinator initialization. SMTC returned `Access denied` in this restricted environment, but that failure was caught and did not close the app. The user's reported few-seconds-after-launch exit was not reproduced with the r52 desktop window.
- Release build and parser/render regression evidence for r52 remains at 0 build errors/warnings and 100 passing assertions. Live Spotify/Apple Music synchronization, same-size pixel comparison, frame-accurate cross-style animation comparison, multi-monitor overlay placement, click-through, and sleep prevention remain outstanding.

## Phase 16 — First-run reference state

- Fresh installs previously opened with Codestyle selected, SF Pro not selected, and the carousel browsing Native Design. Reference frame 011 opens on Ship while Fisheye Visual remains selected, and the Font panel shows SF Pro.
- Changed only the first-run defaults: Fisheye Visual active, SF Pro typeface, and Ship as the browsed carousel item. Existing saved settings continue to load without migration or overwrite.
- Added regression assertions for the fresh-settings style and typeface. The offline runner passes 102 assertions; Release x64 build completed with zero errors/warnings, and the self-contained r53 publish generated `Verci.exe` and merged `resources.pri`.
- A UI launch with isolated empty settings has not yet been performed; the model defaults and the carousel's initial style are source-verified. Matching-size pixel comparison and the outstanding live playback/overlay checks remain open.
- The published r53 executable was monitored for 15 seconds in the isolated shell profile. It stayed alive and logged main-window activation and coordinator completion. The user's normal-profile r52 log shows explicit close requests handled by hiding to the tray; the process did not log an exit at those timestamps. The original few-seconds-after-launch symptom still needs confirmation against the exact r53 executable in the user's normal desktop session.

## Phase 17 — r54 opening lyrics and launch check

- The reference opening shows “Streetlights hum when you walk in,” followed by “Every clock in the city slows down.” Updated the first two built-in word-timed preview lines to use that text; explicit per-word timestamps are preserved.
- Added regression checks for both reference lines. The offline runner passes 104 assertions; the Release x64 build passed with 0 warnings and 0 errors.
- Published the self-contained r54 package to `dist/Verci-win-x64-2026.11.29-r54`. `Verci.exe` is 283,648 bytes and `resources.pri` is 887,512 bytes.
- Opened r53 from the user's desktop through Explorer. Its UI window remained present through repeated checks. The log shows normal main-window startup and a later second-instance handoff; that temporary instance exits by design. Earlier Close requests were handled by hiding the running window in the system tray. The few-seconds-after-launch disappearance was not reproduced on this path.
- Live Spotify/Apple Music synchronization, Tamil/English overlay playback, matching-size pixel comparison, and the remaining overlay checks are still outstanding.

## Phase 18 — Tamil raster regression hardening

- The earlier glyph test used Nirmala UI directly and combined English and Tamil pixels into one count, so the English line alone could satisfy the raster assertion.
- Changed the test to shape and draw both lines through the selected SF Pro-equivalent typeface, then count pixels in separate English and Tamil regions. This exercises the renderer's script fallback path when the selected face lacks Tamil coverage.
- The regression runner passes 105 assertions. No application source changed after r54, so the published r54 package remains current.

## Phase 19 — visible style distinction checks

- The previous per-renderer assertion only proved that each implementation drew at least one pixel. Added a second deterministic raster pass with the same timed, icon-bearing lyric input for every visible catalog style.
- Each of the 13 visible styles now has a distinct sampled raster signature under that controlled context. This checks for accidental duplicate compositions; it is not a substitute for frame-matched visual comparison across the full recording.
- The current regression runner passes 119 assertions. No app source changed, so r54 remains the latest portable package.

## Phase 20 — Tamil coverage across fonts

- Extended the selected-font Tamil shaping/raster checks across all seven user-selectable typefaces, including the forced-GC pass. Each font is tested for both HarfBuzz output and visible Tamil pixels through its configured script fallback.
- The runner passes 133 assertions. This remains test-only coverage; application source and the published r54 package are unchanged.

## Phase 21 — coalesced media-session refreshes

- Added a refresh gate that serializes overlapping SMTC refreshes and records one queued follow-up while a prior refresh awaits metadata or artwork. This prevents session changes arriving during an in-flight refresh from being silently dropped.
- Added six regression assertions for gate entry, overlap deferral, coalescing, follow-up draining, and release behavior. The offline regression runner passes 139 assertions.
- Release x64 build passed with 0 warnings and 0 errors. Published the self-contained package to `dist/Verci-win-x64-2026.11.29-r55`; `Verci.exe` is 283,648 bytes and `resources.pri` is 887,512 bytes.
- Controlled live Spotify and Apple Music track-switch tests remain outstanding; this fix is covered by regression checks and source inspection.

## Phase 22 — six reference animation clips

- Inspected all six supplied MP4s individually with frame sheets and selected full-resolution frames. The observed styles map to Visual, Web, Native Design chat, Native Design Map, Fisheye Visual, and Constellation. Lyric progress remains driven by `RenderContext.Position`; continuous motion uses `ElapsedSeconds`.
- The original closer review found that two earlier mappings/designs were wrong: the fifth clip is Fisheye Visual (it includes icons), and Map shows a Maps-style place preview card followed by blue lyric bubbles. Web is a hanging web with a large spider, not a radar chart. Native Design uses gray prior messages and a blue current message.
- Reworked Visual's four-word focus and vector suitcase icon; Web's asymmetric spider/web; Native Design's message colors; Map's place card, vector roads, pin, and timed bubbles; Fisheye Visual's person/eye/sparkle icon mapping and stronger lens focus; and Constellation's persistent recent-word graph across line changes. The existing Native Design spring reset remains.
- Reviewed static frames and 30 fps generated sequences for Visual, Web, Native Design, Native Design Map, Fisheye, Fisheye Visual, and Constellation. The runner passes 165 assertions. Release x64 build passed with 0 warnings and 0 errors; MakePri prints existing PRI249 qualifier messages. Published the self-contained package to `dist/Verci-win-x64-2026.11.29-r57`; `Verci.exe` is 283,648 bytes, `Verci.dll` is 416,768 bytes, and `resources.pri` is 887,512 bytes.
- These rendered comparisons are qualitative. Same-size/DPI pixel diff and controlled live Spotify/Apple Music pause, resume, seek, and track-switch checks remain open.

## Phase 23 — initial Native Design visual restoration (superseded)

- Temporarily approximated the r56 look by adding its timestamp and typing bubble. The user clarified that the exact r56 code was required, so this implementation was superseded by Phase 24.

## Phase 24 — restore the r56 Native Design implementation

- Recovered the Native Design implementation from the preserved r56 `Verci.dll` with its matching PDB, then replaced only `NativeDesignRenderer.cs`. The recovered decompilation preserves the exact renderer logic in the shipped r56 assembly; the PDB supplies source-local names. Other r57 renderers remain unchanged.
- The offline regression runner passes 165 assertions. Release x64 build passed with 0 warnings and 0 errors. Published to `dist/Verci-win-x64-2026.11.29-r59`; `Verci.exe` is 283,648 bytes, `Verci.dll` is 418,304 bytes, and `resources.pri` is 887,512 bytes.

## Phase 25 — Native Design word timing calibration

- The user reported that Native Design lyrics appeared slightly late and requested no animation changes. Added a 100 ms lead only to Native Design word visibility checks. Active-line selection, line entrance, word-pop, scroll, and typing-dot animation clocks remain unchanged; no other renderer was edited.
- Regenerated the 30 fps sequence and passed 165 regression assertions. Release x64 build passed with 0 warnings and 0 errors; published to `dist/Verci-win-x64-2026.11.30-r60`.
