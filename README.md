# FVerci Recreation

An independent, license-free Windows recreation of Verci, built with C#/.NET 10, WinUI 3, SkiaSharp, HarfBuzz, Windows media-session integration, LRCLIB, and NetEase lyrics.

The original Verci executable was not modified. This project does not use activation keys or Polar licensing.

## Build

    dotnet build src\FVerci\FVerci.csproj -c Release -p:Platform=x64

## Publish

    dotnet publish src\FVerci\FVerci.csproj -c Release -r win-x64 -p:Platform=x64 --self-contained true -o dist\FVerci-win-x64

Run dist\FVerci-win-x64\FVerci.exe directly. It is self-contained and does not require installation or activation. The main window activates before Windows media-session discovery completes. By default, closing the window hides it in the system tray; the tray menu can restore or quit the app.

## Regression checks

    dotnet run --project tests\FVerci.RegressionTests\FVerci.RegressionTests.csproj -c Release --no-restore

## Install

Run installer\install.ps1 to install FVerci.exe into %LocalAppData%\Programs\FVerci and create a Start Menu shortcut.