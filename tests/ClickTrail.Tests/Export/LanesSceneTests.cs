using ClickTrail.Core.Video;
using Xunit;

namespace ClickTrail.Tests.Export;

/// <summary>Lanes scenes: what threads, waiting code, processes, a queue and transactions come to, each worked out by hand first; what is wrong is said; and every view is drawn.</summary>
public sealed class LanesSceneTests
{
    private static string Scene(string part, string narration = "") =>
        $$"""{ "kind": "lanes", "title": "At the same time", "narration": "{{(narration.Length > 0 ? narration : "Two of them work at the same time, and we look at what each of them does. Then the time goes on, and something happens between them. At the end we see what has come out of it.")}}", "lanes": {{part}} }""";
    private static Lanes Of(string part) => VideoComposition.FromJson($$"""{ "schema": "clicktrail.video.v1", "scenes": [ {{Scene(part)}} ] }""").Scenes[0].Lanes!;

    // ------------------------------------------------------------------ threads

    private static readonly Dictionary<string, double> Ten = new() { ["count"] = 10 };

    private static IReadOnlyList<(double, IReadOnlyList<LaneDo>)> Threads(params (double Start, string Steps)[] threads) =>
        threads.Select(t => (t.Start, (IReadOnlyList<LaneDo>)t.Steps.Split(", ").Select(s => LaneThreads.Read(s).Do!).ToList())).ToList();

    private static string[] Lane(ThreadRun run, int lane) => run.Blocks.Where(b => b.Lane == lane).Select(b => FormattableString.Invariant($"{b.From:0.##}-{b.To:0.##} {b.Text}")).ToArray();

    [Fact]
    public void A_change_that_is_written_over_is_found_and_a_lock_mends_it()
    {
        var threads = Threads((0, "read count, add 1, write count"), (1, "read count, add 1, write count"));
        var run = LaneThreads.Run(threads, new[] { "A", "B" }, Ten);
        Assert.Equal(new[] { "0-1 read 10", "1-2 +1 = 11", "2-3 write 11" }, Lane(run, 0));
        Assert.Equal(new[] { "1-2 read 10", "2-3 +1 = 11", "3-4 write 11" }, Lane(run, 1));
        Assert.Equal(new LaneClash(4, 1, 0, "count", 10, 11, 11, 3), Assert.Single(run.Clashes));
        Assert.Equal((11.0, 12.0), (run.Last("count"), LaneThreads.InTurn(threads, Ten)["count"]));
        Assert.Equal("count", Assert.Single(run.Races).Name);

        // The lock is held from the first use to the last, and the other waits for it.
        var mended = LaneThreads.Run(LaneThreads.Mended(threads, run, "key"), new[] { "A", "B" }, Ten);
        Assert.Equal(new[] { "0-1 lock key", "1-2 read 10", "2-3 +1 = 11", "3-4 write 11", "4-5 unlock key" }, Lane(mended, 0));
        Assert.Equal(new[] { "1-5 waits for key", "5-6 lock key", "6-7 read 11", "7-8 +1 = 12", "8-9 write 12", "9-10 unlock key" }, Lane(mended, 1));
        Assert.Equal((12.0, 10.0, 0, 0), (mended.Last("count"), mended.Total, mended.Clashes.Count, mended.Races.Count));
        Assert.Equal(new[] { (0, 0.0, 5.0), (1, 5.0, 10.0) }, mended.Holds.Select(h => (h.Lane, h.From, h.To)));
        // Free, taken by A; B in the line; taken by B; free again.
        Assert.Equal(new[] { "0 0:", "1 0:1", "5 1:", "10 -1:" }, mended.Locks.Select(e => FormattableString.Invariant($"{e.At} {e.Owner}:{string.Join(",", e.Queue)}")));
    }

    [Fact]
    public void Uses_that_nothing_guards_are_found_even_when_the_times_happen_to_work_out()
    {
        var threads = Threads((0, "read count, add 1, write count"), (5, "read count, add 1, write count"));
        var run = LaneThreads.Run(threads, new[] { "A", "B" }, Ten);
        Assert.Equal((12.0, 0, 1), (run.Last("count"), run.Clashes.Count, run.Races.Count));
        // Another lock does not help; the same one does, and so does waiting for the end of the other.
        Assert.Single(LaneThreads.Run(Threads((0, "lock a, read count, add 1, write count, unlock a"), (9, "lock b, read count, add 1, write count, unlock b")), new[] { "A", "B" }, Ten).Races);
        Assert.Empty(LaneThreads.Run(Threads((0, "lock a, read count, add 1, write count, unlock a"), (2, "lock a, read count, add 1, write count, unlock a")), new[] { "A", "B" }, Ten).Races);
        var waits = LaneThreads.Run(Threads((0, "read count, add 1, write count"), (0, "wait A, read count, add 5, write count")), new[] { "A", "B" }, Ten);
        Assert.Equal(new[] { "0-3 waits for A", "3-4 read 11", "4-5 +5 = 16", "5-6 write 16" }, Lane(waits, 1));
        Assert.Empty(waits.Races);
        // Two that only read do not get in each other's way.
        Assert.Empty(LaneThreads.Run(Threads((0, "read count"), (0, "read count")), new[] { "A", "B" }, Ten).Races);
    }

