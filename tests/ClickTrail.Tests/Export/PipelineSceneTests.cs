using ClickTrail.Core.Video;
using Xunit;

namespace ClickTrail.Tests.Export;

/// <summary>Pipeline scenes: what runs when, what is skipped, how long it takes, what is read from a file, and where a release is after each step.</summary>
public sealed class PipelineSceneTests
{
    private static string Pipeline(string part) => $$"""{ "kind": "pipeline", "title": "Pipeline", "pipeline": {{part}} }""";

    private const string Usual = """
        "stages": [ { "name": "Build", "jobs": [ { "name": "Compile", "seconds": 80 } ] },
          { "name": "Test", "jobs": [ { "name": "Unit tests", "seconds": 45 }, { "name": "Code style", "seconds": 20 } ] },
          { "name": "Deploy", "seconds": 60 } ]
        """;

    private static Pipeline Of(string part) => VideoComposition.FromJson($$"""{ "schema": "clicktrail.video.v1", "scenes": [ {{Pipeline(part)}} ] }""").Scenes[0].Pipeline!;

    /// <summary>"Compile 0-80, Unit tests 80-125 failed, Deploy skipped": every job with its start and its end.</summary>
    private static string Runs(string part)
    {
        var p = Of(part);
        var shape = PipelineFamily.Read(p);
        Assert.Empty(shape.Problems);
        var run = PipelineRuns.Run(shape.Jobs, shape.Stages.Count, p.Machines);
        return string.Join(", ", run.Jobs.Select((j, i) => run.Times[i] is var t && t.State == JobEnd.Skipped ? $"{j.Name} skipped" : FormattableString.Invariant($"{j.Name} {t.Start:0.##}-{t.End:0.##}{(t.State == JobEnd.Failed ? " failed" : "")}")))
            + FormattableString.Invariant($"; {run.Total:0.##}");
    }

    [Fact]
    public void Jobs_run_side_by_side_and_stages_wait_for_each_other()
    {
        Assert.Equal("Compile 0-80, Unit tests 80-125, Code style 80-100, Deploy 125-185; 185", Runs($"{{ {Usual} }}"));
        // With one machine the second job waits for it.
        Assert.Equal("Compile 0-80, Unit tests 80-125, Code style 125-145, Deploy 145-205; 205", Runs($"{{ {Usual}, \"machines\": 1 }}"));
    }

    [Fact]
    public void What_waits_for_a_failure_is_skipped()
    {
        Assert.Equal("Build 0-80, Unit tests 80-125 failed, Code style 80-100, Deploy skipped; 125", Runs("""
            { "stages": [ { "name": "Build", "seconds": 80 }, { "name": "Test", "jobs": [ { "name": "Unit tests", "seconds": 45, "result": "fails" }, { "name": "Code style", "seconds": 20 } ] }, { "name": "Deploy", "seconds": 60 } ] }
            """));
        // One that may fail does not stop the rest.
        Assert.Equal("Build 0-10, Scan 10-15 failed, Deploy 15-25; 25", Runs("""
            { "stages": [ { "name": "Build", "seconds": 10 }, { "name": "Check", "jobs": [ { "name": "Scan", "seconds": 5, "result": "fails", "mayFail": true } ] }, { "name": "Deploy", "seconds": 10 } ] }
            """));
        // "always" runs whatever happened, "failure" only after one.
        Assert.Equal("Build 0-10 failed, Deploy skipped, Tell the team 10-12, Clean up 12-15; 15", Runs("""
            { "stages": [ { "name": "Build", "seconds": 10, "result": "fails" }, { "name": "Deploy", "seconds": 10 },
              { "name": "Tell the team", "seconds": 2, "when": "failure" }, { "name": "Clean up", "seconds": 3, "when": "always" } ] }
            """));
        Assert.Equal("Build 0-10, Deploy 10-20, Tell the team skipped, Clean up 20-23; 23", Runs("""
            { "stages": [ { "name": "Build", "seconds": 10 }, { "name": "Deploy", "seconds": 10 },
              { "name": "Tell the team", "seconds": 2, "when": "failure" }, { "name": "Clean up", "seconds": 3, "when": "always" } ] }
            """));
    }

