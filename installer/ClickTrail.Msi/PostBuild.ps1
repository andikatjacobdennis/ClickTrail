<#
.SYNOPSIS
    Finishes ClickTrail's MSI after the setup project builds it (the project's PostBuildEvent runs this).

.DESCRIPTION
    powershell -NoProfile -ExecutionPolicy Bypass -File PostBuild.ps1 -Msi <the .msi> -Icon <ClickTrail.ico>

    Icons: the setup project stores a shortcut's .ico in the MSI's Icon table under a name ending in .exe. Windows then
    reads it as a program, finds no icon in it, and the Start menu and desktop shortcuts show a blank one. This stores
    ClickTrail.ico once, as "ClickTrail.ico", and points the shortcuts and the Installed apps entry at it.

    Shortcuts: they point at ClickTrail.exe itself (ordinary shortcuts, not advertised ones). They can be pinned to the
    taskbar, and opening ClickTrail never starts a repair.

    Installing, upgrading, repairing and removing:
    - Every build gets a product code and a package code of its own. Opening the same package again offers Repair and
      Remove; a different build (a higher version, or the same version built again) replaces the installed one.
    - Earlier and same-version builds are removed (Upgrade table, VersionMax inclusive); only a higher installed version
      stops the package.
    - The installed copy is removed before the new files are copied (RemoveExistingProducts right after
      InstallInitialize), so a rebuilt program of the same file version replaces the old one instead of being skipped.
    - It installs for the user who runs it (into %LOCALAPPDATA%\Programs\ClickTrail) and needs no administrator rights,
      so Windows asks no permission question (summary "Word Count" bit 8).
    - No restore point is made first (MSIFASTINSTALL=1): making one can keep "Preparing to install" waiting for minutes.

    The Finished page gets an "Open ClickTrail now" check box (ticked), after installing only, as the Installer Projects
    extension's EnableLaunchApplication.js does it.

    The last line it writes says it finished; build-installer.ps1 looks for it, because the build reports success even
    when this step fails.
#>
param(
    [Parameter(Mandatory)] [string] $Msi,
    [Parameter(Mandatory)] [string] $Icon
)
$ErrorActionPreference = 'Stop'
$IconName = 'ClickTrail.ico'
$Program = 'ClickTrail.exe'

foreach ($path in $Msi, $Icon) { if (-not (Test-Path $path)) { throw "PostBuild.ps1: $path is missing." } }

$installer = New-Object -ComObject WindowsInstaller.Installer
function Invoke-Com($target, [string] $name, [object[]] $arguments = @(), [string] $kind = 'InvokeMethod') {
    # Windows PowerShell 5.1 wraps pipeline values in PSObject, which COM rejects: pass the values themselves.
    $plain = [object[]]@($arguments | ForEach-Object { if ($_ -is [psobject]) { $_.PSObject.BaseObject } else { $_ } })
    $target.GetType().InvokeMember($name, [Reflection.BindingFlags]$kind, $null, $target, $plain)
}
function New-Record([object[]] $values) {
    $record = Invoke-Com $installer 'CreateRecord' @($values.Count)
    for ($i = 0; $i -lt $values.Count; $i++) {
        $value = $values[$i]
        if ($value -is [int]) { Invoke-Com $record 'IntegerData' @(($i + 1), $value) 'SetProperty' | Out-Null }
        else { Invoke-Com $record 'StringData' @(($i + 1), [string]$value) 'SetProperty' | Out-Null }
    }
    $record
}

