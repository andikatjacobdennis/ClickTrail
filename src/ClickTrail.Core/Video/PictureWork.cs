using System.Text.Json;
using System.Text.Json.Nodes;

namespace ClickTrail.Core.Video;

/// <summary>
/// Everything that is worked out from a video's pictures and clips (subjects cut out, letters filled): its checks and its
/// files, for the places where a whole composition is gone through.
/// </summary>
internal static class PictureWork
{
    public static IEnumerable<string> Problems(VideoComposition c, Scene s, string at) =>
        CutOuts.Problems(s, at).Concat(TextFills.Problems(c, s, at)).Concat(ClipRepairs.Problems(s, at)).Concat(SurfaceTracks.Problems(s, at)).Concat(FaceFilms.Problems(s, at));

    /// <summary>What is wrong with settings that are not a scene's.</summary>
    public static IEnumerable<string> Problems(VideoComposition c) => TextFills.Problems(c).Concat(c.Signer?.Repair?.Problems("signer.repair") ?? Array.Empty<string>()).Concat(FaceFilms.Problems(c));

    /// <summary>Names the files of a scene, or with none those of the whole video, with what sets each anew.</summary>
    public static void Files(VideoComposition c, int? scene, Action<int?, NamedFileKind, string, string?, Action<string>> add)
    {
        FaceFilms.Files(c, scene, add);
        if (scene is not { } at)
        {
            TextFills.Files(null, c.Canvas.TitleFill, add);
            ClipRepairs.Files(null, c.Signer?.Repair, add);
            return;
        }
        var s = c.Scenes[at];
        void Mask(PictureSubject? subject, string what) { if (subject is not null) add(at, NamedFileKind.Picture, what, subject.Mask, p => subject.Mask = p); }
        Mask(s.Subject, "the mask of the picture's subject");
        TextFills.Files(at, s.TitleFill, add);
        foreach (var e in s.Elements ?? new())
        {
            Mask(e.Subject, "the mask of an element's subject");
            TextFills.Files(at, e.TextFill, add);
            ClipRepairs.Files(at, e.Repair, add);
        }
    }

    /// <summary>For the version in high contrast: every word whole, in one plain colour, on a plain ground.</summary>
    public static void Plain(VideoComposition c)
    {
        c.Canvas.TitleFill = null;
        foreach (var s in c.Scenes)
        {
            s.TitleFill = null;
            if (s.Kind == SceneKind.Card && s.Layout == CardLayout.Behind) (s.Layout, s.Subject) = (CardLayout.Picture, null);
            foreach (var e in s.Elements ?? new())
            {
                e.TextFill = null;
                if (e.Behind.Of is not null) e.Behind = default;
            }
        }
    }
}

/// <summary>Reads and writes a setting that has a short form as well: its full form, name by name.</summary>
internal static class FullForm
{
    /// <param name="what">What the setting is, for the message when a name is not known ("A text's fill").</param>
    public static T Read<T>(JsonObject from, JsonSerializerOptions options, string what) where T : new()
    {
        var made = new T();
        var known = UnknownNames.NamesOf(typeof(T));
        foreach (var (name, node) in from)
        {
            if (name.Length == 0 || name[0] is '_' or '$' || name.StartsWith("//", StringComparison.Ordinal)) continue;
            if (!known.TryGetValue(name, out var p)) throw new JsonException($"{what} has {Listed(known.Keys)}; \"{name}\" is not known.");
            if (UnknownNames.Find(node, p.PropertyType).FirstOrDefault() is { } inside) throw new JsonException($"{what}: \"{name}\": {inside}");
            if (node is null) continue;
            p.SetValue(made, node.Deserialize(p.PropertyType, options));
        }
        return made;
    }

    /// <summary>Only what is not as usual is written.</summary>
    public static void Write<T>(Utf8JsonWriter writer, T value, JsonSerializerOptions options) where T : new()
    {
        var usual = new T();
        writer.WriteStartObject();
        foreach (var (name, p) in UnknownNames.NamesOf(typeof(T)))
        {
            if (p.GetValue(value) is not { } own || Equals(own, p.GetValue(usual)) || !p.CanWrite) continue;
            writer.WritePropertyName(name);
            JsonSerializer.Serialize(writer, own, p.PropertyType, options);
        }
        writer.WriteEndObject();
    }

    /// <summary>"a", "b" and "c".</summary>
    private static string Listed(IEnumerable<string> names)
    {
        var all = names.Select(n => $"\"{n}\"").ToList();
        return all.Count < 2 ? string.Concat(all) : string.Join(", ", all.Take(all.Count - 1)) + " and " + all[^1];
    }
}
