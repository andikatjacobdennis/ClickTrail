using ClickTrail.Export;
using ClickTrail.Presentation.Services;
using Xunit;

namespace ClickTrail.Tests.Presentation;

public class FileDialogServiceTests
{
    [Theory]
    [InlineData("C:\\x\\Rec.zip", 1, ExportFormat.MhtmlZip)]
    [InlineData("C:\\x\\Rec.md", 2, ExportFormat.Markdown)]
    [InlineData("C:\\x\\Rec.zip", 3, ExportFormat.MarkdownZip)]
    [InlineData("C:\\x\\Rec.md", 1, ExportFormat.Markdown)] // typed extension wins over the filter
    [InlineData("C:\\x\\Rec.MD", 3, ExportFormat.Markdown)]
    public void Format_follows_extension_then_filter(string path, int filter, ExportFormat expected) =>
        Assert.Equal(expected, Win32FileDialogService.FormatFor(path, filter));

    [Fact]
    public void Save_filter_keeps_zip_first_and_adds_markdown_types()
    {
        var parts = Win32FileDialogService.SaveFilter.Split('|');
        Assert.Equal(32, parts.Length);
        Assert.Equal("*.ps1", parts[31]);
        Assert.Equal("*.wiki", parts[29]);
        Assert.Equal("*.m4a", parts[27]);
        Assert.Equal("*.wav", parts[25]);
        Assert.Equal("*.json", parts[19]);
        Assert.Equal("*.mp4", parts[21]);
        Assert.Equal("*.gif", parts[23]);
        Assert.StartsWith("ZIP File", parts[0]);
        Assert.Equal("*.md", parts[3]);
        Assert.Equal("*.zip", parts[5]);
    }
}