    [Fact]
    public void A_circle_of_threads_that_wait_for_each_other_is_found_and_one_order_mends_it()
    {
        var threads = Threads((0, "lock A, work 1, lock B, work 1, unlock B, unlock A"), (0, "lock B, work 1, lock A, work 1, unlock A, unlock B"));
        var run = LaneThreads.Run(threads, new[] { "T1", "T2" }, new Dictionary<string, double>());
        Assert.Equal(2, run.Circle!.At);
        Assert.Equal(new[] { (0, "B"), (1, "A") }, run.Circle.Waits);
        Assert.Equal(new[] { "0-1 lock A", "1-2 works", "2-4 waits for B" }, Lane(run, 0));
        Assert.Equal(new[] { "0-1 lock B", "1-2 works", "2-4 waits for A" }, Lane(run, 1));

        var mended = LaneThreads.Run(LaneThreads.Mended(threads, run, null), new[] { "T1", "T2" }, new Dictionary<string, double>());
        Assert.Null(mended.Circle);
        Assert.Equal(new[] { "0-1 lock A", "1-2 works", "2-3 lock B", "3-4 works", "4-5 unlock B", "5-6 unlock A" }, Lane(mended, 0));
        Assert.Equal(new[] { "0-6 waits for A", "6-7 lock A", "7-8 works", "8-9 lock B", "9-10 works", "10-11 unlock A", "11-12 unlock B" }, Lane(mended, 1));

        // Three round a table, each with the fork at its left in the hand.
        var table = Threads((0, "lock f1, lock f2, work, unlock f1, unlock f2"), (0, "lock f2, lock f3, work, unlock f2, unlock f3"), (0, "lock f3, lock f1, work, unlock f3, unlock f1"));
        var stuck = LaneThreads.Run(table, new[] { "P1", "P2", "P3" }, new Dictionary<string, double>());
        Assert.Equal(new[] { (0, "f2"), (1, "f3"), (2, "f1") }, stuck.Circle!.Waits);
        Assert.Null(LaneThreads.Run(LaneThreads.Mended(table, stuck, null), new[] { "P1", "P2", "P3" }, new Dictionary<string, double>()).Circle);
        // One that waits for a thread which waits for a lock that the first one holds: a circle too.
        Assert.Equal(new[] { (0, ""), (1, "key") }, LaneThreads.Run(Threads((0, "lock key, wait B, unlock key"), (0, "work 2, lock key, unlock key")), new[] { "A", "B" }, new Dictionary<string, double>()).Circle!.Waits);
    }

    [Fact]
    public void Who_has_waited_longest_gets_the_lock_next()
    {
        var run = LaneThreads.Run(Threads((0, "lock key, work 2, unlock key"), (1, "lock key, work 2, unlock key"), (0.5, "lock key, work 2, unlock key")), new[] { "A", "B", "C" }, new Dictionary<string, double>());
        Assert.Equal(new[] { (0, 0.0, 4.0), (2, 4.0, 8.0), (1, 8.0, 12.0) }, run.Holds.Select(h => (h.Lane, h.From, h.To)));
        Assert.Null(run.Circle);
    }

    // ------------------------------------------------------------------ taking turns

    private static LanePlan Plan(string rule, double slice, int cores, params (double Arrives, double Needs, int Priority)[] jobs) =>
        LaneSchedule.Plan(jobs.Select((j, i) => new LaneJob($"P{i + 1}", j.Arrives, j.Needs, j.Priority)).ToList(), rule, slice, cores);

    [Fact]
    public void Waiting_and_turnaround_times_come_out_as_in_the_books()
    {
        void Is(LanePlan p, double[] waits, double wait, double around) { Assert.Equal(waits, p.Waits); Assert.Equal(wait, p.AverageWait, 6); Assert.Equal(around, p.AverageAround, 6); }
        // 24, 3 and 3: in the order they come 0 + 24 + 27, the other way round 0 + 3 + 6.
        Is(Plan("first", 0, 1, (0, 24, 1), (0, 3, 1), (0, 3, 1)), new[] { 0.0, 24, 27 }, 17, 27);
        Is(Plan("first", 0, 1, (0, 3, 1), (0, 3, 1), (0, 24, 1)), new[] { 0.0, 3, 6 }, 3, 13);
        Is(Plan("shortest", 0, 1, (0, 6, 1), (0, 8, 1), (0, 7, 1), (0, 3, 1)), new[] { 3.0, 16, 9, 0 }, 7, 13);
        Is(Plan("remaining", 0, 1, (0, 8, 1), (1, 4, 1), (2, 9, 1), (3, 5, 1)), new[] { 9.0, 0, 15, 2 }, 6.5, 13);
        Is(Plan("turns", 4, 1, (0, 24, 1), (0, 3, 1), (0, 3, 1)), new[] { 6.0, 4, 7 }, 17 / 3.0, 47 / 3.0);
        Is(Plan("priority", 0, 1, (0, 10, 3), (0, 1, 1), (0, 2, 4), (0, 1, 5), (0, 5, 2)), new[] { 6.0, 0, 16, 18, 1 }, 8.2, 12);
    }

    private static string Turns(LanePlan p) => string.Join(" ", p.Turns.Select(t => FormattableString.Invariant($"P{t.Job + 1}@{t.Core + 1}:{t.From:0.##}-{t.To:0.##}")));

    [Fact]
    public void Turns_go_round_and_several_cores_share_the_work()
    {
        // One that comes just when a turn ends stands before the one whose turn it was; two turns in a row are one.
        Assert.Equal("P1@1:0-2 P2@1:2-4 P1@1:4-7", Turns(Plan("turns", 2, 1, (0, 5, 1), (2, 2, 1))));
        Assert.Equal("P1@1:0-4 P2@2:0-3 P3@2:3-5 P4@1:4-5", Turns(Plan("first", 0, 2, (0, 4, 1), (0, 3, 1), (0, 2, 1), (0, 1, 1))));
        // The shorter rest takes the core at once, and only then.
        Assert.Equal("P1@1:0-1 P2@1:1-5 P4@1:5-10 P1@1:10-17 P3@1:17-26", Turns(Plan("remaining", 0, 1, (0, 8, 1), (1, 4, 1), (2, 9, 1), (3, 5, 1))));
        Assert.Equal("P1@1:0-3 P2@1:3-5", Turns(Plan("remaining", 0, 1, (0, 3, 1), (1, 2, 1))));
        // Nobody there for a while.
        Assert.Equal("P1@1:0-1 P2@1:4-6", Turns(Plan("shortest", 0, 1, (0, 1, 1), (4, 2, 1))));
    }

    // ------------------------------------------------------------------ a queue

