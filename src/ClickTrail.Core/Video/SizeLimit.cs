using System.Globalization;

namespace ClickTrail.Core.Video;

/// <summary>What a video whose file must not be larger than asked (<c>encoding.megabytes</c>) does with its room: sound, picture, and what is said about it.</summary>
public static class SizeLimit
{
    /// <summary>A megabyte is counted as 1,000,000 bytes, the smaller of its two meanings, so the file fits either way.</summary>
    public const double Megabyte = 1_000_000;

    /// <summary>The smallest and the largest file that can be asked for, in megabytes.</summary>
    public const double Least = 0.5, Most = 100_000;

    /// <summary>The lowest quality a video is coded to for its size. Below it, small letters get dirty edges and soft backgrounds fall into blocks.</summary>
    public const int LeastQuality = 25;

    /// <summary>From here on down, soft backgrounds may show blocks: that is said.</summary>
    private const int Rough = 40;

    /// <summary>The bit rates the system's sound coder takes, best first.</summary>
    private static readonly uint[] SoundRates = { 192_000, 160_000, 128_000, 96_000 };

    /// <summary>The bit rate of a sound track without a wanted size.</summary>
    public static uint UsualSoundRate(int channels) => channels == 2 ? 192_000u : 128_000u;

    /// <summary>
    /// The bit rate of each sound track: the usual one while all <paramref name="tracks"/> together take at most their <paramref name="share"/> of
    /// the file, else the best one that does, and never less than 96 kbit/s, where speech is still clear.
    /// </summary>
    public static uint SoundRate(double? megabytes, double seconds, int tracks, int channels, double share = 1 / 3.0)
    {
        uint usual = UsualSoundRate(channels);
        if (megabytes is not { } size) return usual;
        return SoundRates.Where(r => r <= usual).FirstOrDefault(r => SoundBytes(r, seconds, tracks) <= size * Megabyte * share, SoundRates[^1]);
    }

    private static double SoundBytes(uint rate, double seconds, int tracks) => rate / 8.0 * Math.Max(0, seconds) * Math.Max(1, tracks);

    /// <summary>Room for what else goes into the file: captions, chapters, the description and a small cover picture.</summary>
    public static long Details(VideoComposition composition)
    {
        long words = composition.Scenes.Sum(s => (long)(s.Narration?.Length ?? 0));
        return 90_000 + words * 3 * (1 + (composition.Languages?.Count ?? 0)) + (composition.Description?.Length ?? 0) * 2L;
    }

    /// <summary>What is wrong with the wanted size before anything is made: the sound alone leaves the picture next to nothing. Null when nothing is.</summary>
    public static string? Problem(VideoComposition composition, double seconds)
    {
        if (composition.Encoding?.Megabytes is not { } size) return null;
        int tracks = 1 + (composition.Languages?.Count ?? 0) + (composition.Voice.SlowTrack is null ? 0 : 1)
                     + (composition.Scenes.Any(s => !string.IsNullOrWhiteSpace(s.Description)) ? 1 : 0);
        double sound = SoundBytes(SoundRates[^1], seconds, tracks);
        if (sound < size * Megabyte * 0.6) return null;
        return $"The file may take {Size(size * Megabyte)}, and its sound alone needs about {Size(sound)}{(tracks > 1 ? $" for {tracks} sound tracks" : "")}: "
               + "that leaves too little for the picture. Allow more (\"encoding.megabytes\"), or make a shorter video" + (tracks > 1 ? " or fewer sound tracks." : ".");
    }

    /// <summary>What to say about the quality the picture got.</summary>
    /// <param name="fits">Whether the picture fits the room it was given.</param>
    public static string Quality(double megabytes, int usual, int least, int most, bool fits)
    {
        string got = least == most ? $"quality {least}" : $"quality {least} to {most}";
        if (!fits)
            return $"Even at {got}, the lowest at which small text stays clean, the picture is too large for {Size(megabytes * Megabyte)}. "
                   + "A smaller picture, fewer frames a second or a shorter video would fit.";
        return $"To stay within {Size(megabytes * Megabyte)}, the picture was coded at {got} instead of {usual}."
               + (least < Rough ? " Soft backgrounds may show blocks: a smaller picture (\"resolution\": \"HD\") would look cleaner in a file of this size." : "");
    }

