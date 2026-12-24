namespace ClickTrail.Core.Video;

internal sealed partial class HistoryDrawing
{
    // The three places a change can be, as columns with a card for each file; a fourth for what is stashed, when something is.

    private sealed record Card(string Path, string Version, int Column, int Slot, string State);

    private const double CardGap = 8;
    private double _cardSize = 21, _cardHigh = 48, _placeTitle = 50;
    /// <summary>In an upright frame the places stand one under another, with two cards beside each other in each.</summary>
    private int CardsAcross => _in.Tall ? 2 : 1;
    private static readonly string[] PlaceNames = { "Working files", "Staged", "Committed", "Stashed" };
    private static readonly string[] PlaceIcons = { "folder", "plus", "tick", "box" };
    private readonly Dictionary<(string, string), (Figure Card, Figure State, bool Gone)> _cards = new();
    /// <summary>Where each place is, from the top of all of them.</summary>
    private readonly List<(double Left, double Top, double Width, double High)> _placeBoxes = new();

    private bool Stashes => _states.Any(s => s.Stash.Count > 0);

    /// <summary>The cards at a state: a file's version stands in the first place that has it on the way to being committed.</summary>
    private List<Card> CardsAt(HistoryState s)
    {
        var made = new List<Card>();
        var head = s.Head is { } h ? _repo[h].Files : new Dictionary<string, string>();
        var (working, staged) = _repo.Places(s);
        void Column(int column, IEnumerable<(string Path, string Version, string State)> cards)
        {
            int slot = 0;
            foreach (var (path, version, state) in cards) made.Add(new Card(path, version, column, slot++, state));
        }
        // A deleted file's card is the version it had, marked; the same version in two places is told apart by the place.
        Column(2, head.Where(f => HistoryRepo.IsNamed(f.Key)).OrderBy(f => f.Key, StringComparer.Ordinal).Select(f => (f.Key, f.Value, "")));
        Column(1, staged.Select(f => (f.Path, s.Index.GetValueOrDefault(f.Path) ?? "deleted", f.State)));
        Column(0, working.Select(f => (f.Path, s.Work.GetValueOrDefault(f.Path) ?? "deleted", f.State)));
        if (s.Stash.Count > 0) Column(3, s.Stash.SelectMany((x, k) => x.Work.Select(f => (f.Key, f.Value, k == 0 ? "" : $"stash {k}")).Concat(x.Gone.Select(f => (f, "deleted", "deleted")))).OrderBy(f => f.Item1, StringComparer.Ordinal));
        return made;
    }

    private double PlacesHigh(double width)
    {
        _placeBoxes.Clear();
        int n = Stashes ? 4 : 3;
        var most = Enumerable.Range(0, n).Select(k => Math.Max(1, _states.Max(s => CardsAt(s).Count(c => c.Column == k)))).ToList();
        double gap = _in.Tall ? 14 : 22, wide = _in.Tall ? width : (width - gap * (n - 1)) / n, card = (wide - 24 - CardGap * (CardsAcross - 1)) / CardsAcross;
        int longest = _states.SelectMany(CardsAt).Select(c => c.Path.Length).DefaultIfEmpty(8).Max();
        _cardSize = Math.Clamp((card - 40) / (longest * 0.53 + 1.6 + 4.6), 20.5, Math.Max(21, _size));
        (_cardHigh, _placeTitle) = (_cardSize * 1.7 + 12, _cardSize * 1.4 + 20);
        double y = 0;
        for (int k = 0; k < n; k++)
        {
            double high = _placeTitle + (_in.Tall ? (most[k] + CardsAcross - 1) / CardsAcross : most.Max()) * (_cardHigh + CardGap) + 10;
            _placeBoxes.Add((_in.Tall ? 0 : k * (wide + gap), _in.Tall ? y : 0, wide, high));
            y += high + gap;
        }
        return _placeBoxes.Max(b => b.Top + b.High);
    }

    private bool _placesDrawn;
    /// <summary>In which place each card stands now.</summary>
    private readonly Dictionary<(string, string), int> _inPlace = new();