$db = Invoke-Com $installer 'OpenDatabase' @($Msi, 1)  # 1 = transact: nothing is written until Commit
function Invoke-Sql([string] $sql, $record) {
    try {
        $view = Invoke-Com $db 'OpenView' @($sql)
        if ($null -eq $record) { Invoke-Com $view 'Execute' | Out-Null } else { Invoke-Com $view 'Execute' @($record) | Out-Null }
        Invoke-Com $view 'Close' | Out-Null
    }
    catch { throw "PostBuild.ps1: $($_.Exception.InnerException.Message) in: $sql" }
}
function Get-Rows([string] $sql, [int] $columns) {
    $view = Invoke-Com $db 'OpenView' @($sql)
    Invoke-Com $view 'Execute' | Out-Null
    while ($record = Invoke-Com $view 'Fetch') {
        , @(1..$columns | ForEach-Object { Invoke-Com $record 'StringData' @($_) 'GetProperty' })
    }
    Invoke-Com $view 'Close' | Out-Null
}
function Get-Property([string] $name) {
    $rows = @(Get-Rows "SELECT ``Value`` FROM ``Property`` WHERE ``Property`` = '$name'" 1)
    if ($rows.Count -ne 1) { throw "PostBuild.ps1: the MSI has no $name property." }
    $rows[0][0]
}
function Set-Property([string] $name, [string] $value) {
    Invoke-Sql "DELETE FROM ``Property`` WHERE ``Property`` = '$name'"
    Invoke-Sql 'INSERT INTO `Property` (`Property`, `Value`) VALUES (?, ?)' (New-Record @($name, $value))
}

# The program file: the one ClickTrail.exe in the main folder (its File table name may be "SHORT~1.EXE|ClickTrail.exe").
$programRows = @(Get-Rows 'SELECT `File`, `Component_`, `FileName` FROM `File`' 3 |
    Where-Object { $_[2] -eq $Program -or $_[2].EndsWith("|$Program") })
if ($programRows.Count -ne 1) { throw "PostBuild.ps1: expected one $Program in the MSI, found $($programRows.Count)." }
$programFile = $programRows[0][0]
$programComponent = $programRows[0][1]

# The search for a copy installed by ClickTrail-Setup.exe (its launch condition) must read the current user's hive,
# where that setup registers itself: Root 1 (HKCU). The setup project always writes 2 (HKLM) for its registry searches.
$searchKey = 'Software\Microsoft\Windows\CurrentVersion\Uninstall\ClickTrail'
Invoke-Sql "UPDATE ``RegLocator`` SET ``Root`` = 1 WHERE ``Key`` = '$searchKey'"
$search = @(Get-Rows 'SELECT `Root`, `Key` FROM `RegLocator`' 2 | Where-Object { $_[1] -eq $searchKey })
if ($search.Count -ne 1 -or $search[0][0] -ne '1') { throw "PostBuild.ps1: the search for the exe setup's copy must read HKCU (Root 1); it reads $($search | ForEach-Object { $_[0] })." }

# Icons: one real .ico for the shortcuts and the Installed apps entry.
Invoke-Sql 'DELETE FROM `Icon`'
$iconRecord = New-Record @($IconName, '')
Invoke-Com $iconRecord 'SetStream' @(2, (Resolve-Path $Icon).Path) | Out-Null
Invoke-Sql 'INSERT INTO `Icon` (`Name`, `Data`) VALUES (?, ?)' $iconRecord
Set-Property 'ARPPRODUCTICON' $IconName

# Shortcuts: ordinary ones, to ClickTrail.exe.
$shortcuts = @(Get-Rows 'SELECT `Shortcut` FROM `Shortcut`' 1)
if ($shortcuts.Count -ne 2) { throw "PostBuild.ps1: expected the Start menu and desktop shortcuts, found $($shortcuts.Count)." }
Invoke-Sql "UPDATE ``Shortcut`` SET ``Target`` = '[#$programFile]', ``Component_`` = '$programComponent', ``Icon_`` = '$IconName', ``IconIndex`` = 0"

# A product code and a package code of this build's own.
$productCode = [guid]::NewGuid().ToString('B').ToUpperInvariant()
Set-Property 'ProductCode' $productCode
$packageCode = [guid]::NewGuid().ToString('B').ToUpperInvariant()

# Remove earlier and same-version builds (512 = msidbUpgradeAttributesVersionMaxInclusive); stop only for a higher
# version (2 = msidbUpgradeAttributesOnlyDetect, the minimum not inclusive).
$version = Get-Property 'ProductVersion'
$upgradeCode = Get-Property 'UpgradeCode'
Invoke-Sql 'DELETE FROM `Upgrade`'
$insertUpgrade = 'INSERT INTO `Upgrade` (`UpgradeCode`, `VersionMin`, `VersionMax`, `Attributes`, `ActionProperty`) VALUES (?, ?, ?, ?, ?)'
Invoke-Sql $insertUpgrade (New-Record @($upgradeCode, '', $version, 512, 'PREVIOUSVERSIONSINSTALLED'))
Invoke-Sql $insertUpgrade (New-Record @($upgradeCode, $version, '', 2, 'NEWERPRODUCTFOUND'))
# The installed copy goes first, then the new files are copied.
Invoke-Sql 'UPDATE `InstallExecuteSequence` SET `Sequence` = 1525 WHERE `Action` = ''RemoveExistingProducts'''

