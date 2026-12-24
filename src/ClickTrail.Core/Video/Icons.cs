using System.Globalization;
using System.Text;

namespace ClickTrail.Core.Video;

/// <summary>
/// Line icons for cards, labels and badges, drawn as shapes so they stay sharp at any size. Each is a path on a 24 by 24
/// grid, meant for a round-ended line about 2 wide.
/// </summary>
public static class Icons
{
    private const string Round = "M12,3 A9,9 0 1 1 11.99,3 Z ";

    private static readonly SortedDictionary<string, string> Paths = new(StringComparer.OrdinalIgnoreCase)
    {
        ["tick"] = "M5,12.8 L10,17.6 L19.5,6.6",
        ["cross"] = "M6,6 L18,18 M18,6 L6,18",
        ["plus"] = "M12,5 V19 M5,12 H19",
        ["minus"] = "M5,12 H19",
        ["warning"] = "M12,3.5 L22,20.5 H2 Z M12,10 V14.6 M12,17.4 V17.5",
        ["info"] = Round + "M12,11.2 V16.4 M12,7.6 V7.7",
        ["question"] = Round + "M9.3,9.4 A2.8,2.8 0 1 1 13.2,12 C12.3,12.4 12,12.9 12,13.8 M12,16.7 V16.8",
        ["idea"] = "M9,18 H15 M10.2,21 H13.8 M12,3 A6.2,6.2 0 0 0 8.3,14.1 C8.9,14.7 9,15.2 9,15.6 H15 C15,15.2 15.1,14.7 15.7,14.1 A6.2,6.2 0 0 0 12,3 Z",
        ["clock"] = Round + "M12,7 V12 L15.4,14",
        ["hourglass"] = "M6,3.5 H18 M6,20.5 H18 M7.5,3.5 C7.5,9 11,10.4 11,12 C11,13.6 7.5,15 7.5,20.5 M16.5,3.5 C16.5,9 13,10.4 13,12 C13,13.6 16.5,15 16.5,20.5",
        ["lock"] = "M6,11 H18 V20 H6 Z M8.5,11 V8 A3.5,3.5 0 0 1 15.5,8 V11 M12,14.6 V16.4",
        ["unlock"] = "M6,11 H18 V20 H6 Z M8.5,11 V7.6 A3.5,3.5 0 0 1 15.2,6.4 M12,14.6 V16.4",
        ["gear"] = Gear(),
        ["star"] = Star(),
        ["heart"] = "M12,20.5 C5,15.5 3,12 3,8.7 A4.7,4.7 0 0 1 12,6.6 A4.7,4.7 0 0 1 21,8.7 C21,12 19,15.5 12,20.5 Z",
        ["arrow-right"] = "M4,12 H20 M13.5,5.5 L20,12 L13.5,18.5",
        ["arrow-left"] = "M20,12 H4 M10.5,5.5 L4,12 L10.5,18.5",
        ["arrow-up"] = "M12,20 V4 M5.5,10.5 L12,4 L18.5,10.5",
        ["arrow-down"] = "M12,4 V20 M5.5,13.5 L12,20 L18.5,13.5",
        ["search"] = "M10.5,4 A6.5,6.5 0 1 1 10.49,4 Z M15.4,15.4 L20.5,20.5",
        ["user"] = "M12,4 A4,4 0 1 1 11.99,4 Z M4.5,20.5 C4.5,16.5 7.8,14.6 12,14.6 C16.2,14.6 19.5,16.5 19.5,20.5",
        ["users"] = "M9,5 A3.5,3.5 0 1 1 8.99,5 Z M2.5,19.5 C2.5,16 5.3,14.4 9,14.4 C12.7,14.4 15.5,16 15.5,19.5 M15.6,5.3 A3.5,3.5 0 0 1 15.6,11.7 M17.6,14.8 C19.9,15.4 21.5,17 21.5,19.5",
        ["home"] = "M3.5,11.5 L12,4 L20.5,11.5 M6,9.6 V20 H18 V9.6 M10,20 V14.5 H14 V20",
        ["mail"] = "M3,6 H21 V18.5 H3 Z M3.4,6.8 L12,13.5 L20.6,6.8",
        ["phone"] = "M8,3 H16 A1,1 0 0 1 17,4 V20 A1,1 0 0 1 16,21 H8 A1,1 0 0 1 7,20 V4 A1,1 0 0 1 8,3 Z M11,18 H13",
        ["laptop"] = "M5,5 H19 V15.5 H5 Z M5,15.5 L2.2,19.5 H21.8 L19,15.5",
        ["monitor"] = "M3,4.5 H21 V16 H3 Z M12,16 V20 M8,20 H16",
        ["camera"] = "M3,8 H7.5 L9,5.5 H15 L16.5,8 H21 V19 H3 Z M12,10 A3.3,3.3 0 1 1 11.99,10 Z",
        ["video"] = "M3,7 H15 V17 H3 Z M15,10.8 L21,7.5 V16.5 L15,13.2",
        ["mic"] = "M12,3 A3,3 0 0 1 15,6 V11 A3,3 0 0 1 9,11 V6 A3,3 0 0 1 12,3 Z M6,11 A6,6 0 0 0 18,11 M12,17 V21 M8.5,21 H15.5",
        ["speaker"] = "M4,9.5 H8 L13,5.5 V18.5 L8,14.5 H4 Z M16,9 A4.5,4.5 0 0 1 16,15 M18.5,6.5 A8,8 0 0 1 18.5,17.5",
        ["play"] = "M7,4.5 L19.5,12 L7,19.5 Z",
        ["pause"] = "M8.5,5 V19 M15.5,5 V19",
        ["stop"] = "M6,6 H18 V18 H6 Z",
        ["file"] = "M6,3 H14 L19,8 V21 H6 Z M14,3 V8 H19",
        ["folder"] = "M3,6 H9.5 L11.5,8.5 H21 V19 H3 Z",
        ["trash"] = "M4,6.5 H20 M9,6.5 V4 H15 V6.5 M6,6.5 L7,20.5 H17 L18,6.5 M10,10.5 V16.5 M14,10.5 V16.5",
        ["pencil"] = "M4,20 L5,15.5 L16,4.5 L19.5,8 L8.5,19 Z M13.5,7 L17,10.5",
        ["link"] = "M10,14 L14,10 M11.5,7.5 L14,5 A3.5,3.5 0 0 1 19,10 L16.5,12.5 M12.5,16.5 L10,19 A3.5,3.5 0 0 1 5,14 L7.5,11.5",
        ["download"] = "M12,4 V15 M7,10.5 L12,15.5 L17,10.5 M4,20 H20",
        ["upload"] = "M12,16 V5 M7,9.5 L12,4.5 L17,9.5 M4,20 H20",
        ["cloud"] = "M7,18.5 A4.5,4.5 0 0 1 6.6,9.6 A5.8,5.8 0 0 1 17.7,10.6 A4,4 0 0 1 17.5,18.5 Z",
        ["database"] = "M5,6 A7,2.8 0 1 1 19,6 A7,2.8 0 1 1 5,6 Z M5,6 V18 A7,2.8 0 0 0 19,18 V6 M5,12 A7,2.8 0 0 0 19,12",
        ["server"] = "M4,4 H20 V10.5 H4 Z M4,13.5 H20 V20 H4 Z M7.5,7.2 V7.3 M7.5,16.7 V16.8 M11,7.25 H16.5 M11,16.75 H16.5",
        ["code"] = "M8.5,7 L3.5,12 L8.5,17 M15.5,7 L20.5,12 L15.5,17 M13.5,5 L10.5,19",
        ["terminal"] = "M3,5 H21 V19 H3 Z M7,9.5 L10,12 L7,14.5 M12,15 H16.5",
        ["bug"] = "M12,8 A4.5,5.5 0 0 1 16.5,13.5 A4.5,5.5 0 0 1 7.5,13.5 A4.5,5.5 0 0 1 12,8 Z M12,8 V19 M9,5 L10.5,8.2 M15,5 L13.5,8.2 M3.5,9 L7.9,11.5 M20.5,9 L16.1,11.5 M3,14.5 H7.5 M21,14.5 H16.5 M4.5,20 L8.4,17.2 M19.5,20 L15.6,17.2",
        ["shield"] = "M12,3 L19.5,6 V11.5 C19.5,16 16.5,19.3 12,21 C7.5,19.3 4.5,16 4.5,11.5 V6 Z M8.5,11.8 L11.2,14.4 L15.8,9.2",
        ["key"] = "M8,8.5 A3.5,3.5 0 1 1 7.99,8.5 Z M11.5,12 H21 V15.5 M17,12 V14.6",
        ["bell"] = "M6,16.5 V11 A6,6 0 0 1 18,11 V16.5 L20,18.5 H4 Z M10,21 H14 M12,3 V5",
        ["calendar"] = "M4,6 H20 V20 H4 Z M4,10.5 H20 M8.5,3.5 V7.5 M15.5,3.5 V7.5",
        ["chart"] = "M4,4 V20 H20 M8.5,16.5 V12 M12.5,16.5 V8 M16.5,16.5 V10.5",
        ["trend"] = "M4,4 V20 H20 M7.5,15.5 L11.5,11 L14.5,13.5 L19.5,7.5 M15.5,7.5 H19.5 V11.5",
        ["pin"] = "M12,21 C7,15.5 5.5,12.7 5.5,9.7 A6.5,6.5 0 0 1 18.5,9.7 C18.5,12.7 17,15.5 12,21 Z M12,7.2 A2.5,2.5 0 1 1 11.99,7.2 Z",
        ["flag"] = "M5,21 V4 M5,5 H18.5 L15.5,9.2 L18.5,13.5 H5",
        ["eye"] = "M2,12 C5,7 8.5,5.5 12,5.5 C15.5,5.5 19,7 22,12 C19,17 15.5,18.5 12,18.5 C8.5,18.5 5,17 2,12 Z M12,9 A3,3 0 1 1 11.99,9 Z",
        ["globe"] = Round + "M3,12 H21 M12,3 C15,6 16,9 16,12 C16,15 15,18 12,21 C9,18 8,15 8,12 C8,9 9,6 12,3",
        ["book"] = "M12,6.5 C10,5 7,4.5 3.5,4.8 V18.3 C7,18 10,18.5 12,20 C14,18.5 17,18 20.5,18.3 V4.8 C17,4.5 14,5 12,6.5 Z M12,6.5 V20",
        ["bolt"] = "M13,3 L5,13.5 H11 L10,21 L19,10 H12.5 Z",
        ["fire"] = "M12,21 C8,21 5.5,18.3 5.5,15 C5.5,11.5 8,10 9,7.5 C9.5,6 9.3,4.5 9,3 C13,4.5 15,7.5 15,10.5 C16,10 16.3,9.2 16.4,8.4 C17.8,10.2 18.5,12.5 18.5,15 C18.5,18.3 16,21 12,21 Z",
        ["rocket"] = "M12,3 C16,5.5 17,9.5 16.5,14.5 H7.5 C7,9.5 8,5.5 12,3 Z M12,8 A1.8,1.8 0 1 1 11.99,8 Z M7.4,12 L4.5,16.5 L7.7,16 M16.6,12 L19.5,16.5 L16.3,16 M10,18 V20.3 M14,18 V20.3 M12,18 V21.5",
        ["processor"] = "M7,7 H17 V17 H7 Z M10,10 H14 V14 H10 Z M9.5,3.5 V7 M14.5,3.5 V7 M9.5,17 V20.5 M14.5,17 V20.5 M3.5,9.5 H7 M3.5,14.5 H7 M17,9.5 H20.5 M17,14.5 H20.5",
        ["cart"] = "M2.5,4 H5.5 L8,15.5 H18.5 L21,7.5 H6.3 M9.5,18.6 A1.1,1.1 0 1 1 9.49,18.6 Z M17,18.6 A1.1,1.1 0 1 1 16.99,18.6 Z",
        ["chat"] = "M4,5 H20 V16 H12 L7.5,20 V16 H4 Z",
        ["like"] = "M7,10.5 H3.5 V20 H7 Z M7,10.5 L11,3.5 C13,3.5 13.5,5 13.2,6.5 L12.6,9.5 H18.5 C20,9.5 20.8,10.7 20.4,12.2 L18.7,18.3 C18.4,19.4 17.6,20 16.5,20 H7",
        ["dislike"] = "M7,13.5 H3.5 V4 H7 Z M7,13.5 L11,20.5 C13,20.5 13.5,19 13.2,17.5 L12.6,14.5 H18.5 C20,14.5 20.8,13.3 20.4,11.8 L18.7,5.7 C18.4,4.6 17.6,4 16.5,4 H7",
        ["refresh"] = "M19.5,12 A7.5,7.5 0 1 1 17,6.4 M17.5,2.8 V6.8 H13.5",
        ["undo"] = "M8.5,5 L4,9.5 L8.5,14 M4,9.5 H14.5 A5,5 0 0 1 14.5,19.5 H9",
        ["redo"] = "M15.5,5 L20,9.5 L15.5,14 M20,9.5 H9.5 A5,5 0 0 0 9.5,19.5 H15",
        ["copy"] = "M8.5,8.5 H20 V20 H8.5 Z M5.5,15.5 H4 V4 H15.5 V5.5",
        ["save"] = "M4,4 H16.5 L20,7.5 V20 H4 Z M8,4 V9 H15.5 V4 M7.5,20 V13.5 H16.5 V20",
        ["filter"] = "M3.5,5 H20.5 L14,13 V19.5 L10,17 V13 Z",
        ["list"] = "M8.5,6 H20 M8.5,12 H20 M8.5,18 H20 M4.5,6 V6.1 M4.5,12 V12.1 M4.5,18 V18.1",
        ["menu"] = "M4,6.5 H20 M4,12 H20 M4,17.5 H20",
        ["more"] = "M5.5,12 V12.1 M12,12 V12.1 M18.5,12 V12.1",
        ["box"] = "M12,3 L20.5,7.5 V16.5 L12,21 L3.5,16.5 V7.5 Z M3.5,7.5 L12,12 L20.5,7.5 M12,12 V21",
        ["layers"] = "M12,3.5 L21,8.5 L12,13.5 L3,8.5 Z M3,12.5 L12,17.5 L21,12.5 M3,16.3 L12,21.3 L21,16.3",
        ["plug"] = "M9,3 V8 M15,3 V8 M6.5,8 H17.5 V11.5 A5.5,5.5 0 0 1 6.5,11.5 Z M12,17 V21",
        ["battery"] = "M3,8 H18.5 V16 H3 Z M21.2,11 V13 M6.5,11 V13 M9.5,11 V13 M12.5,11 V13",
        ["wifi"] = "M3,9.5 A13,13 0 0 1 21,9.5 M6,13 A8.5,8.5 0 0 1 18,13 M9,16.3 A4.2,4.2 0 0 1 15,16.3 M12,19.4 V19.5",
        ["sun"] = "M12,8 A4,4 0 1 1 11.99,8 Z M12,2.5 V4.5 M12,19.5 V21.5 M2.5,12 H4.5 M19.5,12 H21.5 M5.3,5.3 L6.7,6.7 M17.3,17.3 L18.7,18.7 M5.3,18.7 L6.7,17.3 M17.3,6.7 L18.7,5.3",
        ["moon"] = "M19.8,14.3 A8.2,8.2 0 1 1 9.7,4.2 A6.6,6.6 0 0 0 19.8,14.3 Z",
        ["target"] = Round + "M12,7 A5,5 0 1 1 11.99,7 Z M12,11.5 V12.5",
        ["trophy"] = "M7.5,4 H16.5 V10 A4.5,4.5 0 0 1 7.5,10 Z M7.5,5.5 H4 C4,9 5.5,10.5 7.7,10.8 M16.5,5.5 H20 C20,9 18.5,10.5 16.3,10.8 M12,14.5 V18 M8,20.5 H16 M9.5,18 H14.5",
        ["money"] = "M3,6.5 H21 V17.5 H3 Z M12,9.2 A2.8,2.8 0 1 1 11.99,9.2 Z M6,9.6 V9.7 M18,14.3 V14.4",
        ["graduate"] = "M12,5 L22,9.5 L12,14 L2,9.5 Z M6.5,11.7 V16.5 C9.5,19 14.5,19 17.5,16.5 V11.7 M22,9.5 V15",
        ["branch"] = "M7,7.5 V16.5 M7,3.5 A2,2 0 1 1 6.99,3.5 Z M7,16.5 A2,2 0 1 1 6.99,16.5 Z M17,5.5 A2,2 0 1 1 16.99,5.5 Z M17,9.5 C17,13.5 7,11.8 7,16.5",
        ["tag"] = "M3.5,4 H12 L20.5,12.5 L12.5,20.5 L3.5,11.5 Z M7.8,8.2 V8.3",
        ["test"] = "M9,3 H15 M10,3 V9.5 L4.5,18.5 A1.5,1.5 0 0 0 5.8,20.8 H18.2 A1.5,1.5 0 0 0 19.5,18.5 L14,9.5 V3 M7.5,14.5 H16.5",
        ["magnet"] = "M5,4 H9.5 V12 A2.5,2.5 0 0 0 14.5,12 V4 H19 V12 A7,7 0 0 1 5,12 Z M5,8 H9.5 M14.5,8 H19",
        ["robot"] = "M5,8.5 H19 V19 H5 Z M12,8.5 V5 M12,3.6 V3.7 M9,12.8 V13 M15,12.8 V13 M9.5,16 H14.5 M2.8,12 V15.5 M21.2,12 V15.5",
        ["eye-off"] = "M2,12 C5,7 8.5,5.5 12,5.5 C15.5,5.5 19,7 22,12 C19,17 15.5,18.5 12,18.5 C8.5,18.5 5,17 2,12 Z M12,9 A3,3 0 1 1 11.99,9 Z M4.5,20.5 L19.5,3.5",
    };

