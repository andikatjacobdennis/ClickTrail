using System.Text.Json.Nodes;
using static ClickTrail.Core.Text.AppWords;

namespace ClickTrail.Core.Video;

public static partial class VideoWords
{
    /// <summary>
    /// The composition or playlist in the words file's language: every text that has a translation is replaced where it
    /// stands (the rest of the file stays as it is written), what waited for a word of the narration waits for the
    /// translated one, and the voice is left to choose.
    /// </summary>
    public static TranslatedVideo Translate(string json, WordsFile words)
    {
        var root = Parse(json);
        var videos = Videos(root);
        var secrets = SecretsIn(root);
        var leaves = Leaves(root, secrets);
        var (left, placed, notes) = (new List<string>(), new List<string>(), new List<string>());
        var said = Translations(words);
        // A moment's word may be written with other capitals than the label it goes with ("stack" and "Stack").
        var anyCase = said.Where(p => p.Value.Length > 0).GroupBy(p => p.Key, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.First().Value, StringComparer.OrdinalIgnoreCase);
        var put = new Dictionary<string, string>(StringComparer.Ordinal);
        var comments = new List<(Leaf Leaf, string Text)>();
        int unknown = 0;
        foreach (var leaf in leaves.Where(l => l.Kind != LeafKind.Moment))
        {
            if (leaf.Kind == LeafKind.Zone)
            {
                var parts = leaf.Text.Split('/');
                var now = string.Join("/", parts.Select(p => said.GetValueOrDefault(p.Trim()) is { Length: > 0 } t ? t : p));
                if (now != leaf.Text) put[leaf.Path] = now;
                continue;
            }
            if (said.TryGetValue(leaf.Text, out var translated) && translated.Length > 0)
            {
                if (leaf.Kind == LeafKind.Comment) comments.Add((leaf, translated));
                else put[leaf.Path] = translated;
            }
            else
            {
                if (!said.ContainsKey(leaf.Text)) unknown++;
                left.Add(WhereIs(leaf.Path));
            }
        }
        // Comments go back into their code, the last one first so that the places of the others stay.
        foreach (var code in comments.GroupBy(c => c.Leaf.Path))
        {
            string whole = TextOf(code.First().Leaf.Node)!;
            foreach (var (leaf, translated) in code.OrderByDescending(c => c.Leaf.Start))
            {
                string was = Unveiled(leaf.Text, secrets);
                whole = whole[..leaf.Start] + translated.ReplaceLineEndings(" ") + whole[(leaf.Start + was.Length)..];
            }
            put[code.Key] = whole;
        }
        var (made, _) = JsonTextEdit.Replace(json, (place, _) => put.GetValueOrDefault(place.Path) is { } text ? Unveiled(text, secrets) : null);

        // What waited for a word waits for the translated one.
        foreach (var leaf in leaves.Where(l => l.Kind == LeafKind.Moment))
        {
            string way = leaf.Path[..(leaf.Path.IndexOf(']', leaf.Path.IndexOf("scenes[", StringComparison.OrdinalIgnoreCase)) + 1)];
            var scene = leaves.FirstOrDefault(l => l.Owner == typeof(Scene) && l.Property == nameof(Scene.Narration) && l.Video == leaf.Video && l.Scene == leaf.Scene);
            if (scene is null || !put.TryGetValue(scene.Path, out var narration)) continue;
            int occurrence = leaf.Node is JsonObject o && Get(o, "occurrence") is JsonValue n && n.TryGetValue<int>(out int times) ? times : 1;
            var given = words.Timed?.FirstOrDefault(t => t.Text == leaf.Text && t.Scene == leaf.Scene + 1 && t.Video == leaf.Video + 1)?.Translation is { } own && own.Trim().Length > 0 ? own.Trim() : anyCase.GetValueOrDefault(leaf.Text);
            (string Word, int Occurrence)? now = null;
            if (given is { Length: > 0 })
            {
                var heard = SpeechTiming.Words(narration, 100);
                if (LessonSchedule.WordTime(heard, given, occurrence) is not null) now = (given, occurrence);
                else if (LessonSchedule.WordTime(heard, given) is not null) now = (given, 1);
            }
            if (now is null && (now = SamePlace(scene.Text, leaf.Text, occurrence, narration)) is { } found)
                placed.Add(T($"{WhereIs(way)}: \"{leaf.Text}\" is now \"{found.Word}\""));
            if (now is null) continue;
            JsonNode? node;
            if (leaf.Node is JsonObject before)
            {
                var copy = (JsonObject)before.DeepClone();
                copy[copy.First(p => p.Key.Equals("word", StringComparison.OrdinalIgnoreCase)).Key] = now.Value.Word;
                foreach (var key in copy.Where(p => p.Key.Equals("occurrence", StringComparison.OrdinalIgnoreCase)).Select(p => p.Key).ToList()) copy.Remove(key);
                if (now.Value.Occurrence > 1) copy["occurrence"] = now.Value.Occurrence;
                node = copy;
            }
            else node = now.Value.Occurrence > 1 ? new JsonObject { ["word"] = now.Value.Word, ["occurrence"] = now.Value.Occurrence } : JsonValue.Create(now.Value.Word);
            made = JsonTextEdit.Put(made, leaf.Path, node);
        }

        // Its language, and a voice that speaks it: the ones it names speak the other.
        var voices = new List<string>();
        foreach (var (way, video, _) in videos)
        {
            made = JsonTextEdit.Put(made, way + "language", words.To);
            // Times set by hand and cuts were for the other voice.
            if (Get(video, "scenes") is JsonArray scenes)
                for (int i = 0; i < scenes.Count; i++)
                    foreach (var name in new[] { "wordTimes", "voiceCuts" })
                        if (scenes[i] is JsonObject one && Get(one, name) is not null) made = JsonTextEdit.Put(made, $"{way}scenes[{i}].{name}", null);
            if (Get(video, "voice") is JsonObject voice)
            {
                if (TextOf(Get(voice, "name")) is { } name) { voices.Add(name); made = JsonTextEdit.Put(made, way + "voice.name", null); }
                if (Get(voice, "pronounce") is JsonObject { Count: > 0 }) notes.Add(T($"\"voice.pronounce\" was written for {LanguageCodes.NativeName(words.From)}: check it for {LanguageCodes.NativeName(words.To)}."));
            }
            if (Get(video, "speakers") is JsonArray speakers)
                for (int i = 0; i < speakers.Count; i++)
                    if (speakers[i] is JsonObject speaker && TextOf(Get(speaker, "voice")) is { } theirs) { voices.Add(theirs); made = JsonTextEdit.Put(made, $"{way}speakers[{i}].voice", null); }
            if (Get(video, "music") is JsonObject music && Get(music, "chapters") is JsonObject { Count: > 0 }) notes.Add(T("\"music.chapters\" goes by the chapters' names: write the translated names there."));
            var own = Get(video, "phrases") as JsonObject is { } had ? (JsonObject)had.DeepClone() : new JsonObject();
            foreach (var e in words.Texts.Where(e => e.Where?.Contains("ClickTrail's own words") == true && e.Translation.Trim().Length > 0)) own[e.Text] = e.Translation.Trim();
            if (own.Count > 0) made = JsonTextEdit.Put(made, way + "phrases", own);
        }
        if (Get(root, "defaults") is JsonObject defaults && Get(defaults, "voice") is JsonObject usual && TextOf(Get(usual, "name")) is { } usually) { voices.Add(usually); made = JsonTextEdit.Put(made, "defaults.voice.name", null); }
        if (voices.Count > 0)
        {
            string named = string.Join(", ", voices.Distinct()), theirs = LanguageCodes.NativeName(words.To);
            notes.Add(T(voices.Distinct().Count(), $"The voice it named ({named}) gave way to one on this computer that speaks {theirs}; name another in \"voice.name\" if you like.",
                $"The voices it named ({named}) gave way to one on this computer that speaks {theirs}; name another in \"voice.name\" if you like."));
        }
        // Descriptions ClickTrail makes are in English: the translated ones are written out.
        int undescribed = 0;
        foreach (var (way, _, _, text) in Described(videos))
        {
            if (said.GetValueOrDefault(text) is { Length: > 0 } t) made = JsonTextEdit.Put(made, way, t);
            else undescribed++;
        }
        if (undescribed > 0) notes.Add(T(undescribed, "\"describe\" makes its descriptions in English: 1 of them has no translation yet.", $"\"describe\" makes its descriptions in English: {undescribed} of them have no translation yet."));
        if (unknown > 0) notes.Add(T(unknown, "1 text is not in the words file (the video changed since it was made): make it again with \"video words\"; its translations are kept.",
            $"{unknown} texts are not in the words file (the video changed since it was made): make it again with \"video words\"; its translations are kept."));
        return new TranslatedVideo(made, put.Count + comments.Count - comments.Select(c => c.Leaf.Path).Distinct().Count(), left, placed, notes);
    }