    [Fact]
    public void A_stage_waits_for_what_it_names_and_a_job_for_the_jobs_it_names()
    {
        // Scan and Test start together after Build; Deploy waits for the longer one.
        Assert.Equal("Build 0-80, Test 80-125, Scan 80-170, Deploy 170-230; 230", Runs("""
            { "stages": [ { "name": "Build", "seconds": 80 }, { "name": "Test", "seconds": 45 }, { "name": "Scan", "seconds": 90, "needs": "Build" }, { "name": "Deploy", "seconds": 60, "needs": [ "Test", "Scan" ] } ] }
            """));
        // Without a need a stage starts at once.
        Assert.Equal("Build 0-80, Words 0-30; 80", Runs("""{ "stages": [ { "name": "Build", "seconds": 80 }, { "name": "Words", "seconds": 30, "needs": [] } ] }"""));
        // Inside a stage: Pack after Compile; Report waits for a job of another stage only, not for its whole stage.
        Assert.Equal("Compile 0-20, Pack 20-25, Slow test 25-85, Quick test 25-30, Report 30-33; 85", Runs("""
            { "stages": [ { "name": "Build", "jobs": [ { "name": "Compile", "seconds": 20 }, { "name": "Pack", "seconds": 5, "needs": "Compile" } ] },
              { "name": "Test", "jobs": [ { "name": "Slow test", "seconds": 60 }, { "name": "Quick test", "seconds": 5 } ] },
              { "name": "Tell", "jobs": [ { "name": "Report", "seconds": 3, "needs": "Quick test" } ] } ] }
            """));
    }

    [Theory]
    [InlineData(0, "0 s")]
    [InlineData(59.4, "59 s")]
    [InlineData(60, "1 min")]
    [InlineData(80, "1 min 20 s")]
    [InlineData(185, "3 min 5 s")]
    [InlineData(3900, "1 h 5 min")]
    public void Times_are_written_as_they_are_said(double seconds, string said) => Assert.Equal(said, PipelineRuns.Time(seconds));

