using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Controls;

namespace ClickTrail.Presentation.Controls;

/// <summary>
/// The part of a window that another one can lie over, such as the drawing board over the video editor. While it is covered, a
/// screen reader does not find what is in it either, and reads only what lies in front.
/// </summary>
public sealed class Underneath : DockPanel
{
    public static readonly DependencyProperty IsCoveredProperty = DependencyProperty.Register(nameof(IsCovered), typeof(bool), typeof(Underneath), new FrameworkPropertyMetadata(false, (o, _) =>
    {
        if (UIElementAutomationPeer.FromElement((Underneath)o) is not { } peer) return;
        peer.ResetChildrenCache();
        peer.InvalidatePeer();
        peer.RaiseAutomationEvent(AutomationEvents.StructureChanged);
    }));

    public bool IsCovered { get => (bool)GetValue(IsCoveredProperty); set => SetValue(IsCoveredProperty, value); }

    protected override AutomationPeer OnCreateAutomationPeer() => new Peer(this);

    private sealed class Peer(Underneath owner) : FrameworkElementAutomationPeer(owner)
    {
        protected override List<AutomationPeer>? GetChildrenCore() => ((Underneath)Owner).IsCovered ? null : base.GetChildrenCore();
        protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.Pane;
        protected override string GetClassNameCore() => nameof(Underneath);
        // It is only a place for others: what is in it is met as if it were not there.
        protected override bool IsControlElementCore() => false;
        protected override bool IsContentElementCore() => false;
    }
}
