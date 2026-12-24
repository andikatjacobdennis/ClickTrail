using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Threading;

namespace ClickTrail.Presentation.Controls;

/// <summary>
/// A text that is marked as live (AutomationProperties.LiveSetting) is read out when it changes. The system only marks such a
/// text; nobody hears of a change unless the program says that there was one, which this does for every text of the app.
/// </summary>
internal static class LiveTexts
{
    /// <summary>Follows the text from inside, so that nothing holds on to a window that was closed.</summary>
    private static readonly DependencyProperty FollowedProperty = DependencyProperty.RegisterAttached("Followed", typeof(string), typeof(LiveTexts), new PropertyMetadata(null, (o, _) => Changed((TextBlock)o)));

#pragma warning disable CA2255 // It must be there before the first text is made, whoever makes it.
    [ModuleInitializer]
    internal static void Start() => AutomationProperties.LiveSettingProperty.OverrideMetadata(typeof(TextBlock), new FrameworkPropertyMetadata(AutomationLiveSetting.Off, (o, e) =>
    {
        if (e.NewValue is AutomationLiveSetting.Off) BindingOperations.ClearBinding(o, FollowedProperty);
        else BindingOperations.SetBinding(o, FollowedProperty, new Binding(nameof(TextBlock.Text)) { RelativeSource = RelativeSource.Self, Mode = BindingMode.OneWay });
    }));
#pragma warning restore CA2255

    /// <summary>For tests: a text was told.</summary>
    internal static event Action<TextBlock>? Told;

    private static void Changed(TextBlock text)
    {
        if (text.Text.Length == 0) return;
        // Often it becomes visible in the same moment: what nobody sees is not read out, what appears is.
        text.Dispatcher.BeginInvoke(DispatcherPriority.Background, () =>
        {
            if (!text.IsVisible && PresentationSource.FromVisual(text) is not null || text.Visibility != Visibility.Visible || text.Text.Length == 0) return;
            Told?.Invoke(text);
            if (AutomationPeer.ListenerExists(AutomationEvents.LiveRegionChanged))
                (UIElementAutomationPeer.FromElement(text) ?? UIElementAutomationPeer.CreatePeerForElement(text))?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
        });
    }
}
