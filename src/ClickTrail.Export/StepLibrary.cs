using ClickTrail.Core.Model;
using ClickTrail.Core.Storage;
using ClickTrail.Core.Text;
using static ClickTrail.Core.Text.AppWords;

namespace ClickTrail.Export;

/// <summary>Steps that were kept under a name.</summary>
/// <param name="File">The project that holds them.</param>
/// <param name="Changed">When they were last changed.</param>
/// <param name="Texts">What each step says.</param>
public sealed record KeptSteps(string Name, string File, int Pictures, DateTime Changed, IReadOnlyList<string> Texts)
{
    public int Steps => Texts.Count;

    /// <summary>"4 steps, 3 pictures".</summary>
    public string Size => T(Steps, "1 step", $"{Steps} steps") + (Pictures == 0 ? "" : ", " + T(Pictures, "1 picture", $"{Pictures} pictures"));
    /// <summary>What a screen reader says.</summary>
    public override string ToString() => $"{Name}, {Size}";
}

/// <summary>
/// The step library: steps that come back in many guides, such as signing in or opening a program, kept once and put into
/// each of them. It is a folder of ordinary projects, so it can be shared and copied, and each of them can be opened and
/// changed like any other guide.
/// </summary>
public sealed class StepLibrary
{
    /// <param name="folder">Where they are kept; null for the usual folder.</param>
    public StepLibrary(string? folder = null) => Folder = string.IsNullOrWhiteSpace(folder) ? AppPaths.StepLibrary : Path.GetFullPath(folder.Trim());

    public string Folder { get; }

    /// <summary>What is kept, by name. <paramref name="unread"/> counts the files that could not be read.</summary>
    public IReadOnlyList<KeptSteps> List(out int unread)
    {
        unread = 0;
        var kept = new List<KeptSteps>();
        if (!Directory.Exists(Folder)) return kept;
        foreach (var file in Directory.EnumerateFiles(Folder, "*" + ProjectFile.Extension))
        {
            if (TryRead(file) is { } k) kept.Add(k);
            else unread++;
        }
        return kept.OrderBy(k => k.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
    }

    public IReadOnlyList<KeptSteps> List() => List(out _);

    /// <summary>Reads what a project holds; null when it cannot be read or has no steps.</summary>
    public static KeptSteps? TryRead(string file)
    {
        try
        {
            using var doc = ProjectFile.Open(file);
            var s = doc.Session;
            if (s.Steps.Count == 0) return null;
            // A file that was given another name goes by that one.
            string own = Path.GetFileNameWithoutExtension(file), title = s.Title ?? "";
            return new KeptSteps(title.Length > 0 && ExportNaming.SafeName(title).Equals(own, StringComparison.OrdinalIgnoreCase) ? title : own,
                Path.GetFullPath(file), s.Steps.Count(x => x.HasScreenshot), File.GetLastWriteTime(file), s.Steps.Select(x => x.Description).ToList());
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException) { return null; }
    }

    /// <summary>The steps kept under a name, or null.</summary>
    public KeptSteps? Find(string name) => List().FirstOrDefault(k => k.Name.Equals(name.Trim(), StringComparison.CurrentCultureIgnoreCase));

    /// <summary>Where steps with this name are kept.</summary>
    public string FileOf(string name) => Path.Combine(Folder, ExportNaming.SafeName(UntrustedText.SingleLine(name, 80)) + ProjectFile.Extension);

    /// <summary>
    /// Keeps steps of a guide under a name, with their pictures as they are now. Steps that are left out of the guide's
    /// documents are left out here too.
    /// </summary>
    /// <param name="picture">Gives the file with a step's picture.</param>
    /// <param name="overwrite">Whether steps already kept under this name are replaced.</param>
    public KeptSteps Keep(RecordingSession session, IReadOnlyCollection<int> numbers, string name, Func<RecordedStep, string?> picture, bool overwrite = false)
    {
        var title = UntrustedText.SingleLine(name, 80) ?? "";
        if (title.Length == 0) throw new ArgumentException("Give the steps a name.");
        var steps = session.Steps.Where(s => numbers.Contains(s.Number) && !s.ExcludeFromExport).ToList();
        if (steps.Count == 0) throw new ArgumentException(numbers.Count == 0 ? "Choose at least one step." : "These steps are left out of the guide, so there is nothing to keep.");
        var path = FileOf(title);
        if (File.Exists(path) && !overwrite) throw new IOException(T($"The library already has steps named “{title}”."));

        var kept = new RecordingSession { Id = Guid.NewGuid(), StartedAt = steps[0].Timestamp, EndedAt = steps[^1].Timestamp, Title = title, Language = session.Language };
        var pictures = new Dictionary<int, string>();
        foreach (var step in steps)
        {
            var copy = step.Clone();
            copy.Number = kept.Steps.Count + 1;
            copy.Elapsed = step.Elapsed - steps[0].Elapsed;
            if (step.HasScreenshot && picture(step) is { } file) pictures[copy.Number] = file;
            kept.Steps.Add(copy);
        }
        Directory.CreateDirectory(Folder);
        ResilientIO.WriteAtomic(path, s => ProjectFile.Write(s, kept, pictures));
        return TryRead(path) ?? throw new IOException(T("The kept steps could not be read again."));
    }
}