    [Fact]
    public void A_queue_fills_and_empties_and_the_right_one_waits()
    {
        var run = LaneQueues.Run(new[] { new LaneQueues.Maker(0, 1, 6) }, new[] { new LaneQueues.Taker(0, 2) }, 2);
        string Lane(int lane) => string.Join(" ", run.Blocks.Where(b => b.Lane == lane).Select(b => FormattableString.Invariant($"{b.From}-{b.To}:{b.Kind}{(b.Kind is "make" or "use" ? b.Step : "")}")));
        Assert.Equal("0-1:make1 1-2:make2 2-3:make3 3-4:make4 4-5:make5 5-6:make6 6-7:full", Lane(0));
        Assert.Equal("0-1:empty 1-3:use1 3-5:use2 5-7:use3 7-9:use4 9-11:use5 11-13:use6", Lane(1));
        Assert.Equal((13.0, 2), (run.Total, run.Most));
        // What is in it after every move, the oldest first.
        Assert.Equal("1+[1] 1-[] 2+[2] 3+[2,3] 3-[3] 4+[3,4] 5-[4] 5+[4,5] 7-[5] 7+[5,6] 9-[6] 11-[]",
            string.Join(" ", run.Moves.Select(m => FormattableString.Invariant($"{m.At}{(m.In ? "+" : "-")}[{string.Join(",", m.Then)}]"))));
        // Two consumers keep up: nobody ever waits for room.
        Assert.DoesNotContain(LaneQueues.Run(new[] { new LaneQueues.Maker(0, 1, 6) }, new[] { new LaneQueues.Taker(0, 2), new LaneQueues.Taker(0, 2) }, 2).Blocks, b => b.Kind == "full");
    }

    // ------------------------------------------------------------------ transactions

    private static readonly Dictionary<string, double> Accounts = new() { ["Anna"] = 100, ["Ben"] = 50 };

    private static (string Ann, string Bob, string Faults, string Table) Users(string level, double annStart, string ann, double bobStart, string bob, bool versions = false)
    {
        var run = LaneTransactions.Run(new[] { (annStart, ann), (bobStart, bob) }.Select(u => (u.Item1, (IReadOnlyList<TransactionDo>)u.Item2.Split(", ").Select(s => LaneTransactions.Read(s).Do!).ToList())).ToList(), new[] { "Ann", "Bob" }, Accounts, level, versions);
        string Lane(int lane) => string.Join(", ", run.Blocks.Where(b => b.Lane == lane).Select(b => FormattableString.Invariant($"{b.From}-{b.To} {b.Text}")));
        return (Lane(0), Lane(1), string.Join("; ", run.Faults.Select(f => FormattableString.Invariant($"{f.At} {(f.Lane == 0 ? "Ann" : "Bob")} {f.Kind}: {f.Says}")).Concat(run.Ends.Where(e => e.How == "refused").Select(e => FormattableString.Invariant($"{e.Ends} {(e.Lane == 0 ? "Ann" : "Bob")} refused: {e.Why}")))),
            string.Join(", ", run.Tables[^1].Rows.Select(r => FormattableString.Invariant($"{r.Key} {r.Value}"))));
    }

    [Fact]
    public void What_is_not_confirmed_is_seen_only_without_any_isolation()
    {
        const string Ann = "begin, write Anna - 30, pause, undo", Bob = "begin, read Anna, commit";
        var dirty = Users("read uncommitted", 0, Ann, 1, Bob);
        Assert.Equal(("1-2 begin, 2-3 Anna: 70, 3-4 commit", "2 Bob dirty: Ann has not confirmed this yet"), (dirty.Bob, dirty.Faults));
        // All of what was undone is gone.
        Assert.Equal("Anna 100, Ben 50", dirty.Table);
        var waits = Users("read committed", 0, Ann, 1, Bob);
        Assert.Equal(("1-2 begin, 2-4 waits, 4-5 Anna: 100, 5-6 commit", ""), (waits.Bob, waits.Faults));
        var versions = Users("read committed", 0, Ann, 1, Bob, versions: true);
        Assert.Equal(("1-2 begin, 2-3 Anna: 100, 3-4 commit", ""), (versions.Bob, versions.Faults));
    }

    [Fact]
    public void A_value_can_change_between_two_reads_until_the_level_keeps_it()
    {
        const string Ann = "begin, write Anna = 70, commit", Bob = "begin, read Anna, pause 3, read Anna, commit";
        var changed = Users("read committed", 2, Ann, 0, Bob);
        Assert.Equal(("0-1 begin, 1-2 Anna: 100, 5-6 Anna: 70, 6-7 commit", "5 Bob changed: it was 100 a moment ago"), (changed.Bob, changed.Faults));
        // The read keeps its lock: the one who writes has to wait until the reader is done.
        var kept = Users("repeatable read", 2, Ann, 0, Bob);
        Assert.Equal(("2-3 begin, 3-7 waits, 7-8 Anna = 70, 8-9 commit", "0-1 begin, 1-2 Anna: 100, 5-6 Anna: 100, 6-7 commit", ""), (kept.Ann, kept.Bob, kept.Faults));
        // With versions nobody waits: the reader sees the table as it was when it began.
        var picture = Users("snapshot", 2, Ann, 0, Bob);
        Assert.Equal(("2-3 begin, 3-4 Anna = 70, 4-5 commit", "0-1 begin, 1-2 Anna: 100, 5-6 Anna: 100, 6-7 commit", ""), (picture.Ann, picture.Bob, picture.Faults));
        Assert.Equal("Anna 70, Ben 50", picture.Table);
    }