    [Fact]
    public void The_boxes_say_how_long_each_job_took_and_the_clock_how_it_ended()
    {
        var plan = FamilyCheck.Plan(Pipeline($"{{ {Usual} }}"));
        double end = plan.End;
        Assert.Equal(("1 min 20 s", "45 s", "20 s", "1 min"), (Says("time Compile"), Says("time Unit tests"), Says("time Code style"), Says("time Deploy")));
        Assert.Equal("Passed in 3 min 5 s", Says("result 1"));
        // Before its turn a job says nothing; the clock starts at nothing.
        Assert.Equal(("", "0 s"), (Words("time Deploy", 0.5), Words("clock", 0.5)));
        // Three stages, a step for each.
        Assert.Equal(3, plan.Steps.Count);

        var failed = FamilyCheck.Plan(Pipeline("""
            { "stages": [ { "name": "Build", "seconds": 80 }, { "name": "Test", "seconds": 45, "result": "fails" }, { "name": "Deploy", "seconds": 60 } ], "steps": [ { "run": "all" } ] }
            """));
        Assert.Equal("Failed after 2 min 5 s", FamilyCheck.Says(failed, "result 1", failed.End));
        Assert.Equal(("failed after 45 s", "skipped"), (At(failed, "time Test"), At(failed, "time Deploy")));

        // One that may fail says so, and the pipeline passes.
        var allowed = FamilyCheck.Plan(Pipeline("""
            { "stages": [ { "name": "Build", "seconds": 10 }, { "name": "Check", "jobs": [ { "name": "Scan", "seconds": 5, "result": "fails", "mayFail": true } ] }, { "name": "Deploy", "seconds": 10 } ], "steps": [ { "run": "all" } ] }
            """));
        Assert.Equal(("failed (allowed)", "10 s", "Passed in 25 s"), (At(allowed, "time Scan"), At(allowed, "time Deploy"), FamilyCheck.Says(allowed, "result 1", allowed.End)));

        string Says(string name) => Words(name, end);
        string Words(string name, double t) => plan.Find(name) is { Words: { } live } ? live(t) : FamilyCheck.Says(plan, name, t);
        string At(FigurePlan p, string name) => p.Find(name)!.Words!(p.End);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_line_to_a_later_stage_goes_past_the_stages_between(bool tall)
    {
        var plan = FamilyCheck.Plan(Pipeline("""
            { "stages": [ { "name": "Build", "seconds": 5 }, { "name": "Words", "seconds": 5, "needs": [] }, { "name": "Test", "seconds": 5, "needs": "Build" }, { "name": "Spelling", "seconds": 5, "needs": "Words" }, { "name": "Deploy", "seconds": 5, "needs": [ "Build", "Test", "Words" ] } ] }
            """), tall);
        var line = plan.Find("past Words Deploy")!.At(0);
        foreach (var name in new[] { "Test", "Spelling" })
        {
            // As long as the stages it goes past (a little more at each end), and clear of them.
            var stage = plan.Find($"job {name}")!.At(0);
            Assert.InRange(tall ? line.H - stage.H : line.W - stage.W, 0, 12);
            Assert.True(tall ? Math.Abs(line.X - stage.X) > stage.W / 2 + 10 : Math.Abs(line.Y - stage.Y) > stage.H / 2 + 10, $"{name}: the line at {line.X:0}, {line.Y:0} is in the stage at {stage.X:0}, {stage.Y:0} ({stage.W:0} × {stage.H:0})");
        }
        // What Test waits for already is not joined to Deploy a second time.
        Assert.Null(plan.Find("past Build Deploy"));
    }

    [Fact]
    public void Put_right_the_pipeline_runs_again_and_passes()
    {
        var p = Of("""
            { "stages": [ { "name": "Build", "seconds": 80 }, { "name": "Test", "seconds": 45, "result": "fails" }, { "name": "Deploy", "seconds": 60 } ],
              "steps": [ { "run": "Test" }, { "fix": "Test" }, { "run": "Deploy" } ] }
            """);
        var story = PipelineFamily.Tell(p, PipelineFamily.Read(p));
        Assert.Empty(story.Problems);
        Assert.Equal(new[] { (false, 125.0), (true, 185.0) }, story.Runs.Select(r => (r.Passed, r.Total)));
        Assert.Equal(new[] { (0, 0.0, 125.0), (1, 0.0, 0.0), (1, 0.0, 185.0) }, story.Beats.Select(b => (b.Run, b.From, b.To)));
        Assert.Contains("It is put right, and the second run passes. It takes 3 min 5 s.", SceneFamilies.Of(SceneKind.Pipeline)!.Describe(new Scene { Kind = SceneKind.Pipeline, Pipeline = p }));
    }

    [Fact]
    public void A_gate_opens_by_itself_or_with_its_own_step()
    {
        const string gated = """ "stages": [ { "name": "Build", "seconds": 80 }, { "name": "Deploy", "seconds": 60, "approval": "the release manager" } ] """;
        var by = PipelineFamily.Tell(Of($"{{ {gated} }}"), PipelineFamily.Read(Of($"{{ {gated} }}")));
        Assert.Equal(new[] { 0, 1 }, by.Beats.Select(b => b.Opens.Count));
        var plan = FamilyCheck.Plan(Pipeline($$"""{ {{gated}}, "steps": [ { "run": "Build" }, { "approve": "Deploy" }, { "run": "Deploy" } ] }"""));
        Assert.Contains("waits Deploy", FamilyCheck.Seen(plan, plan.Steps[1] - 0.1));
        Assert.DoesNotContain("waits Deploy", FamilyCheck.Seen(plan, plan.Steps[1] + 1));
        Assert.Contains("approved Deploy", FamilyCheck.Seen(plan, plan.Steps[1] + 1));
        Assert.Equal(("Waits for the release manager", "Approved by the release manager"), (FamilyCheck.Says(plan, "waits Deploy", 0), FamilyCheck.Says(plan, "approved Deploy", 9)));
        FamilyCheck.Wrong(Pipeline($$"""{ {{gated}}, "steps": [ { "run": "Deploy" }, { "approve": "Deploy" } ] }"""), "is approved only in step 2");
        FamilyCheck.Wrong(Pipeline($$"""{ {{gated}}, "steps": [ { "approve": "Build" } ] }"""), "waits for no one");
    }

    // ------------------------------------------------------------------ its file

    private const string Staged = """
        trigger:
        - main

        stages:
        - stage: Build
          jobs:
          - job: Compile
            steps:
            - script: dotnet build   # once

        - stage: Test
          dependsOn: Build
          jobs:
          - job: Unit
            displayName: Unit tests
            steps:
            - script: dotnet test
          - job: Style
            steps:
            - script: dotnet format
        - stage: Deploy
          dependsOn: [Build, Test]
          condition: succeeded()
          jobs:
          - deployment: Web
            environment: live
        """;

    private const string Named = """
        name: Build and publish
        on: push
        jobs:
          build:
            steps:
              - uses: shared/checkout@v4
              - name: Install
                run: npm ci
              - run: |
                  npm run build
                  npm run pack
          test:
            needs: build
            steps: [{ name: Unit tests, run: npm test }]
          publish:
            needs: [build, test]
            if: always()
            steps:
              - name: Publish
                run: ./publish.sh
                continue-on-error: true
        """;

    private const string Listed = """
        stages: [build, test, deploy]

        .defaults: &defaults
          stage: test
          image: base

        compile:
          stage: build
          script: make

        unit:
          <<: *defaults
          script: make test

        style:
          extends: .defaults
          needs: []
          allow_failure: true
          script: make style

        release:
          stage: deploy
          when: manual
          script: make release
        """;

    private static PipelineReading Read(string file) => PipelineReader.Read(file.Split('\n').Select(l => l.TrimEnd('\r')).ToList());

    /// <summary>"Build 5-9: Compile; Test 11-20 (Build): Unit tests, Style": each stage, its lines, what it needs and its jobs.</summary>
    private static string Told(PipelineReading read) => string.Join("; ", read.Stages.Select((s, i) =>
        $"{s.Name} {string.Join("+", read.Blocks[i].Select(b => $"{b.From}-{b.To}"))}{(s.Needs is { Count: > 0 } n ? $" ({string.Join(" ", n)})" : "")}: {string.Join(", ", s.Jobs.Select(j => j.Name))}"));

    [Fact]
    public void Stages_and_jobs_are_read_from_the_three_usual_ways_of_writing_them()
    {
        var staged = Read(Staged);
        Assert.Empty(staged.Problems);
        Assert.Empty(staged.Notes);
        Assert.Equal("Build 5-9: Compile; Test 11-20 (Build): Unit tests, Style; Deploy 21-26 (Build Test): Web", Told(staged));

        var named = Read(Named);
        Assert.Empty(named.Problems);
        Assert.Equal("build 4-11: checkout, Install, npm run build; test 12-14 (build): Unit tests; publish 15-21 (build test): Publish", Told(named));
        Assert.Equal((StageWhen.Always, true), (named.Stages[2].When, named.Stages[2].Jobs[0].MayFail));

        var listed = Read(Listed);
        Assert.Empty(listed.Problems);
        Assert.Equal("build 7-9: compile; test 11-13+15-19: unit, style; deploy 21-24: release", Told(listed));
        Assert.Equal("true", listed.Stages[2].Approval);
        Assert.True(listed.Stages[1].Jobs[1] is { MayFail: true, Free: true });
    }

    [Fact]
    public void Steps_of_a_job_run_one_after_another_and_a_job_without_needs_starts_at_once()
    {
        string file = System.Text.Json.JsonSerializer.Serialize(Named);
        Assert.Equal("checkout 0-5, Install 5-35, npm run build 35-75, Unit tests 75-140, Publish 140-165; 165", Runs($$"""
            { "file": { "code": {{file}} }, "times": { "checkout": 5, "Install": 30, "npm run build": 40, "Unit tests": 65, "publish": 25 } }
            """));
        // "publish" runs even after a failure, as its condition says.
        Assert.Equal("checkout 0-5, Install 5-35, npm run build 35-75, Unit tests 75-140 failed, Publish 140-165; 165", Runs($$"""
            { "file": { "code": {{file}} }, "times": { "checkout": 5, "Install": 30, "npm run build": 40, "Unit tests": 65, "publish": 25 }, "fails": "Unit tests" }
            """));
        string listed = System.Text.Json.JsonSerializer.Serialize(Listed);
        // "style" needs nothing, so it starts with the first stage.
        Assert.Equal("compile 0-10, unit 10-30, style 0-4, release 30-45; 45", Runs($$"""{ "file": { "code": {{listed}} }, "times": { "compile": 10, "unit": 20, "style": 4, "release": 15 } }"""));
    }

    [Fact]
    public void What_a_file_does_not_say_is_told_and_not_guessed()
    {
        Assert.Contains("takes a stage from another file (\"build.yml\"), which is not read", Assert.Single(Read("stages:\n- template: build.yml").Problems));
        Assert.Contains("line 2", Assert.Single(Read("jobs:\n\tbuild:\n\t\tsteps: []").Problems));
        Assert.Contains("no stages, jobs or steps", Assert.Single(Read("name: nothing").Problems));
        Assert.Contains("a condition decides when \"deploy\" runs", Assert.Single(Read("jobs:\n  deploy:\n    if: branch == 'main'\n    steps:\n    - run: ./deploy.sh").Notes));
        Assert.Contains("runs in several copies; one is shown", Assert.Single(Read("jobs:\n  test:\n    strategy:\n      matrix:\n        version: [8, 9]\n    steps:\n    - run: make test").Notes));
        FamilyCheck.Wrong(Pipeline("""{ "file": { "code": "jobs:\n  build:\n    steps:\n    - run: make" }, "times": { "tests": 5 } }"""), "\"times\" names \"tests\", which is not in the file (\"make\")");
        FamilyCheck.Wrong(Pipeline("""{ "file": { "name": "ci.yml", "code": "jobs:\n  build:\n    steps:\n    - run: make" }, "stages": [ { "name": "Deploy" } ] }"""), "the stage \"Deploy\" was not found in \"ci.yml\" (it has \"build\")");
    }

    [Fact]
    public void The_block_of_a_stage_is_lit_while_it_runs()
    {
        string file = System.Text.Json.JsonSerializer.Serialize(Staged);
        var plan = FamilyCheck.Plan(Pipeline($$"""{ "file": { "name": "pipeline.yml", "code": {{file}} } }"""));
        Assert.Contains("lines 5-9", plan.Sheet.Figures.Select(f => f.Name));
        bool Lit(string lines, double t) => plan.Sheet.Figures.Any(f => f.Name == lines && f.At(t).Opacity > 0.15);
        Assert.Equal((true, false), (Lit("lines 5-9", plan.Steps[0] + 0.5), Lit("lines 11-20", plan.Steps[0] + 0.5)));
        Assert.Equal((false, true), (Lit("lines 5-9", plan.Steps[1] + 0.5), Lit("lines 11-20", plan.Steps[1] + 0.5)));
    }

    // ------------------------------------------------------------------ releases

    private const string Places = """ "environments": [ { "name": "Test", "version": "2.0" }, { "name": "Staging", "version": "2.0" }, { "name": "Live", "version": "2.0", "approval": "the release manager" } ] """;

    [Fact]
    public void A_release_goes_through_the_environments_in_order_and_the_earlier_one_comes_back()
    {
        var (moves, running, problems) = PipelineFamily.Follow(Of($$"""
            { {{Places}}, "steps": [ { "release": "2.1" }, { "release": "2.1" }, { "to": "Live" }, { "approve": "Live" }, { "fail": "1 payment in 5 fails" }, { "back": true }, { "release": "2.2" } ] }
            """));
        Assert.Empty(problems);
        Assert.Equal(new[] { "2.2", "2.1", "2.0" }, running);
        Assert.Equal(new[] { "Enters 0 2.1", "Enters 1 2.1", "Waits 2 2.1", "Opens 2 2.1", "Fails 2 2.1", "Back 2 2.0", "Enters 0 2.2" }, moves.Select(m => $"{m.Kind} {m.Place} {m.Version}"));
        Assert.Contains("At the end: Test 2.2, Staging 2.1, Live 2.0.", SceneFamilies.Of(SceneKind.Pipeline)!.Describe(new Scene
        {
            Kind = SceneKind.Pipeline, Pipeline = Of($$"""{ {{Places}}, "steps": [ { "release": "2.1" }, { "to": "Staging" }, { "release": "2.2" } ] }"""),
        }));
        // Back to a release that ran there before the last one.
        var older = PipelineFamily.Follow(Of("""{ "environments": [ { "name": "Live", "version": "1.8" } ], "steps": [ { "release": "1.9" }, { "release": "2.0" }, { "fail": "It is slow" }, { "back": "1.8" } ] }"""));
        Assert.Empty(older.Problems);
        Assert.Equal(new[] { "1.8" }, older.Running);
    }

    [Theory]
    [InlineData("""{ "release": "2.1", "to": "Live" }""", "before it has been on \"Staging\"")]
    [InlineData("""{ "release": "2.0", "to": "Test" }""", "2.0 already runs on \"Test\"")]
    [InlineData("""{ "approve": "Live" }""", "no release waits there")]
    [InlineData("""{ "approve": "Test" }""", "waits for no one")]
    [InlineData("""{ "back": true }""", "nothing has been released yet")]
    [InlineData("""{ "release": "2.1" }, { "back": "1.0" }""", "goes back to 1.0, which has not been on \"Test\" (2.0 has)")]
    [InlineData("""{ "release": "2.1" }, { "fail": "It is slow" }, { "release": "2.1" }""", "though it fails on \"Test\"")]
    [InlineData("""{ "release": "2.1" }, { "to": "Office" }""", "is not an environment (\"Test\", \"Staging\", \"Live\")")]
    [InlineData("""{ "run": "Test" }""", "go with \"stages\"")]
    [InlineData("""{ "release": "2.1", "back": true }""", "does one thing")]
    public void What_a_release_cannot_do_is_said(string steps, string says) => FamilyCheck.Wrong(Pipeline($$"""{ {{Places}}, "steps": [ {{steps}} ] }"""), says);

    [Fact]
    public void What_runs_in_each_environment_is_seen()
    {
        var plan = FamilyCheck.Plan(Pipeline($$"""{ {{Places}}, "steps": [ { "release": "2.1" }, { "to": "Staging" }, { "to": "Live" }, { "approve": "Live" }, { "fail": "Payments fail" }, { "back": true } ] }"""));
        // The cards in a lane's own place, from the first lane to the last.
        string Runs(double t) => string.Join(" ", plan.Sheet.Figures.Where(f => f.Name.StartsWith("release ", StringComparison.Ordinal) && f.At(t) is { Seen: true, Scale: > 0.9 }).OrderBy(f => f.At(t).X).Select(f => f.At(t).Text.To));
        Assert.Equal("2.0 2.0 2.0", Runs(0.9));
        Assert.Equal("2.1 2.1 2.0", Runs(plan.Steps[3] - 0.05));
        Assert.Equal("2.1 2.1 2.1", Runs(plan.Steps[4] - 0.05));
        Assert.Equal("2.1 2.1 2.0", Runs(plan.End));
        Assert.Contains(plan.Sheet.Figures, f => f.Name == "status Live" && f.At(plan.Steps[5] - 0.1) is { Seen: true, Text.To: "Payments fail" });
    }

    // ------------------------------------------------------------------ checks and pictures

    [Fact]
    public void What_cannot_be_is_said()
    {
        FamilyCheck.Wrong(Pipeline("{}"), "it needs \"stages\"");
        FamilyCheck.Wrong(Pipeline("""{ "stages": [ { "name": "Build", "seconds": 5, "needs": "Test" }, { "name": "Test", "seconds": 5 } ] }"""), "these wait for each other");
        FamilyCheck.Wrong(Pipeline("""{ "stages": [ { "name": "Build", "seconds": 5 }, { "name": "Test" } ] }"""), "\"Test\" has no \"seconds\"");
        FamilyCheck.Wrong(Pipeline("""{ "stages": [ { "name": "Build", "needs": "Plan" } ] }"""), "needs \"Plan\", which is not a stage");
        FamilyCheck.Wrong(Pipeline("""{ "stages": [ { "name": "Build" }, { "name": "build" } ] }"""), "two stages are named");
        FamilyCheck.Wrong(Pipeline("""{ "stages": [ { "name": "Build" } ], "steps": [ { "run": "Test" } ] }"""), "runs \"Test\", which is not a stage or a job");
        FamilyCheck.Wrong(Pipeline("""{ "stages": [ { "name": "Build" } ], "steps": [ { "run": "Build" }, { "fix": "Build" } ] }"""), "is not a job that failed");
        FamilyCheck.Wrong(Pipeline("""{ "stages": [ { "name": "Build" } ], "steps": [ { "release": "2.0" } ] }"""), "go with \"environments\"");
        FamilyCheck.Wrong(Pipeline($$"""{ "stages": [ { "name": "Build" } ], {{Places}}, "steps": [ { "release": "2.1" } ] }"""), "not both");
        // Without any times it shows only what runs after what.
        Assert.Empty(FamilyCheck.Problems(Pipeline("""{ "stages": [ { "name": "Build" }, { "name": "Test" } ] }""")));
    }

    [Fact]
    public async Task They_are_drawn_wide_and_upright() => await FamilyCheck.AllAsync(new[]
    {
        Pipeline($"{{ {Usual} }}"),
        Pipeline("""
            { "machines": 2, "stages": [ { "name": "Build", "seconds": 80 }, { "name": "Test", "jobs": [ { "name": "Unit tests", "seconds": 45, "result": "fails" }, { "name": "Integration tests", "seconds": 95 }, { "name": "Code style", "seconds": 20 } ] },
              { "name": "Scan", "seconds": 30, "needs": "Build" }, { "name": "Deploy", "seconds": 60, "needs": [ "Test", "Scan" ], "approval": "the release manager" } ],
              "steps": [ { "run": "Test", "note": "A unit test fails: Deploy is skipped" }, { "fix": "Unit tests", "note": "We fix the test and push again" }, { "run": "Scan" }, { "approve": "Deploy" }, { "run": "all", "note": "Now all of it passes" } ] }
            """),
        Pipeline("""{ "stages": [ { "name": "Build" }, { "name": "Test", "jobs": [ { "name": "Unit tests" }, { "name": "Pack", "needs": "Unit tests" } ] }, { "name": "Deploy", "approval": true } ] }"""),
        Pipeline($$"""{ "file": { "name": "pipeline.yml", "code": {{System.Text.Json.JsonSerializer.Serialize(Staged)}} }, "times": { "Compile": 80, "Unit": 45, "Style": 20, "Web": 60 } }"""),
        Pipeline($$"""{ "file": { "code": {{System.Text.Json.JsonSerializer.Serialize(Named)}} }, "steps": [ { "run": "build", "note": "The steps of a job run one after another" }, { "run": "all" } ] }"""),
        Pipeline($$"""
            { {{Places}}, "steps": [ { "release": "2.1", "note": "Release 2.1 starts in Test" }, { "release": "2.1" }, { "release": "2.1" }, { "approve": "Live" },
              { "fail": "1 payment in 5 fails", "note": "The problem shows only with real customers" }, { "back": true, "note": "The earlier release is still there: it comes back" } ] }
            """),
        Pipeline("""{ "environments": [ { "name": "Test" }, { "name": "Live", "approval": true } ], "steps": [ { "release": "1.0" }, { "release": "1.0" }, { "approve": "Live" } ] }"""),
    }, uprightToo: true);
}
