namespace ClickTrail.Core.Video;

/// <summary>What a file named by a composition is.</summary>
public enum NamedFileKind { Picture, Sound, Voice, Music, Look, Text, Recording, Folder, Clip, Font, Repository, Model, Shader, Drawing }

/// <summary>
/// A file (or a folder) a composition names: the scene it is in (0-based; null for the whole video), what it is, its
/// path as written, and how to put another path in its place.
/// </summary>
public sealed record NamedFile(int? Scene, NamedFileKind Kind, string What, string Path, Action<string> Set)
{
    /// <summary>"Scene 4" or "The video".</summary>
    public string Where => Scene is { } s ? "Scene " + (s + 1).ToString(System.Globalization.CultureInfo.InvariantCulture) : "The video";

    public bool Exists => Kind is NamedFileKind.Folder or NamedFileKind.Repository ? Directory.Exists(Path) : File.Exists(Path);
}

/// <summary>
/// Every file a composition names, in one place: its pictures, sounds, recordings, look files, tables and captured
/// output. Used to make paths whole, to say which are missing, to gather them into one folder and to point to them again.
/// </summary>
public static class CompositionFiles
{
    /// <summary>Every file named, in the order of the scenes. ClickTrail's own samples ("sample:runner") are not files.</summary>
    public static IReadOnlyList<NamedFile> Of(VideoComposition c)
    {
        var files = new List<NamedFile>();
        void Add(int? scene, NamedFileKind kind, string what, string? path, Action<string> set)
        {
            if (string.IsNullOrWhiteSpace(path) || path.StartsWith("sample:", StringComparison.OrdinalIgnoreCase)) return;
            files.Add(new NamedFile(scene, kind, what, path, set));
        }
        Add(null, NamedFileKind.Picture, "the logo", c.Brand.Logo, p => c.Brand.Logo = p);
        if (c.Presenter is { } presenter) Add(null, NamedFileKind.Picture, "the presenter's picture", presenter.Image, p => presenter.Image = p);
        void Like(int? scene, PictureFix? fix) { if (fix is not null) Add(scene, NamedFileKind.Picture, "the picture whose colours are matched", fix.Match, p => fix.Match = p); }
        Like(null, c.Fix);
        Like(null, c.Presenter?.Fix);
        Like(null, c.Signer?.Fix);
        Footages.Files(c, Add);
        Add(null, NamedFileKind.Folder, "the folder of recordings", c.Voice.Recordings, p => c.Voice.Recordings = p);
        Add(null, NamedFileKind.Recording, "the recording", c.Recording, p => c.Recording = p);
        if (c.Look is { } whole) Add(null, NamedFileKind.Look, "the look file", whole.Cube, p => whole.Cube = p);
        if (c.Signer is { } signer) Add(null, NamedFileKind.Clip, "the signer's video", signer.Clip, p => signer.Clip = p);
        foreach (var name in (c.Canvas.Fonts ?? new()).Keys.ToList()) Add(null, NamedFileKind.Font, $"the font \"{name}\"", c.Canvas.Fonts![name], p => c.Canvas.Fonts[name] = p);
        if (c.Music is { } music) Add(null, NamedFileKind.Music, "the music", music.File, p => music.File = p);
        PictureWork.Files(c, null, Add);
        foreach (var (thumb, n) in (c.Thumbnails ?? new List<ThumbnailSpec>()).Select((x, k) => (x, k + 1)))
            Add(null, NamedFileKind.Picture, $"the picture of thumbnail {n}", thumb.Image, p => thumb.Image = p);
        for (int i = 0; i < c.Scenes.Count; i++)
        {
            var s = c.Scenes[i];
            int at = i;
            Add(at, NamedFileKind.Picture, "the picture", s.Image, p => s.Image = p);
            PictureWork.Files(c, at, Add);
            Like(at, s.Fix);
            if (s.Look is { } own) Add(at, NamedFileKind.Look, "the look file", own.Cube, p => own.Cube = p);
            Add(at, NamedFileKind.Voice, "the recording of the narration", s.NarrationFile, p => s.NarrationFile = p);
            Add(at, NamedFileKind.Clip, "the signer's clip", s.Signer, p => s.Signer = p);
            foreach (var (step, k) in s.Steps.Select((x, k) => (x, k + 1)))
                Add(at, NamedFileKind.Text, $"the output of step {k}", step.OutputFile, p => step.OutputFile = p);
            foreach (var sound in s.Sounds) Add(at, NamedFileKind.Sound, "the sound", sound.File, p => sound.File = p);
            foreach (var o in s.Overlays)
                Add(at, NamedFileKind.Picture, o.Type == OverlayType.Image ? "the picture placed on it" : $"the picture of a {o.Type.ToString().ToLowerInvariant()} overlay", o.Image, p => o.Image = p);
            foreach (var n in s.Nodes) Add(at, NamedFileKind.Picture, $"the picture of box \"{n.Id}\"", n.Image, p => n.Image = p);
            foreach (var e in s.Elements ?? new())
            {
                Add(at, NamedFileKind.Picture, "an element's picture", e.Image, p => e.Image = p);
                Add(at, NamedFileKind.Picture, "the second picture of a comparison", e.Image2, p => e.Image2 = p);
                Add(at, NamedFileKind.Clip, "a clip", e.Clip, p => e.Clip = p);
                if (e.Drawing is { } film) Add(at, NamedFileKind.Drawing, "a drawing", film.File, p => film.File = p);
                Like(at, e.Fix);
                if (e.Look is { } laid) Add(at, NamedFileKind.Look, "the look file of an element", laid.Cube, p => laid.Cube = p);
                OfShader(e.Shader, "of an effect", (kind, what, path, set) => Add(at, kind, what, path, set));
            }
            OfShader(s.TransitionShader, "of the change of scene", (kind, what, path, set) => Add(at, kind, what, path, set));
            if (s.Shot is { } shot)
            {
                Add(at, NamedFileKind.Picture, "the picture of its shot", shot.Image, p => shot.Image = p);
                Add(at, NamedFileKind.Picture, "the second picture of its shot", shot.Image2, p => shot.Image2 = p);
            }
            foreach (var family in SceneFamilies.All) family.Files(s, (kind, what, path, set) => Add(at, kind, what, path, set));
            if (s.Chart is { } chart) Add(at, NamedFileKind.Text, "the chart's table", chart.Table, p => chart.Table = p);
            if (s.Game is { } game)
            {
                Add(at, NamedFileKind.Picture, "the tiles", game.Tiles, p => game.Tiles = p);
                foreach (var (name, sprite) in game.Sprites) Add(at, NamedFileKind.Picture, $"the pictures of sprite \"{name}\"", sprite.Sheet, p => sprite.Sheet = p);
                foreach (var layer in game.Layers ?? new()) Add(at, NamedFileKind.Picture, "a background layer", layer.Image, p => layer.Image = p);
            }
            if (s.Stage is { } stage)
            {
                Add(at, NamedFileKind.Picture, "the backdrop", stage.Backdrop, p => stage.Backdrop = p);
                foreach (var (name, character) in stage.Characters)
                {
                    Add(at, NamedFileKind.Picture, $"the picture of \"{name}\"", character.Art, p => character.Art = p);
                    foreach (var part in character.Parts ?? new())
                    {
                        Add(at, NamedFileKind.Picture, $"a part of \"{name}\"", part.Image, p => part.Image = p);
                        if (part.Swaps is { } swaps)
                            foreach (var key in swaps.Keys.ToList()) Add(at, NamedFileKind.Picture, $"a part of \"{name}\"", swaps[key], p => swaps[key] = p);
                    }
                    if (character.Mouths is { } mouths)
                        foreach (var key in mouths.Keys.ToList()) Add(at, NamedFileKind.Picture, $"a mouth of \"{name}\"", mouths[key], p => mouths[key] = p);
                }
                foreach (var (name, prop) in stage.Props ?? new()) Add(at, NamedFileKind.Picture, $"the picture of \"{name}\"", prop.Image, p => prop.Image = p);
            }
        }
        return files;
    }