    [Fact]
    public void A_new_row_turns_up_between_two_counts_until_the_level_is_serializable()
    {
        const string Ann = "begin, insert Carl 20, commit", Bob = "begin, count, pause 3, count, commit";
        var phantom = Users("repeatable read", 2, Ann, 0, Bob);
        Assert.Equal(("0-1 begin, 1-2 counts 2, 5-6 counts 3, 6-7 commit", "5 Bob phantom: there were 2 a moment ago"), (phantom.Bob, phantom.Faults));
        var none = Users("serializable", 2, Ann, 0, Bob);
        Assert.Equal(("2-3 begin, 3-7 waits, 7-8 adds Carl: 20, 8-9 commit", "0-1 begin, 1-2 counts 2, 5-6 counts 2, 6-7 commit", ""), (none.Ann, none.Bob, none.Faults));
        Assert.Equal("Anna 100, Ben 50, Carl 20", none.Table);
        Assert.Equal("", Users("snapshot", 2, Ann, 0, Bob).Faults);
    }

    [Fact]
    public void A_change_that_is_built_on_an_old_value_is_lost_waits_or_is_refused()
    {
        const string Ann = "begin, read Anna, write Anna - 30, commit", Bob = "begin, read Anna, write Anna - 50, commit";
        // Both start from 100. 100 - 30 - 50 would be 20.
        var lost = Users("read committed", 0, Ann, 0, Bob);
        Assert.Equal(("0-1 begin, 1-2 Anna: 100, 2-4 waits, 4-5 Anna = 50, 5-6 commit", "4 Bob lost: built on 100, but it is 70 by now", "Anna 50, Ben 50"), (lost.Bob, lost.Faults, lost.Table));
        // Both keep their read locks, each waits for the other: one of them is undone.
        var circle = Users("repeatable read", 0, Ann, 0, Bob);
        Assert.Equal(("0-1 begin, 1-2 Anna: 100, 2-3 waits, 3-4 Anna = 70, 4-5 commit", "0-1 begin, 1-2 Anna: 100, 2-3 undone", "3 Bob refused: each waited for the other", "Anna 70, Ben 50"), circle);
        var refused = Users("snapshot", 0, Ann, 0, Bob);
        Assert.Equal(("0-1 begin, 1-2 Anna: 100, 2-4 waits, 4-5 undone", "5 Bob refused: Anna was changed since it began", "Anna 70, Ben 50"), (refused.Bob, refused.Faults, refused.Table));
        // The first one undoes: there is nothing to be refused for.
        var free = Users("snapshot", 0, "begin, read Anna, write Anna - 30, undo", 0, Bob);
        Assert.Equal(("", "Anna 50, Ben 50"), (free.Faults, free.Table));
        // Without a read before it, a change is made to what is there: nothing is lost.
        Assert.Equal(("", "Anna 20, Ben 50"), (Users("read committed", 0, "begin, write Anna - 30, commit", 0, "begin, write Anna - 50, commit") is var both ? both.Faults : "", both.Table));
    }

    [Fact]
    public void All_of_it_happens_or_nothing()
    {
        Assert.Equal("Anna 70, Ben 80", Users("read committed", 0, "begin, write Anna - 30, write Ben + 30, commit", 9, "begin, read Ben, commit").Table);
        Assert.Equal("Anna 100, Ben 50", Users("read committed", 0, "begin, write Anna - 30, fail", 9, "begin, read Ben, commit").Table);
        // One reads its own change before it is confirmed.
        Assert.Equal("0-1 begin, 1-2 Anna = 70, 2-3 Anna: 70, 3-4 deletes Ben, 4-5 counts 1, 5-6 undo", Users("serializable", 0, "begin, write Anna - 30, read Anna, delete Ben, count, undo", 9, "begin, commit").Ann);
    }

    // ------------------------------------------------------------------ code that waits

    private static readonly Dictionary<string, double> Calls = new() { ["GetUser"] = 3, ["GetOrders"] = 2 };

    /// <summary>"GetUser 0-3, GetOrders 3-5; waits 1:0-3 2:3-5; 5": the calls, where the code waits, and how long all of it takes.</summary>
    private static string Follow(string code, Dictionary<string, double>? takes = null, Dictionary<string, double>? work = null, string? language = null)
    {
        var (run, problems) = LaneAsyncs.Follow(code.Split('\n').Select(l => l.TrimEnd('\r')).ToList(), takes ?? Calls, work ?? new(), language);
        Assert.Empty(problems);
        return FormattableString.Invariant($"{string.Join(", ", run.Calls.Select(c => FormattableString.Invariant($"{c.Name} {c.From}-{c.To}")))}; waits {string.Join(" ", run.Waits.Select(w => FormattableString.Invariant($"{w.Line + 1}:{w.From}-{w.To}")))}; {run.Total}");
    }

    [Theory]
    [InlineData("var user = await GetUser();\nvar orders = await GetOrders();\nShow(user, orders);", "GetUser 0-3, GetOrders 3-5; waits 1:0-3 2:3-5; 5")]
    [InlineData("var user = GetUser();\nvar orders = GetOrders();\nawait Task.WhenAll(user, orders);", "GetUser 0-3, GetOrders 0-2; waits 3:0-3; 3")]
    [InlineData("Task<User> user = GetUser();\nTask<Order[]> orders = GetOrders();\nShow(await user, await orders);", "GetUser 0-3, GetOrders 0-2; waits 3:0-3; 3")]
    [InlineData("const [user, orders] = await Promise.all([GetUser(), GetOrders()]);", "GetUser 0-3, GetOrders 0-2; waits 1:0-3; 3")]
    [InlineData("const first = await Promise.race([GetUser(), GetOrders()]);", "GetUser 0-3, GetOrders 0-2; waits 1:0-2; 3")]
    [InlineData("await GetOrders(await GetUser());", "GetUser 0-3, GetOrders 3-5; waits 1:0-3 1:3-5; 5")]
    [InlineData("async Task Load()\n{\n    // GetUser() is slow\n    var all = new List<Task>();\n    all.Add(GetUser());\n    all.Add(GetOrders());\n    await Task.WhenAll(all);\n}", "GetUser 0-3, GetOrders 0-2; waits 7:0-3; 3")]
    [InlineData("GetUser();\nawait GetOrders();", "GetUser 0-3, GetOrders 0-2; waits 2:0-2; 3")]
    public void The_code_says_what_starts_when_and_where_it_waits(string code, string expected) => Assert.Equal(expected, Follow(code));