    /// <summary>
    /// The composition or playlist with the words file's language added as one more: a sound track and captions of its
    /// own ("translations"), and the title, description and chapters for the video sites that show each viewer theirs.
    /// </summary>
    public static TranslatedVideo AddTrack(string json, WordsFile words)
    {
        var root = Parse(json);
        var said = Translations(words);
        var secrets = SecretsIn(root);
        var left = new List<string>();
        int put = 0;
        string made = json;
        string? For(string? text, string where)
        {
            if (string.IsNullOrWhiteSpace(text)) return null;
            if (said.GetValueOrDefault(Veiled(text, secrets)) is { Length: > 0 } t) { put++; return Unveiled(t, secrets); }
            left.Add(where);
            return null;
        }
        foreach (var (way, video, number) in Videos(root))
        {
            string at = number is { } n ? T($"video {n + 1}, ") : "";
            var list = Get(video, "languages") as JsonArray;
            int index = list is null ? 0 : list.Select((l, i) => (l, i)).Where(x => x.l is JsonObject o && string.Equals(TextOf(Get(o, "code")), words.To, StringComparison.OrdinalIgnoreCase)).Select(x => x.i).DefaultIfEmpty(list.Count).First();
            var entry = list is not null && index < list.Count ? (JsonObject)list[index]!.DeepClone() : new JsonObject { ["code"] = words.To };
            if (For(TextOf(Get(video, "title")), at + "title") is { } title) entry["title"] = TitleMarks.Plain(title);
            if (For(TextOf(Get(video, "description")), at + "description") is { } description) entry["description"] = description;
            var chapters = new JsonObject();
            if (Get(video, "scenes") is JsonArray scenes)
                for (int i = 0; i < scenes.Count; i++)
                {
                    if (scenes[i] is not JsonObject scene) continue;
                    if (TextOf(Get(scene, "chapter")) is { } chapter && !chapters.ContainsKey(chapter.Trim()) && For(chapter, T($"{at}scene {i + 1}: chapter")) is { } name) chapters[chapter.Trim()] = name.Trim();
                    if (For(TextOf(Get(scene, "narration")), T($"{at}scene {i + 1}: narration")) is { } narration) made = JsonTextEdit.Put(made, $"{way}scenes[{i}].translations.{words.To}", narration);
                }
            if (chapters.Count > 0) entry["chapters"] = chapters;
            var own = new JsonObject();
            foreach (var phrase in DescriptionPhrases) if (said.GetValueOrDefault(phrase) is { Length: > 0 } t) own[phrase] = t;
            if (own.Count > 0) entry["phrases"] = own;
            made = JsonTextEdit.Put(made, $"{way}languages[{index}]", entry);
        }
        return new TranslatedVideo(made, put, left.Distinct().ToList(), Array.Empty<string>(), Array.Empty<string>());
    }