    /// <summary>The files that a shader setting names: its own, and its pictures.</summary>
    internal static void OfShader(OwnShader? shader, string whose, NameFile name)
    {
        if (shader is null) return;
        name(NamedFileKind.Shader, "the shader file " + whose, shader.File, p => shader.File = p);
        for (int k = 0; k < (shader.Pictures?.Count ?? 0); k++) { int n = k; name(NamedFileKind.Picture, "a picture for the shader " + whose, shader.Pictures![n], p => shader.Pictures[n] = p); }
    }

    /// <summary>The names a composition gives its files that are not whole paths, as they are written.</summary>
    public static IEnumerable<string> Beside(VideoComposition c) => Of(c).Select(f => f.Path).Where(p => !Path.IsPathRooted(p));

    /// <summary>Settings that hold words or code: what is written there is never a file, whatever it says.</summary>
    private static readonly HashSet<string> Words = new(StringComparer.OrdinalIgnoreCase)
    {
        "narration", "translations", "title", "subtitle", "description", "text", "label", "labels", "caption", "name", "chapter", "note", "notes", "question", "answer", "options", "term", "meaning",
        "code", "output", "command", "commands", "lines", "value", "values", "cells", "rows", "columns", "write", "formula", "say", "words", "phrases", "pronounce", "id",
    };

