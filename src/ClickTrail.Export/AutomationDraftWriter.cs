using System.Globalization;
using System.Text;
using ClickTrail.Core.Input;
using ClickTrail.Core.Model;
using ClickTrail.Core.Text;
using ClickTrail.Core.Video;

namespace ClickTrail.Export;

/// <summary>
/// The guide as a draft of a script that does its steps by itself, for a person or an assistant to finish. Steps in
/// programs find windows and elements by the names that were recorded, with the accessibility interface of Windows; steps
/// in web pages go to a WebDriver server, the interface for driving browsers that the web's own standards body wrote. The
/// script needs nothing installed but that server, and does nothing until it is told to. Captured text is untrusted: it
/// only ever stands inside single quotes or after a comment sign.
/// </summary>
public static class AutomationDraftWriter
{
    public static string Write(RecordingSession session, string fileName = "Guide.ps1")
    {
        var steps = session.Steps.Where(s => !s.ExcludeFromExport).OrderBy(s => s.Number).ToList();
        var acts = steps.Where(s => !s.IsNote && s.Action != ActionKind.Comment).ToList();
        var pages = InPages(acts);
        bool web = pages.Count > 0, desktop = pages.Count < acts.Count;
        int first = steps.Count == 0 ? 1 : steps[0].Number, last = steps.Count == 0 ? 1 : steps[^1].Number;
        var sb = new StringBuilder();
        void Line(string s = "") => sb.Append(s).Append("\r\n");

        Line("<#");
        Line($" A draft made by ClickTrail from \"{Remark(session.DisplayTitle)}\" ({acts.Count.ToString(CultureInfo.InvariantCulture)} steps, recorded {session.StartedAt.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)}).");
        Line();
        Line(" It has never been run. Read every step, finish the lines marked TODO, and try it on test data first.");
        Line();
        string own = Remark(fileName);
        Line($"   .\\{own}                       says what each step would do, and does nothing");
        Line($"   .\\{own} -Run                  does the steps");
        Line($"   .\\{own} -Run -From 4 -To 6    does only these steps");
        if (web)
        {
            Line();
            Line(" The steps in web pages go to a WebDriver server, the program that drives a browser for tests. Start the one");
            Line(" that belongs to your browser first, and give its address with -Driver.");
        }
        Line("#>");
        Line("[CmdletBinding()]");
        Line("param(");
        Line("    [switch] $Run,              # without it, nothing is done");
        Line($"    [int] $From = {first.ToString(CultureInfo.InvariantCulture)},");
        Line($"    [int] $To = {last.ToString(CultureInfo.InvariantCulture)},");
        Line("    [int] $Wait = 15" + (web ? "," : " ") + "            # seconds to wait for a window, an element or a page");
        if (web) Line("    [string] $Driver = 'http://localhost:4444'");
        Line(")");
        sb.Append(Normal(Shared));
        if (desktop) sb.Append(Normal(Desktop));
        if (web) sb.Append(Normal(Web));

        Line();
        Line("# ------------------------------------------------------------------ the steps");
        string? page = null;    // the address of the page that is open
        int act = 0;
        foreach (var s in steps)
        {
            Line();
            foreach (var note in Notes(s)) Line("# " + note);
            if (s.IsNote || s.Action == ActionKind.Comment) continue;
            Line($"Step {s.Number.ToString(CultureInfo.InvariantCulture)} {Quote(StepText.Heading(s))} {{");
            var next = ++act < acts.Count ? acts[act] : null;
            var lines = pages.Contains(s) ? PageStep(s, next, ref page) : WindowStep(s, next);
            foreach (var l in lines) Line("    " + l);
            Line("}");
        }
        if (web)
        {
            Line();
            Line("if ($Session) { Invoke-Driver Delete \"/session/$Session\" | Out-Null }");
        }
        return sb.ToString();
    }