    private static readonly Dictionary<string, string> Also = new(StringComparer.OrdinalIgnoreCase)
    {
        ["check"] = "tick", ["ok"] = "tick", ["yes"] = "tick", ["x"] = "cross", ["no"] = "cross", ["close"] = "cross", ["alert"] = "warning", ["bulb"] = "idea", ["light"] = "idea",
        ["settings"] = "gear", ["cog"] = "gear", ["time"] = "clock", ["person"] = "user", ["people"] = "users", ["edit"] = "pencil", ["bin"] = "trash", ["delete"] = "trash",
        ["cpu"] = "processor", ["chip"] = "processor", ["email"] = "mail", ["add"] = "plus", ["location"] = "pin", ["web"] = "globe", ["flask"] = "test", ["package"] = "box",
        ["comment"] = "chat", ["sound"] = "speaker", ["thumbs-up"] = "like", ["thumbs-down"] = "dislike", ["graph"] = "chart", ["secure"] = "shield", ["fast"] = "bolt",
    };

    public static IReadOnlyList<string> Names { get; } = Paths.Keys.ToList();

    public static bool Has(string name) => Paths.ContainsKey(name) || Also.ContainsKey(name);

    /// <summary>The icon's path on its 24 by 24 grid, or null when there is none of that name.</summary>
    public static string? Path(string name) => Paths.GetValueOrDefault(Also.GetValueOrDefault(name, name));