    /// <summary>What to say about the finished file.</summary>
    public static string Result(long bytes, double megabytes) => bytes <= megabytes * Megabyte
        ? $"The file takes {Size(bytes)} of the {Size(megabytes * Megabyte)} allowed."
        : $"The file takes {Size(bytes)}, more than the {Size(megabytes * Megabyte)} allowed.";

    /// <summary>"7.9 MB", in millions of bytes, rounded up: a file just over a limit never reads as the limit.</summary>
    public static string Size(double bytes)
    {
        double steps = bytes >= 10 * Megabyte ? 10 : 100;
        return (Math.Ceiling(bytes / Megabyte * steps - 1e-6) / steps).ToString("0.##", CultureInfo.InvariantCulture) + " MB";
    }
}

/// <summary>
/// Works out the quality of each piece of a video whose picture must not take more room than given. The video was made once at its usual quality,
/// so the size of each piece is known there. How much smaller a lower quality makes it depends on what is seen (from a twentieth for a slow zoom
/// over a photo to four fifths for a page of code), so a few pieces are tried first, and each piece is expected to do as those that are as busy as it is.
/// Then the pieces are made one after another, each at the best quality that leaves enough for the rest, put right by what the finished ones really took.
/// Neighbours differ so little that nobody sees it.
/// </summary>
public sealed class SizeFit
{
    /// <summary>The share of the room that is planned with: what is a little larger than expected still fits.</summary>
    private const double Aim = 0.975;

    /// <summary>
    /// Qualities go in steps of this much, and from one piece to the next by one step at most. A coder hardly tells two in between apart, and after a small
    /// change to the video most pieces get the quality they had, so they are used again.
    /// </summary>
    internal const int Step = 2;

    /// <summary>A better quality is only given on the way when more than this share of the room would stay empty: small differences do not count.</summary>
    private const double Worth = 0.07;

    /// <summary>At most this many qualities are tried.</summary>
    internal const int MostTries = 4;

    /// <summary>Two qualities this near are mostly the same to a coder.</summary>
    private const int Near = 3;

    private readonly (long Bytes, int Frames)[] _first;
    private readonly long _room;
    private readonly int _usual, _least;

    // The pieces that are tried, the calmest first; and for each piece, which of them it is like and by how much.
    private readonly int[] _samples;
    private readonly (int Sample, double Part)[][] _like;
    // For each of them: the bytes, at the usual quality, of the pieces like it that have no quality yet.
    private readonly double[] _coming;
    // Quality → how large each of them is there, as a share of its size at the usual quality.
    private readonly SortedDictionary<int, double[]> _tried = new();

    private readonly int[] _quality;     // 0: not chosen yet
    private readonly long[] _bytes;      // 0: not made yet
    private readonly double[] _guess;
    private double _open, _expected, _taken;
    private int _last, _rounds;
    private int? _all;

    /// <param name="first">Each piece as it was made at the usual quality: its bytes and its frames.</param>
    /// <param name="quality">The usual quality.</param>
    /// <param name="room">The most bytes all pieces may take together.</param>
    public SizeFit(IReadOnlyList<(long Bytes, int Frames)> first, int quality, long room)
    {
        if (first.Count == 0) throw new ArgumentException("There are no pieces.", nameof(first));
        (_first, _usual, _room) = (first.Select(p => (Math.Max(1, p.Bytes), Math.Max(1, p.Frames))).ToArray(), quality, Math.Max(1, room));
        _least = Math.Min(SizeLimit.LeastQuality, quality);
        (_quality, _bytes, _guess) = (new int[_first.Length], new long[_first.Length], new double[_first.Length]);
        _samples = Choose();
        _like = Enumerable.Range(0, _first.Length).Select(Like).ToArray();
        _coming = new double[_samples.Length];
        for (int i = 0; i < _first.Length; i++) foreach (var (s, part) in _like[i]) _coming[s] += _first[i].Bytes * part;
        _tried[quality] = Enumerable.Repeat(1.0, _samples.Length).ToArray();
    }

    /// <summary>All pieces get one quality, for a coder that says in the pieces what quality they have: others could not be joined.</summary>
    public bool Same { get; set; }

    /// <summary>The pieces that are tried first.</summary>
    public IReadOnlyList<int> Samples => _samples;

    /// <summary>The bytes of all pieces as they are made now.</summary>
    public long Total => _bytes.Sum();

    /// <summary>Whether all pieces are made and fit.</summary>
    public bool Fits => _bytes.All(b => b > 0) && Total <= _room;