    /// <summary>The steps in web pages. Typed text has no address of its own: it went into the page that the step before it was in.</summary>
    private static HashSet<RecordedStep> InPages(IReadOnlyList<RecordedStep> acts)
    {
        var made = new HashSet<RecordedStep>();
        for (int i = 0; i < acts.Count; i++)
            if (acts[i].PageAddress is { Length: > 0 }
                || i > 0 && acts[i].Action == ActionKind.TypeText && made.Contains(acts[i - 1]) && acts[i - 1].ProcessName == acts[i].ProcessName) made.Add(acts[i]);
        return made;
    }

    private static IEnumerable<string> Notes(RecordedStep s)
    {
        var text = s.IsNote ? s.Description : s.Comment;
        return string.IsNullOrWhiteSpace(text) ? Array.Empty<string>() : text.Replace("\r\n", "\n").Split('\n', '\r').Where(l => l.Trim().Length > 0).Select(Remark);
    }

    // ------------------------------------------------------------------ steps in programs

    private static List<string> WindowStep(RecordedStep s, RecordedStep? next)
    {
        var made = new List<string>();
        var program = s.ProcessName is { Length: > 0 } p ? p.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? p[..^4] : p : "";
        made.Add($"$window = Get-AppWindow {Quote(program)} {Quote(s.WindowTitle ?? "")}");
        int times = Math.Max(1, s.RepeatCount);
        switch (s.Action)
        {
            case ActionKind.KeyPress:
                Keys(made, s, s.UsKeys ?? s.KeyChord, "Send-Keys", k => "0x" + k.ToString("X2", CultureInfo.InvariantCulture), KeyCode);
                break;
            case ActionKind.MouseWheel:
                made.Add($"Invoke-Wheel $window {(s.ScrolledDown ? -times : times).ToString(CultureInfo.InvariantCulture)}");
                break;
            case ActionKind.Drag when Named(s) && s.DropTargetName is { Length: > 0 } drop:
                made.Add($"Invoke-Drag (Get-Element $window {Target(s)}) (Get-Element $window {Quote(drop)})");
                break;
            case ActionKind.Drag:
                made.Add("# TODO: say what is dragged and where; the names were not recorded" + Places(s));
                break;
            case var _ when !Known(s):
                made.Add("# TODO: find the element; it had no name when it was recorded" + Places(s));
                break;
            case ActionKind.TypeText:
                made.Add($"$field = Get-Element $window {Target(s)}");
                Typed(made, s, "Set-Text");
                break;
            case ActionKind.LeftClick:
                made.Add(TextField(s) ? $"$field = Get-Element $window {Target(s)}" : $"Invoke-Element (Get-Element $window {Target(s)})");
                if (TextField(s))
                {
                    made.Add("Invoke-Mouse $field Left 1");
                    if (!Follows(s, next)) Untold(made, s, "Set-Text");
                }
                break;
            default:
                string button = s.Action switch { ActionKind.RightClick => "Right 1", ActionKind.MiddleClick => "Middle 1", _ => "Left 2" };
                made.Add($"Invoke-Mouse (Get-Element $window {Target(s)}) {button}");
                break;
        }
        return made;
    }

    // ------------------------------------------------------------------ steps in web pages

