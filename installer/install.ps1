$ErrorActionPreference = "Stop"

$sourceDir = Join-Path $PSScriptRoot "..\dist\FVerci-win-x64"
if (-not (Test-Path (Join-Path $sourceDir "FVerci.exe"))) {
    Write-Error "Build output not found at $sourceDir. Run 'dotnet publish' first."
}

$installDir = Join-Path $env:LOCALAPPDATA "Programs\FVerci"
New-Item -ItemType Directory -Force -Path $installDir | Out-Null
Copy-Item -Path (Join-Path $sourceDir "*") -Destination $installDir -Recurse -Force

$startMenu = Join-Path $env:APPDATA "Microsoft\Windows\Start Menu\Programs\FVerci.lnk"
$wsh = New-Object -ComObject WScript.Shell
$shortcut = $wsh.CreateShortcut($startMenu)
$shortcut.TargetPath = Join-Path $installDir "FVerci.exe"
$shortcut.WorkingDirectory = $installDir
$shortcut.Description = "FVerci Lyrics (Independent Free Recreation)"
$shortcut.Save()

Write-Host "Installed FVerci to $installDir and created Start Menu shortcut."