    /// <summary>The icon a name may have meant.</summary>
    public static string? Near(string name) => UnknownNames.Nearest(name.ToLowerInvariant(), Names.Concat(Also.Keys));

    private static string Gear()
    {
        const int teeth = 8;
        var sb = new StringBuilder();
        for (int i = 0; i < teeth; i++)
        {
            // Each tooth: up its side, across its top, down its other side, and along to the next.
            double a = 2 * Math.PI * i / teeth - Math.PI / 2;
            foreach (var (turn, r) in new[] { (-0.24, 7.0), (-0.15, 9.4), (0.15, 9.4), (0.24, 7.0) })
                sb.Append(sb.Length == 0 ? 'M' : 'L').Append(At(a + turn, r)).Append(' ');
        }
        return sb.Append("Z M12,8.9 A3.1,3.1 0 1 1 11.99,8.9 Z").ToString();
    }

    private static string Star()
    {
        var sb = new StringBuilder();
        for (int i = 0; i < 10; i++) sb.Append(i == 0 ? 'M' : 'L').Append(At(Math.PI * i / 5 - Math.PI / 2, i % 2 == 0 ? 9.6 : 4.2)).Append(' ');
        return sb.Append('Z').ToString();
    }

    private static string At(double angle, double r) =>
        string.Create(CultureInfo.InvariantCulture, $"{12 + r * Math.Cos(angle):0.##},{12 + r * Math.Sin(angle):0.##}");
}