    private static List<string> PageStep(RecordedStep s, RecordedStep? next, ref string? page)
    {
        var made = new List<string>();
        if (s.PageAddress is { Length: > 0 } here)
        {
            var address = here.Contains("://", StringComparison.Ordinal) ? here : "https://" + here;
            if (page is null) made.Add($"Open-Page {Quote(address)}");
            else if (page != here) made.Add($"Wait-Page {Quote(here)}      # if nothing before leads there: Open-Page {Quote(address)}");
            page = here;
        }
        int times = Math.Max(1, s.RepeatCount);
        switch (s.Action)
        {
            case ActionKind.KeyPress:
                Keys(made, s, s.KeyChord, "Send-PageKeys", k => "0x" + k.ToString("X4", CultureInfo.InvariantCulture), PageKeyCode);
                break;
            case ActionKind.MouseWheel:
                made.Add($"Invoke-PageWheel {(s.ScrolledDown ? times : -times).ToString(CultureInfo.InvariantCulture)}");
                break;
            case ActionKind.Drag when Named(s) && s.DropTargetName is { Length: > 0 } drop:
                made.Add($"Invoke-PageDrag (Get-PageElement {Target(s)}) (Get-PageElement {Quote(drop)})");
                break;
            case ActionKind.Drag:
                made.Add("# TODO: say what is dragged and where; the names were not recorded" + Places(s));
                break;
            case var _ when !Known(s):
                made.Add("# TODO: find the element; it had no name when it was recorded" + Places(s));
                break;
            case ActionKind.TypeText:
                made.Add($"$field = Get-PageElement {Target(s)}");
                Typed(made, s, "Set-PageText");
                break;
            case ActionKind.LeftClick when TextField(s):
                made.Add($"$field = Get-PageElement {Target(s)}");
                made.Add("Invoke-PageClick $field");
                if (!Follows(s, next)) Untold(made, s, "Set-PageText");
                break;
            case ActionKind.LeftClick:
                made.Add($"Invoke-PageClick (Get-PageElement {Target(s)})");
                break;
            default:
                string button = s.Action switch { ActionKind.RightClick => "2 1", ActionKind.MiddleClick => "1 1", _ => "0 2" };
                made.Add($"Invoke-PagePointer (Get-PageElement {Target(s)}) {button}");
                break;
        }
        return made;
    }

    // ------------------------------------------------------------------ what was typed

    /// <summary>The next step says what was typed into the field that this one clicks.</summary>
    private static bool Follows(RecordedStep s, RecordedStep? next) => next is { Action: ActionKind.TypeText } && next.ProcessName == s.ProcessName
        && (next.TargetName == s.TargetName || s.Pointer is { } at && next.TargetBounds?.Contains(at) == true);

    private static void Typed(List<string> made, RecordedStep s, string command)
    {
        if (Password(s)) Untold(made, s, command);
        else if (s.Kept is { Kind: KeptTextKind.Typed } kept) made.Add($"{command} $field {QuoteText(kept.Text)}      # this replaces everything in the field");
        else made.AddRange(new[] { "# TODO: what was typed here was not kept. Write it in:", $"# {command} $field 'the text'" });
    }

    private static void Untold(List<string> made, RecordedStep s, string command) => made.AddRange(Password(s)
        ? new[] { "# TODO: a password goes here. Ask for it when the script runs, and never write it into this file:", $"# {command} $field (New-Object Net.NetworkCredential '', (Read-Host 'Password' -AsSecureString)).Password" }
        : new[] { "# TODO: typed text was not kept. If something is typed here:", $"# {command} $field 'the text'" });

    // ------------------------------------------------------------------ what was recorded

    private static bool Named(RecordedStep s) => s.TargetName is { Length: > 0 };
    /// <summary>A text field without a label can still be found: it is the first of its kind.</summary>
    private static bool Known(RecordedStep s) => Named(s) || TextField(s);
    private static bool TextField(RecordedStep s) => s.TargetControlType is "edit" or "text box" or "textbox" or "document" || s.InspectionNote is TargetNamePolicy.EditableNote or TargetNamePolicy.PasswordNote;
    private static bool Password(RecordedStep s) => s.InspectionNote is TargetNamePolicy.PasswordNote or TargetNamePolicy.SecretNote;
    private static string Target(RecordedStep s) => Quote(s.TargetName ?? "") + (s.TargetControlType is { Length: > 0 } kind ? " " + Quote(kind) : "");
    private static string Places(RecordedStep s) => s.Pointer is { } p
        ? $" (it was at {p.X.ToString(CultureInfo.InvariantCulture)}, {p.Y.ToString(CultureInfo.InvariantCulture)} on the screen{(s.DragEndPoint is { } to ? $", and went to {to.X.ToString(CultureInfo.InvariantCulture)}, {to.Y.ToString(CultureInfo.InvariantCulture)}" : "")})" : "";