    /// <summary>The quality a piece has now.</summary>
    public int this[int piece] => _quality[piece];

    /// <summary>The lowest and the highest quality in use.</summary>
    public (int Least, int Most) Used => (_quality.Min(), _quality.Max());

    /// <summary>How busy a piece is: the logarithm of what each of its frames takes.</summary>
    private double Busy(int piece) => Math.Log(_first[piece].Bytes / (double)_first[piece].Frames);

    /// <summary>
    /// Pieces that stand for the whole: in the order of how busy they are, one from each equal share of the bytes, so calm and busy parts count as much
    /// as they weigh. Which one of a share is settled by the piece itself, so after a small change to the video mostly the same ones are tried. Of a short
    /// video all are.
    /// </summary>
    private int[] Choose()
    {
        var order = Enumerable.Range(0, _first.Length).OrderBy(Busy).ThenBy(i => i).ToArray();
        if (order.Length <= 6) return order;
        int count = Math.Min(8, 4 + order.Length / 25);
        double all = _first.Sum(p => (double)p.Bytes), sum = 0;
        var chosen = new (int Piece, uint Draw)?[count];
        foreach (int i in order)
        {
            int share = Math.Min(count - 1, (int)((sum + _first[i].Bytes / 2.0) / all * count));
            sum += _first[i].Bytes;
            uint draw = (uint)(_first[i].Bytes * 31 + _first[i].Frames) * 2654435769u;
            if (chosen[share] is not { } before || draw < before.Draw) chosen[share] = (i, draw);
        }
        return chosen.Where(c => c is not null).Select(c => c!.Value.Piece).ToArray();
    }

    /// <summary>The tried pieces that are as busy as a piece: the one just below it and the one just above.</summary>
    private (int Sample, double Part)[] Like(int piece)
    {
        int own = Array.IndexOf(_samples, piece);
        if (own >= 0) return new[] { (own, 1.0) };
        double busy = Busy(piece);
        int above = Array.FindIndex(_samples, s => Busy(s) >= busy);
        if (above < 0) return new[] { (_samples.Length - 1, 1.0) };
        if (above == 0) return new[] { (0, 1.0) };
        double low = Busy(_samples[above - 1]), high = Busy(_samples[above]), part = high - low < 1e-9 ? 1 : (busy - low) / (high - low);
        return new[] { (above - 1, 1 - part), (above, part) };
    }

    /// <summary>The quality to try the <see cref="Samples"/> at; null when enough is known to begin.</summary>
    public int? Next()
    {
        if (_tried.Count > MostTries) return null;
        double want = _room * Aim;
        var sizes = _tried.Keys.ToDictionary(q => q, All);
        // Near enough: the pieces themselves put the rest right.
        if (sizes.Where(t => t.Value <= want && t.Value >= want * 0.9).Select(t => t.Key).DefaultIfEmpty(0).Max() is var good and > 0)
        {
            // Every piece was tried at it, so what it comes to is known better than for any other.
            if (_samples.Length == _first.Length) _all = good;
            return null;
        }
        int large = sizes.Where(t => t.Value > want).Select(t => t.Key).DefaultIfEmpty(_usual).Min();
        int fits = sizes.Where(t => t.Value <= want).Select(t => t.Key).DefaultIfEmpty(0).Max();
        int next = OnStep(Math.Min(Best(All, want), large - Near));
        return next <= fits || _tried.ContainsKey(next) ? null : next;
    }

    /// <summary>A quality on one of the steps, which are counted from the lowest one; the usual quality is one of its own.</summary>
    private int OnStep(int quality) => quality >= _usual ? _usual : quality <= _least ? _least : quality - (quality - _least) % Step;

    /// <summary>The bytes the <see cref="Samples"/> took at a quality, in the same order.</summary>
    public void Tried(int quality, IReadOnlyList<long> bytes) =>
        _tried[quality] = _samples.Select((s, i) => Math.Max(1, bytes[i]) / (double)_first[s].Bytes).ToArray();

    /// <summary>What the pieces without a quality would take together at a quality.</summary>
    private double All(int quality)
    {
        double sum = 0;
        for (int s = 0; s < _coming.Length; s++) sum += _coming[s] * Share(s, quality);
        return sum;
    }

    /// <summary>What a piece is expected to take at a quality.</summary>
    private double Expected(int piece, int quality) => _first[piece].Bytes * _like[piece].Sum(l => l.Part * Share(l.Sample, quality));

