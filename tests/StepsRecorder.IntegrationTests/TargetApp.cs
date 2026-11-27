using System.Diagnostics;
using System.Windows.Automation;

namespace StepsRecorder.IntegrationTests;

/// <summary>
/// A separate process with a known, accessible UI (a Windows Forms window with a button), used as the
/// "application being recorded". It is started with PowerShell so no extra project is needed.
/// </summary>
internal sealed class TargetApp : IDisposable
{
    public const string WindowTitle = "SR Integration Target";
    public const string ButtonText = "Integration Save";

    private readonly Process _process;

    private TargetApp(Process process, AutomationElement window, AutomationElement button)
    {
        _process = process;
        Window = window;
        Button = button;
    }

    public AutomationElement Window { get; }
    public AutomationElement Button { get; }
    public int ProcessId => _process.Id;

    public static TargetApp Start()
    {
        const string script =
            "Add-Type -AssemblyName System.Windows.Forms;" +
            "$f = New-Object System.Windows.Forms.Form; $f.Text = '" + WindowTitle + "'; $f.Width = 420; $f.Height = 220;" +
            "$f.StartPosition = 'Manual'; $f.Left = 120; $f.Top = 120; $f.TopMost = $true;" +
            "$b = New-Object System.Windows.Forms.Button; $b.Text = '" + ButtonText + "'; $b.Left = 40; $b.Top = 40; $b.Width = 200; $b.Height = 50;" +
            "$f.Controls.Add($b);" +
            "$p = New-Object System.Windows.Forms.TextBox; $p.Name = 'PasswordBox'; $p.UseSystemPasswordChar = $true; $p.Text = 'hunter2'; $p.Left = 40; $p.Top = 100; $p.Width = 200; $f.Controls.Add($p);" +
            "$t = New-Object System.Windows.Forms.TextBox; $t.Name = 'LeakyBox'; $t.Text = 'typed secret'; $t.AccessibleName = 'typed secret'; $t.Left = 40; $t.Top = 130; $t.Width = 200; $f.Controls.Add($t);" +
            "[void]$f.ShowDialog()";
        var exe = File.Exists(@"C:\Program Files\PowerShell\7\pwsh.exe") ? @"C:\Program Files\PowerShell\7\pwsh.exe" : "powershell.exe";
        var psi = new ProcessStartInfo(exe, $"-NoProfile -NonInteractive -Command \"{script}\"")
        {
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        var p = Process.Start(psi)!;
        var sw = Stopwatch.StartNew();
        while (sw.Elapsed < TimeSpan.FromSeconds(30))
        {
            var window = AutomationElement.RootElement.FindFirst(TreeScope.Children,
                new PropertyCondition(AutomationElement.NameProperty, WindowTitle));
            var button = window?.FindFirst(TreeScope.Descendants, new PropertyCondition(AutomationElement.NameProperty, ButtonText));
            if (button is not null) return new TargetApp(p, window!, button);
            Thread.Sleep(200);
        }
        try { p.Kill(entireProcessTree: true); } catch { }
        throw new InvalidOperationException("The integration target window did not appear.");
    }

    public void Dispose()
    {
        try { _process.Kill(entireProcessTree: true); } catch { /* already gone */ }
        _process.Dispose();
    }
}
