namespace ClickTrail.Core.Video;

public static partial class DiagramLayout
{
    /// <summary>
    /// Divide and conquer: the boxes split into their connected parts (boxes joined by lines, whichever way they lead),
    /// each part laid out on its own, and the parts packed in shelves in the order they were written (the part of the
    /// first box first). A shelf holds parts side by side across the layers, each starting at the shelf's first layer.
    /// The layers of a shelf line up, each as thick as its thickest box in any of its parts, so that the router's
    /// channels between layers hold for every part. Shelves follow one another down the layers. Of the ways to break the
    /// parts into shelves in order, the one kept lets the drawing be largest in a space of the given shape
    /// (<paramref name="aspect"/>: its width over its height), the fewest shelves when two tie. A part with a line that
    /// goes round the outside of its layers takes a shelf of its own, so that nothing is beside it in the way.
    ///
    /// Each part is small, so the exact methods of the stages (the exact order of a layer, the network simplex method)
    /// stay fast however many parts there are, and boxes of one part are never mixed in among another's.
    /// Returns null when the boxes are all one part.
    /// </summary>
    private static LayeredLayout? InParts(IReadOnlyList<(double W, double H)> sizes, IReadOnlyList<(int Upper, int Lower)> links,
        bool across, double layerGap, double gap, IReadOnlyList<PortStyle>? styles, double aspect)
    {
        int n = sizes.Count;
        var parent = Enumerable.Range(0, n).ToArray();
        int Find(int i)
        {
            while (parent[i] != i) i = parent[i] = parent[parent[i]];
            return i;
        }
        bool Valid((int Upper, int Lower) l) => l.Upper >= 0 && l.Lower >= 0 && l.Upper < n && l.Lower < n;
        foreach (var l in links.Where(Valid)) parent[Find(l.Upper)] = Find(l.Lower);
        var parts = Enumerable.Range(0, n).GroupBy(Find).Select(g => g.Order().ToList()).OrderBy(p => p[0]).ToList();
        if (parts.Count < 2) return null;

        var laid = new List<LayeredLayout>();
        foreach (var part in parts)
        {
            var index = new Dictionary<int, int>();
            for (int k = 0; k < part.Count; k++) index[part[k]] = k;
            var own = links.Where(l => Valid(l) && index.ContainsKey(l.Upper)).Select(l => (index[l.Upper], index[l.Lower])).ToList();
            var ownStyles = styles is null ? null : part.Select(b => b < styles.Count ? styles[b] : PortStyle.Spread).ToList();
            laid.Add(Layered(part.Select(b => sizes[b]).ToList(), own, across, layerGap, gap, null, null, ownStyles));
        }
        double Along(int p) => across ? laid[p].Height : laid[p].Width;
        double Thick(int p, int l) => laid[p].Bands[l].To - laid[p].Bands[l].From;

        // The parts broken into shelves in order: next fit within a length along the layers.
        List<List<int>> Shelves(double limit)
        {
            var shelves = new List<List<int>>();
            var shelf = new List<int>();
            double used = 0;
            for (int p = 0; p < parts.Count; p++)
            {
                bool alone = laid[p].Loops.Count > 0;
                if (shelf.Count > 0 && (alone || used + gap + Along(p) > limit + 1e-6))
                {
                    shelves.Add(shelf);
                    shelf = new List<int>();
                    used = 0;
                }
                shelf.Add(p);
                used += (shelf.Count > 1 ? gap : 0) + Along(p);
                if (alone)
                {
                    shelves.Add(shelf);
                    shelf = new List<int>();
                    used = 0;
                }
            }
            if (shelf.Count > 0) shelves.Add(shelf);
            return shelves;
        }
        // Each shelf's layers: where each starts and how thick it is.
        (double[] Top, double[] Thick, double Depth) LayersOf(List<int> shelf)
        {
            int count = shelf.Max(p => laid[p].Bands.Count);
            var thick = new double[count];
            foreach (int p in shelf)
                for (int l = 0; l < laid[p].Bands.Count; l++) thick[l] = Math.Max(thick[l], Thick(p, l));
            var top = new double[count];
            for (int l = 1; l < count; l++) top[l] = top[l - 1] + thick[l - 1] + layerGap;
            return (top, thick, top[^1] + thick[^1]);
        }
        double WidthOf(List<int> shelf) => shelf.Sum(Along) + gap * (shelf.Count - 1);
        (double Along, double Depth) Size(List<List<int>> shelves) =>
            (shelves.Max(WidthOf), shelves.Sum(s => LayersOf(s).Depth) + layerGap * (shelves.Count - 1));

        double total = parts.Count == 0 ? 0 : Enumerable.Range(0, parts.Count).Sum(Along) + gap * (parts.Count - 1);
        double widest = Enumerable.Range(0, parts.Count).Max(Along);
        List<List<int>>? best = null;
        double bestScale = -1;
        for (int count = 1; count <= parts.Count; count++)
        {
            var shelves = Shelves(Math.Max(widest, total / count));
            var (along, depth) = Size(shelves);
            // How large the drawing can be in the space: its width and height against the space's.
            double width = across ? depth : along, height = across ? along : depth;
            double scale = Math.Min(aspect / Math.Max(1e-9, width), 1 / Math.Max(1e-9, height));
            if (scale > bestScale * (1 + 1e-9)) (best, bestScale) = (shelves, scale);
        }

        // Every box, line and layer put where its shelf and its place in the shelf say.
        var (alongAll, depthAll) = Size(best!);
        var centres = new (double X, double Y)[n];
        var layerOf = new int[n];
        var bands = new List<(double From, double To)>();
        var passes = new Dictionary<(int Upper, int Lower), List<double>>();
        var loops = new List<(int Upper, int Lower)>();
        double shelfTop = 0;
        foreach (var shelf in best!)
        {
            var (top, thick, depth) = LayersOf(shelf);
            int first = bands.Count;
            for (int l = 0; l < top.Length; l++) bands.Add((shelfTop + top[l], shelfTop + top[l] + thick[l]));
            // Each shelf in the middle of the drawing's width.
            double start = (alongAll - WidthOf(shelf)) / 2;
            foreach (int p in shelf)
            {
                var part = parts[p];
                for (int k = 0; k < part.Count; k++)
                {
                    int l = laid[p].LayerOf[k];
                    double along = (across ? laid[p].Centres[k].Y : laid[p].Centres[k].X) + start;
                    double layer = shelfTop + top[l] + thick[l] / 2;
                    centres[part[k]] = across ? (layer, along) : (along, layer);
                    layerOf[part[k]] = first + l;
                }
                foreach (var (key, places) in laid[p].Passes) passes[(part[key.Upper], part[key.Lower])] = places.Select(x => x + start).ToList();
                loops.AddRange(laid[p].Loops.Select(l => (part[l.Upper], part[l.Lower])));
                start += Along(p) + gap;
            }
            shelfTop += depth + layerGap;
        }
        return across
            ? new LayeredLayout(centres.ToList(), depthAll, alongAll, new(), layerOf, bands, passes, loops)
            : new LayeredLayout(centres.ToList(), alongAll, depthAll, new(), layerOf, bands, passes, loops);
    }
}
