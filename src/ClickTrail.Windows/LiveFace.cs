using ClickTrail.Core.Video;

namespace ClickTrail.Windows;

/// <summary>
/// Follows a face while it is filmed: each picture is read before the next one comes. First the face is looked for, then it is
/// learnt for a moment how this person looks, and from there on everything is measured against that, as in a film (see
/// <see cref="FaceTracker"/>). What comes later cannot be known here, so the film read afterwards is a little more exact.
/// </summary>
internal sealed class LiveFace
{
    /// <summary>In seconds: how long a face is learnt, and when what is known of it is worked out again from all that was seen since.</summary>
    internal const double Learn = 1.5;
    private static readonly double[] Again = { 1.5, 3, 6, 12, 30 };
    /// <summary>In seconds: one that is not seen for so long may be somebody else when it comes back.</summary>
    private const double Gone = 2.5;
    /// <summary>In seconds: how long it takes to go over to the face, and back when it is not seen.</summary>
    private const double Soft = 0.25;
    /// <summary>So many looks of a face are kept to know how it usually is.</summary>
    private const int Most = 240;
    /// <summary>In degrees: turned further, only one eye is seen well.</summary>
    private const double Aside = 10;

    private int _w, _h, _fine;
    /// <summary>The pictures from which a face is learnt, and those of them in which it was looked for.</summary>
    private readonly List<float[]> _first = new();
    private readonly List<FaceTracker.Look> _looks = new();
    private HeadFollower? _follower;
    private FaceReading? _reading, _before;
    private double _since, _read, _seenAt, _lookedAt, _keptAt, _at = double.NegativeInfinity, _seen;
    private readonly List<(HeadPose Pose, byte[] Flat)> _kept = new();
    private Task<FaceReading>? _better;
    private double _crooked;
    private int _round;
    private FaceMove _last = FaceMove.None;
    private readonly Calm[] _calm = Enumerable.Range(0, 11).Select(i => i switch
    {
        0 or 1 or 2 => new Calm(1.3, 7),            // where the head is and how near: in widths of the head
        3 or 4 or 5 => new Calm(1.3, 0.11),         // how it is held: in degrees
        6 or 7 => new Calm(6, 2.5),                 // eyes: a blink takes only a few pictures
        8 or 9 => new Calm(1.5, 1.8),               // brows
        _ => new Calm(5, 2.5),                      // the mouth
    }).ToArray();

    public LiveFaceState State { get; private set; }

    /// <summary>How wide the pictures should be: a small face is looked at in larger ones.</summary>
    public int Wide { get; private set; } = 640;

    /// <summary>Where the head is, in pixels: its middle behind the eyes, and the distance between the eyes; null when it is not seen.</summary>
    public (double X, double Y, double Size)? Head { get; private set; }

    /// <summary>Forgets the face: the next one that is found is learnt anew.</summary>
    public void StartOver()
    {
        (State, _follower, _reading, _before, _better, Head, _round) = (LiveFaceState.Looking, null, null, null, null, null, 0);
        _first.Clear();
        _looks.Clear();
        _kept.Clear();
    }

    /// <summary>What the face does in the next picture.</summary>
    /// <param name="light">How light each dot is, row by row.</param>
    /// <param name="at">When the picture was taken, in seconds.</param>
    public FaceMove Next(float[] light, int w, int h, double at)
    {
        if ((w, h) != (_w, _h)) { StartOver(); (_w, _h) = (w, h); }
        double step = Math.Clamp(at - _at, 0.001, 0.5);
        _at = at;
        FaceMove? now = State switch
        {
            LiveFaceState.Looking => Look(light),
            LiveFaceState.Learning => LearnFrom(light),
            _ => Follow(light),
        };
        // Where it is not seen, everything goes back softly to how it usually is.
        _seen = Math.Clamp(_seen + (now is null ? -step : step) / Soft, 0, 1);
        if (now is { } move) _last = Calmed(move, step);
        else _last = _last with { EyeL = 1, EyeR = 1, Mouth = 0 };
        return _last with { Seen = _seen };
    }

    // ------------------------------------------------------------------ looking and learning

    /// <summary>The face that the system finds in a picture, and what the picture says by itself about how it is held.</summary>
    private FaceTracker.Look? Found(float[] light, int number)
    {
        foreach (var box in FaceTracker.Find(light, _w, _h).Take(1))
        {
            if (FaceTracker.PartsOf(light, _w, _h, box) is not { } parts || parts.Apart < 6) continue;
            var (pose, even) = FaceTracker.Turned(light, _w, _h, parts);
            return new(number, FaceTracker.PartOf(light, _w, _h, pose, 0.9, _looks.Count == 0 ? HeadPicture.FineOf(pose.Size) : _fine), parts, pose, even);
        }
        return null;
    }

