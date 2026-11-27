<#
.SYNOPSIS
  Repeatable end-to-end harness: drives the real Steps Recorder against a helper "Example Editor" window,
  captures UI-state screenshots, and saves the recording as Markdown, Markdown ZIP and MHT ZIP.

.DESCRIPTION
  * Uses REAL mouse and keyboard input (SendInput) aimed at the helper window, so it moves your pointer for
    about 30 seconds. Do not touch the mouse or keyboard while it runs.
  * The helper window covers the primary monitor (top-most) so recorded screenshots contain no other
    desktop content.
  * Toolbar buttons are pressed through UI Automation (Invoke), which does not generate input.

.EXAMPLE
  pwsh -File tools/Run-EndToEndDemo.ps1 -App src/StepsRecorder.App/bin/Release/net10.0-windows/StepsRecorder.exe
#>
param(
    [string]$App = (Join-Path $PSScriptRoot '..\src\StepsRecorder.App\bin\Debug\net10.0-windows\StepsRecorder.exe'),
    [string]$OutputDir = (Join-Path $PSScriptRoot '..\docs\sample'),
    [string]$ShotsDir = (Join-Path $PSScriptRoot '..\docs\screenshots\implementation')
)
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes, System.Drawing, System.Windows.Forms
Add-Type @"
using System; using System.Runtime.InteropServices;
public static class E2E {
  [DllImport("user32.dll")] public static extern bool SetProcessDpiAwarenessContext(IntPtr v);
  [DllImport("user32.dll")] public static extern bool SetCursorPos(int x, int y);
  [DllImport("user32.dll")] public static extern void mouse_event(int f, int x, int y, int d, IntPtr e);
  [DllImport("user32.dll")] public static extern void keybd_event(byte vk, byte scan, int flags, IntPtr extra);
  [DllImport("user32.dll")] public static extern bool PrintWindow(IntPtr h, IntPtr hdc, uint flags);
  [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h, out RECT r);
  [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h);
  public struct RECT { public int L, T, R, B; }
  public static void Click(int x, int y, bool right) { SetCursorPos(x, y); System.Threading.Thread.Sleep(60);
    mouse_event(right ? 8 : 2, 0, 0, 0, IntPtr.Zero); System.Threading.Thread.Sleep(40); mouse_event(right ? 16 : 4, 0, 0, 0, IntPtr.Zero); }
  public static void Drag(int x1, int y1, int x2, int y2) { SetCursorPos(x1, y1); System.Threading.Thread.Sleep(80); mouse_event(2,0,0,0,IntPtr.Zero);
    for (int i = 1; i <= 10; i++) { SetCursorPos(x1 + (x2 - x1) * i / 10, y1 + (y2 - y1) * i / 10); System.Threading.Thread.Sleep(25); }
    mouse_event(4,0,0,0,IntPtr.Zero); }
  public static void Key(byte vk, bool down) { keybd_event(vk, 0, down ? 0 : 2, IntPtr.Zero); }
  [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr SendMessage(IntPtr h, int msg, IntPtr w, string l);
  [DllImport("user32.dll")] static extern IntPtr SendMessage(IntPtr h, int msg, IntPtr w, IntPtr l);
  [DllImport("user32.dll")] static extern bool PostMessage(IntPtr h, int msg, IntPtr w, IntPtr l);
  [DllImport("user32.dll")] static extern IntPtr GetParent(IntPtr h);
  [DllImport("user32.dll")] static extern int GetDlgCtrlID(IntPtr h);
  // CB_SETCURSEL, then tell the owner (CBN_SELCHANGE) so the dialog updates its file type.
  public static void SelectCombo(IntPtr combo, int index) {
    SendMessage(combo, 0x014E, (IntPtr)index, IntPtr.Zero);
    int id = GetDlgCtrlID(combo);
    SendMessage(GetParent(combo), 0x0111, (IntPtr)((1 << 16) | (id & 0xFFFF)), combo); }
  public static void SetText(IntPtr edit, string text) { SendMessage(edit, 0x000C, IntPtr.Zero, text); }
  public static void PressButton(IntPtr button) { PostMessage(button, 0x00F5, IntPtr.Zero, IntPtr.Zero); }
}
"@
[E2E]::SetProcessDpiAwarenessContext([IntPtr](-4)) | Out-Null
$AE = [System.Windows.Automation.AutomationElement]
$TS = [System.Windows.Automation.TreeScope]
New-Item -ItemType Directory -Force $OutputDir, $ShotsDir | Out-Null

function Cond($p, $v) { New-Object System.Windows.Automation.PropertyCondition $p, $v }
function AndC($a, $b) { New-Object System.Windows.Automation.AndCondition $a, $b }
function Find-Window([string]$name, [int]$processId = 0, [int]$timeoutMs = 10000) {
    $sw = [Diagnostics.Stopwatch]::StartNew()
    while ($sw.ElapsedMilliseconds -lt $timeoutMs) {
        # Owned windows (dialogs) appear nested under their owner in the UIA tree, so search descendants too.
        $isWindow = Cond ($AE::ControlTypeProperty) ([System.Windows.Automation.ControlType]::Window)
        foreach ($top in $AE::RootElement.FindAll($TS::Children, $isWindow)) {
            if ($processId -ne 0 -and $top.Current.ProcessId -ne $processId) { continue }
            if ($top.Current.Name -like $name) { return $top }
            foreach ($w in $top.FindAll($TS::Descendants, $isWindow)) {
                if ($w.Current.Name -like $name) { return $w }
            }
        }
        Start-Sleep -Milliseconds 150
    }
    throw "Window '$name' not found"
}
function Find-Named($root, [string]$name, [int]$timeoutMs = 5000) {
    $sw = [Diagnostics.Stopwatch]::StartNew()
    while ($sw.ElapsedMilliseconds -lt $timeoutMs) {
        $e = $root.FindFirst($TS::Descendants, (New-Object System.Windows.Automation.PropertyCondition ($AE::NameProperty), $name))
        if ($e) { return $e }
        Start-Sleep -Milliseconds 100
    }
    throw "Element '$name' not found"
}
function Find-Id($root, [string]$id) {
    $root.FindFirst($TS::Descendants, (New-Object System.Windows.Automation.PropertyCondition ($AE::AutomationIdProperty), $id))
}
function Invoke-Element($e) { $e.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke() }
function Center($e) { $r = $e.Current.BoundingRectangle; return @([int]($r.X + $r.Width / 2), [int]($r.Y + $r.Height / 2)) }
function Snap-Window($element, [string]$name) {
    $h = [IntPtr]$element.Current.NativeWindowHandle
    $r = New-Object E2E+RECT; [E2E]::GetWindowRect($h, [ref]$r) | Out-Null
    $bmp = New-Object System.Drawing.Bitmap ($r.R - $r.L), ($r.B - $r.T)
    $g = [System.Drawing.Graphics]::FromImage($bmp); $hdc = $g.GetHdc()
    [E2E]::PrintWindow($h, $hdc, 2) | Out-Null
    $g.ReleaseHdc($hdc); $g.Dispose()
    $bmp.Save((Join-Path $ShotsDir "$name.png")); $bmp.Dispose()
}
# Keeps only the bottom part of an image (removes folder trees that can show account names).
function Crop-Image([string]$name, [int]$x, [int]$y) {
    $path = Join-Path $ShotsDir "$name.png"
    $src = [System.Drawing.Image]::FromFile($path)
    $rect = New-Object System.Drawing.Rectangle $x, $y, ($src.Width - $x), ($src.Height - $y)
    $dst = (New-Object System.Drawing.Bitmap $src).Clone($rect, $src.PixelFormat)
    $src.Dispose(); $dst.Save($path); $dst.Dispose()
}
function Snap-Screen([string]$name) {
    $b = [System.Windows.Forms.Screen]::PrimaryScreen.Bounds
    $bmp = New-Object System.Drawing.Bitmap $b.Width, $b.Height
    $g = [System.Drawing.Graphics]::FromImage($bmp); $g.CopyFromScreen($b.X, $b.Y, 0, 0, $bmp.Size); $g.Dispose()
    $bmp.Save((Join-Path $ShotsDir "$name.png")); $bmp.Dispose()
}

# ---------------------------------------------------------------- helper "Example Editor"
$editorScript = @'
Add-Type -AssemblyName System.Windows.Forms
[System.Windows.Forms.Application]::EnableVisualStyles()
$f = New-Object System.Windows.Forms.Form
$f.Text = 'Untitled - Example Editor'; $f.FormBorderStyle = 'None'; $f.TopMost = $true; $f.StartPosition = 'Manual'
$f.Bounds = [System.Windows.Forms.Screen]::PrimaryScreen.Bounds; $f.BackColor = 'White'
$menu = New-Object System.Windows.Forms.MenuStrip
$file = New-Object System.Windows.Forms.ToolStripMenuItem 'File'
[void]$file.DropDownItems.Add('New'); [void]$file.DropDownItems.Add('Save'); [void]$file.DropDownItems.Add('Exit')
$edit = New-Object System.Windows.Forms.ToolStripMenuItem 'Edit'
[void]$menu.Items.Add($file); [void]$menu.Items.Add($edit)
$title = New-Object System.Windows.Forms.Label
$title.Text = 'Example Editor (test application)'; $title.Font = New-Object System.Drawing.Font('Segoe UI', 14)
$title.AutoSize = $true; $title.Left = 24; $title.Top = 48
$box = New-Object System.Windows.Forms.TextBox
$box.Multiline = $true; $box.Left = 24; $box.Top = 100; $box.Width = 900; $box.Height = 420; $box.Name = 'Document'
$box.AccessibleName = 'Document'; $box.Font = New-Object System.Drawing.Font('Consolas', 12)
$save = New-Object System.Windows.Forms.Button
$save.Text = 'Save'; $save.Left = 24; $save.Top = 540; $save.Width = 120; $save.Height = 36
$f.Controls.Add($box); $f.Controls.Add($save); $f.Controls.Add($title); $f.Controls.Add($menu); $f.MainMenuStrip = $menu
[void]$f.ShowDialog()
'@
$encoded = [Convert]::ToBase64String([Text.Encoding]::Unicode.GetBytes($editorScript))
$editorProc = Start-Process pwsh -ArgumentList '-NoProfile', '-EncodedCommand', $encoded -PassThru -WindowStyle Hidden
$appProc = $null
try {
    $editor = Find-Window 'Untitled - Example Editor' $editorProc.Id 30000
    $fileMenu = Find-Named $editor 'File'
    $saveButton = Find-Named $editor 'Save'
    $document = Find-Named $editor 'Document'

    # ------------------------------------------------------------ recorder
    $appProc = Start-Process $App -PassThru
    $main = Find-Window 'Steps Recorder' $appProc.Id 20000
    Start-Sleep -Milliseconds 800
    Snap-Window $main '01-toolbar-idle'

    # Help drop-down and Settings dialog
    Invoke-Element (Find-Named $main 'Help')
    Start-Sleep -Milliseconds 600
    $menu = $AE::RootElement.FindFirst($TS::Children, (AndC (Cond ($AE::ProcessIdProperty) $appProc.Id) (Cond ($AE::ControlTypeProperty) ([System.Windows.Automation.ControlType]::Menu))))
    if ($menu) { Snap-Window $menu '02-help-menu' }
    Invoke-Element (Find-Named $AE::RootElement 'Settings...')
    $settings = Find-Window 'Steps Recorder Settings' $appProc.Id
    Start-Sleep -Milliseconds 500
    Snap-Window $settings '03-settings-dialog'
    # Set Output Location so the Save dialog opens in the sample folder (never in a personal folder).
    $outBox = Find-Id $settings 'OutputBox'
    $outBox.GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern).SetValue((Join-Path (Resolve-Path $OutputDir) 'Sample Recording.md'))
    Start-Sleep -Milliseconds 300
    Invoke-Element (Find-Named $settings 'OK')
    Start-Sleep -Milliseconds 400