    [Fact]
    public void In_some_languages_a_call_only_starts_when_it_is_waited_for()
    {
        Assert.Equal("GetUser 0-3, GetOrders 3-5; waits 3:0-3 4:3-5; 5", Follow("a = GetUser()\nb = GetOrders()\nawait a\nawait b", language: "python"));
        Assert.Equal("GetUser 0-3, GetOrders 0-2; waits 3:0-3; 3", Follow("a = asyncio.create_task(GetUser())\nb = asyncio.create_task(GetOrders())\nawait a\nawait b", language: "python"));
        Assert.Equal("GetUser 0-3, GetOrders 0-2; waits 1:0-3; 3", Follow("user, orders = await asyncio.gather(GetUser(), GetOrders())", language: "python"));
        Assert.Equal("GetUser 0-3, GetOrders 3-5; waits 3:0-3 4:3-5; 5", Follow("let a = GetUser();\nlet b = GetOrders();\na.await;\nb.await;", language: "rust"));
        Assert.Equal("GetUser 0-3, GetOrders 0-2; waits 1:0-3; 3", Follow("let (a, b) = tokio::join!(GetUser(), GetOrders());", language: "rust"));
        // The code itself works between the calls.
        Assert.Equal("GetUser 0-3, GetOrders 4-6; waits 1:0-3 3:4-6; 6", Follow("var user = await GetUser();\nDraw(user);\nawait GetOrders();", work: new() { ["Draw"] = 1 }));
    }

    // ------------------------------------------------------------------ what is wrong is said

    private const string Two = """{ "name": "A", "does": ["read count", "add 1", "write count"] }, { "name": "B", "start": 1, "does": ["read count", "add 1", "write count"] }""";

    [Theory]
    [InlineData("""{ }""", "it needs \"threads\", \"code\", \"processes\", a \"queue\" or \"transactions\"")]
    [InlineData("""{ "threads": [ { "name": "A", "does": ["work"] }, { "name": "B", "does": ["work"] } ], "queue": {} }""", "one thing at a time")]
    [InlineData("""{ "values": { "count": 10 }, "queue": { "producers": [ { "name": "P" } ], "consumers": [ { "name": "C" } ] } }""", "\"values\" goes with \"threads\"")]
    [InlineData("""{ "threads": [ { "name": "A", "does": ["work"] } ] }""", "one thread alone")]
    [InlineData("""{ "threads": [ { "name": "A", "does": ["jump"] }, { "name": "a", "does": ["work"] } ] }""", "\"jump\" is not a step", "have the name \"A\"")]
    [InlineData("""{ "values": { "count": 10 }, "threads": [ { "name": "A", "does": ["read cuont"] }, { "name": "B", "does": ["write count"] } ] }""", "did you mean \"count\"", "it has not read anything yet")]
    [InlineData("""{ "threads": [ { "name": "A", "does": ["lock key", "work"] }, { "name": "B", "does": ["unlock key"] } ] }""", "it never unlocks \"key\"", "it does not hold \"key\"")]
    [InlineData("""{ "threads": [ { "name": "A", "does": ["lock key", "lock key", "unlock key"] }, { "name": "B", "does": ["wait C"] } ] }""", "it would wait for itself", "there is no thread \"C\"")]
    [InlineData("""{ "threads": [ { "name": "A", "does": ["work 2"] }, { "name": "B", "does": ["work 3"] } ], "fixed": true }""", "nothing goes wrong here")]
    [InlineData("""{ "threads": [ { "name": "A", "does": ["work 20"] }, { "name": "B", "does": ["wait A", "work 9"] } ] }""", "more than 26 cannot be read")]
    [InlineData("""{ "values": { "count": 10 }, "threads": [ TWO ], "steps": [ { "run": "clash" }, { "run": 2 }, { "run": "deadlock" }, { "run": "next" }, {} ] }""",
        "step 2: 2 is over already", "step 3: \"deadlock\" is not a moment here", "step 4: there is nothing after", "step 5 says nothing")]
    [InlineData("""{ "values": { "count": 10 }, "threads": [ TWO ], "steps": [ { "run": 9 } ] }""", "it is all over at 4, before 9")]
    [InlineData("""{ "code": ["await GetUser();"] }""", "say how long each call takes")]
    [InlineData("""{ "code": ["foreach (var id in ids)", "    await GetUser(id);"], "takes": { "GetUser": 3, "GetOrder": 2 } }""", "line 1: only code that runs from top to bottom", "\"GetOrder\" is in \"takes\", but the code never calls it")]
    [InlineData("""{ "code": ["GetUser();"], "takes": { "GetUser": 3 }, "then": ["await GetUser();"] }""", "\"code\" never waits")]
    [InlineData("""{ "code": ["await GetUser();"], "takes": { "GetUser": 0, "My call": 1 } }""", "\"GetUser\" has to take more than 0", "\"My call\" is not the name of a call")]
    [InlineData("""{ "code": ["await GetUser();"], "takes": { "GetUser": 2 }, "steps": [ { "run": "line 2" } ] }""", "\"line 2\" is not a moment here", "\"line 1\"")]
    [InlineData("""{ "processes": [ { "name": "P1", "needs": 0 }, { "name": "P1", "arrives": -1 } ], "rule": "shortst" }""", "\"needs\" says how long", "have the name \"P1\"", "did you mean \"shortest\"", "\"arrives\" cannot be below 0")]
    [InlineData("""{ "processes": [ { "name": "P1", "needs": 100 }, { "name": "P2", "needs": 50 } ], "rule": "turns", "slice": 1 }""", "turns, more than can be seen")]
    [InlineData("""{ "queue": { "producers": [ { "name": "Baker" } ] } }""", "the queue needs \"consumers\"")]
    [InlineData("""{ "queue": { "size": 12, "producers": [ { "name": "Baker", "items": 40 } ], "consumers": [ { "name": "Seller", "every": 0 } ] } }""", "1 to 8", "40 items are more", "\"every\" says how long")]
    [InlineData("""{ "transactions": { "rows": { "Anna": 100 }, "level": "read comitted", "users": [ { "name": "Ann", "does": ["read Ana"] } ] } }""", "did you mean \"read committed\"", "there is no row \"Ana\" (did you mean \"Anna\"?)", "starts with \"begin\"")]
    [InlineData("""{ "transactions": { "rows": { "Anna": 100 }, "users": [ { "name": "Ann", "does": ["begin", "insert Anna 5", "change Anna"] }, { "name": "Bob", "does": ["begin", "read Anna"] } ] } }""", "\"Anna\" is in the table already", "\"change Anna\" is not a step", "ends with \"commit\"")]
    [InlineData("""{ "transactions": { "rows": { "Anna": 100 }, "level": "serializable", "versions": true, "users": [ { "name": "Ann", "does": ["begin", "commit"] } ] } }""", "use the level \"snapshot\"")]
    public void What_cannot_be_is_said_in_plain_words(string part, params string[] says)
    {
        foreach (string one in says) FamilyCheck.Wrong(Scene(part.Replace("TWO", Two)), one);
    }

