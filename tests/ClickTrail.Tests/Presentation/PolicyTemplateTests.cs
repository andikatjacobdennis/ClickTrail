using System.IO;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using ClickTrail.Core.Settings;
using ClickTrail.Core.Storage;
using ClickTrail.Tests.Core;
using ClickTrail.Windows;
using Microsoft.Win32;
using Xunit;

namespace ClickTrail.Tests.Presentation;

/// <summary>The rules for organisations: the template for administrators says what ClickTrail reads, and the folders it can set work.</summary>
public sealed class PolicyTemplateTests : IDisposable
{
    private readonly TempDir _dir = new();
    private readonly string _key = @"Software\ClickTrail-tests-" + Guid.NewGuid().ToString("N");
    public void Dispose()
    {
        AppPaths.Use(null);
        Registry.CurrentUser.DeleteSubKeyTree(_key, throwOnMissingSubKey: false);
        _dir.Dispose();
    }

    private static readonly XNamespace Ns = "http://schemas.microsoft.com/GroupPolicy/2006/07/PolicyDefinitions";
    private static string Repo(string file)
    {
        for (var at = new DirectoryInfo(AppContext.BaseDirectory); at is not null; at = at.Parent)
            if (File.Exists(Path.Combine(at.FullName, file))) return Path.Combine(at.FullName, file);
        throw new FileNotFoundException(file);
    }

    [Fact]
    public void The_template_has_every_rule_and_explains_it()
    {
        var rules = XDocument.Load(Repo("docs/policy/ClickTrail.admx"));
        var words = XDocument.Load(Repo("docs/policy/en-US/ClickTrail.adml"));
        var texts = words.Descendants(Ns + "string").ToDictionary(s => (string)s.Attribute("id")!, s => s.Value);
        var forms = words.Descendants(Ns + "presentation").ToDictionary(p => (string)p.Attribute("id")!, p => p.Descendants().Select(e => (string?)e.Attribute("refId")).Where(r => r is not null).ToList());
        var used = new HashSet<string>();

        // Each text and each form that is asked for is there, and none is left over.
        foreach (Match m in Regex.Matches(rules.ToString(), @"\$\((string|presentation)\.([^)]+)\)"))
        {
            used.Add(m.Groups[2].Value);
            if (m.Groups[1].Value == "string") Assert.False(string.IsNullOrWhiteSpace(texts.GetValueOrDefault(m.Groups[2].Value)), m.Value);
            else Assert.True(forms.ContainsKey(m.Groups[2].Value), m.Value);
        }
        Assert.Empty(texts.Keys.Except(used));

        // The rules are the ones ClickTrail reads, each under its own name.
        var policies = rules.Descendants(Ns + "policy").ToList();
        var known = typeof(OrganizationPolicy).GetProperties().Where(p => p.CanWrite && p.GetMethod?.IsStatic == false).Select(p => p.Name).Order(StringComparer.Ordinal).ToList();
        Assert.Equal(known, policies.Select(p => (string)p.Attribute("name")!).Order(StringComparer.Ordinal));
        foreach (var p in policies)
        {
            string name = (string)p.Attribute("name")!;
            Assert.Equal(PolicyReader.KeyPath, (string?)p.Attribute("key"));
            Assert.Equal("Both", (string?)p.Attribute("class"));
            var parts = p.Element(Ns + "elements")?.Elements().ToList();
            Assert.Equal(name, (string?)p.Attribute("valueName") ?? (string?)Assert.Single(parts!).Attribute("valueName"));
            if (parts is not null) Assert.Equal(parts.Select(e => (string?)e.Attribute("id")), forms[name]);
            Assert.Contains("do not configure", texts[name + "_Help"]);
        }
        // And the page for administrators names them all.
        var page = File.ReadAllText(Repo("docs/POLICY.md"));
        foreach (var name in known) Assert.Contains($"| `{name}` |", page);
    }