Set-Property 'MSIFASTINSTALL' '1'

# "Open ClickTrail now" on the Finished page, ticked, shown after installing only.
Invoke-Sql "UPDATE ``Control`` SET ``Control_Next`` = 'CheckboxLaunch' WHERE ``Dialog_`` = 'FinishedForm' AND ``Control`` = 'BodyTextRemove'"
Invoke-Sql "UPDATE ``Control`` SET ``Height`` = 33 WHERE ``Dialog_`` = 'FinishedForm' AND (``Control`` = 'BodyText' OR ``Control`` = 'BodyTextRemove')"
Invoke-Sql 'INSERT INTO `Control` (`Dialog_`, `Control`, `Type`, `X`, `Y`, `Width`, `Height`, `Attributes`, `Property`, `Text`, `Control_Next`, `Help`) VALUES (?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?)' `
    (New-Record @('FinishedForm', 'CheckboxLaunch', 'CheckBox', 18, 117, 343, 12, 3, 'LAUNCHAPP', '{\VSI_MS_Sans_Serif13.0_0_0}Open [ProductName] now', 'UpdateText', '|'))
$insertCondition = 'INSERT INTO `ControlCondition` (`Dialog_`, `Control_`, `Action`, `Condition`) VALUES (?, ?, ?, ?)'
Invoke-Sql $insertCondition (New-Record @('FinishedForm', 'CheckboxLaunch', 'Show', 'REMOVE=""'))
Invoke-Sql $insertCondition (New-Record @('FinishedForm', 'CheckboxLaunch', 'Hide', 'REMOVE<>""'))
Invoke-Sql "UPDATE ``ControlEvent`` SET ``Ordering`` = 1 WHERE ``Dialog_`` = 'FinishedForm' AND ``Event`` = 'EndDialog'"
Invoke-Sql 'INSERT INTO `ControlEvent` (`Dialog_`, `Control_`, `Event`, `Argument`, `Condition`, `Ordering`) VALUES (?, ?, ?, ?, ?, ?)' `
    (New-Record @('FinishedForm', 'CloseButton', 'DoAction', 'LaunchClickTrail', 'LAUNCHAPP=1 AND REMOVE=""', 0))
# 210 = 18 (run an installed file) + 64 (ignore its exit code) + 128 (do not wait for it).
Invoke-Sql 'INSERT INTO `CustomAction` (`Action`, `Type`, `Source`, `Target`) VALUES (?, ?, ?, ?)' (New-Record @('LaunchClickTrail', 210, $programFile, ''))
Set-Property 'LAUNCHAPP' '1'

# Summary information: this build's package code; no administrator rights needed (8), files in the MSI (2).
$summary = Invoke-Com $db 'SummaryInformation' @(4) 'GetProperty'
Invoke-Com $summary 'Property' @(9, $packageCode) 'SetProperty' | Out-Null
$wordCount = [int](Invoke-Com $summary 'Property' @(15) 'GetProperty')
Invoke-Com $summary 'Property' @(15, ($wordCount -bor 8)) 'SetProperty' | Out-Null
Invoke-Com $summary 'Persist' | Out-Null

Invoke-Com $db 'Commit' | Out-Null
[void][Runtime.InteropServices.Marshal]::FinalReleaseComObject($summary)
[void][Runtime.InteropServices.Marshal]::FinalReleaseComObject($db)

Write-Host "PostBuild.ps1: shortcuts and Installed apps use $IconName; shortcuts point at $Program; 'Open ClickTrail now' on the last page."
Write-Host "PostBuild.ps1: finished. Product code $productCode, package code $packageCode; installs per user without administrator rights; replaces earlier and same-version builds."