    # Start recording
    Invoke-Element (Find-Named $main 'Start Record')
    Start-Sleep -Milliseconds 900
    Snap-Window $main '04-toolbar-recording'

    # 1. Left-click File menu, 2. left-click Save in the drop-down
    $c = Center $fileMenu; [E2E]::Click($c[0], $c[1], $false); Start-Sleep -Milliseconds 900
    $saveItem = $null
    foreach ($w in $AE::RootElement.FindAll($TS::Children, (New-Object System.Windows.Automation.PropertyCondition ($AE::ProcessIdProperty), $editorProc.Id))) {
        $candidate = $w.FindFirst($TS::Descendants, (AndC (Cond ($AE::NameProperty) 'Save') (Cond ($AE::ControlTypeProperty) ([System.Windows.Automation.ControlType]::MenuItem))))
        if ($candidate) { $saveItem = $candidate }
    }
    if ($saveItem) { $c = Center $saveItem; [E2E]::Click($c[0], $c[1], $false) } else { [E2E]::Key(0x1B, $true); [E2E]::Key(0x1B, $false) }
    Start-Sleep -Milliseconds 900

    # 3. Click in the document and type text (typing must NOT be recorded), 4. Ctrl+S
    $c = Center $document; [E2E]::Click($c[0], $c[1], $false); Start-Sleep -Milliseconds 700
    [System.Windows.Forms.SendKeys]::SendWait('private text that must not be recorded')
    Start-Sleep -Milliseconds 400
    [System.Windows.Forms.SendKeys]::SendWait('^s'); Start-Sleep -Milliseconds 1300

