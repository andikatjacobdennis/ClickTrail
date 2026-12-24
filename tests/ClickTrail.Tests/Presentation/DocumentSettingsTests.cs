using System.IO;
using System.Windows.Media;
using ClickTrail.Core.Settings;
using ClickTrail.Core.Storage;
using ClickTrail.Presentation.ViewModels;
using Xunit;

namespace ClickTrail.Tests.Presentation;

/// <summary>The Saving page: choosing, changing and keeping a template for documents.</summary>
public sealed class DocumentSettingsTests : IDisposable
{
    private readonly TempDir _dir = new();
    private readonly InMemorySettingsService _settings = new();
    private readonly FakeFiles _files = new();
    private readonly FakeMessages _messages = new();
    public void Dispose() => _dir.Dispose();

    private SettingsViewModel Page() => new(_settings, _files, _messages) { LookFolder = Path.Combine(_dir.Path, "templates") };

    [Fact]
    public void A_template_brings_its_choices_and_your_colours_stay()
    {
        var page = Page();
        Assert.Equal("Plain", page.SelectedLook!.Name);
        page.LookAccent = "#0B6E4F";
        Assert.Equal(Color.FromRgb(0x0B, 0x6E, 0x4F), ((SolidColorBrush)page.LookAccentBrush).Color);
        page.SelectedLook = page.Looks.Single(l => l.Name == "Work instruction");
        Assert.True(page.LookCover && page.LookContents && !page.LookDetails);
        Assert.Equal("{title}", page.LookHeader);
        Assert.Equal("#0B6E4F", page.LookAccent);
        Assert.Equal("", page.LookNote);

        page.LookLayout = DocumentLayout.Side;
        Assert.Contains("Changed from \"Work instruction\"", page.LookNote);
        page.WikiText = WikiMarkup.Numbered;
        Assert.Empty(page.Apply());
        var kept = _settings.Current.Look!;
        Assert.Equal(("Work instruction", "#0B6E4F", DocumentLayout.Side, true), (kept.Name, kept.Accent, kept.Layout, kept.Cover));
        Assert.Equal(WikiMarkup.Numbered, _settings.Current.Markdown!.Wiki);

        // The page opens the next time as it was left.
        var again = Page();
        Assert.Equal(DocumentLayout.Side, again.LookLayout);
        Assert.Equal("Work instruction", again.SelectedLook!.Name);
        Assert.Equal(WikiMarkup.Numbered, again.WikiText);
        again.LookAccent = "greenish";
        Assert.Contains("greenish", Assert.Single(again.Apply()));
    }

    [Fact]
    public void Your_own_template_is_kept_shared_and_added()
    {
        var page = Page();
        page.SelectedLook = page.Looks.Single(l => l.Name == "Handout");
        page.LookAccent = "#8A1538";
        _files.SaveFilePath = Path.Combine(_dir.Path, "templates", "Our brand.look.json");
        page.SaveLookCommand.Execute();
        Assert.Contains("Saved the template \"Our brand\"", page.LookNote);
        Assert.Equal("Our brand", page.SelectedLook!.Name);
        Assert.Equal(DocumentLayout.Side, DocumentLook.Find("Our brand", page.LookFolder).Layout);

        // Someone else adds the file; it brings its colours along.
        var other = new SettingsViewModel(new InMemorySettingsService(), _files, _messages) { LookFolder = Path.Combine(_dir.Path, "other") };
        _files.OpenPath = _files.SaveFilePath;
        other.AddLookCommand.Execute();
        Assert.Equal("Our brand", other.SelectedLook!.Name);
        Assert.Equal("#8A1538", other.LookAccent);
        Assert.True(File.Exists(Path.Combine(_dir.Path, "other", "Our brand.look.json")));

        var broken = Path.Combine(_dir.Path, "broken.look.json");
        File.WriteAllText(broken, "{ }");
        _files.OpenPath = broken;
        other.AddLookCommand.Execute();
        Assert.Contains("could not be added", _messages.Errors.Last());
        Assert.Equal("Our brand", other.SelectedLook!.Name);

        page.FindText = "checklist";
        Assert.Equal(5, page.SelectedPage);
        Assert.Contains("Document template", page.FindResult);
    }
}