    /// <param name="keys">For a window the keys by their places on a US keyboard, because it is sent their numbers; for a page the signs it is to see.</param>
    private static void Keys(List<string> made, RecordedStep s, string? keys, string command, Func<int, string> written, Func<string, int?> code)
    {
        // Keys pressed one after the other ("Ctrl+K, Ctrl+C") are sent one after the other.
        var presses = KeyStrokes.Groups(keys).Select(g => g.Select(code).ToList()).ToList();
        if (presses.Count == 0 || presses.Any(p => p.Count == 0 || p.Any(k => k is null))) { made.Add("# TODO: press " + Remark(s.KeyChord ?? "the key")); return; }
        string line = string.Join("; ", presses.Select(p => $"{command} {string.Join(", ", p.Select(k => written(k!.Value)))}")), remark = Remark(StepText.Keys(s));
        made.Add(s.RepeatCount > 1 ? $"foreach ($n in 1..{s.RepeatCount.ToString(CultureInfo.InvariantCulture)}) {{ {line} }}      # {remark}" : $"{line}      # {remark}");
    }

    private static readonly Dictionary<string, int> KeyCodes = Enumerable.Range(1, 254).Where(vk => vk is not KeyNames.VK_RWIN).Select(vk => (Name: KeyNames.Name(vk), vk))
        .Where(k => !k.Name.StartsWith("Key 0x", StringComparison.Ordinal)).GroupBy(k => k.Name, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.First().vk, StringComparer.OrdinalIgnoreCase);

    internal static int? KeyCode(string name) => name.ToLowerInvariant() switch
    {
        "ctrl" => KeyNames.VK_CONTROL, "shift" => KeyNames.VK_SHIFT, "alt" => KeyNames.VK_MENU, "win" => KeyNames.VK_LWIN, "num plus" => 0x6B, "comma" => 0xBC,
        _ => KeyCodes.TryGetValue(name, out var vk) ? vk : null,
    };

    /// <summary>The number the WebDriver standard gives to a key that is not a letter; a letter or sign is itself.</summary>
    internal static int? PageKeyCode(string name) => name.ToLowerInvariant() switch
    {
        "ctrl" => 0xE009, "shift" => 0xE008, "alt" => 0xE00A, "win" or "windows" => 0xE03D, "enter" => 0xE007, "tab" => 0xE004, "esc" => 0xE00C, "backspace" => 0xE003, "space" => 0x20,
        "page up" => 0xE00E, "page down" => 0xE00F, "end" => 0xE010, "home" => 0xE011, "left" => 0xE012, "up" => 0xE013, "right" => 0xE014, "down" => 0xE015,
        "insert" => 0xE016, "delete" => 0xE017, "comma" => ',', "num plus" => 0xE025, "num *" => 0xE024, "num -" => 0xE027, "num ." => 0xE028, "num /" => 0xE029,
        var n when n.StartsWith("num ", StringComparison.Ordinal) && int.TryParse(n.AsSpan(4), NumberStyles.None, CultureInfo.InvariantCulture, out var digit) && digit < 10 => 0xE01A + digit,
        var n when n.Length is 2 or 3 && n[0] == 'f' && int.TryParse(n.AsSpan(1), NumberStyles.None, CultureInfo.InvariantCulture, out var f) && f is >= 1 and <= 12 => 0xE030 + f,
        var n when n.Length == 1 && n[0] is > ' ' and (< '\uD800' or > '\uF8FF') && !char.IsControl(n[0]) => n[0],
        _ => null,
    };

    // ------------------------------------------------------------------ captured text in a script