    private FaceMove? Look(float[] light)
    {
        if (Found(light, 0) is { } look) Begin(light, look);
        return null;
    }

    private void Begin(float[] light, FaceTracker.Look look)
    {
        // A small face says more in a larger picture; the next one is.
        if (look.Parts.Apart < 44 && Wide < 1280 && (int)Math.Min(1280, _w * 56 / Math.Max(4, look.Parts.Apart)) is var wide && wide > 1.1 * Wide) { Wide = wide; return; }
        StartOver();
        _fine = HeadPicture.FineOf(look.Pose.Size);
        _first.Add(light);
        Seen(look);
        (State, _since) = (LiveFaceState.Learning, _at);
    }

    private void Seen(FaceTracker.Look look)
    {
        _looks.Add(look);
        (_seenAt, Head) = (_at, (look.Pose.X, look.Pose.Y, look.Pose.Size));
    }

    /// <summary>For a moment the face is only looked at. Then it is learnt from all of these pictures at once, or it is begun anew.</summary>
    private FaceMove? LearnFrom(float[] light)
    {
        if (_first.Count % 3 == 0 && Found(light, _first.Count) is { } look) Seen(look);
        _first.Add(light);
        if (_at - _seenAt > 0.7) { StartOver(); return null; }
        if (_at - _since < Learn || _looks.Count < 8 && _at - _since < 2 * Learn) return null;
        if (!Learnt()) { StartOver(); return null; }
        (State, _since, _seenAt, _keptAt) = (LiveFaceState.Following, _at, _at, _at);
        _first.Clear();
        _looks.Clear();
        foreach (var c in _calm) c.Forget();
        return null;
    }

    /// <summary>
    /// As in a film, the head is known by the picture in which it is seen best. One picture alone says badly where straight ahead is,
    /// so all in which it was looked for are asked, and the middle of what they say is believed. False when it cannot be followed.
    /// </summary>
    private bool Learnt()
    {
        var best = _looks.MaxBy(l => l.Good(l.Pose))!;
        var pose = best.Pose;
        var (poses, flats) = (new HeadPose[_first.Count], new byte[]?[_first.Count]);
        for (int pass = 0; ; pass++)
        {
            if (HeadMatch.Of(best.Picture, pose, _w) is not { } match) return false;
            HeadFollower Follower() => new(_w, _h, _fine, pose, new() { match }, (pose, pose), true, true);
            void Go(HeadFollower with, int from, int to, int by) { for (int i = from; i != to; i += by) (poses[i], flats[i]) = with.Next(_first[i]); }
            // The one that goes on to the last picture follows from there on.
            _follower = Follower();
            Parallel.Invoke(() => Go(_follower, best.Number, _first.Count, 1), () => Go(Follower(), best.Number - 1, -1, -1));
            var known = _looks.Where(l => flats[l.Number] is not null).Select(l => (Look: l, Held: poses[l.Number])).ToArray();
            if (known.Length < 4) return false;
            double turned = Middle(known.Select(k => k.Held.Turn - k.Look.Pose.Turn)), nod = Middle(known.Select(k => k.Held.Nod));
            _crooked = Middle(known.Select(k => k.Held.Tilt - k.Look.Pose.Tilt));
            if (pass > 0 || Math.Abs(turned) < 0.1) break;
            HeadPose Held((FaceTracker.Look Look, HeadPose Held) k) => k.Held with { Turn = k.Held.Turn - turned, Nod = k.Held.Nod - nod, Tilt = k.Held.Tilt - _crooked };
            var better = known.MaxBy(k => k.Look.Good(Held(k)));
            (best, var held) = (better.Look, Held(better));
            pose = FaceTracker.PoseOf(best.Parts, _w, held.Turn, held.Tilt);
        }
        for (int i = 0; i < poses.Length; i++) if (flats[i] is { } flat) _kept.Add((poses[i], flat));
        // Most of the pictures have to show it, or something else was taken for a face.
        if (_kept.Count < Math.Max(6, poses.Length * 6 / 10)) return false;
        _reading = Made(_kept, _crooked, -1);
        // Later on, this first moment counts no more than any other.
        var some = _kept.Where((_, i) => i % 6 == 3).ToList();
        _kept.Clear();
        _kept.AddRange(some);
        return true;
    }

