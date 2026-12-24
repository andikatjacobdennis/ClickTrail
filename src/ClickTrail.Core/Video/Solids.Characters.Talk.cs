namespace ClickTrail.Core.Video;

internal sealed partial class SolidCharactersView
{
    /// <summary>
    /// The voice is shared out among them: who speaks moves the lips, lifts the brows at a question and lets the hands fall on
    /// the words that count; the others look at who speaks, nod at the end of a sentence, and are taken by an exclamation.
    /// </summary>
    private void Talk(SolidStage stage)
    {
        var words = stage.Input.Words;
        if (words.Count == 0) return;
        var said = _planner.Said.OrderBy(s => s.At).ToList();
        // When nobody is told to speak, the first one speaks all of it.
        if (said.Count == 0)
        {
            if (_roles.FirstOrDefault(r => r.Is.Talks ?? true) is not { } only || _roles.All(r => r.Is.Talks == false)) return;
            said.Add((only, words[0].Start - 0.05, null, null));
        }
        double last = words[^1].End;
        var lines = said.Select((s, k) => (s.Who, From: s.At, To: Math.Max(s.At + 0.2, s.Until ?? Math.Min(k + 1 < said.Count ? said[k + 1].At - 0.02 : double.PositiveInfinity, last)), s.To)).ToList();
        foreach (var (who, from, to, whom) in lines)
        {
            who.Actor.Sounds.AddRange(Characters.MouthShapes(words, from - 0.05, to));
            var mine = words.Where(w => w.Start >= from - 0.05 && w.Start < to).ToList();
            if (mine.Count == 0) continue;
            who.Actor.Speaks.Add((mine[0].Start, Math.Min(to, mine[^1].End)));
            var others = _roles.Where(r => r != who).ToList();
            if (whom is not null) who.Sees.Add((from, to + 0.2, 0, t => whom.Actor.At(t).Eyes));
            foreach (var other in others) other.Sees.Add((from + 0.12, to, 0, t => who.Actor.At(t).Eyes));
            int sentence = 0;
            foreach (var w in mine)
            {
                string text = w.Text.TrimEnd();
                if (!(text.EndsWith('.') || text.EndsWith('!') || text.EndsWith('?'))) continue;
                sentence++;
                foreach (var (other, j) in others.Select((o, j) => (o, j)))
                {
                    if (text.EndsWith('!')) other.Actor.Reacts.Add((w.End - 0.2, w.End + 0.9, FigureFace.Of(Face.For(Emotion.Surprised)), 0.45));
                    else if (text.EndsWith('?')) other.Actor.Reacts.Add((w.End - 0.2, w.End + 1.0, FigureFace.Of(Face.For(Emotion.Curious)), 0.5));
                    else if ((sentence + j) % 2 == 1 && other.Free("head") < w.End - 0.2) { other.Actor.Sways.Add(FigureActs.Nod(w.End - 0.15, 1.0, 0.75)); other.Busy(w.End + 1.2, "head"); }
                }
                if (text.EndsWith('?')) who.Actor.Brows.Add((w.Start - 0.1, w.End + 0.3, 0.55, 0.55));
            }
            Beats(who, Characters.StressedWords(words, from, to));
        }
        foreach (var r in _roles) r.Actor.Sounds.Sort((a, b) => a.At.CompareTo(b.At));
    }

    /// <summary>The speaker's hands fall on the words that count, now one, now the other; never while an arm does something else.</summary>
    private static void Beats(FigureRole who, IReadOnlyList<TimedWord> stressed)
    {
        int side = 1;
        double free = double.NegativeInfinity;
        foreach (var w in stressed)
        {
            double from = w.Start - 0.45, to = w.Start + 0.75;
            if (from < Math.Max(0.1, free)) continue;
            bool Busy(int s) => who.Holds[s] is not null || who.Actor.Gestures.Any(g => g.Side == s && g.From < to + 0.2 && g.To + g.Out > from - 0.2);
            bool Goes() => who.Actor.Legs.Any(l => l.Start < to && l.End > from) || who.Actor.SpotAt(w.Start).Stance is not null;
            if (Goes()) continue;
            if (Busy(side)) side = 1 - side;
            if (Busy(side)) continue;
            who.Actor.Gestures.Add(FigureActs.Beat(side, w.Start + 0.02));
            side = 1 - side;
            free = to + 0.5;
        }
    }
}