    /// <summary>A text in single quotes. The shell takes four other signs for a single quote too, so each of them is doubled.</summary>
    internal static string Quote(string text)
    {
        var sb = new StringBuilder("'");
        foreach (var c in text)
        {
            if (char.IsControl(c)) { sb.Append(' '); continue; }
            sb.Append(c);
            if (c is '\'' or '\u2018' or '\u2019' or '\u201A' or '\u201B') sb.Append(c);
        }
        return sb.Append('\'').ToString();
    }

    /// <summary>A text with its lines and tabs: each piece in quotes, with the codes for what is between them.</summary>
    internal static string QuoteText(string text)
    {
        var lines = text.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n')
            .Select(l => l.Contains('\t') ? "(" + string.Join(" + \"`t\" + ", l.Split('\t').Select(Quote)) + ")" : Quote(l)).ToList();
        return lines.Count == 1 ? lines[0] : "(@(" + string.Join(", ", lines) + ") -join \"`r`n\")";
    }

    /// <summary>A text for a comment: one line, and nothing that could end a block of comments.</summary>
    internal static string Remark(string text)
    {
        var sb = new StringBuilder(text.Length);
        foreach (var c in text) sb.Append(char.IsControl(c) || c is '\u0085' or '\u2028' or '\u2029' ? ' ' : c);
        return sb.ToString().Replace("#>", "# >", StringComparison.Ordinal).Replace("<#", "< #", StringComparison.Ordinal).Trim();
    }

    private static string Normal(string script) => script.Replace("\r\n", "\n", StringComparison.Ordinal).Replace("\n", "\r\n", StringComparison.Ordinal);

    // ------------------------------------------------------------------ what every draft begins with

    private const string Shared = """

        Set-StrictMode -Version 2.0
        $ErrorActionPreference = 'Stop'

        # ------------------------------------------------------------------ helpers

        # Says what a step does, and does it when the script was started with -Run.
        function Step([int] $Number, [string] $What, [scriptblock] $Do) {
            if ($Number -lt $From -or $Number -gt $To) { return }
            Write-Host ('{0,3}  {1}' -f $Number, $What)
            if ($Run) { & $Do }
        }

        # Looks again and again until something is there, for as long as -Wait says.
        function Wait-For([string] $What, [scriptblock] $Look) {
            $end = (Get-Date).AddSeconds($Wait)
            do {
                $found = & $Look
                if ($found) { return $found }
                Start-Sleep -Milliseconds 200
            } while ((Get-Date) -lt $end)
            throw "Not there after $Wait seconds: $What"
        }

        """;