    # 5. Double-click a word, 6. right-click, 7. Esc closes the context menu
    $r = $document.Current.BoundingRectangle
    $wx = [int]($r.X + 40); $wy = [int]($r.Y + 14)
    [E2E]::Click($wx, $wy, $false); Start-Sleep -Milliseconds 90; [E2E]::Click($wx, $wy, $false); Start-Sleep -Milliseconds 900
    [E2E]::Click($wx + 200, $wy + 100, $true); Start-Sleep -Milliseconds 900
    [E2E]::Key(0x1B, $true); [E2E]::Key(0x1B, $false); Start-Sleep -Milliseconds 1300

    # Pause: this click must not be recorded
    Invoke-Element (Find-Named $main 'Pause Record'); Start-Sleep -Milliseconds 700
    Snap-Window $main '05-toolbar-paused'
    $c = Center $saveButton; [E2E]::Click($c[0], $c[1], $false); Start-Sleep -Milliseconds 700
    Invoke-Element (Find-Named $main 'Resume Record'); Start-Sleep -Milliseconds 700

    # Add Comment with a highlighted region around the Save button
    Invoke-Element (Find-Named $main 'Add Comment')
    $dialog = Find-Window 'Highlight Problem and Comment' $appProc.Id
    Start-Sleep -Milliseconds 600
    $b = $saveButton.Current.BoundingRectangle
    [E2E]::Drag([int]$b.X - 12, [int]$b.Y - 12, [int]($b.X + $b.Width + 12), [int]($b.Y + $b.Height + 12))
    Start-Sleep -Milliseconds 400
    $edit = $dialog.FindFirst($TS::Descendants, (Cond ($AE::ControlTypeProperty) ([System.Windows.Automation.ControlType]::Edit)))
    $edit.GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern).SetValue("The Save button should ask for a file name.`r`nSecond line: *not* markup <b>.")
    Start-Sleep -Milliseconds 300
    Snap-Screen '06-comment-overlay'
    Invoke-Element (Find-Named $dialog 'OK')
    Start-Sleep -Milliseconds 900

    # 8. Click the Save button, 9. scroll the document
    $c = Center $saveButton; [E2E]::Click($c[0], $c[1], $false); Start-Sleep -Milliseconds 900
    $c = Center $document; [E2E]::SetCursorPos($c[0], $c[1]); [E2E]::mouse_event(0x0800, 0, 0, -240, [IntPtr]::Zero); Start-Sleep -Milliseconds 1300

    # Stop and review
    Invoke-Element (Find-Named $main 'Stop Record')
    Start-Sleep -Milliseconds 2500
    Snap-Window $main '07-review'

    # Enlarge the first screenshot
    Invoke-Element (Find-Named $main 'Screenshot for step 1')
    $viewer = Find-Window 'Step 1 of *' $appProc.Id
    Start-Sleep -Milliseconds 1000
    Snap-Window $viewer '08-screenshot-viewer'
    $viewer.GetCurrentPattern([System.Windows.Automation.WindowPattern]::Pattern).Close()
    Start-Sleep -Milliseconds 400

    # Review edit: remove step 2 (the Esc that closed the menu) through its Remove link, confirming the prompt.
    $removeLinks = @($main.FindAll($TS::Descendants, (AndC (Cond ($AE::NameProperty) 'Remove') (Cond ($AE::ControlTypeProperty) ([System.Windows.Automation.ControlType]::Hyperlink)))))
    if ($removeLinks.Count -ge 2) {
        Invoke-Element $removeLinks[1]
        Start-Sleep -Milliseconds 700
        # Message-box buttons are plain window panes for UI Automation: click with BM_CLICK.
        [E2E]::PressButton([IntPtr](Find-Named $main 'Yes').Current.NativeWindowHandle)
        Start-Sleep -Milliseconds 900
        Snap-Window $main '11-review-after-remove'
    } else { throw 'Remove links not found in the review' }

    # Save three ways through the Save dialog
    $targets = @(
        @{ Name = 'Sample Recording.md'; Filter = 'Markdown with screenshots folder (*.md)' },
        @{ Name = 'Sample Recording (Markdown).zip'; Filter = 'Markdown in ZIP File (*.zip)' },
        @{ Name = 'Sample Recording (MHT).zip'; Filter = 'ZIP File (*.zip)' })
    foreach ($t in $targets) {
        $full = Join-Path (Resolve-Path $OutputDir) $t.Name
        Invoke-Element (Find-Named $main 'Save')
        $dlgNested = Find-Window 'Save As' $appProc.Id
        $dlg = $AE::FromHandle([IntPtr]$dlgNested.Current.NativeWindowHandle) # full tree is only exposed from the dialog's own handle
        Start-Sleep -Milliseconds 700
        if ($t.Name -eq 'Sample Recording.md') { Snap-Window $dlg '09-save-dialog'; Crop-Image '09-save-dialog' 0 375 }
        # The common dialog exposes its controls as plain window panes, so drive them with Win32 messages.
        $typeHost = Find-Id $dlg 'FileTypeControlHost'
        $nameHost = Find-Id $dlg 'FileNameControlHost'
        if (-not $typeHost -or -not $nameHost) { throw 'Save dialog controls not found' }
        $comboHwnd = [IntPtr]$typeHost.Current.NativeWindowHandle
        $editHwnd = [IntPtr](Find-Id $nameHost '1001').Current.NativeWindowHandle
        $saveHwnd = [IntPtr]($dlg.FindFirst($TS::Descendants, (AndC (Cond ($AE::AutomationIdProperty) '1') (Cond ($AE::NameProperty) 'Save')))).Current.NativeWindowHandle
        $index = @('ZIP File (*.zip)', 'Markdown with screenshots folder (*.md)', 'Markdown in ZIP File (*.zip)').IndexOf($t.Filter)
        [E2E]::SelectCombo($comboHwnd, $index); Start-Sleep -Milliseconds 400
        [E2E]::SetText($editHwnd, $full); Start-Sleep -Milliseconds 300
        [E2E]::PressButton($saveHwnd)
        Start-Sleep -Milliseconds 3000
    }
    Snap-Window $main '10-review-after-save'
    "Saved to $OutputDir"
}
finally {
    if ($appProc -and -not $appProc.HasExited) {
        # The recording was saved, so closing must not prompt; it must exit without logging an error.
        $logPath = Join-Path $env:LOCALAPPDATA 'StepsRecorderMd\Logs\errors.log'
        $logBefore = if (Test-Path $logPath) { (Get-Content $logPath).Count } else { 0 }
        $appProc.CloseMainWindow() | Out-Null
        if (-not $appProc.WaitForExit(8000)) { $appProc.Kill(); Write-Warning 'Steps Recorder did not exit after closing its window' }
        $logAfter = if (Test-Path $logPath) { (Get-Content $logPath).Count } else { 0 }
        if ($logAfter -ne $logBefore) { Write-Warning 'Steps Recorder logged an error while closing' } else { 'App closed cleanly' }
    }
    if ($editorProc -and -not $editorProc.HasExited) { $editorProc.Kill() }
}
