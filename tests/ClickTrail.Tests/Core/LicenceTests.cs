using System.IO;
using System.Xml.Linq;
using Xunit;

namespace ClickTrail.Tests.Core;

/// <summary>The licence, and the notices for the parts made by others: they go with every copy of the program and fit what is in it.</summary>
public sealed class LicenceTests
{
    private static string Repo(string file)
    {
        for (var at = new DirectoryInfo(AppContext.BaseDirectory); at is not null; at = at.Parent)
            if (File.Exists(Path.Combine(at.FullName, file))) return Path.Combine(at.FullName, file);
        throw new FileNotFoundException(file);
    }

    [Fact]
    public void The_licence_names_the_same_owner_as_the_program()
    {
        var licence = File.ReadAllText(Repo("LICENSE"));
        Assert.StartsWith("MIT License", licence, StringComparison.Ordinal);
        Assert.Contains(XDocument.Load(Repo("Directory.Build.props")).Descendants("Copyright").Single().Value, licence, StringComparison.Ordinal);
    }

    [Fact]
    public void The_notices_name_every_package_in_the_program_with_its_version()
    {
        var versions = XDocument.Load(Repo("Directory.Packages.props")).Descendants("PackageVersion")
            .ToDictionary(p => p.Attribute("Include")!.Value, p => p.Attribute("Version")!.Value);
        var projects = Directory.GetDirectories(Path.Combine(Path.GetDirectoryName(Repo("Directory.Packages.props"))!, "src")).SelectMany(d => Directory.GetFiles(d, "*.csproj")).ToList();
        var shipped = projects.SelectMany(p => XDocument.Load(p).Descendants("PackageReference"))
            .Where(p => p.Attribute("ExcludeAssets")?.Value != "all").Select(p => p.Attribute("Include")!.Value).Distinct().ToList();
        Assert.True(projects.Count >= 5 && shipped.Count >= 4, $"{projects.Count} projects, {shipped.Count} packages");
        var notices = File.ReadAllText(Repo("THIRD-PARTY-NOTICES.txt"));
        Assert.All(shipped, p => Assert.Contains($"{p} {versions[p]}", notices, StringComparison.Ordinal));
        // Both files stand beside the program.
        var program = File.ReadAllText(Repo("src/ClickTrail.App/ClickTrail.App.csproj"));
        Assert.All(new[] { "LICENSE.txt", "THIRD-PARTY-NOTICES.txt" }, f => Assert.Contains($"Link=\"{f}\" CopyToOutputDirectory", program, StringComparison.Ordinal));
    }
}
