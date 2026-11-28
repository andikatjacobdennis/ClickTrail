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
        Assert.Equal(20, parts.Length);
        Assert.Equal("*.json", parts[19]);
        Assert.StartsWith("ZIP File", parts[0]);
        Assert.Equal("*.md", parts[3]);
        Assert.Equal("*.zip", parts[5]);
    }
}
