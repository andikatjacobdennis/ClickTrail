<#
.SYNOPSIS
  Builds the ClickTrail Windows setup: artifacts/installer/ClickTrail-Setup-<version>-x64.exe

.DESCRIPTION
  1. Publishes ClickTrail self-contained for win-x64 (users need no .NET installation).
  2. Builds the uninstaller (the setup project without a payload) into the program folder.
  3. Zips the program folder.
  4. Builds the setup with the zip embedded (single trimmed file).

.EXAMPLE
  pwsh -File installer/build-installer.ps1
#>
param([string]$Configuration = 'Release')
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
$out = Join-Path $root 'artifacts\installer'
$app = Join-Path $out 'app'
$uninstall = Join-Path $out 'uninstaller'
$setupOut = Join-Path $out 'setup'
$payload = Join-Path $out 'payload.zip'
$setupProject = Join-Path $PSScriptRoot 'ClickTrail.Setup\ClickTrail.Setup.csproj'

Remove-Item $out -Recurse -Force -ErrorAction SilentlyContinue
New-Item -ItemType Directory -Force $out | Out-Null

Write-Host '1/4 Publishing ClickTrail (self-contained, win-x64)...'
dotnet publish (Join-Path $root 'src\ClickTrail.App\ClickTrail.App.csproj') -c $Configuration -r win-x64 --self-contained true -o $app
if ($LASTEXITCODE -ne 0) { throw 'Publishing ClickTrail failed.' }

function Clear-SetupBuild { Remove-Item (Join-Path $PSScriptRoot 'ClickTrail.Setup\bin'), (Join-Path $PSScriptRoot 'ClickTrail.Setup\obj') -Recurse -Force -ErrorAction SilentlyContinue }

Write-Host '2/4 Building the uninstaller...'
Clear-SetupBuild
dotnet publish $setupProject -c $Configuration -r win-x64 --self-contained true -o $uninstall -p:PayloadZip=
if ($LASTEXITCODE -ne 0) { throw 'Building the uninstaller failed.' }
Copy-Item (Join-Path $uninstall 'ClickTrail.Setup.exe') (Join-Path $app 'Uninstall ClickTrail.exe')

Write-Host '3/4 Packaging the program files...'
Add-Type -AssemblyName System.IO.Compression.FileSystem
[System.IO.Compression.ZipFile]::CreateFromDirectory($app, $payload, [System.IO.Compression.CompressionLevel]::Optimal, $false)

Write-Host '4/4 Building the setup...'
Clear-SetupBuild
dotnet publish $setupProject -c $Configuration -r win-x64 --self-contained true -o $setupOut "-p:PayloadZip=$payload"
if ($LASTEXITCODE -ne 0) { throw 'Building the setup failed.' }
$version = (Get-Item (Join-Path $app 'ClickTrail.exe')).VersionInfo.ProductVersion.Split('+')[0]
$final = Join-Path $out "ClickTrail-Setup-$version-x64.exe"
Move-Item (Join-Path $setupOut 'ClickTrail.Setup.exe') $final -Force
'Setup: {0} ({1:N1} MB)' -f $final, ((Get-Item $final).Length / 1MB)
