namespace ClickTrail.Core.Video;

/// <summary>What can be wrong with the characters of a 3D scene as they are written, each with what to write instead.</summary>
internal static class CastChecks
{
    private static string Or(IEnumerable<string> all) { var l = all.ToList(); return l.Count < 2 ? string.Concat(l) : string.Join(", ", l.Take(l.Count - 1)) + " or " + l[^1]; }
    private static bool In(string? word, IEnumerable<string> all) => word is null || all.Contains(word.Trim(), StringComparer.OrdinalIgnoreCase);
    private static string Near(string word, IEnumerable<string> all) => UnknownNames.Nearest(word, all) is { } near ? $" (did you mean \"{near}\"?)" : "";

    /// <summary>What a step has that only a character can do.</summary>
    private static string? Lone(SolidStep x) => x switch
    {
        { Who: not null } => "who", { To: not null } => "to", { Through: not null } => "through", { Until: not null } => "until", { View: not null } => "view", { Facing: not null } => "facing", { Target: not null } => "target", { Point: not null } => "point", { Feel: not null } => "feel",
        { Mix: not null } => "mix", { Hand: not null } => "hand", { Foot: not null } => "foot", { Elbow: not null } => "elbow", { Brows: not null } => "brows", { Pose: not null } => "pose", { Prop: not null } => "prop", { Colours: not null } => "colours", { Mouth: not null } => "mouth", { Height: not null } => "height",
        { Motion: not null } => "motion", { File: not null } => "file", { Speed: not null } => "speed", { Shapes: not null } => "shapes", { Knee: not null } => "knee", _ => null,
    };

