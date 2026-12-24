using System.Windows.Markup;

namespace ClickTrail.Presentation.Controls;

/// <summary>A text of a window in the language of the windows: <c>{ctl:T 'Save the guide'}</c>.</summary>
[MarkupExtensionReturnType(typeof(string))]
public sealed class TExtension(string text) : MarkupExtension
{
    [ConstructorArgument("text")]
    public string Text { get; } = text;

    public override object ProvideValue(IServiceProvider serviceProvider) => T(Text);
}