    private static FaceReading Made(IReadOnlyList<(HeadPose Pose, byte[] Flat)> from, double crooked, int hands)
    {
        var made = new FaceReading(from.Select(k => k.Pose).ToArray(), from.Select(k => k.Flat).ToArray(), crooked, hands);
        made.Read();
        return made;
    }

    private static double Middle(IEnumerable<double> values)
    {
        var v = values.ToArray();
        Array.Sort(v);
        return v.Length == 0 ? 0 : v.Length % 2 == 1 ? v[v.Length / 2] : (v[v.Length / 2 - 1] + v[v.Length / 2]) / 2;
    }

    // ------------------------------------------------------------------ following

    private FaceMove? Follow(float[] light)
    {
        var (pose, flat) = _follower!.Next(light);
        if (flat is null) { Missing(light); return null; }
        (State, _seenAt, Head) = (LiveFaceState.Following, _at, (pose.X, pose.Y, pose.Size));
        Keep(pose, flat);
        var now = _reading!.One(pose, flat);
        // What is known better goes over softly, or the character would jump.
        if (_before is not null && _at - _read < 1) now = FaceMove.Between(_before.One(pose, flat), now, Math.Clamp(_at - _read, 0, 1));
        else _before = null;
        // One that winks looks into the camera. Of a head turned to the side, the far eye is seen badly: it does what the near one does.
        return now.Turn > Aside ? now with { EyeR = now.EyeL } : now.Turn < -Aside ? now with { EyeL = now.EyeR } : now;
    }

    private void Missing(float[] light)
    {
        Head = null;
        if (_at - _seenAt < 2 * Soft) return;
        State = LiveFaceState.Lost;
        // After a while whoever is found is learnt anew: it may be somebody else, or the light is another.
        if (_at - _seenAt < Gone || _at - _lookedAt < 0.4) return;
        _lookedAt = _at;
        if (Found(light, 0) is { } look) Begin(light, look);
    }

    /// <summary>Some pictures of what the person does are kept, and from time to time what is usual is worked out from them again.</summary>
    private void Keep(HeadPose pose, byte[] flat)
    {
        if (_at - _keptAt >= 0.2)
        {
            _keptAt = _at;
            _kept.Add((pose, flat));
            if (_kept.Count > Most) for (int i = _kept.Count / 2; i > 0; i -= 2) _kept.RemoveAt(i - 1);
        }
        if (_better is { IsCompleted: true } done)
        {
            _better = null;
            if (done.IsCompletedSuccessfully && done.Result.Enough) (_before, _reading, _read) = (_reading, done.Result, _at);
        }
        if (_better is null && _at - _since >= (_round < Again.Length ? Again[_round] : Again[^1] * (_round - Again.Length + 2)))
        {
            _round++;
            // With one hand, and beside the following, which must not wait for it.
            var (some, crooked) = (_kept.ToArray(), _crooked);
            _better = Task.Run(() => Made(some, crooked, 1));
        }
    }

    private FaceMove Calmed(FaceMove m, double step)
    {
        double C(int i, double v) => _calm[i].Next(v, step);
        return new(1, C(0, m.X), C(1, m.Y), C(2, m.Near), C(3, m.Tilt), C(4, m.Turn), C(5, m.Nod), C(6, m.EyeL), C(7, m.EyeR), C(8, m.BrowL), C(9, m.BrowR), C(10, m.Mouth));
    }

    /// <summary>
    /// Takes the little trembling of the measuring away without knowing what comes next: what moves slowly is smoothed much, what
    /// moves quickly hardly, so that it does not lag behind.
    /// </summary>
    /// <param name="still">How quickly it follows what stands nearly still, in Hertz.</param>
    /// <param name="more">How much quicker for each unit a second that it moves.</param>
    internal sealed class Calm(double still, double more)
    {
        private double _value, _was, _speed;
        private bool _any;

        public void Forget() => _any = false;

        public double Next(double v, double step)
        {
            if (!_any) { (_any, _value, _was, _speed) = (true, v, v, 0); return v; }
            static double Share(double hertz, double step) => 1 / (1 + 1 / (2 * Math.PI * hertz * step));
            _speed += ((v - _was) / step - _speed) * Share(3, step);
            _was = v;
            return _value += (v - _value) * Share(still + more * Math.Abs(_speed), step);
        }
    }
}
