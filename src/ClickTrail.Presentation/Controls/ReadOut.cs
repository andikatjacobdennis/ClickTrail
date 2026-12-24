using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;

namespace ClickTrail.Presentation.Controls;

/// <summary>
/// Tells a screen reader something that is seen on the screen but that the keyboard is not at, such as the command that is chosen in
/// a list while one types in the box above it. Without a screen reader nothing happens.
/// </summary>
internal static class ReadOut
{
    /// <summary>For tests: what was told.</summary>
    internal static event Action<string>? Told;

    /// <param name="from">The thing on the window that it belongs to.</param>
    public static void Say(UIElement from, string text)
    {
        if (text.Length == 0) return;
        Told?.Invoke(text);
        if (!AutomationPeer.ListenerExists(AutomationEvents.Notification)) return;
        // What was said before about the same thing is out of date.
        (UIElementAutomationPeer.FromElement(from) ?? UIElementAutomationPeer.CreatePeerForElement(from))?
            .RaiseNotificationEvent(AutomationNotificationKind.Other, AutomationNotificationProcessing.MostRecent, text, "ClickTrail." + from.GetType().Name);
    }
}
