using System.Globalization;
using System.Text.RegularExpressions;

namespace ClickTrail.Core.Video;

/// <summary>One call with two classes behind it: the call at the top, the two classes side by side under it, and what each gives.</summary>
internal static partial class EditorVersus
{
    // ------------------------------------------------------------------ what each gives

    /// <summary>"discount.Apply(1000, 2)": the method's name and what it is given; null when it is no call.</summary>
    internal static (string Method, IReadOnlyList<string> Given)? Read(string call)
    {
        var m = CallShape().Match(call.Trim());
        if (!m.Success) return null;
        string inside = m.Groups["given"].Value.Trim();
        return (m.Groups["name"].Value, inside.Length == 0 ? Array.Empty<string>() : inside.Split(',').Select(x => x.Trim()).ToList());
    }

    [GeneratedRegex(@"(?:^|[.\s=])(?<name>[A-Za-z_]\w*)\s*\((?<given>[^()]*)\)\s*;?$", RegexOptions.CultureInvariant)]
    private static partial Regex CallShape();

    private static CodeReader ReaderOf(EditorSide s) => new(new[] { new CodeText(s.Name, CodeReader.LanguageOf(s.Name, s.Language), Editors.Tidy(s.Code)) });

    /// <summary>What the call gives with this class behind it, when its method does no more than return one sum or one text; else null.</summary>
    internal static string? Work(EditorSide side, string call)
    {
        if (Read(call) is not var (name, given)) return null;
        if (ReaderOf(side).Methods.FirstOrDefault(m => m.Name == name) is not { } method) return null;
        string all = method.Whole(Editors.Tidy(side.Code));
        string? language = CodeReader.LanguageOf(side.Name, side.Language);
        // Behind the names it takes: its body in brackets, behind "=>", or behind the ":" of a language written by indentation.
        int after = Math.Max(0, all.IndexOf(')')), brace = all.IndexOf('{', after), arrow = all.IndexOf("=>", after, StringComparison.Ordinal);
        string body;
        if (language is "python" or "py")
        {
            int start = all.IndexOf(':', after);
            if (start < 0) return null;
            body = all[(start + 1)..].Trim();
        }
        else if (arrow > 0 && (brace < 0 || brace > arrow)) body = "return " + UpTo(all[(arrow + 2)..], ';').Trim();
        else if (brace > 0) body = UpTo(all[(brace + 1)..], '}').Trim();
        else return null;
        body = body.TrimEnd(';', ' ');
        if (!body.StartsWith("return ", StringComparison.Ordinal) || body.Contains(';', StringComparison.Ordinal)) return null;
        var names = EditorTruth.Parameters(all, language);
        return EditorTruth.Text(body[7..], n => names.IndexOf(n) is >= 0 and var i && i < given.Count ? EditorTruth.Value(given[i], _ => null, language) : null, language);
    }

    /// <summary>A text up to a sign that stands in no brackets of its own.</summary>
    private static string UpTo(string text, char sign)
    {
        int deep = 0;
        for (int i = 0; i < text.Length; i++)
        {
            if (deep == 0 && text[i] == sign) return text[..i];
            if (text[i] is '(' or '{' or '[') deep++;
            else if (text[i] is ')' or '}' or ']' && --deep < 0) return text[..i];
        }
        return text;
    }

    private static string Result(EditorSide side, string call) => side.Result ?? Work(side, call) ?? "";

    internal static IEnumerable<string> Problems(EditorSame same)
    {
        const string who = "\"editor\": \"same\": ";
        if (string.IsNullOrWhiteSpace(same.Call)) yield return who + "it needs the \"call\" (\"discount.Apply(1000)\").";
        else if (Read(same.Call) is null) yield return who + $"\"call\" \"{same.Call}\" is not a call: write it as \"discount.Apply(1000)\".";
        if (same.Two.Count != 2) { yield return who + "\"two\" holds the two classes: [{ name, code }, { name, code }]."; yield break; }
        for (int i = 0; i < 2; i++)
        {
            var side = same.Two[i];
            string which = side.Name.Length > 0 ? side.Name : i == 0 ? "the first class" : "the second class";
            if (string.IsNullOrWhiteSpace(side.Name)) yield return who + $"{which} needs a \"name\".";
            if (side.Code.All(string.IsNullOrWhiteSpace)) { yield return who + $"{which} needs its \"code\"."; continue; }
            if (side.Code.Count > 24) yield return who + $"{which} has {side.Code.Count} lines: show the class with its one method (24 at most).";
            if (Read(same.Call) is not var (method, _)) continue;
            if (ReaderOf(side).Methods.All(m => m.Name != method)) yield return who + $"{which} has no method \"{method}\".";
            else if (Work(side, same.Call) is { } worked) { if (side.Result is { } said && EditorTruth.Contradicts(said, worked)) yield return who + $"{which} gives {worked}, not \"{said}\": leave \"result\" out, it is worked out."; }
            else if (string.IsNullOrWhiteSpace(side.Result)) yield return who + $"what {which} gives cannot be worked out from its code: give it a \"result\".";
        }
    }