    public static IEnumerable<string> Of(Solid s)
    {
        var names = s.Characters.Keys.Select(n => n.Trim()).ToList();
        if (names.Count > 6) yield return $"it has {names.Count} characters: more than 6 are not told apart; show the ones that matter.";
        var shapes = SolidShapesView.NamesOf(s.Shapes);
        foreach (var (name, c) in s.Characters)
        {
            string who = $"character \"{name}\": ";
            if (name.Trim().Length == 0) { yield return "a character has no name: write it before its settings: { \"ann\": { … } }."; continue; }
            if (names.Count(n => n.Equals(name.Trim(), StringComparison.OrdinalIgnoreCase)) > 1) yield return $"{who}two characters have this name: give each its own.";
            if (shapes.Contains(name.Trim(), StringComparer.OrdinalIgnoreCase)) yield return $"{who}a shape is called the same: give one of them another name.";
            if (c.At is { Count: not 2 }) yield return $"{who}\"at\" is where it stands on the ground: [x, y]; {c.At.Count} numbers are given.";
            if (c.Size is <= 0.05 or > 60) yield return $"{who}\"size\" is how tall it is ({Solids.Number(c.Size.Value)}): a grown person is about 1.7, a child 1.2.";
            if (!In(c.View, FigureWords.Views)) yield return $"{who}\"view\" is {Or(FigureWords.Views)}; \"{c.View}\" is none of them.";
            if (c.Feel is { } feel && Characters.EmotionNamed(feel) is null) yield return $"{who}\"feel\" is an emotion (happy, curious, surprised …); \"{feel}\" is none that is known{Near(feel, Enum.GetNames<Emotion>().Select(e => e.ToLowerInvariant()))}.";
            bool sample = c.Rig is null || c.Rig.Trim().StartsWith("sample:", StringComparison.OrdinalIgnoreCase);
            bool dog = c.Rig?.Trim().Equals("sample:dog", StringComparison.OrdinalIgnoreCase) == true;
            if (dog && (c.Hair is not null ? "hair" : c.Wears is { Count: > 0 } ? "wears" : c.Poses is { Count: > 0 } ? "poses" : c.Holding is not null ? "holding" : null) is { } people) yield return $"{who}\"{people}\" is for people, not for a dog.";
            if (!sample && c.Hair is not null) yield return $"{who}\"hair\" is for the samples: a model has its own.";
            if (sample && c.Swings is { Count: > 0 }) yield return $"{who}\"swings\" is for the joints of a model: the hair and the clothes of a sample swing of themselves.";
            if (!sample && c.Wears is { Count: > 0 }) yield return $"{who}\"wears\" is for the samples: a model has its own clothes.";
            else
                foreach (var w in c.Wears ?? new())
                    if (!FigureWear.Kinds.ContainsKey(w.Trim())) yield return $"{who}\"wears\" is {string.Join(", ", FigureWear.Kinds.Keys.SkipLast(1))} or {FigureWear.Kinds.Keys.Last()}; \"{w}\" is none of them{(UnknownNames.Nearest(w, FigureWear.Kinds.Keys) is { } near ? $" (did you mean \"{near}\"?)" : "")}.";
            if (sample)
            {
                var slots = dog ? FigureBeast.Slots.ToList() : FigureOwn.Slots.Concat((c.Wears ?? new()).Select(w => w.Trim())).ToList();
                foreach (var slot in (c.Colours ?? new()).Keys)
                    if (!In(slot, slots)) yield return FigureWear.Kinds.ContainsKey(slot.Trim()) ? $"{who}it wears no {slot.Trim()} that could have a colour: write \"wears\": [\"{slot.Trim()}\"]." : $"{who}it has no colour \"{slot}\"{Near(slot, slots)}: use {Or(slots)}.";
            }
            foreach (var colour in (c.Colours ?? new()).Values) if (!FigureInks.Has(colour)) yield return $"{who}\"{colour}\" is not a colour: write a name (accent, good, bad, c1 to c8) or \"#RRGGBB\".";
            foreach (var (pose, bones) in c.Poses ?? new())
            {
                if (bones.Count == 0) yield return $"{who}the pose \"{pose}\" turns no bone: {{ \"upperArmR\": [70, 60], \"forearmR\": 130 }}.";
                foreach (var (bone, turn) in bones)
                {
                    // The joints of a model are checked when it has been read.
                    if (sample && FigureNames.Named(bone) is null) yield return $"{who}the pose \"{pose}\" has no bone \"{bone}\"{Near(bone, FigureNames.Words)}: use {Or(FigureNames.Words.Where(w => !w.StartsWith("eye")))}.";
                    else if (turn.Numbers is not { Count: >= 1 and <= 3 }) yield return $"{who}in the pose \"{pose}\", \"{bone}\" is turned by degrees: one number bends it forward, [forward, aside, turn] says more.";
                    else if (turn.Numbers.Any(v => Math.Abs(v) > 180)) yield return $"{who}in the pose \"{pose}\", \"{bone}\" is turned by more than 180 degrees.";
                }
            }
        }
        foreach (var (x, k) in s.Steps.Select((x, k) => (x, k)))
        {
            string where = $"step {k + 1}: ", act = FigureWords.Act(x);
            if (x.Together && k == 0) yield return $"{where}\"together\" begins a step with the one before it, and there is none before the first.";
            if (act.Length == 0)
            {
                if (x.Together && !s.Steps.Take(k).Any()) continue;
                if (Lone(x) is { } lone && !(lone == "until")) yield return $"{where}\"{lone}\" is for what a character does: write it with \"do\" ({(lone is "to" or "through" ? "\"walk\"" : lone is "feel" or "mix" ? "\"feel\"" : lone is "pose" ? "\"pose\"" : lone is "prop" ? "\"hold\"" : lone is "mouth" ? "\"mouth\"" : lone is "motion" or "file" or "speed" ? "\"motion\"" : lone is "colours" ? "\"colours\"" : lone is "brows" ? "\"brows\"" : "\"look\", \"reach\" …")}).";
            }
            else
            {
                if (s.Characters.Count == 0) { yield return $"{where}\"do\": \"{x.Do}\" is for a character, and the scene has none: \"characters\": {{ \"ann\": {{ }} }}."; continue; }
                if (!In(act, FigureWords.Acts)) yield return $"{where}\"{x.Do}\" is nothing a character can do{Near(act, FigureWords.Acts)}: use {Or(FigureWords.Acts)}.";
                if (act == "feel" && x.Mix is null && Characters.EmotionNamed(x.Feel) is null) yield return $"{where}\"feel\" is an emotion (happy, curious, surprised …), or give several in \"mix\"{(x.Feel is { } f ? $"; \"{f}\" is none that is known{Near(f, Enum.GetNames<Emotion>().Select(e => e.ToLowerInvariant()))}" : "")}.";
                if (act == "mouth" && (x.Mouth is null || !Characters.Mouths.Contains(x.Mouth.Trim().ToLowerInvariant()))) yield return $"{where}\"mouth\" is the shape of a sound: {Or(Characters.Mouths)}.";
                if (act == "motion" && x.File is { } file && !FigureDances.Is(file) && Path.GetExtension(file).ToLowerInvariant() is not (".bvh" or ".glb" or ".gltf")) yield return $"{where}\"{Path.GetFileName(file)}\" is no file of recorded movements that is read here: use .bvh, .glb or .gltf.";
                if (act != "motion" && (x.Motion ?? x.File) is not null) yield return $"{where}\"{(x.Motion is null ? "file" : "motion")}\" is a recorded movement: write it with \"do\": \"motion\".";
                if (act == "face" && x.Shapes is not { Count: > 0 }) yield return $"{where}say which \"shapes\" of the face, each with how much of it: {{ \"smile\": 0.8, \"open\": 0.3 }}.";
                if (act != "face" && x.Shapes is not null) yield return $"{where}\"shapes\" are those of a face: write them with \"do\": \"face\".";
                if (act == "colours" && x.Colours is not { Count: > 0 }) yield return $"{where}say which \"colours\" change: {{ \"shirt\": \"c2\" }}.";
                if (act == "pose" && string.IsNullOrWhiteSpace(x.Pose)) yield return $"{where}say which \"pose\": {Or(FigureActs.Poses.Where(p => p != "sit"))}, or one of the character's own.";
            }
            if (x.Who is { } who && !In(who, names)) yield return $"{where}there is no character \"{who}\"{Near(who, names)}{(names.Count > 0 ? $": use {Or(names)}" : "")}.";
            foreach (var e in (x.Mix ?? new()).Keys) if (Characters.EmotionNamed(e) is null) yield return $"{where}\"{e}\" in \"mix\" is not an emotion{Near(e, Enum.GetNames<Emotion>().Select(n => n.ToLowerInvariant()))}.";
            if (!In(x.Hand, new[] { "left", "right", "both" })) yield return $"{where}\"hand\" is left, right or both; \"{x.Hand}\" is none of them.";
            if (!In(x.Foot, new[] { "left", "right" })) yield return $"{where}\"foot\" is left or right; \"{x.Foot}\" is neither.";
            if (x.Elbow is { } elbow && FigurePlanner.Elbow(elbow) is null) yield return $"{where}\"elbow\" points out, in, down, up or back; \"{elbow}\" is none of them.";
            if (!In(x.Knee, FigurePlanner.Knees.Keys)) yield return $"{where}\"knee\" points {Or(FigurePlanner.Knees.Keys)}; \"{x.Knee}\" is none of them.";
            else if (x.Knee is not null && x.Foot is null) yield return $"{where}\"knee\" is for a foot that reaches: add \"foot\": \"left\" or \"right\".";
            foreach (var (shape, much) in x.Shapes ?? new()) if (much is < -1 or > 1.5) yield return $"{where}\"{shape}\" in \"shapes\" is how much of it: 0 (none) to 1 (all of it).";
            if (!In(x.View, FigureWords.Views)) yield return $"{where}\"view\" is {Or(FigureWords.Views)}; \"{x.View}\" is none of them.";
            if (x.Brows is { } brows && (brows.Count != 2 || brows.Any(b => b is < -1 or > 1))) yield return $"{where}\"brows\" is how far each goes up, [left, right], from -1 to 1.";
            if (x.Speed is <= 0.19 or > 4) yield return $"{where}\"speed\" is how fast a recorded movement goes: 1 as it was recorded, from 0.2 to 4.";
            if (x.Height is < 0.02 or > 0.6) yield return $"{where}\"height\" is how high it jumps, as a share of how tall it is: 0.16 is usual, 0.02 to 0.6.";
            if (x.Through is { } through && through.Any(p => p.Count is not (2 or 3))) yield return $"{where}\"through\" is a list of places on the ground: [[1, 0], [2, -1]].";
            foreach (var colour in (x.Colours ?? new()).Values) if (!FigureInks.Has(colour)) yield return $"{where}\"{colour}\" is not a colour: write a name (accent, good, bad, c1 to c8) or \"#RRGGBB\".";
            if (s.Characters.Count == 0) continue;
            foreach (var (what, given, better) in new[] { ("move", x.Move?.Keys, "\"do\": \"walk\", \"to\": [2, 0]"), ("shift", x.Shift?.Keys, "\"do\": \"walk\", \"to\": [2, 0]"), ("turn", x.Turn?.Keys, "\"do\": \"turn\", \"facing\": \"left\""), ("spin", x.Spin?.Keys, "\"do\": \"turn\", \"facing\": \"left\"") })
                foreach (var name in given ?? Enumerable.Empty<string>())
                    if (names.FirstOrDefault(n => n.Equals(name.Trim(), StringComparison.OrdinalIgnoreCase)) is { } found) yield return $"{where}\"{what}\" is for shapes; {found} goes on its own feet: {{ \"who\": \"{found}\", {better} }}.";
            foreach (var name in x.Scale?.Keys ?? Enumerable.Empty<string>()) if (In(name, names)) yield return $"{where}\"scale\" is for shapes: how tall {name.Trim()} is, its own \"size\" says.";
        }
    }
}