    // ------------------------------------------------------------------ steps

    [Fact]
    public void Steps_stop_the_time_at_a_moment_and_go_on_from_there()
    {
        var plan = FamilyCheck.Plan(Scene($$"""{ "values": { "count": 10 }, "threads": [ {{Two}} ], "fixed": true, "steps": [ { "run": 2, "note": "Both have read ten." }, { "run": "clash" }, { "run": "next" } ] }"""));
        Assert.Equal(3, plan.Steps.Count);
        Assert.Equal("2", FamilyCheck.Says(plan, "time", plan.Steps[1] - 0.05));
        Assert.Equal("10", FamilyCheck.Says(plan, "value count", plan.Steps[1] - 0.05));
        Assert.Equal("4", FamilyCheck.Says(plan, "time", plan.Steps[2] - 0.05));
        Assert.Equal(("11", "should be 12"), (FamilyCheck.Says(plan, "value count", plan.Steps[2] - 0.05), FamilyCheck.Says(plan, "value count more", plan.Steps[2] - 0.05)));
        Assert.Equal(("12", "10", "With a lock: key"), (FamilyCheck.Says(plan, "value count", plan.End), FamilyCheck.Says(plan, "fixed time", plan.End), FamilyCheck.Says(plan, "title", plan.End)));
        Assert.Contains("count is 12: no change is lost.", Reads(plan, plan.End));
    }

    /// <summary>All words that are seen at a moment.</summary>
    private static List<string> Reads(FigurePlan plan, double t) => plan.Sheet.Figures.Where(f => f.At(t).Seen).Select(f => f.At(t).Text.To).Where(x => x.Length > 0).ToList();

    [Theory]
    [InlineData("""{ "values": { "count": 10 }, "threads": [ TWO ], "fixed": true }""",
        "A and B run at the same time. B works with the old count of 10 and writes over what A wrote: count is 11 in the end and should be 12. Mended: count is 12 in the end.")]
    [InlineData("""{ "threads": [ { "name": "T1", "does": ["lock A", "lock B", "unlock B", "unlock A"] }, { "name": "T2", "does": ["lock B", "lock A", "unlock A", "unlock B"] } ], "fixed": true, "unit": "ms" }""",
        "T1 and T2 run at the same time. T1 waits for B, which T2 holds; T2 waits for A, which T1 holds. That is a deadlock: none of them can go on. Mended: all of them are done after 8 ms.")]
    public void What_is_shown_is_said_for_those_who_cannot_see_it(string part, string says) =>
        Assert.Equal(says, new LanesFamily().Describe(VideoComposition.FromJson($$"""{ "schema": "clicktrail.video.v1", "scenes": [ {{Scene(part.Replace("TWO", Two))}} ] }""").Scenes[0]));

    [Fact]
    public void What_the_table_of_levels_promises_is_what_happens()
    {
        // The four that can go wrong, each with the steps that bring it about. Ann comes first in every one of them.
        var tries = new[]
        {
            ("dirty", 0.0, "begin, write Anna - 30, pause, commit", 1.0, "begin, read Anna, commit"),
            ("changed", 2.0, "begin, write Anna = 70, commit", 0.0, "begin, read Anna, pause 3, read Anna, commit"),
            ("phantom", 2.0, "begin, insert Carl 20, commit", 0.0, "begin, count, pause 3, count, commit"),
            ("lost", 0.0, "begin, read Anna, write Anna - 30, commit", 0.0, "begin, read Anna, write Anna - 50, commit"),
        };
        foreach (var level in LanesFamily.TransactionLevels)
        {
            var goes = tries.Select(t => Users(level.Level, t.Item2, t.Item3, t.Item4, t.Item5).Faults.Contains(t.Item1 + ":", StringComparison.Ordinal)).ToArray();
            Assert.Equal((level.Level, level.Dirty, level.Changed, level.Phantom, level.Lost), (level.Level, goes[0], goes[1], goes[2], goes[3]));
        }
    }

