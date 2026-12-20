<#
.SYNOPSIS
  Builds the two ClickTrail installers in artifacts/installer: ClickTrail-Setup-<version>-x64.exe and
  ClickTrail-<version>-x64.msi. Both install the same program.

.DESCRIPTION
  1. Publishes ClickTrail self-contained for win-x64 (users need no .NET installation).
  2. Builds the uninstaller (the setup project without a payload) into the program folder.
  3. Zips the program folder.
  4. Builds the setup with the zip embedded (single trimmed file).
  5. Keeps the MSI project's version the same as the program's (a new version gets a new product and package code).
  6. Builds the MSI with devenv from installer/ClickTrail.Msi: it publishes ClickTrail with
     src/ClickTrail.App/Properties/PublishProfiles/win-x64.pubxml, packs it, and PostBuild.ps1 finishes the package.

  The MSI needs devenv with the "Installer Projects" extension (Extensions > Manage Extensions). Leave it out with -NoMsi.

.EXAMPLE
  pwsh -File installer/build-installer.ps1
.EXAMPLE
  pwsh -File installer/build-installer.ps1 -NoMsi
#>
param([string]$Configuration = 'Release', [switch]$NoMsi)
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

Write-Host '1/6 Publishing ClickTrail (self-contained, win-x64)...'
dotnet publish (Join-Path $root 'src\ClickTrail.App\ClickTrail.App.csproj') -c $Configuration -r win-x64 --self-contained true -o $app
if ($LASTEXITCODE -ne 0) { throw 'Publishing ClickTrail failed.' }

function Clear-SetupBuild { Remove-Item (Join-Path $PSScriptRoot 'ClickTrail.Setup\bin'), (Join-Path $PSScriptRoot 'ClickTrail.Setup\obj') -Recurse -Force -ErrorAction SilentlyContinue }

Write-Host '2/6 Building the uninstaller...'
Clear-SetupBuild
dotnet publish $setupProject -c $Configuration -r win-x64 --self-contained true -o $uninstall -p:PayloadZip=
if ($LASTEXITCODE -ne 0) { throw 'Building the uninstaller failed.' }
Copy-Item (Join-Path $uninstall 'ClickTrail.Setup.exe') (Join-Path $app 'Uninstall ClickTrail.exe')

Write-Host '3/6 Packaging the program files...'
Add-Type -AssemblyName System.IO.Compression.FileSystem
[System.IO.Compression.ZipFile]::CreateFromDirectory($app, $payload, [System.IO.Compression.CompressionLevel]::Optimal, $false)

Write-Host '4/6 Building the setup...'
Clear-SetupBuild
dotnet publish $setupProject -c $Configuration -r win-x64 --self-contained true -o $setupOut "-p:PayloadZip=$payload"
if ($LASTEXITCODE -ne 0) { throw 'Building the setup failed.' }
$version = (Get-Item (Join-Path $app 'ClickTrail.exe')).VersionInfo.ProductVersion.Split('+')[0]
$final = Join-Path $out "ClickTrail-Setup-$version-x64.exe"
Move-Item (Join-Path $setupOut 'ClickTrail.Setup.exe') $final -Force
'Setup: {0} ({1:N1} MB)' -f $final, ((Get-Item $final).Length / 1MB)
if ($NoMsi) { return }

# The MSI. An MSI upgrade compares only major.minor.build, so the package version has three parts.
$msiProject = Join-Path $PSScriptRoot 'ClickTrail.Msi\ClickTrail.Msi.vdproj'
$packageVersion = (($version -split '[.-]')[0..2]) -join '.'
$text = [IO.File]::ReadAllText($msiProject)
$current = [regex]::Match($text, '"ProductVersion" = "8:([^"]+)"').Groups[1].Value
if ($current -ne $packageVersion) {
    Write-Host "5/6 The MSI project said $current; it now says $packageVersion, with a new product and package code (commit it)."
    $newCode = { '"8:{' + [guid]::NewGuid().ToString().ToUpperInvariant() + '}"' }
    $text = $text -replace '"ProductVersion" = "8:[^"]+"', "`"ProductVersion`" = `"8:$packageVersion`""
    $text = [regex]::Replace($text, '(?<="ProductCode" = )"8:\{[0-9A-F-]+\}"', $newCode)
    $text = [regex]::Replace($text, '(?<="PackageCode" = )"8:\{[0-9A-F-]+\}"', $newCode)
    [IO.File]::WriteAllText($msiProject, $text, (New-Object System.Text.UTF8Encoding($false)))
}
else { Write-Host "5/6 The MSI project has the program's version, $packageVersion." }

Write-Host '6/6 Building the MSI...'
$vswhere = Join-Path ${env:ProgramFiles(x86)} 'Microsoft Visual Studio\Installer\vswhere.exe'
$devenv = if (Test-Path $vswhere) { & $vswhere -latest -prerelease -products * -property productPath | Select-Object -First 1 }
if (-not $devenv) { throw 'The MSI needs devenv, which was not found. Build without the MSI with -NoMsi.' }
$devenv = [IO.Path]::ChangeExtension($devenv, '.com')   # the console form: it waits and returns an exit code
$extension = Join-Path (Split-Path $devenv) 'CommonExtensions\Microsoft\VSI'
if (-not (Test-Path $extension)) { throw 'The MSI needs the "Installer Projects" extension in devenv (Extensions > Manage Extensions). Build without the MSI with -NoMsi.' }
$log = Join-Path $out 'msi-build.log'
& $devenv (Join-Path $root 'ClickTrail.sln') /Rebuild Release /Project $msiProject /Out $log | Out-Null
$built = Join-Path $PSScriptRoot 'ClickTrail.Msi\Release\ClickTrail.Msi.msi'
$logText = if (Test-Path $log) { Get-Content $log -Raw } else { '' }
if ($LASTEXITCODE -ne 0 -or -not (Test-Path $built)) {
    if ($logText -match '8000000A') {
        Write-Host "Command-line builds of setup projects need out-of-process builds off once per computer: run $extension\DisableOutOfProcBuild\DisableOutOfProcBuild.exe from its own folder."
    }
    throw "Building the MSI failed (exit code $LASTEXITCODE). The log is $log."
}
# The build reports success even when the post-build step fails; without it the shortcuts have no icon and the package
# cannot replace an earlier build.
if ($logText -notmatch 'PostBuild\.ps1: finished') { throw "PostBuild.ps1 did not finish: the MSI is incomplete. The log is $log." }
$msi = Join-Path $out "ClickTrail-$packageVersion-x64.msi"
Copy-Item $built $msi -Force
'MSI: {0} ({1:N1} MB)' -f $msi, ((Get-Item $msi).Length / 1MB)
