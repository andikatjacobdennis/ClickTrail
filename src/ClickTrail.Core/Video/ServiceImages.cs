namespace ClickTrail.Core.Video;

/// <summary>What one step does to an image and its containers, by the lines of its file and the places of the containers (−1: none).</summary>
/// <param name="Cached">Lines whose layers are taken as they are, because nothing before them has changed.</param>
/// <param name="Builds">Lines that are built now, in order.</param>
/// <param name="Seconds">How long that takes.</param>
/// <param name="New">A build begins with this step (else it goes on with the one before).</param>
/// <param name="Ends">The build is done after it.</param>
/// <param name="Version">How many different images have been built by then.</param>
/// <param name="Clash">Why the container that is started does not run.</param>
internal sealed record ImageBeat(IReadOnlyList<int> Cached, IReadOnlyList<int> Builds, double Seconds, bool New, bool Ends, int Version, int Changed, int Start, int Stop, string? Clash);

/// <summary>
/// Builds an image as it is built in truth: line by line from the top of its file. A layer that is there is used again as long as
/// neither its own line nor one before it has changed; a container runs from the image as it was when it was started.
/// </summary>
internal static class ImageBuilds
{
    private static readonly string[] Layers = { "FROM", "RUN", "COPY", "ADD" };
    private static readonly string[] Settings = { "ENV", "EXPOSE", "CMD", "ENTRYPOINT", "WORKDIR", "USER", "LABEL", "ARG", "VOLUME", "HEALTHCHECK", "SHELL", "STOPSIGNAL" };

    /// <summary>The word a line starts with.</summary>
    public static string Word(string? line) => (line ?? "").Trim().Split(' ', '\t')[0].ToUpperInvariant();
    public static bool Known(string? line) => Layers.Contains(Word(line)) || Settings.Contains(Word(line));
    /// <summary>It puts files in the image; the others only say how it is run.</summary>
    public static bool MakesLayer(string? line) => Layers.Contains(Word(line));
    public static string Words => string.Join(", ", Layers.Concat(Settings.Take(7)));

    private static string Plain(string? text) => string.Join(' ', (text ?? "").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));

    /// <summary>The line that is meant: by its whole text, or by its start when only one line starts so; −1 when it is not there, −2 when several could be meant.</summary>
    public static int Find(ServiceImage image, string? text)
    {
        string wanted = Plain(text);
        if (wanted.Length == 0) return -1;
        var lines = image.Layers.Select(l => Plain(l.Text)).ToList();
        int whole = lines.FindIndex(l => l.Equals(wanted, StringComparison.OrdinalIgnoreCase));
        if (whole >= 0) return whole;
        var starts = Enumerable.Range(0, lines.Count).Where(i => lines[i].StartsWith(wanted, StringComparison.OrdinalIgnoreCase)).ToList();
        return starts.Count == 1 ? starts[0] : starts.Count > 1 ? -2 : -1;
    }

    /// <summary>The port outside and the one inside: "8080:80", or one for both; null when it is not a port.</summary>
    public static (int Out, int In)? Port(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        var parts = text.Split(':');
        if (parts.Length > 2 || parts.Any(p => !int.TryParse(p.Trim(), System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out int one) || one is < 1 or > 65535)) return null;
        var (first, last) = (int.Parse(parts[0], System.Globalization.CultureInfo.InvariantCulture), int.Parse(parts[^1], System.Globalization.CultureInfo.InvariantCulture));
        return (first, last);
    }

    public static (IReadOnlyList<ImageBeat> Beats, IReadOnlyList<string> Problems) Follow(ServiceImage image, IReadOnlyList<ServiceStep> steps)
    {
        int n = image.Layers.Count, done = 0, at = 0, version = 0;
        bool whole = false, going = false, some = false;
        var runs = new bool[image.Containers.Count];
        var beats = new List<ImageBeat>();
        var problems = new List<string>();
        for (int k = 0; k < steps.Count; k++)
        {
            var step = steps[k];
            var cached = new List<int>();
            var builds = new List<int>();
            bool fresh = false, ends = false;
            int changed = -1, start = -1, stop = -1;
            string? clash = null;
            int Line(string text, string what)
            {
                int i = Find(image, text);
                if (i == -1) problems.Add($"step {k + 1}: \"{what}\" names \"{text}\", which is not a line of the image ({string.Join(", ", image.Layers.Select(l => $"\"{Plain(l.Text)}\""))}{(what == "build" ? ", or \"all\"" : "")}).");
                if (i == -2) problems.Add($"step {k + 1}: \"{what}\" says \"{text}\", and several lines start so: write the whole line.");
                return i;
            }
            int Named(string name, string what)
            {
                int i = image.Containers.FindIndex(c => string.Equals(c.Name?.Trim(), name.Trim(), StringComparison.OrdinalIgnoreCase));
                if (i < 0) problems.Add($"step {k + 1}: \"{what}\" names \"{name}\", which is not one of the \"containers\" ({(image.Containers.Count == 0 ? "there are none" : string.Join(", ", image.Containers.Select(c => $"\"{c.Name}\"")))}).");
                return i;
            }
            if (step.Change is { } change && Line(change, "change") is >= 0 and var line)
            {
                changed = line;
                if (done <= line) problems.Add($"step {k + 1} changes \"{Plain(image.Layers[line].Text)}\" before it is built: a step {{ \"build\": \"all\" }} comes first.");
                done = Math.Min(done, line);
                going = false;
            }
            if (step.Build is { } to && (ServicesFamily.All(to) ? n : Line(to, "build") + 1) is > 0 and var until)
            {
                fresh = !going;
                int from = fresh ? 0 : at;
                if (fresh) some = false;
                if (until <= from) problems.Add($"step {k + 1} builds \"{to}\", which is built by then: name a line further down, or \"all\".");
                for (int i = from; i < until; i++) (i < done ? cached : builds).Add(i);
                some |= builds.Count > 0;
                at = Math.Max(from, until);
                done = Math.Max(done, at);
                ends = at >= n;
                going = !ends;
                if (ends) { whole = true; if (some) version++; }
            }
            if (step.Stop is { } gone && Named(gone, "stop") is >= 0 and var stopped)
            {
                if (!runs[stopped]) problems.Add($"step {k + 1} stops \"{image.Containers[stopped].Name}\", which does not run by then.");
                runs[stopped] = false;
                stop = stopped;
            }
            if (step.Start is { } come && Named(come, "start") is >= 0 and var started)
            {
                if (!whole) problems.Add($"step {k + 1} starts \"{image.Containers[started].Name}\" before the image is built: a step {{ \"build\": \"all\" }} comes first.");
                else if (runs[started]) problems.Add($"step {k + 1} starts \"{image.Containers[started].Name}\", which runs already.");
                start = started;
                if (Port(image.Containers[started].Port) is { } port && Enumerable.Range(0, runs.Length).Any(i => i != started && runs[i] && Port(image.Containers[i].Port)?.Out == port.Out)) clash = $"port {port.Out} is taken";
                else runs[started] = true;
            }
            beats.Add(new ImageBeat(cached, builds, builds.Sum(i => image.Layers[i].Seconds ?? 0), fresh, ends, version, changed, start, stop, clash));
        }
        return (beats, problems);
    }
}
