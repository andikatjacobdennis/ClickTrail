namespace ClickTrail.Windows;

/// <summary>
/// Follows a head from one picture to the next. It is known by how it looked in the pictures in which it was turned to the camera, and
/// to each side; when it is lost, or was covered, it is looked for anew.
/// </summary>
/// <param name="pose">How the head was held where it was seen first, to look there when it is not found otherwise.</param>
/// <param name="keys">What the head looks like; it learns more on the way.</param>
/// <param name="held">How it was held in the two pictures before the first one; null when that is not known.</param>
/// <param name="finds">The system's finder of faces may be asked when it is lost.</param>
/// <param name="bridges">
/// Where it does not look like anything it is known by (the brows are raised, and little has been seen of it yet), it may be known by
/// the picture before: for a face that is followed while it is filmed.
/// </param>
internal sealed class HeadFollower(int width, int height, int fine, HeadPose pose, List<HeadMatch> keys, (HeadPose Pose, HeadPose Before)? held, bool finds, bool bridges = false)
{
    private (HeadPose Pose, HeadPose Before)? _held = held;
    /// <summary>In how many pictures it has not been seen now.</summary>
    private int _missing;
    /// <summary>The last picture in which it was seen, and one of those by which it is known until it looks as usual again.</summary>
    private (HeadPicture Picture, HeadPose Pose)? _last;
    private (HeadMatch? Match, HeadPicture Of)? _bridge;

    private static double Apart(HeadPose a, HeadPose b) => Math.Sqrt(Math.Pow(a.Turn - b.Turn, 2) + Math.Pow(a.Nod - b.Nod, 2) + 0.3 * Math.Pow(a.Tilt - b.Tilt, 2));

    /// <summary>How the head is held in the next picture, and its face laid out flat; none when it is not seen.</summary>
    public (HeadPose Pose, byte[]? Flat) Next(float[] greys)
    {
        HeadMatch.Found best = default;
        HeadPicture? picture = null;
        bool bridged = false;
        void Try(HeadPose guess, bool again, HeadMatch? by = null)
        {
            picture = FaceTracker.PartOf(greys, width, height, guess, again ? 0.8 : 0.3, fine);
            double most = 0;
            // The oldest that shows it as well as any is believed: in it, the least has added up.
            foreach (var key in by is not null ? new List<HeadMatch> { by } : keys.OrderBy(k => Apart(k.From, guess)).Take(3).OrderBy(k => keys.IndexOf(k)).ToList())
            {
                var f = key.Find(picture, guess);
                if (!Good(f, guess, again) || f.Like * f.Kept <= most + (most > 0 ? 0.08 : 0)) continue;
                (best, most) = (f, f.Like * f.Kept);
                if (best.Like > 0.8 && best.Kept > 0.7) break;
            }
        }
        if (_held is { } h)
        {
            // It goes on as it went, a little less.
            HeadPose p = h.Pose, b = h.Before;
            Try(_missing > 0 ? p : new(p.X + (p.X - b.X) * 0.7, p.Y + (p.Y - b.Y) * 0.7, p.Size, p.Tilt + (p.Tilt - b.Tilt) * 0.6, p.Turn + (p.Turn - b.Turn) * 0.6, p.Nod + (p.Nod - b.Nod) * 0.6), false);
            if (best.Like <= 0) Try(p, false);
            if (best.Like > 0) _bridge = null;
            else if (_last is { } seen)
            {
                // As long as one picture will do, it stays the same one: with each new one a little more adds up.
                if (_bridge is { Match: { } match }) Try(p, false, match);
                if (best.Like <= 0 && !ReferenceEquals(_bridge?.Of, seen.Picture))
                {
                    _bridge = (HeadMatch.Of(seen.Picture, seen.Pose, width), seen.Picture);
                    if (_bridge is { Match: { } newer }) Try(p, false, newer);
                }
                bridged = best.Like > 0;
            }
        }
        if (best.Like <= 0 && (_held is null || _missing is 0 or 3 or 8 || _missing % 15 == 14))
        {
            // Lost, or not seen yet: the face is looked for anew.
            foreach (var face in finds ? FaceTracker.Find(greys, width, height).Take(2) : Array.Empty<(double X, double Y, double W, double H)>())
                if (FaceTracker.PartsOf(greys, width, height, face) is { } found) Try(FaceTracker.Turned(greys, width, height, found).Pose, true);
            if (best.Like <= 0) Try(pose, true);
        }
        if (best.Like <= 0) { _missing++; return default; }
        // Turned further than before, it is known from there on by how it looks now.
        if (!bridged && best.Like > 0.6 && best.Kept > 0.6 && keys.Count < 16 && keys.All(k => Apart(k.From, best.Pose) > 0.2) && HeadMatch.Of(picture!, best.Pose, width) is { } more) keys.Add(more);
        _held = (best.Pose, _missing == 0 && _held is { } was ? was.Pose : best.Pose);
        _missing = 0;
        if (bridges) _last = (picture!, best.Pose);
        return (best.Pose, FlatFace.Of(picture!, best.Pose, width));
    }

    private static bool Good(HeadMatch.Found f, HeadPose guess, bool again) =>
        f.Inside > 0.4 && f.Like > (again ? 0.6 : 0.5) && f.Kept > (again ? 0.5 : 0.4) && f.Pose.Real && Math.Abs(f.Pose.Turn) < 1.05 && Math.Abs(f.Pose.Nod) < 0.85
        && f.Pose.Size / guess.Size is > 0.6 and < 1.7 && Math.Abs(f.Pose.X - guess.X) < guess.Size * (again ? 1.2 : 0.8) && Math.Abs(f.Pose.Y - guess.Y) < guess.Size * (again ? 1.2 : 0.8);
}
