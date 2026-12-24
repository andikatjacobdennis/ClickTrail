using ClickTrail.Core.Video;
using ClickTrail.Export.Ai;
using Xunit;

namespace ClickTrail.Tests.Export;

/// <summary>What holds for every kind of scene in <see cref="SceneFamilies"/>, asked of each of them.</summary>
public sealed class SceneFamilyTests
{
    public static TheoryData<string> Kinds()
    {
        var all = new TheoryData<string>();
        foreach (var family in SceneFamilies.All) all.Add(family.Name);
        return all;
    }

    private static SceneFamily Family(string name) => SceneFamilies.All.Single(f => f.Name == name);

    private static string Smallest(SceneFamily f) => $$"""{ "kind": "{{f.Name}}", "title": "A title", "{{f.Name}}": {{f.Example}} }""";

    [Theory]
    [MemberData(nameof(Kinds))]
    public async Task The_example_an_author_is_shown_works(string name) => await FamilyCheck.AllAsync(new[] { Smallest(Family(name)) }, uprightToo: true);

    [Theory]
    [MemberData(nameof(Kinds))]
    public void A_scene_without_its_part_is_told_what_it_needs_and_a_part_on_another_kind_where_it_belongs(string name)
    {
        var family = Family(name);
        FamilyCheck.Wrong($$"""{ "kind": "{{name}}", "title": "T" }""", $"a {name} scene needs \"{name}\"");
        FamilyCheck.Wrong($$"""{ "kind": "card", "title": "T", "{{name}}": {{family.Example}} }""", $"\"{name}\" belongs to {name} scenes");
        // null anywhere in it, or an empty one, is told or read past, never a fault.
        foreach (var part in new[] { "null", "{}", "{ \"steps\": null }", "{ \"steps\": [ null, {} ] }" })
        {
            var c = VideoComposition.FromJson($$"""{ "schema": "clicktrail.video.v1", "scenes": [ { "kind": "{{name}}", "title": "T", "{{name}}": {{part}} } ] }""");
            if (!c.Validate().Any()) _ = new CompositionTimeline(c).Lesson(0);
        }
    }

    [Theory]
    [MemberData(nameof(Kinds))]
    public void Its_page_of_the_guide_names_it_and_the_list_of_pages_has_it(string name)
    {
        var family = Family(name);
        Assert.Contains(name + " {", family.Guide);
        Assert.Contains(family.Example, GuideTopics.Read(name));
        Assert.Contains($"\"{name}\": {family.Summary}", VideoAuthoring.Guide(Array.Empty<Persona>(), Array.Empty<string>()));
        Assert.Equal(family.Kind, SceneFamilies.Of(family.Kind)!.Kind);
        Assert.NotNull(typeof(Scene).GetProperty(char.ToUpperInvariant(name[0]) + name[1..]));
    }

    [Fact]
    public void Every_page_of_the_guide_can_be_read_and_one_that_is_not_there_says_what_is()
    {
        foreach (var topic in GuideTopics.All)
        {
            var text = GuideTopics.Read(topic.Id);
            Assert.StartsWith("# ", text);
            Assert.True(text.Length > 200, topic.Id);
            Assert.DoesNotContain("{{", text);
        }
        Assert.Contains("There is no page \"nothing\"", GuideTopics.Read("nothing"));
        Assert.Contains("- \"elements\"", GuideTopics.Read("nothing"));
        // The guide names a page as its example: it has to be one.
        var guide = VideoAuthoring.Guide(Array.Empty<Persona>(), Array.Empty<string>());
        var named = System.Text.RegularExpressions.Regex.Match(guide, "--topic ([a-z]+)\"").Groups[1].Value;
        Assert.NotNull(GuideTopics.Find(named));
    }
}