    private const string Desktop = """

        if ($Run) {
            Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes, WindowsBase
            Add-Type -Namespace Draft -Name Input -MemberDefinition @'
        [DllImport("user32.dll")] public static extern bool SetCursorPos(int x, int y);
        [DllImport("user32.dll")] public static extern void mouse_event(uint what, int x, int y, int amount, System.UIntPtr extra);
        [DllImport("user32.dll")] public static extern void keybd_event(byte key, byte scan, uint what, System.UIntPtr extra);
        [DllImport("user32.dll")] public static extern bool SetForegroundWindow(System.IntPtr window);
        [DllImport("user32.dll")] public static extern bool SetProcessDPIAware();
        '@
            # Places on the screen are counted in its real pixels.
            [Draft.Input]::SetProcessDPIAware() | Out-Null
        }

        # A program's window: the one with this title, or after three seconds any window of the program.
        function Get-AppWindow([string] $Program, [string] $Title) {
            $since = Get-Date
            Wait-For "a window of '$Program' called '$Title'" {
                $windows = @([Windows.Automation.AutomationElement]::RootElement.FindAll('Children', [Windows.Automation.Condition]::TrueCondition))
                $named = @($windows | Where-Object { $_.Current.Name -eq $Title })
                if ($Title -and $named.Count) { return $named[0] }
                if (((Get-Date) - $since).TotalSeconds -lt 3 -or -not $Program) { return }
                $ids = @(Get-Process -Name $Program -ErrorAction SilentlyContinue | ForEach-Object { $_.Id })
                $windows | Where-Object { $ids -contains $_.Current.ProcessId -and $_.Current.Name } | Select-Object -First 1
            }
        }

        # An element by its name and its kind ('button', 'list item'); by its name alone when none has both. Menus and
        # lists open in windows of their own, so the program's other windows are looked through too.
        function Get-Element($Window, [string] $Name, [string] $Kind) {
            $type = [Windows.Automation.AutomationElement]
            $conditions = @()
            if ($Kind) { $conditions += New-Object Windows.Automation.PropertyCondition $type::LocalizedControlTypeProperty, $Kind }
            if ($Name) { $conditions += New-Object Windows.Automation.PropertyCondition $type::NameProperty, $Name }
            $looks = @()
            if ($conditions.Count -eq 2) { $looks += New-Object Windows.Automation.AndCondition $conditions }
            if ($conditions.Count) { $looks += $conditions[-1] }
            $same = New-Object Windows.Automation.PropertyCondition $type::ProcessIdProperty, $Window.Current.ProcessId
            Wait-For "'$Name' $Kind" {
                foreach ($look in $looks) {
                    foreach ($place in @($Window) + @($type::RootElement.FindAll('Children', $same))) {
                        $found = $place.FindFirst('Descendants', $look)
                        if ($found) { return $found }
                    }
                }
            }
        }

        # Does what a click on the element would do, without the mouse where the element allows it.
        function Invoke-Element($Element) {
            $pattern = $null
            try {
                if ($Element.TryGetCurrentPattern([Windows.Automation.InvokePattern]::Pattern, [ref] $pattern)) { $pattern.Invoke(); return }
                if ($Element.TryGetCurrentPattern([Windows.Automation.TogglePattern]::Pattern, [ref] $pattern)) { $pattern.Toggle(); return }
                if ($Element.TryGetCurrentPattern([Windows.Automation.SelectionItemPattern]::Pattern, [ref] $pattern)) { $pattern.Select(); return }
                if ($Element.TryGetCurrentPattern([Windows.Automation.ExpandCollapsePattern]::Pattern, [ref] $pattern)) { $pattern.Expand(); return }
            }
            catch [InvalidOperationException], [ComponentModel.Win32Exception] { }   # some elements offer this and then refuse it
            Invoke-Mouse $Element Left 1
        }

        # The middle of an element on the screen, with its window in front.
        function Get-Middle($Element) {
            $top = $Element
            $walker = [Windows.Automation.TreeWalker]::ControlViewWalker
            while (($up = $walker.GetParent($top)) -and $up -ne [Windows.Automation.AutomationElement]::RootElement) { $top = $up }
            if ($top.Current.NativeWindowHandle) { [Draft.Input]::SetForegroundWindow([IntPtr] $top.Current.NativeWindowHandle) | Out-Null; Start-Sleep -Milliseconds 150 }
            $area = $Element.Current.BoundingRectangle
            if ($area.IsEmpty) { throw "The element '$($Element.Current.Name)' is not on the screen." }
            , @([int] ($area.X + $area.Width / 2), [int] ($area.Y + $area.Height / 2))
        }

        $Buttons = @{ Left = 0x2, 0x4; Right = 0x8, 0x10; Middle = 0x20, 0x40 }

        function Invoke-Mouse($Element, [string] $Button, [int] $Times) {
            $place = Get-Middle $Element
            [Draft.Input]::SetCursorPos($place[0], $place[1]) | Out-Null
            foreach ($n in 1..$Times) { foreach ($what in $Buttons[$Button]) { [Draft.Input]::mouse_event($what, 0, 0, 0, [UIntPtr]::Zero) } }
            Start-Sleep -Milliseconds 150
        }

        function Invoke-Drag($Element, $Onto) {
            $a = Get-Middle $Element
            $b = Get-Middle $Onto
            [Draft.Input]::SetCursorPos($a[0], $a[1]) | Out-Null
            [Draft.Input]::mouse_event(0x2, 0, 0, 0, [UIntPtr]::Zero)
            foreach ($n in 1..20) {
                [Draft.Input]::SetCursorPos($a[0] + ($b[0] - $a[0]) * $n / 20, $a[1] + ($b[1] - $a[1]) * $n / 20) | Out-Null
                Start-Sleep -Milliseconds 15
            }
            [Draft.Input]::mouse_event(0x4, 0, 0, 0, [UIntPtr]::Zero)
        }

        # Turns the wheel over a window: up for a number above 0, down for one below it.
        function Invoke-Wheel($Window, [int] $Notches) {
            $place = Get-Middle $Window
            [Draft.Input]::SetCursorPos($place[0], $place[1]) | Out-Null
            foreach ($n in 1..[Math]::Abs($Notches)) { [Draft.Input]::mouse_event(0x800, 0, 0, 120 * [Math]::Sign($Notches), [UIntPtr]::Zero); Start-Sleep -Milliseconds 40 }
        }

        # Puts text into a field, in place of what is there.
        function Set-Text($Element, [string] $Text) {
            $pattern = $null
            if (-not $Element.TryGetCurrentPattern([Windows.Automation.ValuePattern]::Pattern, [ref] $pattern)) { throw 'This field does not take text from a script.' }
            $pattern.SetValue($Text)
        }

        # Presses keys together, by their numbers, in the window in front.
        function Send-Keys([byte[]] $Keys) {
            if ($window.Current.NativeWindowHandle) { [Draft.Input]::SetForegroundWindow([IntPtr] $window.Current.NativeWindowHandle) | Out-Null; Start-Sleep -Milliseconds 150 }
            foreach ($key in $Keys) { [Draft.Input]::keybd_event($key, 0, 0, [UIntPtr]::Zero) }
            [array]::Reverse($Keys)
            foreach ($key in $Keys) { [Draft.Input]::keybd_event($key, 0, 2, [UIntPtr]::Zero) }
            Start-Sleep -Milliseconds 150
        }

        """;