    [Fact]
    public void The_table_beside_the_processes_says_what_was_worked_out()
    {
        var plan = FamilyCheck.Plan(Scene("""{ "processes": [ { "name": "P1", "needs": 24 }, { "name": "P2", "needs": 3 }, { "name": "P3", "needs": 3 } ], "rule": ["first", "turns"], "slice": 4, "unit": "ms", "steps": [ { "run": "P2" }, { "run": "end" }, { "run": "turns" } ] }"""));
        string? Says(string name, double t) => FamilyCheck.Says(plan, name, t);
        Assert.Equal(("0", "24", "\u2013", "27"), (Says("waiting P1", plan.Steps[1] - 0.05), Says("waiting P2", plan.Steps[1] - 0.05), Says("waiting P3", plan.Steps[1] - 0.05), Says("turnaround P2", plan.Steps[1] - 0.05)));
        Assert.Equal(("27", "17", "27"), (Says("waiting P3", plan.Steps[2] - 0.05), Says("average waiting", plan.Steps[2] - 0.05), Says("average turnaround", plan.Steps[2] - 0.05)));
        Assert.Equal(("6", "4", "7", "5.67", "15.67"), (Says("waiting P1", plan.End), Says("waiting P2", plan.End), Says("waiting P3", plan.End), Says("average waiting", plan.End), Says("average turnaround", plan.End)));
        Assert.Equal(("In turns, 4 ms at a time", "17", "5.67"), (Says("title", plan.End), Says("average first", plan.End), Says("average turns", plan.End)));
        // The better one is marked with a sign once both are there, not with a colour alone.
        var best = Assert.Single(plan.Sheet.Figures, f => f.Name == "best");
        Assert.Equal(plan.Sheet.Figures.Single(f => f.Name == "average turns").Y, best.Y);
        Assert.False(best.At(plan.Steps[2] - 0.05).Seen);
        Assert.True(best.At(plan.End).Seen);
    }

    [Fact]
    public void Both_ways_to_write_the_code_are_compared()
    {
        var plan = FamilyCheck.Plan(Scene("""{ "code": ["var user = await GetUser();", "var orders = await GetOrders();", "Show(user, orders);"], "then": ["var user = GetUser();", "var orders = GetOrders();", "await Task.WhenAll(user, orders);", "Show(await user, await orders);"], "takes": { "GetUser": 3, "GetOrders": 2 }, "unit": "s", "steps": [ { "run": "line 1" }, { "run": "end" }, { "run": "then" } ] }"""));
        Assert.Equal("3 s", FamilyCheck.Says(plan, "time", plan.Steps[1] - 0.05));
        Assert.DoesNotContain("5 s", Reads(plan, plan.Steps[1] - 0.05).Where(x => x == "5 s" && FamilyCheck.Seen(plan, plan.Steps[1] - 0.05).Contains("sum")));
        Assert.Equal(("5 s", "3 s, 2 s less"), (FamilyCheck.Says(plan, "sum", plan.End), FamilyCheck.Says(plan, "then sum", plan.End)));
        Assert.Equal(("One after another", "At the same time"), (FamilyCheck.Says(plan, "title", plan.End), FamilyCheck.Says(plan, "then title", plan.End)));
        Assert.Equal(("waits 3 s", "waits 2 s", "waits 3 s"), (FamilyCheck.Says(plan, "waits 1", plan.End), FamilyCheck.Says(plan, "waits 2", plan.End), FamilyCheck.Says(plan, "then waits 3", plan.End)));
    }

    [Fact]
    public void The_queue_is_seen_to_fill_and_the_table_to_change()
    {
        var queue = FamilyCheck.Plan(Scene("""{ "queue": { "size": 2, "producers": [ { "name": "Baker", "every": 1, "items": 6 } ], "consumers": [ { "name": "Seller", "every": 2 } ] }, "steps": [ { "run": "full" }, { "run": 6 }, { "run": "end" } ] }"""));
        // At 3 one goes in just as another one goes out: it is only at 4 that two of them stay in it.
        Assert.Equal(("4", "2 of 2: full"), (FamilyCheck.Says(queue, "time", queue.Steps[1] - 0.05), FamilyCheck.Says(queue, "count", queue.Steps[1] - 0.05)));
        Assert.Contains("The queue is full: Baker has to wait for room.", Reads(queue, queue.Steps[1] + 5.2));
        Assert.Equal("empty", FamilyCheck.Says(queue, "count", queue.End));
        Assert.Contains("All 6 are through. Baker waited 1 and Seller waited 1.", Reads(queue, queue.End));

        var table = FamilyCheck.Plan(Scene("""{ "transactions": { "rows": { "Anna": 100, "Ben": 50 }, "level": "read uncommitted", "users": [ { "name": "Ann", "does": ["begin", "write Anna - 30", "pause", "undo"] }, { "name": "Bob", "start": 1, "does": ["begin", "read Anna", "commit"] } ] }, "steps": [ { "run": "dirty" }, { "run": "end" } ] }"""));
        double read = table.Steps[1] - 0.05;
        Assert.Equal(("100", "70 (Ann)"), (FamilyCheck.Says(table, "row Anna", read), FamilyCheck.Says(table, "open Anna", read)));
        Assert.Contains("A dirty read: Bob sees 70, but Ann has not confirmed this yet.", Reads(table, read));
        Assert.Equal(("100", ""), (FamilyCheck.Says(table, "row Anna", table.End), FamilyCheck.Says(table, "open Anna", table.End)));
        Assert.Contains("Ann takes it back: all of it is undone.", Reads(table, table.End));
    }

    // ------------------------------------------------------------------ drawn

    [Fact]
    public Task Threads_are_drawn_well() => FamilyCheck.AllAsync(new[]
    {
        Scene($$"""{ "values": { "count": 10 }, "threads": [ {{Two}} ], "fixed": true, "steps": [ { "note": "Both read ten before one of them has written." }, { "note": "With a lock, the second one waits." } ] }"""),
        Scene("""{ "threads": [ { "name": "Thread 1", "does": ["lock A", "work", "lock B", "work", "unlock B", "unlock A"] }, { "name": "Thread 2", "does": ["lock B", "work", "lock A", "work", "unlock A", "unlock B"] } ], "fixed": true, "unit": "ms" }"""),
        Scene("""{ "threads": [ { "name": "Anna", "does": ["lock left", "lock middle", "work", "unlock left", "unlock middle"] }, { "name": "Ben", "does": ["lock middle", "lock right", "work", "unlock middle", "unlock right"] }, { "name": "Carl", "does": ["lock right", "lock left", "work", "unlock right", "unlock left"] } ], "fixed": true, "steps": [ { "run": "deadlock", "note": "Each has taken one, and wants the next one." }, { "run": "end" }, { "run": "fixed", "note": "Now all of them start with the left one." } ] }"""),
        Scene("""{ "values": { "stock": 5, "sold": 0 }, "threads": [ { "name": "Shop", "does": ["read stock", "add -1", "write stock", "read sold", "add 1", "write sold"] }, { "name": "Website", "start": 2, "does": ["read stock", "add -1", "write stock", "read sold", "add 1", "write sold"] }, { "name": "Report", "does": ["wait Shop", "read sold"] } ], "fixed": "till" }"""),
        Scene("""{ "threads": [ { "name": "Main", "does": ["work 2: prepare", "wait Worker", "work 1: show"] }, { "name": "Worker", "start": 1, "does": ["sleep 2", "work 3: load"] } ] }"""),
    }, uprightToo: true);

