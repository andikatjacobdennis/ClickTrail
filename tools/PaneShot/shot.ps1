# Captures the Claude browser pane with PaneShot (Steps Recorder pipeline + OCR redaction).
# Coordinates are given in the 800x500 screenshot frame of the browser tool and scaled to the 1280x800 page.
#   shot.ps1 -Out <png> [-Click 'x,y'] [-Target 'x,y,w,h'] [-Kind left|double|right|middle|none] [-Redact 'x,y,w,h',...]
param(
    [Parameter(Mandatory)][string]$Out,
    [string]$Click,
    [string]$Target,
    [ValidateSet('left', 'double', 'right', 'middle', 'none')][string]$Kind = 'left',
    [string[]]$Redact = @(),
    [double]$FrameScale = 1.6   # 1280 / 800
)
$exe = Join-Path $PSScriptRoot 'bin\Release\net10.0-windows10.0.19041.0\PaneShot.exe'
function Scale([string]$s) { ($s -split ',' | ForEach-Object { [math]::Round([double]$_ * $FrameScale) }) -join ',' }
$argv = @('--out', $Out, '--viewport', '1280,800', '--kind', $(if ($Click) { $Kind } else { 'none' }))
if ($Click) { $argv += @('--click', (Scale $Click)) }
if ($Target) { $argv += @('--target', (Scale $Target)) }
foreach ($r in $Redact) { $argv += @('--redact', (Scale $r)) }
New-Item -ItemType Directory -Force (Split-Path $Out) | Out-Null
# The pane window is occasionally not found for a moment (app re-layout); retry before giving up.
foreach ($attempt in 1..5) {
    & $exe @argv 2>$null
    if ($LASTEXITCODE -eq 0) { break }
    Start-Sleep -Milliseconds 800
}
if ($LASTEXITCODE -ne 0) { throw "PaneShot failed after 5 attempts (exit $LASTEXITCODE). Is the browser pane visible?" }
# Guard: a hidden browser pane makes PaneShot capture the chat view instead. Every tutorial page is the Azure portal,
# whose header bar is blue; reject (and delete) any capture whose top bar is not.
if ($LASTEXITCODE -eq 0 -and (Test-Path $Out)) {
    Add-Type -AssemblyName System.Drawing
    $bmp = [System.Drawing.Bitmap]::new($Out); $px = $bmp.GetPixel(300, 10); $w = $bmp.Width; $h = $bmp.Height; $bmp.Dispose()
    if ($w -ne 1280 -or $h -ne 800) {
        Remove-Item $Out
        throw "Capture rejected: ${w}x${h} instead of 1280x800 (viewport emulation lost?). Re-apply the 1280x800 viewport."
    }
    if (-not ($px.B -gt 150 -and $px.R -lt 60)) {
        Remove-Item $Out
        throw "Capture rejected: top bar is not the portal header (rgb $($px.R),$($px.G),$($px.B)). Is the browser pane visible?"
    }
}