    /// <summary>Each text with its translation ("" while it has none).</summary>
    private static Dictionary<string, string> Translations(WordsFile words)
    {
        var said = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var e in words.Texts.Concat(words.Earlier ?? new()))
            if (!said.TryGetValue(e.Text, out var has) || has.Length == 0) said[e.Text] = e.Translation.Trim();
        return said;
    }

    /// <summary>
    /// The word of a translated narration at the place where <paramref name="phrase"/> was said: in the same sentence, as
    /// far into it. With words after it where it alone is said earlier too.
    /// </summary>
    internal static (string Word, int Occurrence)? SamePlace(string before, string phrase, int occurrence, string after)
    {
        var (a, b) = (SpeechTiming.Words(before, 100), SpeechTiming.Words(after, 100));
        if (b.Count == 0 || LessonSchedule.WordTime(a, phrase, occurrence) is not { } time) return null;
        int i = a.TakeWhile(w => w.Start < time).Count();
        static List<int> Starts(IReadOnlyList<TimedWord> words)
        {
            var at = LessonSchedule.SentenceStarts(words);
            return Enumerable.Range(0, words.Count).Where(k => at.Contains(words[k].Start)).ToList();
        }
        var (sa, sb) = (Starts(a), Starts(b));
        int target;
        if (sa.Count == sb.Count && sa.Count > 0)
        {
            int s = sa.FindLastIndex(k => k <= i);
            int endA = s + 1 < sa.Count ? sa[s + 1] : a.Count, endB = s + 1 < sb.Count ? sb[s + 1] : b.Count;
            target = Math.Min(endB - 1, sb[s] + (int)Math.Round((i - sa[s]) / (double)(endA - sa[s]) * (endB - sb[s])));
        }
        else target = Math.Min(b.Count - 1, (int)Math.Round(i / (double)a.Count * b.Count));
        // A sign that is no word ("—") cannot be waited for: the next word can.
        while (target < b.Count - 1 && !b[target].Text.Any(char.IsLetterOrDigit)) target++;
        string word = "";
        for (int n = 1; n <= 4 && target + n <= b.Count; n++)
        {
            word = string.Join(" ", b.Skip(target).Take(n).Select(w => w.Text)).Trim('.', ',', ';', ':', '!', '?', '"', '“', '”', '«', '»', '(', ')', '…', ' ');
            if (LessonSchedule.WordTime(b, word) is { } first && first == b[target].Start) return (word, 1);
        }
        word = b[target].Text.Trim('.', ',', ';', ':', '!', '?', '"', '“', '”', '«', '»', '(', ')', '…', ' ');
        for (int k = 1; k <= b.Count; k++)
            if (LessonSchedule.WordTime(b, word, k) is not { } t) return null;
            else if (t == b[target].Start) return (word, k);
        return null;
    }
}