/// <summary>Says in words what the characters of a scene do, for viewers who cannot see it.</summary>
internal static class CastTold
{
    private static string List(IReadOnlyList<string> all) => all.Count < 2 ? string.Concat(all) : string.Join(", ", all.Take(all.Count - 1)) + " and " + all[^1];
    private static string Big(string name) => name.Length == 0 ? name : char.ToUpperInvariant(name[0]) + name[1..];

    public static string Of(Solid s, IReadOnlyList<string> things)
    {
        var people = s.Characters.Select(c =>
        {
            string rig = c.Value.Rig?.Trim() ?? "", kind = rig.Length == 0 || rig.Equals("sample:grown", StringComparison.OrdinalIgnoreCase) ? "a grown person" : rig.Equals("sample:kid", StringComparison.OrdinalIgnoreCase) ? "a child" : rig.Equals("sample:dog", StringComparison.OrdinalIgnoreCase) ? "a dog" : $"a figure from the model {Path.GetFileNameWithoutExtension(rig)}";
            return $"{Big(c.Key.Trim())}, {kind}";
        }).ToList();
        string first = s.Characters.Keys.First().Trim();
        var does = new List<string>();
        string last = "";
        foreach (var x in s.Steps)
        {
            string act = FigureWords.Act(x), who = Big((x.Who ?? first).Trim()), at = Goal(x);
            string? what = act switch
            {
                "walk" => $"walks{(at.Length > 0 ? " to " + at : "")}", "run" => $"runs{(at.Length > 0 ? " to " + at : "")}", "turn" => $"turns{(at.Length > 0 ? " to " + at : "")}", "jump" => $"jumps{(at.Length > 0 ? " to " + at : "")}", "sit" => at.Length > 0 ? $"sits down on {at}" : "sits down", "stand" => "stands up",
                "look" => at.Length > 0 ? $"looks at {at}" : null, "feel" => x.Feel is { } f ? $"looks {f.Trim().ToLowerInvariant()}" : null, "nod" => "nods", "shake-head" => "shakes the head", "reach" => $"reaches {(at.Length > 0 ? "for " + at : "out")}", "point" => $"points at {(at.Length > 0 ? at : "something")}",
                "wave" => "waves", "flap" => "beats the wings", "wag" => "wags the tail", "lie" => "lies down", "fall" => "falls", "shake-hands" => $"shakes hands with {at}", "dance" => $"dances with {at}", "lift" => $"lifts {at} up and sets it down again", "shrug" => "shrugs", "open" => "opens the hands", "think" => "thinks", "thumbs" => "holds a thumb up", "clap" => "claps", "hold" => x.Prop is { } p ? $"takes {The(p)}" : at.Length > 0 ? $"holds on to {at}" : null, "put" => $"puts {The(x.Prop ?? "it")} down{(at.Length > 0 ? " on " + at : "")}",
                "give" => $"gives {The(x.Prop ?? "it")} to {at}", "wink" => "winks", "motion" => $"does the recorded movement \"{x.Motion?.Trim() ?? Path.GetFileNameWithoutExtension(x.File ?? "")}\"", _ => null,
            };
            if (what is null) continue;
            if (who == last && does.Count > 0) does[^1] = does[^1] + ", " + what; else does.Add($"{who} {what}");
            last = who;
            if (does.Count >= 8) break;
        }
        string told = string.Concat(does.Select(d => d.LastIndexOf(", ", StringComparison.Ordinal) is > 0 and var cut ? $" {d[..cut]} and {d[(cut + 2)..]}." : $" {d}."));
        return $"In 3D: {List(people)}{(things.Count > 0 ? $"; with {List(things.Take(6).ToList())}" : "")}.{told}";

        static string The(string name) => name.Equals("it", StringComparison.OrdinalIgnoreCase) ? "it" : $"the {name.Trim()}";
        string Goal(SolidStep x)
        {
            string? words = x.To?.Words ?? x.Target ?? x.Facing?.Words;
            if (words is null) return "";
            return s.Characters.Keys.FirstOrDefault(n => words.Trim().StartsWith(n.Trim(), StringComparison.OrdinalIgnoreCase)) is { } name ? Big(name.Trim()) : words.Trim().ToLowerInvariant() is "left" or "right" ? "the " + words.Trim().ToLowerInvariant() : The(words);
        }
    }
}
