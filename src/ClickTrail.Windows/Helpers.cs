using System.Diagnostics;
using System.Text;

namespace ClickTrail.Windows;

/// <summary>
/// A second ClickTrail without a window that does one kind of work for this one and answers line by line. Parts that come from elsewhere can fail or stand still:
/// there, only the helper does.
/// </summary>
public static class Helpers
{
    /// <summary>ClickTrail's own program file; null when there is none to start, as in a test.</summary>
    public static string? Program { get; set; }

    /// <summary>Starts a helper: what it is asked, what it answers, and what ends it. Null when it cannot be started.</summary>
    /// <param name="command">The word that says which work it does.</param>
    internal static (TextWriter Asks, TextReader Answers, Action Stop)? Start(string program, string command)
    {
        try
        {
            var utf8 = new UTF8Encoding(false);
            var process = Process.Start(new ProcessStartInfo(program, command)
            {
                UseShellExecute = false, CreateNoWindow = true, RedirectStandardInput = true, RedirectStandardOutput = true, StandardInputEncoding = utf8, StandardOutputEncoding = utf8,
            });
            if (process is null) return null;
            return (process.StandardInput, process.StandardOutput, () =>
            {
                try { process.StandardInput.Close(); if (!process.WaitForExit(200)) process.Kill(); }
                catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception or IOException or NotSupportedException) { }
                process.Dispose();
            });
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException or IOException) { return null; }
    }

    /// <summary>The helper's own side: answers what it is asked on its input until that ends.</summary>
    /// <param name="serve">Answers each line that is asked.</param>
    public static int Serve(Func<TextReader, TextWriter, int> serve)
    {
        using var asked = new StreamReader(Console.OpenStandardInput(), new UTF8Encoding(false));
        using var told = new StreamWriter(Console.OpenStandardOutput(), new UTF8Encoding(false));
        return serve(asked, told);
    }
}
