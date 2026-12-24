using System.Globalization;

namespace ClickTrail.Presentation.Services;

/// <summary>
/// What a launch asks the running ClickTrail to do. Besides opening a project (double-click on a .ctrail file),
/// the options of the old step recorder that came with Windows are understood, so existing scripts keep working:
/// <c>/start</c>, <c>/stop</c>, <c>/output &lt;file&gt;</c>, <c>/sc 0|1</c>, <c>/maxsc &lt;n&gt;</c>, <c>/gui 0|1</c>.
/// <c>/edit [file]</c> opens the video editor, with a composition or a script.
/// </summary>
public sealed record InstanceArguments
{
    public string? OpenFile { get; init; }
    /// <summary>Open the video editor.</summary>
    public bool Edit { get; init; }
    /// <summary>What it opens; null for its start page.</summary>
    public string? EditFile { get; init; }
    public bool Start { get; init; }
    public bool Stop { get; init; }
    /// <summary>Where /stop saves the recording; the extension picks the format (.zip = web archive in a ZIP, as before).</summary>
    public string? Output { get; init; }
    public bool? ScreenCapture { get; init; }
    public int? MaxScreenshots { get; init; }
    /// <summary>False: keep the window hidden (the tray icon shows the recording).</summary>
    public bool? ShowWindow { get; init; }
    public IReadOnlyList<string> Problems { get; init; } = Array.Empty<string>();

    public bool IsEmpty => OpenFile is null && !Edit && !Start && !Stop && Output is null && ScreenCapture is null && MaxScreenshots is null && ShowWindow is null;

    /// <summary>Only the video editor was asked for, so the recording toolbar can stay away.</summary>
    public bool EditsOnly => Edit && this with { Edit = false, EditFile = null, Problems = Array.Empty<string>() } is { IsEmpty: true };

    public static InstanceArguments Parse(IReadOnlyList<string> args)
    {
        var r = new InstanceArguments();
        var problems = new List<string>();
        for (int i = 0; i < args.Count; i++)
        {
            var a = args[i];
            string? Next() => i + 1 < args.Count ? args[++i] : null;
            bool? Flag()
            {
                var v = Next();
                return v switch { "1" or "on" or "yes" or "true" => true, "0" or "off" or "no" or "false" => false, _ => null };
            }
            if (a.Length > 1 && (a[0] == '/' || a[0] == '-') && !a.Contains('\\') && !a.Contains(':'))
            {
                switch (a.TrimStart('/', '-').ToLowerInvariant())
                {
                    case "edit":
                        r = r with { Edit = true };
                        if (i + 1 < args.Count && !args[i + 1].StartsWith('/') && !args[i + 1].StartsWith('-'))
                        {
                            var file = Path.GetFullPath(Next()!);
                            if (Path.GetExtension(file).ToLowerInvariant() is ".json" or ".txt" or ".md") r = r with { EditFile = file };
                            else problems.Add(T($"/edit opens a composition (.json) or a script (.txt, .md), not {Path.GetFileName(file)}."));
                        }
                        break;
                    case "start": r = r with { Start = true }; break;
                    case "stop": r = r with { Stop = true }; break;
                    case "output":
                        var o = Next();
                        if (string.IsNullOrWhiteSpace(o)) problems.Add(T("/output needs a file name."));
                        else r = r with { Output = Path.GetFullPath(o) };
                        break;
                    case "sc":
                        var sc = Flag();
                        if (sc is null) problems.Add(T("/sc needs 0 or 1."));
                        else r = r with { ScreenCapture = sc };
                        break;
                    case "maxsc":
                        var n = Next();
                        if (int.TryParse(n, NumberStyles.Integer, CultureInfo.InvariantCulture, out int max) && max is >= 1 and <= 999)
                            r = r with { MaxScreenshots = max };
                        else problems.Add(T("/maxsc needs a number from 1 to 999."));
                        break;
                    case "gui":
                        var g = Flag();
                        if (g is null) problems.Add(T("/gui needs 0 or 1."));
                        else r = r with { ShowWindow = g };
                        break;
                    default: problems.Add(T($"Unknown option {a}.")); break;
                }
            }
            else if (r.OpenFile is null && a.EndsWith(".ctrail", StringComparison.OrdinalIgnoreCase))
            {
                r = r with { OpenFile = Path.GetFullPath(a) };
            }
            else
            {
                problems.Add(T($"Not understood: {a}"));
            }
        }
        if (r.Output is not null && !r.Stop) problems.Add(T("/output is used together with /stop."));
        return r with { Problems = problems };
    }
}
