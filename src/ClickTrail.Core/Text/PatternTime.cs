using System.Text.RegularExpressions;

namespace ClickTrail.Core.Text;

/// <summary>
/// How long a pattern may look through a text. This is real time: on a busy computer a program may get none of it for a while, and a
/// computer that sleeps counts its sleep. So it is far more than any pattern needs, and is there for texts that were made to take for ever.
/// </summary>
public static class PatternTime
{
    /// <summary>In milliseconds, for patterns that are made when ClickTrail is built.</summary>
    public const int Limit = 10_000;

    public static readonly TimeSpan Span = TimeSpan.FromMilliseconds(Limit);

    /// <summary>Does something with patterns, and does it once more when the time was over.</summary>
    /// <param name="otherwise">What counts when that does not help.</param>
    public static T Twice<T>(Func<T> look, Func<T> otherwise)
    {
        for (int tries = 0; tries < 2; tries++)
            try { return look(); }
            catch (RegexMatchTimeoutException) { }
        return otherwise();
    }
}
