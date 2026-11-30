<#
.SYNOPSIS
  Makes "ScreenCast Presenter.zip" to send to people (WhatsApp, Teams, email): the portable exe
  and a short "How to install" note.
.DESCRIPTION
  Builds artifacts\win-x64\ScreenCastPresenter.exe with tools\publish.ps1 (unless -NoBuild), then
  zips it with "How to install.txt" into the output folder (the desktop by default). Only the x64
  exe goes in, so nobody has to choose; Windows 11 on Arm runs it too. Recipients double-click the
  exe, and its first-run window adds it to the Start menu and desktop (Installer.cs).
  Keep the exe's name: the first-run install only offers itself for ScreenCastPresenter.exe.
.EXAMPLE
  .\tools\share.ps1
  .\tools\share.ps1 -SkipTests
  .\tools\share.ps1 -NoBuild -OutDir D:\Shares
#>
param(
    [string]$OutDir = [Environment]::GetFolderPath('Desktop'),
    [switch]$NoBuild,
    [switch]$SkipTests
)
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
$exe = Join-Path $root 'artifacts\win-x64\ScreenCastPresenter.exe'

if (-not $NoBuild) {
    & (Join-Path $PSScriptRoot 'publish.ps1') -Runtimes win-x64 -SkipTests:$SkipTests
}
if (-not (Test-Path $exe)) { throw "There's no build at $exe. Run this without -NoBuild." }

$info = Get-Item $exe
$version = $info.VersionInfo.ProductVersion -replace '\+.*$', ''   # drop the "+commit" suffix
$built = $info.LastWriteTime.ToString('d MMM yyyy', [Globalization.CultureInfo]::InvariantCulture)

# Plain ASCII and CRLF, so every Notepad shows it the same.
$note = @"
ScreenCast Presenter - version $version, built $built
Show one window on a TV or in a Zoom or Teams call, and keep the rest of your screen private.


SET IT UP (about a minute, no admin rights needed)

1. Double-click ScreenCastPresenter.exe.
   It's fine to do this straight from the zip.

2. If a blue box says "Windows protected your PC":
   click "More info", then "Run anyway".
   (Windows says this about new apps that aren't signed by a publisher yet.)

3. The welcome window opens. Pick your TV (or just click Next),
   leave "Add to the Start menu and desktop" switched on, and click Done.

That's it. From now on, open it from the ScreenCast Presenter icon on your
desktop, or type "ScreenCast" in the Start menu. You can delete the zip.


USE IT

- Click the icon by the clock to choose what to show and where.
  (Can't see it? Click the ^ arrow next to the clock.)
- A yellow outline on your screen marks what the audience sees.
- Right-click the icon for everything else, including Settings and Quit.


GOOD TO KNOW

- Works on Windows 10 (version 2004 or newer) and Windows 11.
- No account or internet connection needed. It sends no data anywhere.
- To remove it: Windows Settings > Apps, find ScreenCast Presenter, Uninstall.
- If Windows blocks it and there's no "Run anyway" button, the PC's security
  settings don't allow new apps (common on work PCs). Ask your IT team.
- Got a newer zip? Right-click the icon by the clock and choose Quit, open the
  new ScreenCastPresenter.exe, then go to Settings > General and click "Replace it".
"@ -replace "`r?`n", "`r`n"

$staging = Join-Path ([IO.Path]::GetTempPath()) ("scp-share-" + [Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $staging | Out-Null
try {
    Copy-Item $exe $staging
    [IO.File]::WriteAllText((Join-Path $staging 'How to install.txt'), $note, [Text.Encoding]::ASCII)

    New-Item -ItemType Directory -Force -Path $OutDir | Out-Null
    $zip = Join-Path $OutDir 'ScreenCast Presenter.zip'
    if (Test-Path $zip) { Remove-Item $zip -Force }
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    [IO.Compression.ZipFile]::CreateFromDirectory($staging, $zip, [IO.Compression.CompressionLevel]::Optimal, $false)
}
finally {
    Remove-Item $staging -Recurse -Force -ErrorAction SilentlyContinue
}

$size = (Get-Item $zip).Length / 1MB
'{0}  ({1:N1} MB, version {2}, built {3})' -f $zip, $size, $version, $built
