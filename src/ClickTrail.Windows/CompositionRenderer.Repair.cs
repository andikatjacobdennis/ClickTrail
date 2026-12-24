using System.Windows.Media.Imaging;
using ClickTrail.Core.Video;

namespace ClickTrail.Windows;

/// <summary>Filmed clips put right (see <see cref="ClipRepair"/>): which part of each is shown, and where its places go.</summary>
public sealed partial class CompositionRenderer
{
    /// <summary>The seconds of a clip that are shown.</summary>
    private static (double From, double To) Played(ClipPlay play, double shown, double seconds)
    {
        double end = Math.Min(play.To ?? double.PositiveInfinity, seconds > 0 ? seconds : double.PositiveInfinity), from = Math.Min(play.From, end);
        end = play.Play.ToLowerInvariant() switch
        {
            "hold" => from,
            "once" => Math.Min(end, from + Math.Max(0, shown) * play.Speed),
            _ => end,
        };
        return (from, double.IsInfinity(end) ? from : end);
    }

    /// <summary>A clip as it is shown, when something is put right in it; null when it plays as it was filmed.</summary>
    internal static ClipRepairer.Shot? ShotOf(ClipRepair? repair, string clip, ClipPlay play, double shown, (int Width, int Height, double Seconds, double Rate) facts)
    {
        if (repair is not { Any: true }) return null;
        var (from, to) = Played(play, Math.Round(shown, 3), facts.Seconds);
        return new ClipRepairer.Shot(clip, repair, from, to);
    }

    /// <summary>The clip of an element as it is shown.</summary>
    internal static ClipRepairer.Shot? ShotOf(double sceneLength, PlannedElement p, (int Width, int Height, double Seconds, double Rate) facts) =>
        ShotOf(p.Element.Repair, p.Element.Clip!, p.Element.Play ?? new ClipPlay(), (double.IsInfinity(p.End) ? sceneLength : p.End) - p.Start, facts);

    /// <summary>A picture of a clip that plays from its beginning to its end, put right.</summary>
    private BitmapSource? Repaired(ClipRepair? repair, string clip, int number, int width) =>
        repair is { Any: true } && Clips.Facts(clip) is { } facts ? Clips.Repairs.Of(new ClipRepairer.Shot(clip, repair, 0, facts.Seconds))?.Picture(number, width) : Clips.Get(clip, number, width);

    private static string RepairName(ClipRepair? repair) => repair is { Any: true } ? "|" + new ClipRepairer.Shot("", repair, 0, 0).Name : "";

    /// <summary>
    /// Where something followed in a clip is in the picture that is shown (in shares of it): where it was filmed, or when the
    /// clip is steadied or its lens put right, where that place has gone.
    /// </summary>
    private (double X, double Y) OnFilm(SceneNow now, PlannedElement film, (int Width, int Height, double Seconds, double Rate) facts, MotionTracker.Way? way, ElementTrack track, (int Number, double Between) at)
    {
        var place = way?.At(at.Number, at.Between) ?? (track.X, track.Y);
        if (ShotOf(now.Length, film, facts) is not { } shot || Clips.Repairs.Of(shot) is not { Steady: { } steady } work) return place;
        var (x, y) = On(at.Number);
        if (at.Between > 0.01) { var (x2, y2) = On(at.Number + 1); (x, y) = (x + (x2 - x) * at.Between, y + (y2 - y) * at.Between); }
        return (x, y);

        (double X, double Y) On(int number)
        {
            var (u, v) = way?.At(number, 0) ?? (track.X, track.Y);
            (double Px, double Py) p = (u - 0.5, (v - 0.5) * work.Height);
            // A followed way is smoothed a little, which takes some of the shake out of it; here all of it is needed.
            if (way is not null && work.Repair.Steadies && number > way.First && number < way.First + way.X.Length - 1 && !work.Apart(number - 1, number + 1))
            {
                var (a, b) = (work.Moves.Between(number, number - 1).At(p.Px, p.Py), work.Moves.Between(number, number + 1).At(p.Px, p.Py));
                p = (p.Px - (a.X + b.X - 2 * p.Px) / 4, p.Py - (a.Y + b.Y - 2 * p.Py) / 4);
            }
            var (sx, sy) = steady.Shown(number, p.Px, p.Py);
            return (sx + 0.5, sy / work.Height + 0.5);
        }
    }
}
