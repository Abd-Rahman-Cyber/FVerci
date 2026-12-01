<div align="center">
  <img src="src/FVerci/Assets/FVerciLogo.png" alt="FVerci logo: Cloister Black F monogram" width="180" />
  <h1>FVerci</h1>
  <p>My personal project for animated, music-synced lyrics on Windows.</p>
</div>

## A little about the project

Hi, I'm [Abd-Rahman-Cyber](https://github.com/Abd-Rahman-Cyber), and I made FVerci as an independent recreation of Verci's lyric experience. I wanted lyrics to feel connected to the music: words arrive in time, lines move, and each style has its own look.

The logo is named **Cloister Black F**. It is the gold F mark shown above and used by the app.

## What it can do

- Follow playback from Spotify and Apple Music through Windows media sessions.
- Show line-timed LRC and word-timed Enhanced LRC lyrics.
- Render lyrics in Ship, Fisheye, Visual, Fisheye Visual, Codestyle, Codestyle Visual, Branches, Constellation, Native Design, Native Design Map, and Random styles.
- Match lyric colours to album art or use custom colours.
- Change typeface and lyric size, with a live preview.
- Show player, track, and lyric timing status.
- Press Ctrl+Shift+F to show or hide the lyrics overlay.

## Made with

C#, .NET 10, WinUI 3, SkiaSharp, and HarfBuzz, with LRCLIB and NetEase lyric services.

This is an independent, license-free recreation. The original Verci executable has not been modified.

## Build it

    dotnet build src\FVerci\FVerci.csproj -c Release -p:Platform=x64

## Publish a portable build

    dotnet publish src\FVerci\FVerci.csproj -c Release -r win-x64 -p:Platform=x64 --self-contained true -o dist\FVerci-win-x64

Launch dist\FVerci-win-x64\FVerci.exe. It is self-contained. Closing the main window hides the app in the system tray by default.

## Run the regression checks

    dotnet run --project tests\FVerci.RegressionTests\FVerci.RegressionTests.csproj -c Release --no-restore

## Install

Run installer\install.ps1 to install FVerci and add a Start Menu shortcut.

Thanks for checking out my project. If you try it, I’d love to hear what you think.
