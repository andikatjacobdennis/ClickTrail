using ClickTrail.Core.Video;
using ClickTrail.Export.Ai;
using Xunit;

namespace ClickTrail.Tests.Export;

/// <summary>The C# code of code scenes, built with the computer's own C# build tools before rendering.</summary>
/// <remarks>Run apart from the other tests: a build keeps every core busy for a while, which would slow tests that time themselves.</remarks>
[Collection(nameof(CodeBuildTests))]
public sealed class CodeBuildTests
{
    [Fact]
    public async Task Code_that_does_not_build_is_found_with_its_line_and_good_code_and_parts_of_programs_pass()
    {
        var c = new VideoComposition
        {
            Title = "Build",
            Scenes =
            {
                new Scene { Kind = SceneKind.Code, Title = "Program.cs", Language = "csharp", Seconds = 3,
                    Code = "decimal bill = 400;\ndecimal tip = bil * 10 / 100;\nConsole.WriteLine(bill + tip);" },
                new Scene { Kind = SceneKind.Code, Title = "Account.cs", Language = "csharp", Seconds = 3,
                    Code = "public class Account\n{\n    public decimal Balance { get; private set; }\n}" },
                new Scene { Kind = SceneKind.Code, Title = "Program.cs", Language = "csharp", Seconds = 3,
                    Before = "decimal bill = 400;\nConsole.WriteLine(bill);", Code = "decimal bill = 400;\nConsole.WriteLine(bill * 1.1m);" },
            },
        };
        var notes = await CodeBuild.CheckAsync(c);
        // Without C# build tools (version 10 or newer) here, the check says so and there is nothing more to test.
        if (notes is [{ Scene: null } failed]) { Assert.StartsWith("The code could not be built: ", failed.Text); return; }
        var note = Assert.Single(notes);
        Assert.Equal(0, note.Scene);
        Assert.Equal("Scene 1, code, does not build: line 2: CS0103 The name 'bil' does not exist in the current context.", note.Text);
        // Nothing is left behind.
        Assert.Empty(Directory.GetDirectories(Path.GetTempPath(), "ClickTrail-build-*"));
    }
}

/// <summary>Builds run with no other test at the same time.</summary>
[CollectionDefinition(nameof(CodeBuildTests), DisableParallelization = true)]
public sealed class CodeBuildCollection;
