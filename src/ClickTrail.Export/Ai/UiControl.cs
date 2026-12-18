namespace ClickTrail.Export.Ai;

/// <summary>A top-level window on the screen.</summary>
public sealed record UiWindow(string Title, string? Program, int X, int Y, int Width, int Height);

/// <summary>An element of a program's interface, found through its accessibility information.</summary>
public sealed record UiElementFound(string? Name, string Type, string? Id, int X, int Y, int Width, int Height, bool Enabled)
{
    /// <summary>The middle of the element: where to click it.</summary>
    public int CenterX => X + Width / 2;
    public int CenterY => Y + Height / 2;
}

/// <summary>Thrown when the user has taken control back (the pointer moved to the top-left corner of the screen).</summary>
public sealed class UiControlStoppedException() :
    InvalidOperationException("The user stopped the assistant's control of this computer (the pointer was moved to the top-left corner). " +
                              "Ask the user before trying again; restart the server to allow control again.");

/// <summary>
/// Operates the computer's interface for an AI assistant that was explicitly allowed to (the server was started with
/// --allow-ui-control): look at windows and elements, click, type, press keys, scroll, take screenshots, open
/// programs. A banner shows while it is in control, and moving the pointer to the top-left corner of the screen stops
/// it for good. Typing into password fields is refused.
/// <para>The pointer moves as a person's hand moves a mouse (gentle curves at a human pace, a moment's settle before
/// a click), so a screen recording of what it does looks like a person teaching. Moving the mouse while it glides
/// stops that action.</para>
/// </summary>
public interface IUiControl
{
    /// <summary>True once the user has taken control back.</summary>
    bool Stopped { get; }
    IReadOnlyList<UiWindow> Windows();
    /// <summary>Elements whose name contains <paramref name="name"/> (and of <paramref name="type"/>), inside the window whose title contains <paramref name="window"/>.</summary>
    IReadOnlyList<UiElementFound> Find(string? window, string? name, string? type, int max);
    /// <summary>Brings the window whose title contains the text to the front; false when there is none.</summary>
    bool Focus(string window);
    void Click(int x, int y, string button, bool twice);
    /// <summary>Glides the pointer to a screen position without clicking (to show something while talking about it).</summary>
    void Move(int x, int y);
    /// <summary>
    /// Presses <paramref name="button"/> at the first point, moves through the others and lets go at the last: draws
    /// in painting programs, drags items, selects areas. <paramref name="smooth"/> draws a curve through the points;
    /// <paramref name="seconds"/> is how long the stroke takes (null: a calm hand's pace).
    /// </summary>
    void Drag(IReadOnlyList<(int X, int Y)> points, string button, bool smooth, double? seconds);
    void Type(string text);
    /// <summary>A key or combination: "Enter", "Ctrl+S", "Ctrl+Shift+P", "Alt+Tab", "F5".</summary>
    void Keys(string keys);
    void Scroll(int x, int y, int notches);
    /// <summary>A PNG of the whole screen, or of the window whose title contains <paramref name="window"/>.</summary>
    byte[] Screenshot(string? window);
    /// <summary>Opens a program, document or web address.</summary>
    void Launch(string target, string? arguments);
}