    internal static string Describe(EditorSame same) =>
        same.Two.Count == 2 ? $"The same call, {same.Call}, gives {Result(same.Two[0], same.Call)} with {same.Two[0].Name} behind it and {Result(same.Two[1], same.Call)} with {same.Two[1].Name}." : "";

    // ------------------------------------------------------------------ the picture

    internal static ScenePlan Plan(EditorSame same, PlanInput input)
    {
        bool tall = input.Tall;
        double w = tall ? 960 : 1600, wide = tall ? 960 : 780, gap = w - wide * 2;
        var codes = same.Two.Select(s => Editors.Tidy(s.Code)).ToList();
        int lines = codes.Max(c => c.Count), longest = codes.SelectMany(c => c).Select(l => l.Length).DefaultIfEmpty(1).Max();
        double size = Math.Min(27, Math.Min((wide - 60) / ((longest + 3.4) * FigureKit.CodeLetter), (tall ? 330 : 420) / (lines * FigureKit.CodeLine)));
        double codeH = lines * size * FigureKit.CodeLine + 42 + 32, resultH = 92, top = 176;
        double height = tall ? top + 2 * (codeH + 26 + resultH) + 60 : top + codeH + 40 + resultH + 4;
        var sheet = new FigureSheet(w, height);
        double callSize = Math.Min(32, (Math.Min(w, 1200) - 80) / (same.Call.Length * FigureKit.CodeLetter)), callW = same.Call.Length * callSize * FigureKit.CodeLetter + 64;
        sheet.Label(w / 2, 18, w - 40, "The same call", 24, "soft", "center", "semibold").Name = "same call";
        var call = sheet.Box(w / 2, 76, callW, 70, "", "window", "accent");
        (call.Corner, call.Shadow, call.Thick, call.Name) = (12, true, 2.5, "call");
        var words = sheet.Code(w / 2 - callW / 2 + 32, 76, callW, same.Call, CodeReader.LanguageOf(same.Two[0].Name, same.Two[0].Language) ?? "csharp", callSize).On(call);
        (words.Ink, words.Layer, words.H, words.Name) = ("#E2E8F0", 1, callSize * FigureKit.CodeLine, "call text");

        var steps = input.Steps(new Moment?[2], new[] { 2.4, 2.4 });
        double end = 0;
        for (int i = 0; i < 2; i++)
        {
            var side = same.Two[i];
            double left = tall ? 0 : i * (wide + gap), y = tall ? top + i * (codeH + 26 + resultH + 30) : top, t = steps[i];
            var window = sheet.CodeWindow(left, y, wide, codeH, codes[i], CodeReader.LanguageOf(side.Name, side.Language), side.Name, size, true, lines, longest);
            window.Window.Name = "side " + (i + 1);
            var result = sheet.Box(left + wide / 2, y + codeH + (tall ? 26 : 40) + resultH / 2, Math.Min(wide, 460), resultH, "", "head", "line");
            (result.Corner, result.Name) = (14, "result " + (i + 1));
            var gives = sheet.Label(result.X - result.W / 2 + 28, result.Y, 110, "gives", 26, "ink", "left").On(result);
            var value = sheet.Label(result.X + result.W / 2 - 28, result.Y, result.W - 160, "", 44, "ink", "right", "code").On(result);
            (gives.Layer, value.Layer, value.Name) = (1, 1, "gives " + (i + 1));
            // Down from the call into the class; the lines of its method are lit; what it gives comes out under it.
            var link = sheet.Link(call, window.Window, "elbow", "accent", 4);
            (link.FromSide, link.ToSide, link.Name, link.Layer) = (tall ? i == 0 ? "bottom" : "right" : "bottom", tall && i == 1 ? "right" : "top", "way " + (i + 1), tall ? 3 : 0);
            if (!tall) link.FromShift = i == 0 ? -0.35 : 0.35;
            link.Show(t, "draw", 0.6);
            window.Window.Paint(t + 0.5, edge: "accent", thick: 4);
            if (Read(same.Call) is var (name, _) && ReaderOf(side).Methods.FirstOrDefault(m => m.Name == name) is { } method)
            {
                // A softer light than usual, and bright numbers on it: every colour of the code has to read there.
                window.Mark(method.From - 1, method.To - 1, t + 0.6).Fade(t + 0.6, 0.16, 0.3);
                for (int l = 0; l < window.Lines.Count; l++)
                    if (l < method.From - 1 || l > method.To - 1) window.Lines[l].Fade(t + 0.6, 0.5);
                    else if (l < window.Numbers.Count) window.Numbers[l].Paint(t + 0.6, ink: "#E2E8F0");
            }
            var down = sheet.Link(window.Window, result, "straight", "accent", 4);
            (down.FromSide, down.ToSide, down.Name) = ("bottom", "top", "out " + (i + 1));
            down.Show(t + 1.1, "draw", 0.3);
            value.Say(t + 1.4, Result(side, same.Call), 0.3).Pulse(t + 1.4, 1.12);
            result.Paint(t + 1.4, "accent-soft", "accent", thick: 3);
            end = t + 2.0;
        }
        return new FigurePlan(sheet) { Steps = steps, End = end };
    }
}