    private const string Web = """

        $Session = $null

        function Invoke-Driver([string] $Method, [string] $Path, $Body = @{}) {
            $call = @{ Method = $Method; Uri = $Driver.TrimEnd('/') + $Path; TimeoutSec = 90 }
            if ($Method -eq 'Post') {
                $call.Body = [Text.Encoding]::UTF8.GetBytes((ConvertTo-Json $Body -Depth 10 -Compress))
                $call.ContentType = 'application/json; charset=utf-8'
            }
            (Invoke-RestMethod @call).value
        }

        # Opens a page; the first one opens the browser.
        function Open-Page([string] $Address) {
            if (-not $script:Session) { $script:Session = (Invoke-Driver Post '/session' @{ capabilities = @{ alwaysMatch = @{} } }).sessionId }
            Invoke-Driver Post "/session/$Session/url" @{ url = $Address } | Out-Null
        }

        function Wait-Page([string] $Address) {
            Wait-For "the page $Address" { (Invoke-Driver Get "/session/$Session/url") -like "*$([Management.Automation.WildcardPattern]::Escape($Address))*" } | Out-Null
        }

        # A text inside an XPath: with both kinds of quotes in it, it is put together from parts.
        function Get-PathText([string] $Text) {
            if (-not $Text.Contains('"')) { return '"' + $Text + '"' }
            'concat("' + ($Text -replace '"', '", ''"'', "') + '")'
        }

        # An element of the page by the name it shows or tells a screen reader, and by its kind.
        function Get-PageElement([string] $Name, [string] $Kind) {
            $text = Get-PathText $Name
            $is = switch -Regex ($Kind) {
                'radio' { '(self::input[@type="radio"] or @role="radio")'; break }
                'button' { '(self::button or self::summary or @role="button" or self::input[@type="submit" or @type="button" or @type="reset"])'; break }
                'link' { '(self::a or @role="link")'; break }
                'check ?box|switch' { '(self::input[@type="checkbox"] or @role="checkbox" or @role="switch")'; break }
                'edit|text ?box|document' { '(self::input or self::textarea or @contenteditable="true" or @role="textbox" or @role="searchbox")'; break }
                'combo' { '(self::select or @role="combobox")'; break }
                'menu item' { '(@role="menuitem" or @role="menuitemcheckbox" or @role="menuitemradio" or self::a or self::button)'; break }
                'tab item' { '(@role="tab" or self::a or self::button)'; break }
                'image|graphic' { '(self::img or @role="img")'; break }
                default { 'true()' }
            }
            $named = "(normalize-space(.)=$text or @aria-label=$text or @title=$text or @alt=$text or @value=$text or @placeholder=$text or .//img[@alt=$text] or @id=//label[normalize-space(.)=$text]/@for or ancestor::label[normalize-space(.)=$text])"
            if (-not $Name) { $named = 'true()' }
            # The last one is the innermost: a word on a button is also a word of everything around it.
            $paths = "(//body//*[$is and $named])", "(//body//*[$named])"
            $found = Wait-For "'$Name' $Kind" {
                foreach ($path in $paths) {
                    $all = @(Invoke-Driver Post "/session/$Session/elements" @{ using = 'xpath'; value = $path })
                    if ($all.Count -and $all[0]) { if ($Name) { return $all[-1] } else { return $all[0] } }
                }
            }
            $found.'element-6066-11e4-a52e-4f735466cecf'
        }

        function Invoke-PageClick([string] $Element) { Invoke-Driver Post "/session/$Session/element/$Element/click" | Out-Null }

        function Set-PageText([string] $Element, [string] $Text) {
            Invoke-Driver Post "/session/$Session/element/$Element/clear" | Out-Null
            Invoke-Driver Post "/session/$Session/element/$Element/value" @{ text = $Text } | Out-Null
        }

        function Invoke-PageActions($Actions) { Invoke-Driver Post "/session/$Session/actions" @{ actions = @($Actions) } | Out-Null }

        function Get-PageMove([string] $Element) { @{ type = 'pointerMove'; duration = 200; x = 0; y = 0; origin = @{ 'element-6066-11e4-a52e-4f735466cecf' = $Element } } }

        # Buttons are 0 (left), 1 (middle) and 2 (right).
        function Invoke-PagePointer([string] $Element, [int] $Button, [int] $Times) {
            $moves = @(Get-PageMove $Element)
            foreach ($n in 1..$Times) { $moves += @{ type = 'pointerDown'; button = $Button }, @{ type = 'pointerUp'; button = $Button } }
            Invoke-PageActions @{ type = 'pointer'; id = 'mouse'; actions = $moves }
        }

        function Invoke-PageDrag([string] $Element, [string] $Onto) {
            Invoke-PageActions @{ type = 'pointer'; id = 'mouse'; actions = @((Get-PageMove $Element), @{ type = 'pointerDown'; button = 0 }, (Get-PageMove $Onto), @{ type = 'pointerUp'; button = 0 }) }
        }

        # Turns the wheel: down for a number above 0, up for one below it.
        function Invoke-PageWheel([int] $Notches) {
            Invoke-PageActions @{ type = 'wheel'; id = 'wheel'; actions = @(@{ type = 'scroll'; duration = 200; x = 200; y = 200; deltaX = 0; deltaY = 100 * $Notches }) }
        }

        # Presses keys together, by the numbers the standard gives them.
        function Send-PageKeys([int[]] $Keys) {
            $moves = @($Keys | ForEach-Object { @{ type = 'keyDown'; value = [string] [char] $_ } })
            [array]::Reverse($Keys)
            $moves += @($Keys | ForEach-Object { @{ type = 'keyUp'; value = [string] [char] $_ } })
            Invoke-PageActions @{ type = 'key'; id = 'keys'; actions = $moves }
        }

        """;
}
