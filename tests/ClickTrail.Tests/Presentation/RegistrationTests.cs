using System.Reflection;
using ClickTrail.Core.Editing;
using ClickTrail.Export;
using ClickTrail.Presentation;
using Prism.DryIoc;
using Xunit;

namespace ClickTrail.Tests.Presentation;

/// <summary>The app's container wires optional collaborators (they are constructor parameters with defaults).</summary>
public sealed class RegistrationTests : IDisposable
{
    private readonly TempDir _dir = new();
    public void Dispose() => _dir.Dispose();

    private static object? Field(object o, string name) =>
        o.GetType().GetField(name, BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(o);

    [Fact]
    public void Exporter_gets_the_video_writer_and_the_image_editor_gets_the_drawing_engine()
    {
        var container = new DryIocContainerExtension();
        PresentationRegistrations.Register(container, Path.Combine(_dir.Path, "sessions"), Path.Combine(_dir.Path, "settings.json"));
        var exporter = container.Resolve(typeof(IExportService));
        Assert.NotNull(Field(exporter, "_video"));
        var editor = container.Resolve(typeof(ISessionEditor));
        Assert.NotNull(Field(editor, "_annotator"));
        (Field(editor, "_annotator") as IDisposable)?.Dispose();
    }
}