    [Fact]
    public Task Code_that_waits_is_drawn_well() => FamilyCheck.AllAsync(new[]
    {
        Scene("""{ "code": ["var user = await GetUser();", "var orders = await GetOrders();", "Show(user, orders);"], "then": ["var user = GetUser();", "var orders = GetOrders();", "await Task.WhenAll(user, orders);", "Show(await user, await orders);"], "takes": { "GetUser": 3, "GetOrders": 2 }, "unit": "s", "steps": [ { "note": "The second call only starts when the first one is done." }, { "note": "Now both are on their way at once." } ] }"""),
        Scene("""{ "code": ["async def load():", "    page = await fetch_page()", "    draw(page)", "    photo = await fetch_photo()", "    draw(photo)"], "takes": { "fetch_page": 120, "fetch_photo": 240 }, "work": { "draw": 40 }, "language": "python", "unit": "ms" }"""),
        Scene("""{ "code": ["const a = load(1);", "const b = load(2);", "const c = load(3);", "await Promise.all([a, b, c]);"], "takes": { "load": 2 }, "language": "javascript" }"""),
    }, uprightToo: true);

    [Fact]
    public Task Processes_are_drawn_well() => FamilyCheck.AllAsync(new[]
    {
        Scene("""{ "processes": [ { "name": "P1", "needs": 24 }, { "name": "P2", "needs": 3 }, { "name": "P3", "needs": 3 } ], "rule": ["first", "shortest", "turns"], "slice": 4, "unit": "ms", "steps": [ { "note": "Two short ones wait behind a long one." }, { "note": "The short ones go first." }, { "note": "Each gets four, then the next one." } ] }"""),
        Scene("""{ "processes": [ { "name": "Browser", "needs": 8 }, { "name": "Music", "arrives": 1, "needs": 4 }, { "name": "Editor", "arrives": 2, "needs": 9 }, { "name": "Mail", "arrives": 3, "needs": 5 }, { "name": "Backup", "arrives": 4, "needs": 6 } ], "rule": "remaining", "cores": 2 }"""),
        Scene("""{ "processes": [ { "name": "P1", "needs": 10, "priority": 3 }, { "name": "P2", "needs": 1, "priority": 1 }, { "name": "P3", "needs": 2, "priority": 4 }, { "name": "P4", "needs": 1, "priority": 5 }, { "name": "P5", "needs": 5, "priority": 2 } ], "rule": "priority" }"""),
    }, uprightToo: true);

    [Fact]
    public Task Queues_are_drawn_well() => FamilyCheck.AllAsync(new[]
    {
        Scene("""{ "queue": { "size": 3, "producers": [ { "name": "Baker", "every": 1, "items": 7 } ], "consumers": [ { "name": "Seller", "every": 2 } ] }, "unit": "min", "steps": [ { "run": "full", "note": "Bread comes faster than it is sold." }, { "run": "end" } ] }"""),
        Scene("""{ "queue": { "size": 5, "producers": [ { "name": "Camera", "every": 1, "items": 6 }, { "name": "Scanner", "every": 2, "items": 3 } ], "consumers": [ { "name": "Printer", "every": 2 }, { "name": "Screen", "every": 3, "start": 2 } ] } }"""),
        Scene("""{ "queue": { "size": 8, "producers": [ { "name": "Reader", "every": 1, "items": 9 } ], "consumers": [ { "name": "Writer", "every": 1.5, "start": 6 } ] } }"""),
    }, uprightToo: true);

    [Fact]
    public Task Transactions_are_drawn_well() => FamilyCheck.AllAsync(new[]
    {
        Scene("""{ "transactions": { "rows": { "Anna": 100, "Ben": 50 }, "users": [ { "name": "Ann", "does": ["begin", "write Anna - 30", "write Ben + 30", "commit"] } ] }, "steps": [ { "note": "Both changes, or none of them." } ] }"""),
        Scene("""{ "transactions": { "rows": { "Anna": 100, "Ben": 50 }, "level": "read uncommitted", "users": [ { "name": "Ann", "does": ["begin", "write Anna - 30", "pause", "undo"] }, { "name": "Bob", "start": 1, "does": ["begin", "read Anna", "commit"] } ] } }"""),
        Scene("""{ "transactions": { "rows": { "Anna": 100, "Ben": 50 }, "level": "repeatable read", "users": [ { "name": "Ann", "start": 2, "does": ["begin", "insert Carl 20", "commit"] }, { "name": "Bob", "does": ["begin", "count", "pause 3", "count", "commit"] } ] }, "steps": [ { "run": "phantom", "note": "A new row has turned up in between." }, { "run": "end" } ] }"""),
        Scene("""{ "transactions": { "rows": { "Anna": 100, "Ben": 50, "Carl": 10 }, "level": "snapshot", "users": [ { "name": "Ann", "does": ["begin", "read Anna", "write Anna - 30", "commit"] }, { "name": "Bob", "does": ["begin", "read Anna", "write Anna - 50", "commit"] }, { "name": "Eve", "start": 5, "does": ["begin", "delete Carl", "count", "commit"] } ] } }"""),
    }, uprightToo: true);
}