    /// <summary>The cards go where they are at a state; those of versions that are gone leave.</summary>
    private void Cards(int state, double? at)
    {
        double size = _cardSize;
        if (!_placesDrawn)
        {
            _placesDrawn = true;
            for (int k = 0; k < _placeBoxes.Count; k++)
            {
                var (left, top, wide, high) = _placeBoxes[k];
                var place = _sheet.Area(left, _placesTop + top, wide, high, "", "panel", "line");
                (place.Corner, place.Layer, place.Name) = (14, -2, "place " + PlaceNames[k]);
                double y = _placesTop + top + _placeTitle / 2 + 2;
                var title = _in.Tall ? _sheet.Label(left + 18, y, wide - 36, PlaceNames[k], size * 1.1, "soft", "left", "semibold") : _sheet.Label(left + wide / 2, y, wide - 24, PlaceNames[k], size * 1.1, "soft", "center", "semibold");
                (title.Icon, title.Layer) = (PlaceIcons[k], -1);
            }
        }
        (double X, double Y, double W) At(Card c)
        {
            var (left, top, wide, _) = _placeBoxes[c.Column];
            double one = (wide - 24 - CardGap * (CardsAcross - 1)) / CardsAcross;
            return (left + 12 + c.Slot % CardsAcross * (one + CardGap) + one / 2, _placesTop + top + _placeTitle + c.Slot / CardsAcross * (_cardHigh + CardGap) + _cardHigh / 2, one);
        }
        var s = _states[state];
        var now = CardsAt(s);
        var keys = now.GroupBy(c => (c.Path, c.Version)).ToDictionary(g => g.Key, g => g.OrderByDescending(c => c.Column).ToList());
        var used = new HashSet<(string, string)>();
        double t = at ?? 0;
        // What is staged or stashed moves on together; what is new comes in where it is.
        foreach (var card in now)
        {
            var key = (card.Path, card.Version);
            // The same version in two places: the one further back is a card of its own.
            if (keys[key][0] != card) key = (card.Path, card.Version + " in " + card.Column);
            used.Add(key);
            var (x, y, w) = At(card);
            (string edge, string ink) = Look(card.State);
            if (!_cards.TryGetValue(key, out var known))
            {
                var made = _sheet.Box(x, y, w, _cardHigh, "", "head", edge);
                (made.Layer, made.Name) = (3, $"card {card.Path} v{card.Version}");
                var name = _sheet.Label(x - w / 2 + 12, y, w - 24 - size * 4.6, card.Path, size, "ink", "left").On(made);
                (name.Icon, name.IconSize, name.Layer, name.Name) = ("file", size * 1.1, 4, "name " + card.Path + " v" + card.Version);
                var word2 = _sheet.Label(x + w / 2 - 12, y, size * 4.5, card.State, size * 0.96, ink, "right", "semibold").On(made);
                (word2.Layer, word2.Name) = (4, "state " + card.Path + " v" + card.Version);
                if (at is not null)
                {
                    // Out of the cards that are there when a commit brings an older one back; else it pops up.
                    // The others make room first.
                    made.Show(t + 0.35, card.Column == 2 ? "fade" : "pop", 0.35);
                    if (card.Column == 0) made.Light(t + 0.35, t + 1.2);
                }
                _cards[key] = (made, word2, false);
                continue;
            }
            var (figure, word, gone) = known;
            if (gone)
            {
                figure.Move(t, x, y, 0).Fade(t + 0.3, 1, 0.3);
                _cards[key] = (figure, word, false);
            }
            else if (Math.Abs(figure.LastX - x) > 0.5 || Math.Abs(figure.LastY - y) > 0.5)
            {
                bool travels = _inPlace.GetValueOrDefault(key, card.Column) != card.Column;
                figure.Move(t, x, y, at is null ? 0 : travels ? 0.7 : 0.35);
                if (travels && at is not null) figure.Light(t, t + 1.0);
            }
            if (word.LastText != card.State) { word.Paint(t + 0.4, ink: ink, seconds: 0.2).Say(t + 0.4, card.State); figure.Paint(t + 0.4, edge: edge); }
        }
        _inPlace.Clear();
        foreach (var card in now) _inPlace[(card.Path, card.Version)] = card.Column;
        foreach (var key in _cards.Keys.Where(k => !used.Contains(k)).ToList())
        {
            var (figure, word, gone) = _cards[key];
            if (gone) continue;
            // A committed version leaves when the next one has come over it.
            figure.Hide(t + 0.4, 0.3);
            _cards[key] = (figure, word, true);
        }
    }

    private static (string Edge, string Ink) Look(string state) => state switch { "new" => ("good", "good"), "changed" => ("warn", "warn"), "deleted" or "conflict" => ("bad", "bad"), _ => ("line", "soft") };
}