    /// <summary>
    /// How large a tried piece is at a quality, as a share of its size at the usual one: as tried; between two tries on the line between their logarithms;
    /// and below them all as most videos go on. Coders make a lower quality larger now and then: then the larger size is planned with.
    /// </summary>
    internal double Share(int sample, int quality)
    {
        double most = 0;
        (int Quality, double Share)? under = null;
        foreach (var (q, shares) in _tried)
        {
            most = Math.Max(most, shares[sample]);
            if (q == quality) return most;
            if (q < quality) { under = (q, most); continue; }
            if (under is not { } low) return most * Usually(quality) / Usually(q);
            if (q - low.Quality <= Near) return most;
            double part = (quality - low.Quality) / (double)(q - low.Quality);
            return Math.Exp(Math.Log(low.Share) + part * (Math.Log(most) - Math.Log(low.Share)));
        }
        return most;
    }

    // Measured on lessons with cards, code and screens in Full HD: the size at each quality against that at 90.
    private static readonly (int Quality, double Share)[] Curve =
        { (1, 0.15), (10, 0.17), (20, 0.23), (30, 0.29), (40, 0.36), (50, 0.44), (60, 0.55), (70, 0.67), (80, 0.79), (90, 1), (100, 1.45) };

    /// <summary>The size of a usual video at a quality, against that at 90.</summary>
    private static double Usually(int quality)
    {
        int i = Math.Max(1, Array.FindIndex(Curve, c => c.Quality >= quality));
        var (low, high) = (Curve[i - 1], Curve[i]);
        return low.Share + (quality - low.Quality) / (double)(high.Quality - low.Quality) * (high.Share - low.Share);
    }

    /// <summary>The best quality at which it takes at most this much.</summary>
    private int Best(Func<int, double> size, double most)
    {
        for (int q = _usual; q > _least; q = OnStep(q - 1)) if (size(q) <= most) return q;
        return _least;
    }

    /// <summary>The quality for the next piece. Pieces are asked for in order; the results given by then count (<see cref="Done"/>).</summary>
    public int QualityOf(int piece)
    {
        int quality = _all ?? _last;
        if (_all is null && (_last == 0 || !Same))
        {
            // What the finished pieces took against what was expected of them: believed a little more with every one.
            double want = _room * Aim, trust = _room * 0.2, off = (_taken + trust) / (_expected + trust);
            double Whole(int rest) => _taken + (_open + All(rest)) * off;
            // The first quality is kept as long as it does.
            if (_last == 0) quality = Best(Whole, want);
            else if (Whole(_last) > want) quality = OnStep(_last - Step);
            else if (Whole(_last) < want * (1 - Worth) && Whole(OnStep(_last + Step)) <= want) quality = OnStep(_last + Step);
        }
        _quality[piece] = _last = quality;
        foreach (var (s, part) in _like[piece]) _coming[s] = Math.Max(0, _coming[s] - _first[piece].Bytes * part);
        _open += _guess[piece] = Expected(piece, quality);
        return quality;
    }

    /// <summary>A piece is made, at the quality given for it.</summary>
    public void Done(int piece, long bytes)
    {
        if (_bytes[piece] == 0)
        {
            _open -= _guess[piece];
            _expected += _guess[piece];
            _taken += bytes;
        }
        _bytes[piece] = Math.Max(1, bytes);
    }

    /// <summary>
    /// The pieces to make once more, smaller, because all of them together are still too large: the largest ones, as few as should do. Empty when they fit,
    /// and when none can be made smaller.
    /// </summary>
    public IReadOnlyList<(int Piece, int Quality)> Again()
    {
        double over = Total - _room;
        var again = new List<(int Piece, int Quality)>();
        if (over <= 0) return again;
        int less = 2 * Step * ++_rounds;
        foreach (int i in Enumerable.Range(0, _bytes.Length).OrderByDescending(i => _bytes[i]).ThenBy(i => i))
        {
            int lower = OnStep(_quality[i] - less);
            if (lower == _quality[i]) continue;
            again.Add((i, lower));
            // A little less is saved than expected.
            over -= _bytes[i] * Math.Max(0, 1 - Expected(i, lower) / Expected(i, _quality[i])) * 0.8;
            if (over <= 0 && !Same) break;
        }
        foreach (var (piece, quality) in again) _quality[piece] = quality;
        return again;
    }
}