    /// <summary>
    /// The text of a composition that moves from one folder to another. What it names beside its old place is named so
    /// that it is found from the new one; what is not there stays as it is written.
    /// </summary>
    /// <param name="json">The composition, as it is written.</param>
    /// <param name="from">The folder it was in.</param>
    /// <param name="to">The folder it goes to.</param>
    /// <param name="names">The names it gives its files (see <see cref="Beside"/>).</param>
    public static string Moved(string json, string from, string to, IEnumerable<string> names)
    {
        if (string.Equals(Path.GetFullPath(from).TrimEnd('\\', '/'), Path.GetFullPath(to).TrimEnd('\\', '/'), StringComparison.OrdinalIgnoreCase)) return json;
        var now = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var name in names.Distinct())
        {
            string whole;
            try { whole = Path.GetFullPath(Path.Combine(from, name)); }
            catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException) { continue; }
            if (!File.Exists(whole) && !Directory.Exists(whole)) continue;
            // One that lies in the new folder can go with it later.
            var near = Path.GetRelativePath(to, whole);
            now[name] = (near.StartsWith("..", StringComparison.Ordinal) || Path.IsPathRooted(near) ? whole : near).Replace('\\', '/');
        }
        return now.Count == 0 ? json : JsonTextEdit.Replace(json, (place, text) => Words.Contains(place.Name) ? null : now.GetValueOrDefault(text)).Json;
    }

    /// <summary>Makes every path that is not whole start at <paramref name="folder"/>.</summary>
    public static void MakeWhole(VideoComposition c, string folder)
    {
        foreach (var f in Of(c))
            if (!Path.IsPathFullyQualified(f.Path)) f.Set(Path.GetFullPath(Path.Combine(folder, f.Path)));
    }

    /// <summary>The files that are not there, each once for each scene that names it.</summary>
    public static IReadOnlyList<NamedFile> Missing(VideoComposition c) =>
        Of(c).Where(f => Path.IsPathFullyQualified(f.Path) && !f.Exists).ToList();

    /// <summary>What to say about a file that is not there, or that cannot be read.</summary>
    public static string Sentence(NamedFile f, bool there) =>
        $"{f.Where}: {f.What} {(there ? "could not be read" : "was not found")}: {f.Path}";

    /// <summary>
    /// Copies every file the composition names into <paramref name="folder"/> (its pictures, sounds and other files in
    /// folders of their own), makes the composition name the copies, and writes it there as <paramref name="name"/>.
    /// Two files of one name are both kept. Returns what was copied; files that are not there are left as written and
    /// added to <paramref name="missing"/>.
    /// </summary>
    public static IReadOnlyList<string> Collect(VideoComposition c, string folder, string name, List<NamedFile> missing, CancellationToken ct = default)
    {
        folder = Path.GetFullPath(folder);
        Directory.CreateDirectory(folder);
        var copies = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);   // the file it came from → its new path, from the folder
        var taken = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var made = new List<string>();
        foreach (var f in Of(c))
        {
            ct.ThrowIfCancellationRequested();
            if (!f.Exists) { missing.Add(f); continue; }
            if (f.Kind == NamedFileKind.Repository) { f.Set(Path.GetFullPath(f.Path)); continue; }   // it is only read, and stays where it is
            var from = Path.GetFullPath(f.Path);
            if (!copies.TryGetValue(from, out var to))
            {
                string sub = f.Kind switch
                {
                    NamedFileKind.Picture => "pictures", NamedFileKind.Sound or NamedFileKind.Music or NamedFileKind.Voice => "sounds",
                    NamedFileKind.Look => "looks", NamedFileKind.Folder => "recordings", NamedFileKind.Clip => "clips", NamedFileKind.Font => "fonts", NamedFileKind.Shader => "shaders", NamedFileKind.Drawing => "drawings", _ => "files",
                };
                if (f.Kind == NamedFileKind.Model)
                {
                    // A model names its own files (materials, pictures, points) beside it: they go with it, in a folder of their own.
                    string whose = Path.GetFileNameWithoutExtension(from);
                    sub = Path.Combine("models", whose);
                    for (int k = 2; !taken.Add(sub + "|"); k++) sub = Path.Combine("models", $"{whose} ({k})");
                    foreach (var side in SolidModels.Open(from, null, out _)?.Beside ?? Array.Empty<string>())
                    {
                        var near = Path.GetRelativePath(Path.GetDirectoryName(from)!, side);
                        if (near.StartsWith("..", StringComparison.Ordinal) || Path.IsPathRooted(near) || !File.Exists(side)) continue;
                        Directory.CreateDirectory(Path.GetDirectoryName(Path.Combine(folder, sub, near))!);
                        CopyTo(side, Path.Combine(folder, sub, near));
                        made.Add(Path.Combine(sub, near));
                    }
                }
                string stem = Path.GetFileNameWithoutExtension(from), ext = f.Kind == NamedFileKind.Folder ? "" : Path.GetExtension(from);
                if (f.Kind == NamedFileKind.Drawing && from.EndsWith(DrawnFilm.Extension, StringComparison.OrdinalIgnoreCase)) (stem, ext) = (stem[..^".drawing".Length], DrawnFilm.Extension);
                if (f.Kind == NamedFileKind.Folder) to = sub;
                else
                {
                    to = Path.Combine(sub, stem + ext);
                    for (int k = 2; !taken.Add(to); k++) to = Path.Combine(sub, $"{stem} ({k}){ext}");
                }
                var target = Path.Combine(folder, to);
                if (f.Kind == NamedFileKind.Folder)
                {
                    Directory.CreateDirectory(target);
                    foreach (var file in Directory.EnumerateFiles(from))
                    {
                        ct.ThrowIfCancellationRequested();
                        CopyTo(file, Path.Combine(target, Path.GetFileName(file)));
                        made.Add(Path.Combine(to, Path.GetFileName(file)));
                    }
                }
                else
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                    CopyTo(from, target);
                    made.Add(to);
                }
                copies[from] = to;
            }
            f.Set(to.Replace('\\', '/'));
        }
        File.WriteAllText(Path.Combine(folder, name), c.ToJson(), new System.Text.UTF8Encoding(false));
        return made;
    }

    private static void CopyTo(string from, string to)
    {
        if (string.Equals(Path.GetFullPath(from), Path.GetFullPath(to), StringComparison.OrdinalIgnoreCase)) return;
        File.Copy(from, to, overwrite: true);
    }

    /// <summary>
    /// Finds files that are not where the composition says by looking for their names in <paramref name="folders"/> (and
    /// the folders inside them), and points to them there. One found in several places is left as it is, unless one of
    /// them shares more of the old path's folders than the others. Returns what was found and what was not.
    /// </summary>
    public static (IReadOnlyList<(NamedFile File, string Now)> Found, IReadOnlyList<(NamedFile File, int Places)> NotFound) Relink(
        VideoComposition c, IEnumerable<string> folders, CancellationToken ct = default)
    {
        var missing = Of(c).Where(f => f.Kind is not (NamedFileKind.Folder or NamedFileKind.Repository) && !f.Exists).ToList();
        var found = new List<(NamedFile, string)>();
        var not = new List<(NamedFile, int)>();
        if (missing.Count == 0) return (found, not);
        var wanted = missing.Select(f => Path.GetFileName(f.Path)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var places = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
        var look = new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true, MaxRecursionDepth = 12, AttributesToSkip = FileAttributes.ReparsePoint | FileAttributes.System };
        foreach (var folder in folders.Where(Directory.Exists))
            foreach (var file in Directory.EnumerateFiles(folder, "*", look))
            {
                ct.ThrowIfCancellationRequested();
                var name = Path.GetFileName(file);
                if (!wanted.Contains(name)) continue;
                if (!places.TryGetValue(name, out var list)) places[name] = list = new List<string>();
                if (!list.Contains(file, StringComparer.OrdinalIgnoreCase)) list.Add(file);
            }
        foreach (var f in missing)
        {
            var at = places.GetValueOrDefault(Path.GetFileName(f.Path)) ?? new List<string>();
            var best = at.Select(p => (Path: p, Same: SameEnd(p, f.Path))).OrderByDescending(x => x.Same).ToList();
            if (best.Count == 0 || best.Count > 1 && best[0].Same == best[1].Same) { not.Add((f, at.Count)); continue; }
            f.Set(best[0].Path);
            found.Add((f, best[0].Path));
        }
        return (found, not);
    }

    /// <summary>How many folders and names two paths share, counted from their ends.</summary>
    private static int SameEnd(string a, string b)
    {
        var x = a.Split('\\', '/');
        var y = b.Split('\\', '/');
        int n = 0;
        while (n < x.Length && n < y.Length && string.Equals(x[^(n + 1)], y[^(n + 1)], StringComparison.OrdinalIgnoreCase)) n++;
        return n;
    }
}
