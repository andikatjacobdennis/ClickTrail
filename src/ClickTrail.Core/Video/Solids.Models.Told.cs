using System.Globalization;
using System.Text;

namespace ClickTrail.Core.Video;

/// <summary>What is in a model file, in words: for the author who wants to name its parts in a scene.</summary>
public static class SolidModelTold
{
    /// <summary>The parts of a model with their names, sizes and pictures, and what else is in its file.</summary>
    /// <param name="path">The file.</param>
    /// <param name="up">Which way is up in it ("y" or "z"); without it, as is usual for its kind.</param>
    /// <param name="wrong">Why it cannot be read.</param>
    public static string? Of(string path, string? up, out string? wrong)
    {
        if (SolidModels.Open(path, up, out wrong) is not { } m) return null;
        var text = new StringBuilder();
        string name = Path.GetFileName(path);
        text.Append(CultureInfo.InvariantCulture, $"{name}: {m.Kind}, {Many(m.Parts.Count, "part")}, {Many(m.Triangles, "triangle")}, {Size(m.Low, m.High)} in the file's own measure; up is {m.Up}.\n");
        text.Append("Parts, by the names steps and labels use:\n");
        int wide = Math.Min(32, m.Parts.Max(p => p.Name.Length));
        foreach (var p in m.Parts)
        {
            text.Append("  ").Append(p.Name.PadRight(wide)).Append("  ").Append(Many(p.Triangles, "triangle")).Append(", ").Append(Size(p.Low, p.High));
            foreach (var colour in p.Pieces.Select(x => x.Material).Where(x => x.Picture is null).Select(x => x.Color).Distinct().Take(3)) text.Append(", ").Append(colour);
            foreach (var picture in p.Pieces.SelectMany(x => x.Material.Pictures).Distinct()) text.Append(", picture ").Append(picture.Name);
            text.Append('\n');
        }
        foreach (var (group, parts) in m.Groups.Where(g => g.Value.Count > 1))
            text.Append("  ").Append(group.PadRight(wide)).Append("  ").Append(parts.Count == m.Parts.Count ? "all of them" : "together: " + string.Join(", ", parts.Take(12).Select(k => m.Parts[k].Name)) + (parts.Count > 12 ? $" and {parts.Count - 12} more" : "")).Append('\n');
        var pictures = m.Pictures.ToList();
        text.Append(pictures.Count == 0 ? "Pictures: none.\n" : $"Pictures: {string.Join(", ", pictures.Select(p => $"{p.Name} ({Math.Max(1, p.Bytes().Length / 1024):N0} KB)"))}.\n");
        if (m.Skeleton is { } bones) text.Append(CultureInfo.InvariantCulture, $"Joints: {string.Join(", ", bones.Joints.Take(40).Select(j => j.Name))}{(bones.Joints.Count > 40 ? $" and {bones.Joints.Count - 40} more" : "")}. The model is shown as it stands in the file.\n");
        if (m.Motions.Count > 0) text.Append(CultureInfo.InvariantCulture, $"Movements in the file: {string.Join(", ", m.Motions.Select(x => $"{x.Name} ({x.Seconds:0.#} s)"))}.\n");
        foreach (var note in m.Notes) text.Append("Not shown: ").Append(note).Append('\n');
        var part = m.Parts[m.Parts.Count / 2].Name;
        string stem = Path.GetFileNameWithoutExtension(path);
        text.Append(CultureInfo.InvariantCulture, $"In a scene of the kind \"solid\": {{ \"shape\": \"model\", \"file\": \"{name}\", \"name\": \"{stem}\" }}, with steps such as {{ \"lit\": \"{part}\" }}");
        if (m.Parts.Count > 1) text.Append(CultureInfo.InvariantCulture, $" and {{ \"explode\": {{ \"{stem}\": 1 }} }}");
        if (m.Skeleton is not null) text.Append(CultureInfo.InvariantCulture, $". With its joints it can be a character too: \"characters\": {{ \"{stem}\": {{ \"rig\": \"{name}\" }} }} (see the guide's page \"characters-3d\")");
        return text.Append('.').ToString();
    }

    private static string Many(int n, string what) => string.Create(CultureInfo.InvariantCulture, $"{n:N0} {what}{(n == 1 ? "" : "s")}");
    private static string Size(V3 low, V3 high) => $"{One(high.X - low.X)} wide, {One(high.Y - low.Y)} deep, {One(high.Z - low.Z)} high";
    private static string One(double x) => x.ToString(Math.Abs(x) >= 100 ? "N0" : Math.Abs(x) >= 1 ? "0.##" : "0.####", CultureInfo.InvariantCulture);
}