    [Fact]
    public void Folders_and_the_check_for_new_versions_are_read()
    {
        using (var key = Registry.CurrentUser.CreateSubKey(_key))
        {
            key.SetValue("DisableUpdateCheck", 1, RegistryValueKind.DWord);
            key.SetValue("SaveFolder", @"%SystemDrive%\Guides\", RegistryValueKind.String);
            key.SetValue("DataFolder", @"%SystemDrive%\Data\%USERNAME%", RegistryValueKind.ExpandString);
            key.SetValue("StepLibrary", @"%SystemDrive%\Shared\Steps", RegistryValueKind.ExpandString);
        }
        var p = PolicyReader.Read(Registry.CurrentUser, Registry.CurrentUser, _key);
        string drive = Environment.GetEnvironmentVariable("SystemDrive")!;
        Assert.True(p.IsManaged);
        Assert.True(p.DisableUpdateCheck);
        Assert.Equal(drive + @"\Guides", p.SaveFolder);
        Assert.Equal(drive + @"\Data\" + Environment.UserName, p.DataFolder);
        Assert.Equal(drive + @"\Shared\Steps", p.StepLibrary);
        Assert.Contains(p.Describe(), d => d.Contains(p.StepLibrary!));
        // The rule decides while it is there; what the person had chosen stays in their own file.
        var own = new RecorderSettings { StepLibrary = @"D:\Mine" };
        Assert.Equal(p.StepLibrary, p.Enforce(own).StepLibrary);
        Assert.Equal(@"D:\Mine", p.UserPart(p.Enforce(own), own).StepLibrary);
        Assert.Contains(p.Describe(), d => d.Contains("new version"));
        Assert.Contains(p.Describe(), d => d.Contains(p.SaveFolder!));

        // Not a full path, or a name that is not known: ignored.
        using (var key = Registry.CurrentUser.CreateSubKey(_key))
        {
            key.SetValue("DisableUpdateCheck", 0, RegistryValueKind.DWord);
            key.SetValue("SaveFolder", "Guides");
            key.SetValue("DataFolder", @"C:\%NO_SUCH_NAME_HERE%\x");
            key.SetValue("StepLibrary", @"..\Steps");
        }
        p = PolicyReader.Read(Registry.CurrentUser, Registry.CurrentUser, _key);
        Assert.False(p.IsManaged);
        Assert.Null(p.SaveFolder);
        Assert.Null(p.DataFolder);
        Assert.Null(p.StepLibrary);
    }

    [Fact]
    public void The_data_folder_of_an_organisation_is_used_when_it_can_be_written_to()
    {
        string usual = AppPaths.Root, own = Path.Combine(_dir.Path, "Data", "someone");
        Assert.True(AppPaths.Use(own));
        Assert.Equal(own, AppPaths.Root);
        Assert.Equal(Path.Combine(own, "Sessions"), AppPaths.Sessions);
        Assert.Equal(Path.Combine(own, "settings.json"), AppPaths.Settings);
        Assert.Empty(Directory.GetFileSystemEntries(own));   // the trial leaves nothing

        // A file in the way: the usual folder stays.
        string taken = Path.Combine(_dir.Path, "taken");
        File.WriteAllText(taken, "");
        Assert.False(AppPaths.Use(Path.Combine(taken, "Data")));
        Assert.Equal(usual, AppPaths.Root);
        Assert.True(AppPaths.Use(null));
        Assert.Equal(usual, AppPaths.Root);
    }

    [Fact]
    public void A_portable_copy_keeps_everything_beside_the_program()
    {
        string usual = AppPaths.Root, local = AppPaths.Local, collected = AppPaths.Collected, own = Path.Combine(_dir.Path, "ClickTrail");
        Directory.CreateDirectory(own);
        // Without the mark nothing changes, and nothing is written.
        Assert.True(AppPaths.UsePortable(own));
        Assert.Equal((false, usual), (AppPaths.IsPortable, AppPaths.Root));
        Assert.Empty(Directory.GetFileSystemEntries(own));

        File.WriteAllText(Path.Combine(own, AppPaths.PortableMark), "");
        Assert.True(AppPaths.UsePortable(own));
        string data = Path.Combine(own, "Data");
        Assert.Equal((true, data, data, data), (AppPaths.IsPortable, AppPaths.Root, AppPaths.Local, AppPaths.Collected));
        foreach (var place in new[]
        {
            AppPaths.Sessions, AppPaths.Settings, AppPaths.Logs, AppPaths.StepLibrary, AppPaths.ProgramNames, AppPaths.TextHelperKey, new NaturalVoices().Folder,
            ClickTrail.Core.Video.Personas.DefaultFolder, ClickTrail.Core.Video.VideoTemplates.DefaultFolder, ClickTrail.Core.Studio.DraftStore.DefaultFolder,
        }) Assert.StartsWith(data + "\\", place, StringComparison.OrdinalIgnoreCase);
        // It runs beside the installed copy: neither hands its work to the other.
        string name;
        using (var one = ClickTrail.Presentation.Services.SingleInstance.Claim()) name = one.PipeName;

        // A folder that cannot be written to: the usual one, and the copy is told apart from a working one.
        AppPaths.Use(null);
        using (var other = ClickTrail.Presentation.Services.SingleInstance.Claim()) Assert.NotEqual(name, other.PipeName);
        Directory.Delete(data);
        File.WriteAllText(data, "in the way");
        Assert.False(AppPaths.UsePortable(own));
        Assert.Equal((false, usual, local, collected), (AppPaths.IsPortable, AppPaths.Root, AppPaths.Local, AppPaths.Collected));
    }

    [Fact]
    public void The_folder_for_guides_is_offered_first_and_made()
    {
        var state = new UiState(Path.Combine(_dir.Path, "state.json"));
        string folder = Path.Combine(_dir.Path, "Guides");
        Assert.Null(state.SuggestSavePath("Guide 1"));
        Assert.Equal(Path.Combine(folder, "Guide 1.zip"), state.SuggestSavePath("Guide 1", folder));
        Assert.True(Directory.Exists(folder));
        state.Update(s => s with { LastSavePath = Path.Combine(_dir.Path, "Last.pdf") });
        Assert.Equal(Path.Combine(_dir.Path, "Guide 2.pdf"), state.SuggestSavePath("Guide 2"));
        Assert.Equal(Path.Combine(folder, "Guide 2.pdf"), state.SuggestSavePath("Guide 2", folder));   // the last type, in the folder of the rule
        // A folder that cannot be made: the last one, as before.
        string taken = Path.Combine(_dir.Path, "taken");
        File.WriteAllText(taken, "");
        Assert.Equal(Path.Combine(_dir.Path, "Guide 3.pdf"), state.SuggestSavePath("Guide 3", Path.Combine(taken, "x")));
    }
}
