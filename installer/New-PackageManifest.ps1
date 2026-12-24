<#
.SYNOPSIS
  Writes the three files that describe a ClickTrail setup to the package manager of Windows: what it is, where it is
  downloaded from, its checksum, and how it is installed without questions.

.DESCRIPTION
  The files say that the setup is a release of the repository named in src/ClickTrail.Core/Updates/UpdateCheck.cs, under the
  tag v<version>. Send them in only after that release is there. Nothing is sent by this script.

.EXAMPLE
  pwsh -File installer/New-PackageManifest.ps1 -Setup artifacts/installer/ClickTrail-Setup-2.1.0-x64.exe -Version 2.1.0 -Out artifacts/installer/manifest
#>
param([Parameter(Mandatory)][string]$Setup, [Parameter(Mandatory)][string]$Version, [Parameter(Mandatory)][string]$Out)
$ErrorActionPreference = 'Stop'
$source = [IO.File]::ReadAllText((Join-Path (Split-Path $PSScriptRoot -Parent) 'src\ClickTrail.Core\Updates\UpdateCheck.cs'))
$page = [regex]::Match($source, 'Home = "(https://[^"]+)"').Groups[1].Value
if (-not $page) { throw 'The address of the project was not found in UpdateCheck.cs.' }
$copyright = [regex]::Match([IO.File]::ReadAllText((Join-Path (Split-Path $PSScriptRoot -Parent) 'LICENSE')), 'Copyright \(c\)[^\r\n]+').Value
if (-not $copyright) { throw 'The copyright line was not found in LICENSE.' }
$owner, $name = $page.Split('/')[-2..-1]
$id = "$owner.$name"
$hash = (Get-FileHash $Setup -Algorithm SHA256).Hash
$file = Split-Path $Setup -Leaf
New-Item -ItemType Directory -Force $Out | Out-Null

function Save([string]$kind, [string]$ending, [string]$text) {
    $lines = @("# yaml-language-server: `$schema=https://aka.ms/winget-manifest.$kind.1.6.0.schema.json", "PackageIdentifier: $id", "PackageVersion: $Version") + $text.Trim().Replace("`r`n", "`n").Split("`n") + @("ManifestType: $kind", 'ManifestVersion: 1.6.0', '')
    [IO.File]::WriteAllText((Join-Path $Out "$id$ending.yaml"), ($lines -join "`n"))
}

Save 'version' '' 'DefaultLocale: en-US'
Save 'installer' '.installer' @"
Platform:
- Windows.Desktop
MinimumOSVersion: 10.0.17763.0
InstallerType: exe
Scope: user
InstallModes:
- interactive
- silent
InstallerSwitches:
  Silent: --silent
  SilentWithProgress: --silent
  InstallLocation: --dir "<INSTALLPATH>"
ExpectedReturnCodes:
- InstallerReturnCode: 1
  ReturnResponse: cancelledByUser
- InstallerReturnCode: 3
  ReturnResponse: packageInUse
UpgradeBehavior: install
FileExtensions:
- ctrail
AppsAndFeaturesEntries:
- DisplayName: ClickTrail
  Publisher: ClickTrail project
  ProductCode: ClickTrail
Installers:
- Architecture: x64
  InstallerUrl: $page/releases/download/v$Version/$file
  InstallerSha256: $hash
"@
Save 'defaultLocale' '.locale.en-US' @"
PackageLocale: en-US
Publisher: ClickTrail project
PublisherUrl: $page
PackageName: ClickTrail
PackageUrl: $page
License: MIT
LicenseUrl: $page/blob/v$Version/LICENSE
Copyright: $copyright
ShortDescription: Records what you do on the screen as a guide with screenshots, and makes narrated videos.
Description: |-
  Press Start, do your task, press Stop. ClickTrail makes a step-by-step guide with a screenshot of every step, ready to
  edit and to save as PDF, DOCX, a web page or Markdown, and it can turn the guide into a video with a spoken
  explanation. Typed text and passwords are never recorded.
ReleaseNotesUrl: $page/releases/tag/v$Version
Tags:
- documentation
- guide
- screen-recorder
- screenshot
- steps
- tutorial
- video
"@
"Manifest: $Out ($id $Version)"
