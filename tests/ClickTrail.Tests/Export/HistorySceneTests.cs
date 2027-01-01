using System.Diagnostics;
using System.Text.RegularExpressions;
using ClickTrail.Core.Video;
using Xunit;

namespace ClickTrail.Tests.Export;

/// <summary>
/// History scenes: what each command makes of the commits, the branches, the files' three places and the remote copy,
/// against graphs worked out by hand; the ignore rules; the check of a message; a real repository; and that every view is drawn.
/// </summary>
public sealed class HistorySceneTests
{
    // ------------------------------------------------------------------ the simulation, on its own

    /// <summary>Runs commands on an empty repository; commits are called A1, A2 … in the order they are made.</summary>
    private static HistoryRepo Run(params string[] commands) => Go(new HistoryRepo(files: false, "A"), commands);

    private static HistoryRepo Go(HistoryRepo repo, params string[] commands)
    {
        foreach (var c in commands)
        {
            var move = c.StartsWith("edit ") ? repo.Edit(null, c[5..].Split(' ')) : c.StartsWith("other ") ? repo.Elsewhere(null, c[6..], null, null, null, null) : repo.Run(null, c);
            Assert.True(move.Fault is null, $"{c}: {move.Fault}");
        }
        return repo;
    }

    /// <summary>Why a command cannot be run; nothing changes then.</summary>
    private static string Refused(HistoryRepo repo, string command)
    {
        var before = repo.Now;
        int commits = repo.Commits.Count;
        var move = repo.Run(null, command);
        Assert.True(move.Fault is not null, $"{command} was run");
        Assert.Equal(commits, repo.Commits.Count);
        Assert.Equal(before.Head, repo.Now.Head);
        Assert.Equal(before.Branches, repo.Now.Branches);
        return move.Fault!;
    }

    /// <summary>The graph in one line: each commit with the ones before it, where the branches are, and where you are.</summary>
    private static string Graph(HistoryRepo repo)
    {
        var s = repo.Now;
        string commits = string.Join(" ", repo.Commits.Where(c => s.Here.Contains(c.Id)).Select(c => c.Id + (c.After.Count == 0 ? "" : "<" + string.Join("+", c.After))));
        return $"{commits} | {string.Join(" ", s.Branches.OrderBy(b => b.Key, StringComparer.Ordinal).Select(b => $"{b.Key}={b.Value}"))} | {s.Branch ?? "(none)"} {s.Head}";
    }

    private static readonly string[] TwoLines =
    {
        "git init", "git commit -m One", "git commit -m Two", "git switch -c menu", "git commit -m Three", "git commit -m Four", "git switch main", "git commit -m Five",
    };

    [Fact]
    public void Commits_follow_each_other_and_the_branch_goes_along()
    {
        Assert.Equal("A1 A2<A1 | main=A2 | main A2", Graph(Run("git init", "git commit -m One", "git commit -m Two")));
        Assert.Equal("A1 A2<A1 A3<A2 A4<A3 A5<A2 | main=A5 menu=A4 | main A5", Graph(Run(TwoLines)));
        // A branch is only a name for a commit: making one moves nothing.
        Assert.Equal("A1 A2<A1 | main=A2 old=A1 | main A2", Graph(Run("git init", "git commit -m One", "git commit -m Two", "git branch old HEAD~1")));
    }

    [Fact]
    public void A_merge_goes_straight_ahead_when_it_can_and_else_joins_both()
    {
        string[] ahead = { "git init", "git commit -m One", "git switch -c menu", "git commit -m Two", "git switch main" };
        Assert.Equal("A1 A2<A1 | main=A2 menu=A2 | main A2", Graph(Run(ahead.Append("git merge menu").ToArray())));
        Assert.Equal("A1 A2<A1 A3<A1+A2 | main=A3 menu=A2 | main A3", Graph(Run(ahead.Append("git merge --no-ff menu").ToArray())));
        var joined = Run(TwoLines.Append("git merge menu").ToArray());
        Assert.Equal("A1 A2<A1 A3<A2 A4<A3 A5<A2 A6<A5+A4 | main=A6 menu=A4 | main A6", Graph(joined));
        Assert.Equal("Merge branch 'menu'", joined["A6"].Message);
        // All of it as one commit: no second line leads to it.
        Assert.Equal("A1 A2<A1 A3<A2 A4<A3 A5<A2 A6<A5 | main=A6 menu=A4 | main A6", Graph(Run(TwoLines.Concat(new[] { "git merge --squash menu", "git commit -m \"The menu\"" }).ToArray())));
        Assert.Contains("cannot go straight ahead", Refused(Run(TwoLines), "git merge --ff-only menu"));
        Assert.Contains("up to date", Run(TwoLines.Append("git merge menu").ToArray()).Run(null, "git merge menu").Result);
        Assert.Contains("no branch, tag or commit \"men\"", Refused(Run(TwoLines), "git merge men"));
    }

    [Fact]
    public void A_rebase_makes_the_commits_again_on_the_new_base()
    {
        var repo = Run(TwoLines.Concat(new[] { "git switch menu", "git rebase main" }).ToArray());
        // The copies are A3′ and A4′; the old ones are still there, but nothing leads to them.
        Assert.Equal("A1 A2<A1 A3<A2 A4<A3 A5<A2 A3′<A5 A4′<A3′ | main=A5 menu=A4′ | menu A4′", Graph(repo));
        Assert.Equal(new[] { "A1", "A2", "A5", "A3′", "A4′" }.Order(), repo.Kept(repo.Now).Order());
        Assert.Equal(("A3", "Three"), (repo["A3′"].CopyOf, repo["A3′"].Message));
        Assert.Contains("up to date", repo.Run(null, "git rebase main").Result);
        // Then the other branch only has to move on.
        Assert.Contains("fast-forward", Go(repo, "git switch main").Run(null, "git merge menu").Result);
        // Only what is not in menu is moved: from menu's commits on.
        Assert.Equal("A1 A2<A1 A3<A2 A4<A3 A4′<A1 | main=A1 menu=A3 more=A4′ | more A4′",
            Graph(Run("git init", "git commit -m One", "git switch -c menu", "git commit -m Two", "git commit -m Three", "git switch -c more", "git commit -m Four", "git rebase --onto main menu")));
        // Two lines that a merge joined become one, without the merge: first main's own commit, then menu's.
        Assert.Equal("A1 A2<A1 A3<A1 A4<A3+A2 A5<A1 A3′<A5 A2′<A3′ | main=A2′ menu=A2 old=A5 | main A2′",
            Graph(Run("git init", "git commit -m One", "git switch -c menu", "git commit -m Two", "git switch main", "git commit -m Three", "git merge menu", "git switch -c old main~1^", "git commit -m Four", "git switch main", "git rebase old")));
    }

    [Fact]
    public void Commits_can_be_picked_undone_changed_and_left_behind()
    {
        Assert.Equal("A1 A2<A1 A3<A2 A4<A3 A5<A2 A3′<A5 | main=A3′ menu=A4 | main A3′", Graph(Run(TwoLines.Append("git cherry-pick {Three}").ToArray())));
        var undone = Run(TwoLines.Append("git revert HEAD~1").ToArray());
        Assert.Equal(("Revert \"Two\"", "A5"), (undone[undone.Now.Head!].Message, undone[undone.Now.Head!].After[0]));
        // The change of A2 is gone from the files again, and that of A5 is not.
        Assert.Equal(undone["A5"].Files.Count - 1, undone[undone.Now.Head!].Files.Count);
        var amended = Run("git init", "git commit -m One", "git commit -m Twoo", "git commit --amend -m Two");
        Assert.Equal("A1 A2<A1 A2′<A1 | main=A2′ | main A2′", Graph(amended));
        Assert.Equal(("Two", true), (amended["A2′"].Message, amended["A2′"].Replaces));
        Assert.Equal("A1 A2<A1 A3<A2 | main=A1 | main A1", Graph(Run("git init", "git commit -m One", "git commit -m Two", "git commit -m Three", "git reset --hard HEAD~2")));
        // What was left behind can still be found by where you were.
        Assert.Equal("A1 A2<A1 A3<A2 | main=A3 | main A3", Graph(Run("git init", "git commit -m One", "git commit -m Two", "git commit -m Three", "git reset --hard HEAD~2", "git reset --hard HEAD@{1}")));
    }

    [Fact]
    public void You_can_stand_on_a_commit_and_a_tag_stays_where_it_is()
    {
        var repo = Run("git init", "git commit -m One", "git tag v1", "git commit -m Two", "git checkout v1");
        Assert.Equal("A1 A2<A1 | main=A2 | (none) A1", Graph(repo));
        Assert.Equal("A1", repo.Now.Tags["v1"]);
        // A commit made there belongs to no branch, until it is given one.
        Assert.Equal("A1 A2<A1 A3<A1 | main=A2 | (none) A3", Graph(Go(repo, "git commit -m Three")));
        Assert.Equal("A1 A2<A1 A3<A1 | main=A2 try=A3 | try A3", Graph(Go(repo, "git switch -c try")));
        Assert.Contains("--detach", Refused(repo, "git switch v1"));
        Assert.Contains("merged nowhere", Refused(Go(repo, "git switch main"), "git branch -d try"));
        Assert.Equal("A1 A2<A1 A3<A1 | main=A2 | main A2", Graph(Go(repo, "git branch -D try")));
        Assert.Contains("you are on main", Refused(repo, "git branch -d main"));
    }

    [Fact]
    public void Push_fetch_and_pull_move_commits_between_the_copies()
    {
        var repo = Run("git init", "git commit -m One", "git remote add origin https://example.com/shop.git", "git push -u origin main");
        Assert.Equal(("A1", "A1"), (repo.Now.RemoteBranches["main"], repo.Now.Seen["main"]));
        // Someone else is faster: the push is rejected, which is what really happens, not a mistake.
        Go(repo, "other Two", "git commit -m Three");
        var rejected = repo.Run(null, "git push");
        Assert.True(rejected.Rejected);
        Assert.Equal("A2", repo.Now.RemoteBranches["main"]);
        // A fetch brings the commit and moves only what this copy knows of the other.
        Go(repo, "git fetch");
        Assert.Equal(("A3", "A2", true), (repo.Now.Branches["main"], repo.Now.Seen["main"], repo.Now.Here.Contains("A2")));
        // With commits on both sides a pull asks how to join them.
        Assert.Contains("--rebase", repo.Run(null, "git pull").Fault);
        Go(repo, "git pull --no-rebase");
        Assert.Equal(new[] { "A3", "A2" }, repo[repo.Now.Head!].After);
        Assert.Equal("Merge branch 'main' of origin", repo[repo.Now.Head!].Message);
        Go(repo, "git push");
        Assert.Equal((repo.Now.Head, 4), (repo.Now.RemoteBranches["main"], repo.Now.Away.Count));
    }

    [Fact]
    public void A_pull_with_rebase_puts_your_commits_on_top_and_a_force_push_replaces()
    {
        var repo = Run("git init", "git commit -m One", "git remote add origin x", "git push -u origin main", "other Two", "git commit -m Three", "git pull --rebase");
        Assert.Equal(("A3′", "A2"), (repo.Now.Head, repo["A3′"].After[0]));
        Go(repo, "git push", "git commit --amend -m \"Three, better\"");
        Assert.True(repo.Run(null, "git push").Rejected);
        Go(repo, "git push --force");
        Assert.Equal(repo.Now.Head, repo.Now.RemoteBranches["main"]);
        Assert.Contains("follows no remote branch yet: git push -u origin menu", Refused(Go(repo, "git switch -c menu"), "git push"));
    }

    [Fact]
    public void Two_histories_that_began_apart_are_joined_only_when_that_is_asked_for()
    {
        // A repository begun here, and one with commits of its own on the other side: what beginners often meet first.
        var repo = Run("other One", "git init", "git commit -m Two", "git remote add origin https://example.com/shop.git");
        Assert.Contains("no commit in common", Refused(repo, "git pull --no-rebase origin main"));
        // The commits have come all the same; only the joining was refused.
        Assert.Equal(("A1", "A2"), (repo.Now.Seen["main"], repo.Now.Head));
        Assert.Equal("A1 A2 A3<A2+A1 | main=A3 | main A3", Graph(Go(repo, "git pull --no-rebase --allow-unrelated-histories origin main")));
        // Also when a branch follows nothing yet, a pull has fetched before it asks.
        var asks = Run("git init", "git commit -m One", "git remote add origin x", "git push -u origin main", "other Two", "git switch -c menu").Run(null, "git pull");
        Assert.Contains("menu follows no remote branch yet: git pull origin menu", asks.Fault);
        Assert.Equal("A2", asks.After.Seen["main"]);
    }

    [Fact]
    public void A_merge_says_what_was_merged_and_where_to()
    {
        string Named(params string[] more) { var r = Run(TwoLines.Concat(more).ToArray()); return r[r.Now.Head!].Message; }
        Assert.Equal("Merge branch 'menu' (early part)", Named("git merge menu~1"));
        Assert.Equal("Merge branch 'main' into menu", Named("git switch menu", "git merge main"));
        Assert.Equal("Merge branch 'menu' into HEAD", Named("git switch --detach main", "git merge menu"));
        Assert.Equal("Merge tag 'v1'", Named("git tag v1 menu", "git merge v1"));
    }

    [Fact]
    public void The_ways_back_lead_where_they_should()
    {
        // "HEAD" is where you are already, so you stay on the branch; "-" is where you were before.
        Assert.Equal("A1 | main=A1 menu=A1 | menu A1", Graph(Run("git init", "git commit -m One", "git switch -c menu", "git checkout HEAD")));
        Assert.Equal("A1 | main=A1 menu=A1 | main A1", Graph(Run("git init", "git commit -m One", "git switch -c menu", "git switch -")));
        // Undoing what was undone does it again, and is called so.
        Assert.Equal(new[] { "One", "Two", "Revert \"Two\"", "Reapply \"Two\"" }, Run("git init", "git commit -m One", "git commit -m Two", "git revert HEAD", "git revert HEAD").Commits.Select(c => c.Message));
        // A merge and a reset remember where the branch was before them.
        Assert.Equal("A5", Run(TwoLines.Concat(new[] { "git merge menu", "git reset --hard ORIG_HEAD" }).ToArray()).Now.Head);
        Assert.Contains("ORIG_HEAD", Refused(Run("git init", "git commit -m One", "git commit --amend -m Two"), "git reset --hard ORIG_HEAD"));
        // Nothing is left to undo, or to keep in the commit.
        Assert.Contains("is left to undo", Refused(Run("git init", "git commit -m One", "git commit -m Two", "git revert HEAD"), "git revert HEAD~1"));
    }

    // ------------------------------------------------------------------ the three places

    private static HistoryRepo WithFiles(params string[] steps) => Go(new HistoryRepo(files: true, "A"), steps);

    /// <summary>"working: a.cs new; staged: b.cs changed; committed: b.cs".</summary>
    private static string Places(HistoryRepo repo)
    {
        var (working, staged) = repo.Places(repo.Now);
        string head = repo.Now.Head is { } h ? string.Join(", ", repo[h].Files.Keys.Order(StringComparer.Ordinal)) : "";
        return $"working: {string.Join(", ", working.Select(w => $"{w.Path} {w.State}"))}; staged: {string.Join(", ", staged.Select(w => $"{w.Path} {w.State}"))}; committed: {head}";
    }

    private static readonly string[] Committed = { "git init", "edit a.cs b.cs", "git add .", "git commit -m One" };

    [Fact]
    public void Files_go_from_the_working_folder_to_what_is_staged_to_the_commit()
    {
        var repo = WithFiles("git init", "edit a.cs b.cs");
        Assert.Equal("working: a.cs new, b.cs new; staged: ; committed: ", Places(repo));
        Assert.Contains("nothing is staged: git add a.cs first", Refused(repo, "git commit -m One"));
        Assert.Equal("working: b.cs new; staged: a.cs new; committed: ", Places(Go(repo, "git add a.cs")));
        Assert.Equal("working: b.cs new; staged: ; committed: a.cs", Places(Go(repo, "git commit -m One")));
        // Changed again after it was staged: it is in both places.
        Assert.Equal("working: a.cs changed, b.cs new; staged: a.cs changed; committed: a.cs", Places(Go(repo, "edit a.cs", "git add a.cs", "edit a.cs")));
        Assert.Contains("there is no file c.cs", Refused(repo, "git add c.cs"));
        // -a takes the files it knows, not the new ones.
        Assert.Equal("working: b.cs new; staged: ; committed: a.cs", Places(Go(repo, "git commit -am Two")));
        Assert.Contains("nothing is staged", Refused(repo, "git commit -m Three"));
    }

    [Theory]
    [InlineData("git reset --soft HEAD~1", "working: ; staged: a.cs changed; committed: a.cs, b.cs")]
    [InlineData("git reset HEAD~1", "working: a.cs changed; staged: ; committed: a.cs, b.cs")]
    [InlineData("git reset --hard HEAD~1", "working: ; staged: ; committed: a.cs, b.cs")]
    [InlineData("git revert HEAD", "working: ; staged: ; committed: a.cs, b.cs")]
    public void Each_way_to_undo_a_commit_leaves_the_files_where_it_should(string undo, string places)
    {
        var repo = Go(WithFiles(Committed), "edit a.cs", "git commit -am Two");
        string first = repo["A1"].Files["a.cs"], second = repo["A2"].Files["a.cs"];
        Go(repo, undo);
        Assert.Equal(places, Places(repo));
        // What is in the file itself: the change is kept by --soft and --mixed, and gone with --hard and revert.
        Assert.Equal(undo.Contains("hard") || undo.Contains("revert") ? first : second, repo.Now.Work["a.cs"]);
    }

    [Fact]
    public void Restore_stash_and_remove_do_what_they_say()
    {
        var repo = Go(WithFiles(Committed), "edit a.cs", "git add a.cs");
        Assert.Equal("working: a.cs changed; staged: ; committed: a.cs, b.cs", Places(Go(repo, "git restore --staged a.cs")));
        Assert.Equal("working: ; staged: ; committed: a.cs, b.cs", Places(Go(repo, "git restore a.cs")));
        Assert.Equal("working: ; staged: ; committed: a.cs, b.cs", Places(Go(repo, "edit b.cs", "git stash")));
        Assert.Single(repo.Now.Stash);
        Assert.Equal("working: b.cs changed; staged: ; committed: a.cs, b.cs", Places(Go(repo, "git stash pop")));
        Assert.Empty(repo.Now.Stash);
        Assert.Contains("nothing is stashed", Refused(repo, "git stash pop"));
        Assert.Equal("working: b.cs changed; staged: a.cs deleted; committed: a.cs, b.cs", Places(Go(repo, "git rm a.cs")));
        Assert.Equal("working: b.cs changed; staged: ; committed: b.cs", Places(Go(repo, "git commit -m Two")));
        // A switch that would lose a change is refused; one that would not takes it along.
        Go(repo, "git branch old HEAD~1", "edit b.cs");
        Assert.Contains("nothing to stash", Refused(Go(WithFiles(Committed), "edit c.cs"), "git stash"));
        Assert.Equal("working: b.cs changed; staged: ; committed: a.cs, b.cs", Places(Go(repo, "git switch old")));
        Go(repo, "git commit -am Three");
        Assert.Contains("overwrite your changes in b.cs", Refused(Go(repo, "edit b.cs"), "git switch main"));
    }

    [Fact]
    public void Nothing_that_is_in_no_commit_is_lost_without_asking()
    {
        // A new file of yours where the other branch has one of that name.
        var repo = Go(WithFiles(Committed), "git switch -c menu", "edit c.cs", "git add c.cs", "git commit -m Two", "git switch main", "edit c.cs");
        Assert.Contains("overwrite c.cs, a new file of yours: commit it first", Refused(repo, "git switch menu"));
        Assert.Contains("overwrite c.cs", Refused(repo, "git merge menu"));
        Assert.Equal("working: c.cs new; staged: ; committed: a.cs, b.cs", Places(repo));
        // A change goes only when that is said; --cached leaves the file where it is.
        Assert.Contains("-f deletes it anyway", Refused(Go(WithFiles(Committed), "edit a.cs"), "git rm a.cs"));
        Assert.Equal("working: a.cs new; staged: a.cs deleted; committed: a.cs, b.cs", Places(Go(WithFiles(Committed), "edit a.cs", "git add a.cs", "git rm --cached a.cs")));
        // A file you deleted is put aside and comes back deleted.
        var gone = Go(WithFiles(Committed), "git rm a.cs", "git stash");
        Assert.Equal("working: ; staged: ; committed: a.cs, b.cs", Places(gone));
        Assert.Equal("working: a.cs deleted; staged: ; committed: a.cs, b.cs", Places(Go(gone, "git stash pop")));
    }

    [Fact]
    public void A_merge_stops_at_a_conflict_until_it_is_put_right()
    {
        string[] both = Committed.Concat(new[] { "git switch -c menu", "edit a.cs", "git commit -am Two", "git switch main", "edit a.cs", "git commit -am Three" }).ToArray();
        var repo = WithFiles(both);
        var stopped = repo.Run(null, "git merge menu", conflict: new[] { "a.cs" });
        Assert.True(stopped.Stopped);
        Assert.Equal("working: a.cs conflict; staged: ; committed: a.cs, b.cs", Places(repo));
        Assert.Contains("still a conflict in a.cs", Refused(repo, "git commit -m Four"));
        Go(repo, "edit a.cs", "git add a.cs", "git commit -m \"Join the menu\"");
        Assert.Equal(new[] { "A3", "A2" }, repo[repo.Now.Head!].After);
        // Stopped with --abort everything is as before.
        var back = WithFiles(both);
        back.Run(null, "git merge menu", conflict: new[] { "a.cs" });
        Go(back, "git merge --abort");
        Assert.Equal(("A3", "working: ; staged: ; committed: a.cs, b.cs"), (back.Now.Head, Places(back)));
        // Only a file both sides changed can conflict.
        Assert.Contains("b.cs cannot conflict", WithFiles(both).Run(null, "git merge menu", conflict: new[] { "b.cs" }).Fault);
        // A rebase stops at the commit, and goes on from there.
        var line = Go(WithFiles(both), "git switch menu");
        line.Run(null, "git rebase main", conflict: new[] { "a.cs" });
        Assert.Contains("put it right", Refused(line, "git rebase --continue"));
        Go(line, "edit a.cs", "git add a.cs", "git rebase --continue");
        Assert.Equal(("A2′", "A3", "menu"), (line.Now.Head, line["A2′"].After[0], line.Now.Branch));
    }

    [Theory]
    [InlineData("git push", "knows of no remote copy")]
    [InlineData("git switch nowhere", "git switch -c nowhere makes it")]
    [InlineData("git switch -c main", "a branch \"main\" already")]
    [InlineData("git reset --hard HEAD~5", "goes back too far")]
    [InlineData("git frobnicate", "is not shown here (known: init, clone")]
    [InlineData("git commit", "needs its message")]
    [InlineData("git tag v1 nothing", "no branch, tag or commit \"nothing\"")]
    [InlineData("npm install", "starts with git")]
    [InlineData("git init", "a repository already")]
    [InlineData("git revert --hard", "git revert --hard is not shown here")]
    public void A_command_that_cannot_be_run_says_why(string command, string why) => Assert.Contains(why, Refused(Run("git init", "git commit -m One"), command));

    [Fact]
    public void Ids_are_worked_out_from_what_is_in_a_commit_and_are_the_same_each_time()
    {
        HistoryRepo One(string message) => Go(new HistoryRepo(false), "git init", $"git commit -m \"{message}\"", "git commit -m Next");
        var (a, b, c) = (One("First"), One("First"), One("Other"));
        Assert.Equal(a.Commits.Select(x => x.Id), b.Commits.Select(x => x.Id));
        Assert.NotEqual(a.Commits[0].Id, c.Commits[0].Id);
        // A commit's id depends on the one before it, so the same change on another base has another id.
        Assert.NotEqual(a.Commits[1].Id, c.Commits[1].Id);
        Assert.All(a.Commits, x => Assert.Matches("^[0-9a-f]{7}$", x.Id));
    }

    // ------------------------------------------------------------------ what is drawn of it

    private static string Scene(string history) => $$"""{ "kind": "history", "title": "History", "history": {{history}} }""";
    private static FigurePlan Plan(string history, bool tall = false) => FamilyCheck.Plan(Scene(history), tall);
    private static FigureNow At(FigurePlan p, string name, double t) => (p.Find(name) ?? throw new KeyNotFoundException($"No figure \"{name}\": {string.Join(", ", p.Sheet.Figures.Select(f => f.Name).Where(n => n.Length > 0).Distinct())}")).At(t);
    /// <summary>When step n (from 1) is over: just before the next one, or at the end.</summary>
    private static double After(FigurePlan p, int step) => step < p.Steps.Count ? p.Steps[step] - 0.02 : p.End;
    private static bool Seen(FigurePlan p, string name, double t) => p.Find(name) is { } f && f.At(t).Opacity > 0.5;

    [Fact]
    public void Each_branch_has_a_lane_of_its_own_and_its_label_goes_along()
    {
        var p = Plan("""
            { "ids": "A", "start": ["git init", "git commit -m One", "git commit -m Two", "git tag v1"],
              "steps": [{ "command": "git switch -c menu" }, { "command": "git commit -m Three" }, { "command": "git switch main" }, { "command": "git commit -m Four" }, { "command": "git merge menu" }] }
            """);
        double end = p.End;
        // Worked out by hand: A1, A2, A4 and the merge A5 on main's lane, A3 on the one under it; one after the other to the right.
        Assert.Equal(Enumerable.Repeat(At(p, "commit A1", end).Y, 3), new[] { "A2", "A4", "A5" }.Select(id => At(p, "commit " + id, end).Y));
        Assert.True(At(p, "commit A3", end).Y > At(p, "commit A1", end).Y + 40);
        string[] order = { "A1", "A2", "A3", "A4", "A5" };
        Assert.Equal(order, order.OrderByDescending(id => id).OrderBy(id => At(p, "commit " + id, end).X));
        // The lines go to the commit before, and from the merge to both.
        Assert.All(new[] { "line A1-A2", "line A2-A3", "line A2-A4", "line A4-A5", "line A3-A5" }, l => Assert.True(Seen(p, l, end), l));
        Assert.Null(p.Find("line A1-A3"));
        Assert.Null(p.Find("line A3-A4"));
        // Before its command a commit is not there; the labels stand over the commits they name.
        Assert.False(Seen(p, "commit A3", After(p, 1)));
        void Over(string label, string commit, int step)
        {
            var (l, c) = (At(p, label, After(p, step)), At(p, "commit " + commit, After(p, step)));
            Assert.True(Math.Abs(l.X - c.X) < 1 && l.Y < c.Y, $"{label} after step {step}: at {l.X:0},{l.Y:0}, {commit} at {c.X:0},{c.Y:0}");
        }
        Over("branch menu", "A2", 1); Over("head", "A2", 1);
        Over("branch menu", "A3", 2); Over("head", "A3", 2); Over("branch main", "A2", 2);
        Over("head", "A2", 3); Over("branch menu", "A3", 3);
        Over("branch main", "A4", 4); Over("head", "A4", 4);
        Over("branch main", "A5", 5); Over("branch menu", "A3", 5); Over("tag v1", "A2", 5);
        Assert.Equal("A merge commit joins both", FamilyCheck.Says(p, "note", end));
        Assert.Contains("you are here", FamilyCheck.Says(p, "head", end));
    }

    [Fact]
    public void A_rebase_lands_the_commits_one_by_one_and_leaves_the_old_ones_behind()
    {
        var p = Plan("""
            { "ids": "A", "start": ["git init", "git commit -m One", "git switch -c menu", "git commit -m Two", "git commit -m Three", "git switch main", "git commit -m Four", "git switch menu"],
              "steps": [{ "command": "git rebase main" }, { "command": "git switch main" }, { "command": "git merge menu" }] }
            """);
        double t = p.Steps[0], over = After(p, 1);
        Assert.False(Seen(p, "commit A2′", t));
        // The first copy is there before the second.
        double First(string id) => Enumerable.Range(0, 400).Select(k => t + k * 0.02).First(x => Seen(p, "commit " + id, x));
        Assert.True(First("A3′") > First("A2′") + 0.3);
        Assert.True(Seen(p, "left behind A2", over) && Seen(p, "left behind A3", over) && !Seen(p, "commit A2", over));
        Assert.True(Seen(p, "line A4-A2′", over) && Seen(p, "line A2′-A3′", over));
        Assert.Equal(At(p, "commit A3′", over).X, At(p, "branch menu", over).X, 1);
        Assert.Equal("2 new commits; the old ones are left behind", FamilyCheck.Says(p, "note", over));
        // Then main only has to go along the line.
        Assert.Equal(At(p, "commit A3′", p.End).X, At(p, "branch main", p.End).X, 1);
        Assert.StartsWith("Fast-forward", FamilyCheck.Says(p, "note", p.End));
    }

    [Fact]
    public void Standing_on_a_commit_is_said_and_what_a_reset_leaves_steps_back()
    {
        var p = Plan("""{ "ids": "A", "start": ["git init", "git commit -m One", "git commit -m Two"], "steps": [{ "command": "git checkout HEAD~1" }, { "command": "git switch main" }, { "command": "git reset --hard HEAD~1" }, { "command": "git reset --hard HEAD@{1}" }] }""");
        Assert.Contains("on no branch", FamilyCheck.Says(p, "head", After(p, 1)));
        Assert.Contains("you are here", FamilyCheck.Says(p, "head", After(p, 2)));
        Assert.True(Seen(p, "commit A2", After(p, 2)) && !Seen(p, "commit A2", After(p, 3)) && Seen(p, "left behind A2", After(p, 3)));
        // Found again by where you were.
        Assert.True(Seen(p, "commit A2", After(p, 4)) && !Seen(p, "left behind A2", After(p, 4)));
    }

    [Fact]
    public void Commits_go_to_the_remote_copy_with_a_push_and_come_back_with_a_fetch()
    {
        var p = Plan("""
            { "ids": "A", "start": ["git init", "git commit -m One", "git remote add origin https://example.com/shop.git", "git push -u origin main"],
              "steps": [{ "command": "git commit -m Two" }, { "command": "git push" }, { "other": "Three", "by": "Ravi" }, { "command": "git push", "fails": true }, { "command": "git fetch" }, { "command": "git merge origin/main" }] }
            """);
        Assert.False(Seen(p, "commit remote A2", After(p, 1)));
        Assert.True(Seen(p, "commit remote A2", After(p, 2)));
        Assert.Equal("One commit was sent to the remote copy", FamilyCheck.Says(p, "note", After(p, 2)));
        // What Ravi sends is in the remote copy only, until it is fetched.
        Assert.True(Seen(p, "commit remote A3", After(p, 3)) && !Seen(p, "commit A3", After(p, 3)));
        Assert.Equal("Ravi sends a commit to the remote copy", FamilyCheck.Says(p, "note", After(p, 3)));
        double X(string name, int step) => At(p, name, After(p, step)).X;
        Assert.Equal((X("commit A2", 3), X("commit A2", 3)), (X("seen main", 3), X("branch main", 3)));
        // The fetch moves only what this copy knows of the other one; the merge moves the branch.
        Assert.True(Seen(p, "commit A3", After(p, 5)));
        Assert.Equal((X("commit A3", 5), X("commit A2", 5)), (X("seen main", 5), X("branch main", 5)));
        Assert.Equal(X("commit A3", 6), X("branch main", 6), 1);
    }

    [Fact]
    public void A_commit_that_was_amended_after_its_push_is_still_in_the_other_copy()
    {
        var alone = Plan("""{ "ids": "A", "start": ["git init", "git commit -m One", "git commit -m Twoo"], "steps": [{ "command": "git commit --amend -m Two" }] }""");
        // Nothing leads to the old one any more: the new one stands in its place.
        Assert.Equal((At(alone, "commit A2", 0.1).X, At(alone, "commit A2", 0.1).Y), (At(alone, "commit A2′", alone.End).X, At(alone, "commit A2′", alone.End).Y));
        Assert.True(Seen(alone, "commit A2′", alone.End) && !Seen(alone, "commit A2", alone.End));

        var p = Plan("""
            { "ids": "A", "start": ["git init", "git commit -m One", "git commit -m Twoo", "git remote add origin https://example.com/shop.git", "git push -u origin main"],
              "steps": [{ "command": "git commit --amend -m Two" }, { "command": "git push", "fails": true }, { "command": "git push --force" }] }
            """);
        double t = After(p, 2);
        Assert.True(Seen(p, "commit A2", t) && Seen(p, "commit A2′", t) && Seen(p, "commit remote A2", t) && !Seen(p, "commit remote A2′", t));
        Assert.True(Math.Abs(At(p, "commit A2", t).X - At(p, "commit A2′", t).X) + Math.Abs(At(p, "commit A2", t).Y - At(p, "commit A2′", t).Y) > 40);
        // The label of the other copy's branch stays at the old one until the push is forced.
        Assert.StartsWith("Rejected", FamilyCheck.Says(p, "note", t));
        Assert.True(Seen(p, "commit remote A2′", p.End));
    }

    [Fact]
    public void The_graph_goes_the_way_that_is_easier_to_read_unless_one_is_given()
    {
        const string few = """ "ids": "A", "start": ["git init", "git commit -m One", "git commit -m Two"], "steps": [{ "command": "git commit -m Three" }] """;
        // Two copies, two lanes and a merge: one under another they would make the words small.
        const string many = """
             "ids": "A", "remote": ["First page", "Add prices"],
             "steps": [{ "command": "git clone https://example.com/shop.git" }, { "command": "git commit -m \"Add a menu\"" }, { "other": "Fix the footer" }, { "command": "git push", "fails": true }, { "command": "git pull --no-rebase" }, { "command": "git push" }]
            """;
        static bool ToTheRight(FigurePlan p) => At(p, "commit A1", p.End).Y == At(p, "commit A2", p.End).Y || At(p, "commit A2", p.End).X > At(p, "commit A1", p.End).X + 40;
        Assert.True(ToTheRight(Plan("{" + few + "}")));
        Assert.False(ToTheRight(Plan("{" + many + "}")));
        Assert.True(ToTheRight(Plan("{ \"direction\": \"right\"," + many + "}")));
        Assert.False(ToTheRight(Plan("{ \"direction\": \"up\"," + few + "}")));
    }

    /// <summary>In which of the places a file has a card.</summary>
    private static string In(FigurePlan p, string file, double t)
    {
        var made = new List<string>();
        foreach (var place in new[] { "Working files", "Staged", "Committed", "Stashed" })
            if (p.Find("place " + place) is { } box && p.Sheet.Figures.Any(f => f.Name.StartsWith($"card {file} ") && f.At(t).Opacity > 0.5 && Math.Abs(f.At(t).X - box.At(t).X) < box.At(t).W / 2 && Math.Abs(f.At(t).Y - box.At(t).Y) < box.At(t).H / 2)) made.Add(place);
        return string.Join(", ", made);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_files_card_moves_from_place_to_place(bool tall)
    {
        var p = Plan("""
            { "ids": "A", "files": ["a.js", { "name": "b.js", "state": "committed" }], "start": ["git init", "git add .", "git commit -m One"],
              "steps": [{ "edit": "a.js" }, { "command": "git add a.js" }, { "command": "git commit -m Two" }, { "edit": "b.js" }, { "command": "git stash" }, { "command": "git stash pop" }, { "command": "git restore b.js" }] }
            """, tall);
        Assert.Equal(new[] { "Working files, Committed", "Staged, Committed", "Committed" }, new[] { 1, 2, 3 }.Select(k => In(p, "a.js", After(p, k))));
        Assert.Equal(new[] { "Committed", "Working files, Committed", "Committed, Stashed", "Working files, Committed", "Committed" }, new[] { 3, 4, 5, 6, 7 }.Select(k => In(p, "b.js", After(p, k))));
    }

    [Fact]
    public void A_long_history_moves_along_so_that_the_newest_commits_are_seen()
    {
        string many = string.Join(", ", Enumerable.Range(1, 16).Select(k => $"\"git commit -m \\\"Change number {k}\\\"\""));
        var p = Plan($$"""{ "start": ["git init", {{many}}], "steps": [{ "command": "git commit -m \"The newest\"" }] }""");
        var commits = p.Sheet.Figures.Where(f => f.Name.StartsWith("commit ")).ToList();
        Assert.Equal(17, commits.Count);
        var window = p.Find("window")!.At(p.End);
        bool Within(FigureNow c) => Math.Abs(c.X - window.X) < window.W / 2;
        Assert.True(Within(commits[^1].At(p.End)) && !Within(commits[0].At(p.End)));
        Assert.True(Within(commits[^2].At(0.8)));
    }

    // ------------------------------------------------------------------ the other views

    private const string Conflict = """ "file": "app.js", "before": ["start"], "ours": ["one", "two"], "theirs": ["three"], "after": ["end"], "oursName": "main", "theirsName": "menu" """;

    [Theory]
    [InlineData("\"ours\"", "start one two end", "kept: main")]
    [InlineData("\"theirs\"", "start three end", "kept: menu")]
    [InlineData("\"both\"", "start one two three end", "kept: both")]
    [InlineData("[\"four\", \"five\"]", "start four five end", "written by hand")]
    public void A_conflict_shows_both_sides_then_the_lines_that_were_chosen(string result, string left, string said)
    {
        var p = Plan($$"""{ "conflict": { {{Conflict}}, "result": {{result}} } }""");
        string Lines(double t) => string.Join(" ", p.Sheet.Figures.Where(f => f.Font == "code" && !f.Name.StartsWith("number") && f.At(t).Opacity > 0.5).OrderBy(f => f.At(t).Y).Select(f => f.At(t).Text.To));
        Assert.Equal("start <<<<<<< HEAD one two ======= three >>>>>>> menu end", Lines(0.6));
        Assert.Equal(left, Lines(p.End));
        Assert.Equal(said, FamilyCheck.Says(p, "result name", p.End));
        Assert.True(Seen(p, "result name", p.End) && !Seen(p, "ours name", p.End));
        // The lines close up: they stand one after the other, with nothing between them.
        var rows = p.Sheet.Figures.Where(f => f.Font == "code" && !f.Name.StartsWith("number") && f.At(p.End).Opacity > 0.5).Select(f => f.At(p.End).Y).Order().ToList();
        Assert.All(rows.Skip(1).Zip(rows), pair => Assert.Equal(rows[1] - rows[0], pair.First - pair.Second, 1));
    }

    [Fact]
    public void A_files_lines_are_followed_from_commit_to_commit()
    {
        var p = Plan("""
            { "file": { "name": "a.txt", "versions": [{ "message": "First", "lines": ["a", "b", "c"] }, { "message": "Second", "lines": ["a", "B", "c", "d"] }, { "message": "Third", "lines": ["c", "d"] }] } }
            """);
        // Named by the version a line came with and where it stood then: "code 2.4" is d.
        int Row(string name, double t) => Enumerable.Range(1, 4).Single(r => Math.Abs(At(p, "number " + r, t).Y - At(p, name, t).Y) < 1);
        var (first, second, third) = (0.5, After(p, 1), After(p, 2));
        Assert.Equal((1, 2, 3), (Row("code 1.1", first), Row("code 1.2", first), Row("code 1.3", first)));
        Assert.True(Seen(p, "code 1.2", first) && !Seen(p, "code 1.2", second));
        Assert.Equal((1, 2, 3, 4), (Row("code 1.1", second), Row("code 2.2", second), Row("code 1.3", second), Row("code 2.4", second)));
        Assert.Equal((1, 2), (Row("code 1.3", third), Row("code 2.4", third)));
        Assert.True(!Seen(p, "code 1.1", third) && !Seen(p, "code 2.2", third));
        Assert.Equal(("+2", "−1", "+0", "−2"), (FamilyCheck.Says(p, "added 2", 1), FamilyCheck.Says(p, "removed 2", 1), FamilyCheck.Says(p, "added 3", 1), FamilyCheck.Says(p, "removed 3", 1)));
        // Lines 2 and 4 are marked as new, each on its own.
        Assert.Equal(2, p.Sheet.Figures.Count(f => f.Name == "tint added 2"));
        Assert.Equal("1 2 3 4 | 1 2", string.Join(" ", Enumerable.Range(1, 4).Select(r => FamilyCheck.Says(p, "number " + r, second))) + " | " + string.Join(" ", Enumerable.Range(1, 4).Select(r => FamilyCheck.Says(p, "number " + r, third)).Where(n => n.Length > 0)));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_long_file_is_seen_from_its_start_and_then_where_it_changes(bool tall)
    {
        static string Lines(int changed) => string.Join(", ", Enumerable.Range(1, 60).Select(k => $"\"{(k == changed ? "changed" : "line")} {k}\""));
        var p = Plan($$"""{ "file": { "name": "a.txt", "versions": [{ "message": "First", "lines": [{{Lines(0)}}] }, { "message": "Second", "lines": [{{Lines(45)}}] }] } }""", tall);
        var window = At(p, "rows", 0);
        bool There(string name, double t) => p.Find(name) is not null && Seen(p, name, t) && Math.Abs(At(p, name, t).Y - window.Y) < window.H / 2;
        double t = p.Steps[0], marked = t + 0.9;
        Assert.True(There("code 1.1", t - 0.1) && !There("code 1.45", t - 0.1));
        // It goes to line 45 first; there the old line is marked, and then the new one stands in its place.
        Assert.True(There("code 1.45", marked) && There("sign removed 2", marked) && !There("code 1.1", marked));
        Assert.True(There("code 2.45", p.End) && There("sign added 2", p.End) && !Seen(p, "code 1.45", p.End));
        int row = Enumerable.Range(1, 30).First(r => Math.Abs(At(p, "number " + r, p.End).Y - At(p, "code 2.45", p.End).Y) < 1);
        Assert.Equal("45", FamilyCheck.Says(p, "number " + row, p.End));
        // On the way the lines stay a line apart, as when a page is scrolled.
        double high = At(p, "code 1.2", 0.1).Y - At(p, "code 1.1", 0.1).Y;
        Assert.All(new[] { 0.1, 0.2, 0.3 }, s => Assert.Equal(high, At(p, "code 1.47", t + s).Y - At(p, "code 1.46", t + s).Y, 1));
        Assert.All(new[] { 0.1, 0.2, 0.3 }, s => Assert.Equal(high, At(p, "code 1.4", t + s).Y - At(p, "code 1.3", t + s).Y, 1));
        // A file of one line is one too.
        Assert.Equal("b", FamilyCheck.Says(Plan("""{ "file": { "name": "a.txt", "versions": [{ "lines": ["a"] }, { "lines": ["b"] }] } }""", tall), "code 2.1", 9));
    }

    [Fact]
    public void A_pull_request_counts_its_lines_and_is_merged_only_when_its_checks_pass()
    {
        const string change = """ "change": { "file": "menu.js", "firstLineNumber": 12, "lines": ["  a", "- b", "+ c", "+ d", "  e"] }, "files": ["menu.js", { "name": "style.css", "added": 7, "removed": 1 }] """;
        var p = Plan($$"""{ "request": { "title": "Add a menu", "from": "menu", "by": "Asha", {{change}}, "comments": [{ "by": "Ravi", "line": 3, "text": "Why?", "answer": "It is shorter." }, { "by": "Mina", "text": "Good." }], "checks": [{ "name": "Build" }, { "name": "Tests" }] } }""");
        Assert.Equal(("+2", "−1", "+9", "−2"), (FamilyCheck.Says(p, "added 1", p.End), FamilyCheck.Says(p, "removed 1", p.End), FamilyCheck.Says(p, "added", p.End), FamilyCheck.Says(p, "removed", p.End)));
        // The numbers are those of the file as it becomes; a line that was taken out has none.
        Assert.Equal(new[] { "number 1=12", "number 3=13", "number 4=14", "number 5=15" }, p.Sheet.Figures.Where(f => f.Name.StartsWith("number ")).Select(f => $"{f.Name}={f.Text}"));
        // Files, change, comment, answer, comment, checks, merge.
        Assert.Equal(7, p.Steps.Count);
        Assert.True(!Seen(p, "answer 1", After(p, 3)) && Seen(p, "comment 1", After(p, 3)) && Seen(p, "answer 1", After(p, 4)));
        // The next comment folds the one before; without a line it is about the last one added.
        Assert.True(!Seen(p, "comment 1", After(p, 5)) && Seen(p, "folded 1", After(p, 5)) && Seen(p, "comment 2", After(p, 5)));
        Assert.True(At(p, "comment 2", After(p, 5)).Y > At(p, "line 4", After(p, 5)).Y && At(p, "line 5", After(p, 5)).Y > At(p, "comment 2", After(p, 5)).Y);
        Assert.Equal(("Open", "Merged", "passed"), (FamilyCheck.Says(p, "state", After(p, 6)), FamilyCheck.Says(p, "state", p.End), FamilyCheck.Says(p, "result 2", p.End)));

        var stopped = Plan($$"""{ "request": { "title": "Add a menu", "from": "menu", {{change}}, "checks": [{ "name": "Build" }, { "name": "Tests", "result": "fail" }] } }""");
        Assert.Equal(("Blocked", "It cannot be merged yet", "failed"), (FamilyCheck.Says(stopped, "state", stopped.End), FamilyCheck.Says(stopped, "merge says", stopped.End), FamilyCheck.Says(stopped, "result 2", stopped.End)));
        var open = Plan($$"""{ "request": { "title": "Add a menu", "from": "menu", {{change}}, "merge": false } }""");
        Assert.Equal(("Open", "Not merged yet"), (FamilyCheck.Says(open, "state", open.End), FamilyCheck.Says(open, "merge says", open.End)));
    }

    [Fact]
    public void In_an_upright_frame_the_checks_come_where_the_comments_were()
    {
        var p = Plan("""
            { "request": { "title": "Add a menu", "from": "menu", "change": { "file": "menu.js", "lines": ["  a", "- b", "+ c", "  d"] }, "comments": [{ "by": "Ravi", "line": 1, "text": "Why?", "answer": "It is shorter." }], "checks": [{ "name": "Build" }, { "name": "Tests" }] } }
            """, tall: true);
        double before = After(p, 4), after = p.End;
        var (open, shut) = (At(p, "window", before), At(p, "window", after));
        Assert.True(shut.H < open.H - 100);
        // Its top and its lines stay where they were, and the checks are under it.
        Assert.Equal(open.Y - open.H / 2, shut.Y - shut.H / 2, 1);
        Assert.Equal(At(p, "line 1", before).Y, At(p, "line 1", after).Y, 1);
        var checks = At(p, "checks", after);
        Assert.True(checks.Y - checks.H / 2 > shut.Y + shut.H / 2 && At(p, "line 4", after).Y < shut.Y + shut.H / 2);
        Assert.True(At(p, "folded 1", after) is { Opacity: > 0.9 } chip && Math.Abs(chip.Y - At(p, "line 1", after).Y) < 1);
    }

    [Fact]
    public void A_message_is_counted_while_it_is_typed_and_checked_at_the_end()
    {
        string wrong = "Added the menu that we talked about on Monday to all the pages of the shop";
        var p = Plan($$"""{ "message": { "template": ["<what it does>", "", "<why>"], "first": "{{wrong}}", "lines": ["Add a menu to every page", "", "Visitors could not find the prices."] } }""");
        Assert.True(Seen(p, "template 1", 0.6) && !Seen(p, "template 1", p.End));
        Assert.Equal(("0", "74", "24"), (FamilyCheck.Says(p, "count", 0.1), FamilyCheck.Says(p, "count", p.Steps[1] - 0.05), FamilyCheck.Says(p, "count", p.End)));
        // Too long at first, right in the end: a cross, then a tick.
        Assert.True(Seen(p, "check 1 bad", p.Steps[1] - 0.05) && !Seen(p, "check 1 good", p.Steps[1] - 0.05));
        Assert.True(!Seen(p, "check 1 bad", p.End) && Enumerable.Range(1, 4).All(k => Seen(p, $"check {k} good", p.End)));
        Assert.Equal("Add a menu to every page", FamilyCheck.Says(p, "message 1", p.End));
    }

    [Fact]
    public void Each_rule_greys_out_the_files_it_ignores_and_says_which_it_was()
    {
        var p = Plan("""{ "ignored": { "files": ["src/app.js", "src/app.log", "build/a.js", "keep.log"], "rules": ["*.log", "# made by the build", "build/", "!keep.log"] } }""");
        Assert.Equal(3, p.Steps.Count);
        string Why(string path, int step) => p.Sheet.Figures.Where(f => f.Name == "why " + path && f.At(After(p, step)).Opacity > 0.5).Select(f => f.Text).SingleOrDefault() ?? "";
        double Strong(string path, int step) => At(p, "file " + path, After(p, step)).Opacity;
        Assert.Equal(("*.log", "*.log", "", ""), (Why("src/app.log", 1), Why("keep.log", 1), Why("build/a.js", 1), Why("src/app.js", 1)));
        Assert.Equal(("build/", "in build/"), (Why("build", 2), Why("build/a.js", 2)));
        Assert.True(Strong("build/a.js", 1) > 0.9 && Strong("build/a.js", 2) < 0.5);
        Assert.Equal("!keep.log", Why("keep.log", 3));
        Assert.True(Strong("keep.log", 2) < 0.5 && Strong("keep.log", 3) > 0.9 && Strong("src/app.log", 3) < 0.5);
        Assert.Contains("1 file is back", FamilyCheck.Says(p, "note", p.End));
    }

    // ------------------------------------------------------------------ a real repository

    /// <summary>A small repository of made-up people in a temporary folder; null when the program is not installed here.</summary>
    private sealed class MadeUp : IDisposable
    {
        private readonly string _all = Path.Combine(Path.GetTempPath(), "clicktrail-history-" + Guid.NewGuid().ToString("N"));
        private readonly string _program;
        private int _minute, _edits;

        private MadeUp(string program) { _program = program; Directory.CreateDirectory(Folder); }

        public string Folder => Path.Combine(_all, "shop");
        /// <summary>The remote copy, and the folder of someone else who works with it.</summary>
        public string Remote => Path.Combine(_all, "remote.git");
        private string Other => Path.Combine(_all, "other");

        public static MadeUp? Start() => RealRepository.Program() is { } program ? new MadeUp(program) : null;

        public string Git(params string[] words) => Must(Folder, words);

        private string Must(string folder, params string[] words)
        {
            var (code, said) = Run(folder, words);
            return code == 0 ? said : throw new InvalidOperationException($"git {string.Join(" ", words)}: {said}");
        }

        private (int Code, string Said) Run(string folder, IEnumerable<string> words)
        {
            var start = new ProcessStartInfo(_program) { WorkingDirectory = folder, UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
            // Nothing of this computer's own settings, and nobody's real name.
            foreach (var w in new[] { "user.name=Asha", "user.email=asha@example.com", "commit.gpgsign=false", "tag.gpgsign=false", "core.autocrlf=false", "init.defaultBranch=main", "merge.suppressDest=main", "status.renames=false", "gc.auto=0" }.SelectMany(c => new[] { "-c", c }).Concat(words)) start.ArgumentList.Add(w);
            start.Environment["GIT_CONFIG_NOSYSTEM"] = "1";
            start.Environment["GIT_CONFIG_GLOBAL"] = Path.Combine(_all, "no-such-settings");
            start.Environment["GIT_CEILING_DIRECTORIES"] = _all;
            start.Environment["GIT_EDITOR"] = "true";
            start.Environment["GIT_AUTHOR_DATE"] = start.Environment["GIT_COMMITTER_DATE"] = $"2026-03-02T{10 + _minute / 60}:{_minute++ % 60:00}:00Z";
            using var p = Process.Start(start)!;
            var (said, wrong) = (p.StandardOutput.ReadToEndAsync(), p.StandardError.ReadToEndAsync());
            Assert.True(p.WaitForExit(180_000), "the program did not end in three minutes");     // a moment, but not on a computer that is very busy
            return (p.ExitCode, said.Result + (p.ExitCode == 0 ? "" : wrong.Result));
        }

        /// <summary>Runs a command that may be refused; says whether it was done.</summary>
        public bool Try(IEnumerable<string> words) => Run(Folder, words).Code == 0;

        /// <summary>Changes one of nine places of a file, which are far enough apart for changes in two of them to be joined.</summary>
        public void Edit(string file, int place, string? folder = null)
        {
            string path = Path.Combine(folder ?? Folder, file);
            var lines = File.Exists(path) ? File.ReadAllLines(path) : Enumerable.Range(0, 45).Select(k => k % 5 == 0 ? $"place {k / 5 + 1}: -" : $"  {k}").ToArray();
            lines[(place - 1) * 5] = $"place {place}: {++_edits}";
            File.WriteAllText(path, string.Join("\n", lines) + "\n");
        }

        /// <summary>Someone else changes a file and sends it to the remote copy.</summary>
        public void Elsewhere(string file, int place, string message)
        {
            if (!Directory.Exists(Other)) Must(_all, "clone", "-q", Remote, Other);
            Must(Other, "pull", "-q");
            Edit(file, place, Other);
            Must(Other, "add", "-A"); Must(Other, "commit", "-q", "-m", message); Must(Other, "push", "-q");
        }

        /// <summary>How everything stands: where you are, each branch and tag with its commits, and the files.</summary>
        public string Stands()
        {
            var commits = Git("log", "--exclude=refs/stash", "--all", "--topo-order", "--reverse", "--format=%H%x09%P%x09%s", "HEAD").Split('\n', StringSplitOptions.RemoveEmptyEntries)
                .Select(l => l.Split('\t')).ToDictionary(p => p[0], p => (After: p[1].Split(' ', StringSplitOptions.RemoveEmptyEntries), Message: p[2]));
            // It names the other copy by its address; and older ones undo an undo in other words.
            string Line(string id) => LineOf(Regex.Replace(commits[id].Message.Replace(Remote, "origin").Replace(Path.ChangeExtension(Remote, null), "origin"), "^Revert \"Revert \"(.*)\"\"$", "Reapply \"$1\""), commits[id].After.Select(Line));
            string head = File.ReadAllText(Path.Combine(Folder, ".git", "HEAD")).Trim();
            var said = new List<string> { "at " + (head.StartsWith("ref: refs/heads/") ? head[16..] : Line(head)) };
            foreach (var r in Git("for-each-ref", "--format=%(refname) %(objectname)").Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(l => l.Split(' ')))
                if (r[0] is not ("refs/stash" or "refs/remotes/origin/HEAD")) said.Add($"{r[0]["refs/".Length..]}: {Line(r[1])}");
            foreach (var l in Git("status", "--porcelain", "-uall").Split('\n', StringSplitOptions.RemoveEmptyEntries))
            {
                static string How(char c) => c switch { 'A' or '?' => "new", 'M' => "changed", 'D' => "deleted", _ => c.ToString() };
                if (l[0] is not (' ' or '?')) said.Add($"staged {l[3..]} {How(l[0])}");
                if (l[1] != ' ') said.Add($"working {l[3..]} {How(l[1])}");
            }
            string stash = Path.Combine(Folder, ".git", "logs", "refs", "stash");
            said.Add($"stashed {(File.Exists(stash) ? File.ReadAllLines(stash).Length : 0)}");
            return string.Join("\n", said.Order(StringComparer.Ordinal));
        }

        public void Write(string file, params string[] lines) => File.WriteAllText(Path.Combine(Folder, file), string.Join("\n", lines) + "\n");

        public void Commit(string message) { Git("add", "-A"); Git("commit", "-q", "--allow-empty", "-m", message); }

        /// <summary>Every file in it with when it was last written: the same before and after it is read.</summary>
        public string Traces() => string.Join("\n", Directory.EnumerateFiles(Folder, "*", SearchOption.AllDirectories).Order(StringComparer.Ordinal).Select(f => $"{f} {File.GetLastWriteTimeUtc(f).Ticks} {new FileInfo(f).Length}"));

        public void Dispose()
        {
            RealRepository.Forget();
            try
            {
                // What is kept in it is written once and marked read-only.
                foreach (var f in Directory.EnumerateFiles(_all, "*", SearchOption.AllDirectories)) File.SetAttributes(f, FileAttributes.Normal);
                Directory.Delete(_all, true);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
    }

    /// <summary>A commit with those before it: "Merge branch 'menu' &lt; (Four &lt; One &amp; Two &lt; One)".</summary>
    private static string LineOf(string message, IEnumerable<string> after) => after.ToList() switch { [] => message, [var one] => $"{message} < {one}", var more => $"{message} < ({string.Join(" & ", more)})" };

    private static string Stands(HistoryRepo repo)
    {
        var s = repo.Now;
        string Line(string id) => LineOf(repo[id].Message, repo[id].After.Select(Line));
        var (working, staged) = repo.Places(s);
        return string.Join("\n", new[] { "at " + (s.Branch ?? Line(s.Head!)), $"stashed {s.Stash.Count}" }
            .Concat(s.Branches.Select(b => $"heads/{b.Key}: {Line(b.Value)}")).Concat(s.Tags.Select(t => $"tags/{t.Key}: {Line(t.Value)}")).Concat(s.Seen.Select(r => $"remotes/origin/{r.Key}: {Line(r.Value)}"))
            .Concat(working.Select(f => $"working {f.Path} {f.State}")).Concat(staged.Select(f => $"staged {f.Path} {f.State}")).Order(StringComparer.Ordinal));
    }

    /// <summary>
    /// The same commands in the scene's own simulation and in the real program: the same must come of them. "edit a 3" changes the
    /// third place of a file; "! a" behind a command says that both sides changed the same place of a, so that it stops there.
    /// </summary>
    [Theory]
    [InlineData("git init|edit a 1|edit b 2|git add .|git commit -m One|git tag v1|git switch -c menu|edit a 3|git commit -am Two|edit c 4|git add c|git commit -m Three|git switch main|edit b 5|git commit -am Four|git merge menu"
        + "|git branch -d menu|git revert HEAD~1|git revert HEAD|git switch -c try v1|edit a 6|git commit -am Five|git cherry-pick main~3|git rebase main|git switch -|git merge --squash try|git commit -m Six|git reset --soft HEAD~1"
        + "|git commit --amend -m Seven|git merge --ff-only try|git checkout v1")]
    [InlineData("git init|edit a 1|git add .|git commit -m One|git switch -c menu|edit a 2|git commit -am Two|git switch main|edit a 2|git commit -am Three|git merge menu ! a|git merge --abort|git merge menu ! a|edit a 2|git add a|git commit"
        + "|git switch menu|edit b 1|git add b|git commit -m Four|git rebase main~1 ! a|edit a 2|git rebase --continue|git add a|git rebase --continue|edit a 5|git stash|edit b 6|git add b|git switch main|git restore --staged b|git restore b"
        + "|git switch main|git stash pop|edit c 1|git add c|git reset --hard HEAD~1|edit d 1")]
    [InlineData("git init|edit a 1|git add .|git commit -m One|git remote add origin ADDRESS|git push|git push -u origin main|other b 1 Two|edit a 2|git commit -am Three|git push|git pull|git pull --no-rebase|git push|other b 2 Four|git fetch"
        + "|edit a 3|git commit -am Five|git pull --rebase|git switch -c menu|edit c 1|git add c|git commit -m Six|git push -u origin menu|git switch main|git push origin --delete menu|git branch -d menu|git push")]
    public void The_commands_do_what_the_real_program_does(string commands)
    {
        using var shop = MadeUp.Start();
        if (shop is null) return; // The program is not installed on this computer, so there is nothing to compare with.
        if (commands.Contains("ADDRESS")) shop.Git("init", "-q", "--bare", shop.Remote);
        var repo = new HistoryRepo(files: true);
        foreach (var line in commands.Split('|'))
        {
            var part = line.Split(" ! ");
            switch (part[0].Split(' '))
            {
                case ["edit", var file, var place]: repo.Edit(null, new[] { file }); shop.Edit(file, int.Parse(place)); break;
                case ["other", var file, var place, var message]: repo.Elsewhere(null, message, new[] { file }, null, null, "Ravi"); shop.Elsewhere(file, int.Parse(place), message); break;
                default:
                    var move = repo.Run(null, part[0], null, part.Length > 1 ? new[] { part[1] } : null);
                    bool done = shop.Try(HistoryRepo.Split(part[0]).Skip(1).Select(w => w == "ADDRESS" ? shop.Remote : w));
                    // One that stops at a conflict is not done, though it has begun.
                    Assert.True(done == (move.Fault is null && !move.Stopped), $"{line}: {(done ? "the real one does it" : "the real one does not do it")}; here: {move.Fault ?? move.Result ?? "done"}");
                    break;
            }
        }
        Assert.Equal(shop.Stands(), Stands(repo));
    }

    private static string Json(string text) => System.Text.Json.JsonSerializer.Serialize(text);

    [Fact]
    public async Task A_real_repository_is_read_as_it_is_and_never_changed()
    {
        using var shop = MadeUp.Start();
        if (shop is null) return; // The program is not installed on this computer, so there is nothing to read it with.
        shop.Git("init", "-q");
        shop.Write("cart.js", "let sum = 0;", "return sum;"); shop.Commit("First cart");
        shop.Write("cart.js", "let sum = 1;", "return sum;"); shop.Commit("Start at one");
        shop.Git("tag", "v1.0");
        shop.Git("switch", "-q", "-c", "menu");
        shop.Write("menu.js", "let menu = [];"); shop.Commit("Add a menu");
        shop.Git("switch", "-q", "main");
        shop.Write("cart.js", "let sum = 1;", "sum += 40;", "return sum;"); shop.Commit("Añade el envío");
        shop.Git("merge", "-q", "--no-ff", "-m", "Merge branch 'menu'", "menu");
        string traces = shop.Traces();

        var read = RealRepository.Read(shop.Folder, 40);
        Assert.Null(read.Fault);
        Assert.Equal(new[] { "First cart", "Start at one", "Añade el envío", "Add a menu", "Merge branch 'menu'" }.Order(), read.Commits.Select(c => c.Message).Order());
        string Id(string message) => read.Commits.Single(c => c.Message == message).Id;
        var merge = read.Commits.Single(c => c.After.Count == 2);
        Assert.Equal(new[] { Id("Añade el envío"), Id("Add a menu") }, merge.After);
        Assert.Equal(("main", merge.Id, Id("Start at one"), Id("Add a menu")), (read.Branch, read.Head, read.Tags["v1.0"], read.Branches["menu"]));
        // The lines, worked out: the menu's own commit is on menu, all others on main.
        Assert.Equal(new[] { "menu" }, read.Commits.Where(c => c.Branch != "main").Select(c => c.Branch));
        Assert.All(read.Commits, c => Assert.False(c.Cut));

        string folder = Json(shop.Folder);
        var p = Plan($$"""{ "repository": {{folder}}, "direction": "right" }""");
        Assert.True(At(p, "commit " + Id("Add a menu"), p.End).Y > At(p, "commit " + merge.Id, p.End).Y + 40);
        Assert.True(Seen(p, "tag v1.0", p.End) && Seen(p, "branch menu", p.End) && Seen(p, "head", p.End));
        Assert.Equal("All its 5 commits", FamilyCheck.Says(p, "note", p.End));
        // Only the last two, and a command that is only tried in the picture.
        var few = Plan($$"""{ "repository": {{folder}}, "commits": 2, "steps": [{ "command": "git switch -c try" }] }""");
        Assert.Equal(2, few.Sheet.Figures.Count(f => f.Name.StartsWith("commit ")));
        Assert.Contains(few.Sheet.Figures, f => f.Name.StartsWith("older "));
        Assert.True(Seen(few, "branch try", few.End));

        // The file at each commit that changed it, and nobody's name.
        var (versions, fault) = RealRepository.ReadFile(shop.Folder, "cart.js", 8);
        Assert.Null(fault);
        Assert.Equal(new[] { "First cart", "Start at one", "Añade el envío" }, versions.Select(v => v.Message));
        Assert.Equal(new[] { "let sum = 1;", "sum += 40;", "return sum;" }, versions[^1].Lines);
        await FamilyCheck.AllAsync(new[] { Scene($$"""{ "repository": {{folder}} }"""), Scene($$"""{ "repository": {{folder}}, "file": { "name": "cart.js" } }""") }, uprightToo: true);

        FamilyCheck.Wrong(Scene($$"""{ "repository": {{folder}}, "file": { "name": "nothing.js" } }"""), "has a file nothing.js");
        FamilyCheck.Wrong(Scene($$"""{ "repository": {{folder}}, "commits": 90 }"""), "1 to 40");
        Assert.Equal(traces, shop.Traces());
    }

    [Fact]
    public void A_folder_that_is_no_repository_or_has_no_commits_is_told()
    {
        FamilyCheck.Wrong(Scene("""{ "repository": "C:/no/such/folder/here" }"""), "was not found");
        FamilyCheck.Wrong(Scene("""{ "steps": [{ "command": "git init" }, { "command": "git commit -m One" }], "commits": 4 }"""), "goes with \"repository\"");
        using var empty = MadeUp.Start();
        if (empty is null) return;
        // Only when no folder over it is one: a repository is looked for upwards too.
        FamilyCheck.Wrong(Scene($$"""{ "repository": {{Json(empty.Folder)}} }"""), "is not a repository");
        RealRepository.Forget();
        empty.Git("init", "-q");
        FamilyCheck.Wrong(Scene($$"""{ "repository": {{Json(empty.Folder)}} }"""), "has no commits yet");
    }

    // ------------------------------------------------------------------ what is wrong, and what is said

    [Theory]
    [InlineData("{ }", "it needs \"steps\"")]
    [InlineData("""{ "steps": [{ "command": "git merge menu" }] }""", "step 1 (git merge menu) cannot be run")]
    [InlineData("""{ "start": ["git init", "git commit -m One"], "steps": [{ "command": "git switch menu" }] }""", "there is no branch \"menu\"")]
    [InlineData("""{ "start": ["git init", "git merge menu"], "steps": [{ "command": "git status" }] }""", "\"start\"")]
    [InlineData("""{ "start": ["git init", "git commit -m One"], "steps": [{ "command": "git tag v1", "fails": true }] }""", "is marked \"fails\", but it works")]
    [InlineData("""{ "start": ["git init", "git commit -m One"], "steps": [{ "command": "git tag v1", "edit": "a.js" }] }""", "step 1 does one thing")]
    [InlineData("""{ "start": ["git init", "git commit -m One"], "steps": [{ "command": "git tag v1", "conflict": "a.js" }] }""", "\"conflict\"")]
    [InlineData("""{ "start": ["git init", "git commit -m One"], "ids": "commit" }""", "\"ids\" is a letter")]
    [InlineData("""{ "start": ["git init", "git commit -m One"], "show": ["places"] }""", "no file is named")]
    [InlineData("""{ "start": ["git init", "git commit -m One"], "show": ["remote", "graph"] }""", "nothing is ever in it")]
    [InlineData("""{ "files": ["a.js", "a.js"], "steps": [{ "edit": "a.js" }] }""", "names a.js twice")]
    [InlineData("""{ "steps": [{ "command": "git init" }] }""", "no commit is ever made")]
    [InlineData("""{ "view": "conflict" }""", "\"conflict\"")]
    [InlineData("""{ "conflict": { "file": "a.js", "ours": ["a"], "theirs": ["a"], "result": "ours" } }""", "no conflict")]
    [InlineData("""{ "conflict": { "file": "a.js", "ours": ["a"], "theirs": ["b"] } }""", "needs \"result\"")]
    [InlineData("""{ "conflict": { "ours": ["a"], "theirs": ["b"], "result": "ours" } }""", "the name of the file")]
    [InlineData("""{ "conflict": { "file": "a.js", "result": "ours" } }""", "the lines of both sides")]
    [InlineData("""{ "file": { "name": "a.js" } }""", "needs \"versions\"")]
    [InlineData("""{ "file": { "name": "a.js", "versions": [{ "lines": ["a"] }, { "lines": ["a"] }] } }""", "is the same as the one before it")]
    [InlineData("""{ "file": { "versions": [{ "lines": ["a"] }] } }""", "\"file\" needs its \"name\"")]
    [InlineData("""{ "request": { "files": [{ "name": "a.js", "added": 1 }] } }""", "needs a \"title\"")]
    [InlineData("""{ "request": { "title": "Add", "from": "main", "files": [{ "name": "a.js", "added": 1 }] } }""", "into itself")]
    [InlineData("""{ "request": { "title": "Add", "files": ["a.js"] } }""", "how many lines changed in a.js")]
    [InlineData("""{ "request": { "title": "Add", "change": { "file": "a.js", "lines": ["  a"] } } }""", "shows no change")]
    [InlineData("""{ "request": { "title": "Add", "files": [{ "name": "a.js", "added": 1 }], "change": { "lines": ["+ a", "+ b"] } } }""", "but \"change\" shows 2 and 0")]
    [InlineData("""{ "request": { "title": "Add", "change": { "file": "a.js", "lines": ["+ a"] }, "comments": [{ "line": 4, "text": "Why?" }] } }""", "but the change has 1")]
    [InlineData("""{ "request": { "title": "Add", "files": [{ "name": "a.js", "added": 1 }], "checks": [{ "name": "Tests", "result": "fail" }], "merge": true } }""", "so it is not merged")]
    [InlineData("""{ "request": { "title": "Add", "files": [{ "name": "a.js", "added": 1 }], "checks": [{ "name": "Tests", "result": "maybe" }] } }""", "write \"pass\" or \"fail\"")]
    [InlineData("""{ "message": { } }""", "\"message\"")]
    [InlineData("""{ "message": { "first": "Short", "lines": ["Add a menu"] } }""", "\"first\"")]
    [InlineData("""{ "ignored": { "files": ["a.js"] } }""", "needs \"rules\"")]
    [InlineData("""{ "ignored": { "rules": ["*.log"] } }""", "needs \"files\"")]
    public void What_is_wrong_is_told(string history, string says) => FamilyCheck.Wrong(Scene(history), says);

    [Fact]
    public void Files_are_names_or_more_and_a_word_that_means_nothing_is_told()
    {
        var read = VideoComposition.FromJson($$"""{ "schema": "clicktrail.video.v1", "scenes": [ {{Scene("""{ "files": ["a.js", { "name": "b.js", "state": "staged" }] }""")}} ] }""").Scenes[0].History!;
        Assert.Equal(new[] { ("a.js", (HistoryFileState?)null), ("b.js", HistoryFileState.Staged) }, read.Files.Select(f => (f.Name, f.State)));
        var wrong = Assert.ThrowsAny<Exception>(() => VideoComposition.FromJson($$"""{ "schema": "clicktrail.video.v1", "scenes": [ {{Scene("""{ "files": [{ "name": "b.js", "stat": "staged" }] }""")}} ] }"""));
        Assert.Contains("\"stat\" is not known here", wrong.Message);
        Assert.Contains("\"state\"", wrong.Message);
    }

    [Theory]
    [InlineData("""{ "start": ["git init", "git commit -m One", "git switch -c menu"], "steps": [{ "command": "git commit -m Two" }] }""", "At the end you are on the branch menu, at “Two”; main is at “One”.")]
    [InlineData("""{ "conflict": { "file": "a.js", "ours": ["a"], "theirs": ["b"], "theirsName": "menu", "result": "theirs" } }""", "The lines of menu are kept.")]
    [InlineData("""{ "file": { "name": "a.js", "versions": [{ "message": "One", "lines": ["a"] }, { "message": "Two", "lines": ["a", "b"] }] } }""", "The file a.js at 2 commits: “One” (1 line); “Two” (1 line added, 0 taken out).")]
    [InlineData("""{ "request": { "title": "Add", "from": "menu", "files": [{ "name": "a.js", "added": 1 }], "checks": [{ "name": "Tests", "result": "fail" }] } }""", "Tests fails. It cannot be merged yet.")]
    [InlineData("""{ "ignored": { "files": ["a.js", "a.log"], "rules": ["*.log"] } }""", "Ignored: a.log.")]
    public void What_it_shows_is_said_for_those_who_cannot_see_it(string history, string says)
    {
        var scene = FamilyCheck.Read(Scene(history)).Scenes[0];
        Assert.Contains(says, SceneFamilies.Of(scene.Kind)!.Describe(scene));
    }

    [Fact]
    public async Task Every_view_is_read_checked_and_drawn() => await FamilyCheck.AllAsync(new[]
    {
        Scene("""{ "start": ["git init", "git commit -m \"First page\"", "git commit -m \"Add prices\""], "steps": [{ "command": "git switch -c menu" }, { "command": "git commit -m \"Add a menu\"" }, { "command": "git switch main" }, { "command": "git commit -m \"Fix the footer\"" }, { "command": "git merge menu" }, { "command": "git branch -d menu" }] }"""),
        Scene("""{ "start": ["git init", "git commit -m \"First page\"", "git switch -c menu", "git commit -m \"Add a menu\"", "git commit -m \"Menu on phones\"", "git switch main", "git commit -m \"Fix the footer\"", "git switch menu"], "steps": [{ "command": "git rebase main" }, { "command": "git tag v1.0" }] }"""),
        Scene("""{ "files": ["index.html", { "name": "menu.js" }], "start": ["git init", "git add .", "git commit -m \"First version\""], "steps": [{ "edit": ["index.html", "menu.js"] }, { "command": "git add index.html" }, { "command": "git commit -m \"New first page\"" }, { "command": "git reset --soft HEAD~1" }] }"""),
        Scene("""{ "remote": ["First page", "Add prices"], "steps": [{ "command": "git clone https://example.com/shop.git" }, { "command": "git commit -m \"Add a menu\"" }, { "other": "Fix the footer", "by": "Ravi" }, { "command": "git push", "fails": true }, { "command": "git pull --no-rebase" }, { "command": "git push" }] }"""),
        Scene("""{ "ids": "C", "direction": "up", "start": ["git init", "git commit -m \"First page\"", "git commit -m \"Add prices\"", "git switch -c menu", "git commit -m \"Add a menu\"", "git switch main", "git commit -m \"Fix the footer\"", "git merge menu"] }"""),
        Scene($$"""{ "conflict": { {{Conflict}}, "language": "javascript", "result": ["// both teams agreed", "let limit = 15;"] } }"""),
        Scene("""{ "file": { "name": "a.js", "language": "javascript", "versions": [{ "commit": "3f2a9c1", "message": "First cart", "by": "Asha", "when": "2 May", "lines": ["let sum = 0;", "return sum;"] }, { "commit": "b81e04d", "message": "Count how many", "lines": ["let sum = 0;", "sum += count;", "return sum;"] }] } }"""),
        Scene("""{ "request": { "title": "Add a menu", "number": 42, "by": "Asha", "from": "menu", "change": { "file": "menu.js", "lines": ["  a", "- b", "+ c"] }, "comments": [{ "by": "Ravi", "text": "Is there a test for it?", "answer": "There is one now." }], "checks": [{ "name": "Build" }, { "name": "Tests" }] } }"""),
        Scene("""{ "message": { "template": ["<what it does>", "", "<why>"], "first": "Added the menu that we talked about on Monday to all the pages of the shop", "lines": ["Add a menu to every page", "", "Visitors could not find the prices."] } }"""),
        Scene("""{ "ignored": { "files": ["src/app.js", "src/app.log", "build/a.js", "keep.log"], "rules": ["*.log", "build/", "!keep.log"] } }"""),
    }, uprightToo: true);

    // ------------------------------------------------------------------ ignored files

    [Theory]
    [InlineData("app.log", "*.log", true)]
    [InlineData("src/deep/app.log", "*.log", true)]
    [InlineData("app.logs", "*.log", false)]
    [InlineData("bin/app.dll", "bin/", true)]
    [InlineData("src/bin/app.dll", "bin/", true)]
    [InlineData("src/bin/app.dll", "/bin/", false)]
    [InlineData("bin", "bin/", false)]                       // a file called bin is not a folder
    [InlineData("build/a.txt", "/build", true)]
    [InlineData("src/build/a.txt", "/build", false)]
    [InlineData("docs/a.pdf", "docs/*.pdf", true)]
    [InlineData("docs/old/a.pdf", "docs/*.pdf", false)]      // * stays in one folder
    [InlineData("docs/old/a.pdf", "docs/**/*.pdf", true)]
    [InlineData("docs/a.pdf", "docs/**/*.pdf", true)]        // ** may also be no folder at all
    [InlineData("a/b/logs/x.txt", "**/logs", true)]
    [InlineData("logs/x.txt", "logs/**", true)]
    [InlineData("a1.txt", "a?.txt", true)]
    [InlineData("a12.txt", "a?.txt", false)]
    [InlineData("b1.txt", "[a-c][0-9].txt", true)]
    [InlineData("d1.txt", "[!a-c]1.txt", true)]
    [InlineData("a1.txt", "[!a-c]1.txt", false)]
    [InlineData("# notes", "# notes", false)]                // a line that starts with # says something
    [InlineData("#a", "\\#a", true)]
    [InlineData("app.log", "app.log   ", true)]              // spaces at the end do not count
    public void One_rule_ignores_what_it_should(string file, string rule, bool ignored) =>
        Assert.Equal(ignored, IgnoreRules.Of(file, false, new[] { IgnoreRules.Read(rule) }, 1).Ignored);

    [Fact]
    public void The_last_rule_that_fits_decides_but_nothing_comes_back_from_an_ignored_folder()
    {
        var rules = new[] { "*.log", "!keep.log", "temp/", "!temp/keep.log", "data/*", "!data/keep.txt" }.Select(IgnoreRules.Read).ToList();
        IgnoreRules.Verdict Of(string file) => IgnoreRules.Of(file, false, rules, rules.Count);
        Assert.Equal((true, 0), (Of("app.log").Ignored, Of("app.log").Rule));
        Assert.Equal((false, 1), (Of("keep.log").Ignored, Of("keep.log").Rule));
        // The folder itself is ignored, so the rule after it is never looked at for what is in it.
        Assert.Equal((true, 2, "temp/"), (Of("temp/keep.log").Ignored, Of("temp/keep.log").Rule, Of("temp/keep.log").Through));
        // Only what is in data is ignored, not data itself: there it does come back.
        Assert.False(Of("data/keep.txt").Ignored);
        Assert.True(Of("data/x.txt").Ignored);
        Assert.Equal((false, null), (Of("src/app.js").Ignored, Of("src/app.js").Rule));
    }

    [Fact]
    public void Files_are_a_tree_with_folders_first() =>
        Assert.Equal(new[] { "0 docs/", "1 a.md", "0 src/", "1 lib/", "2 z.js", "1 app.js", "0 .env", "0 index.html" },
            HistoryFamily.Tree(new[] { "index.html", "src/app.js", ".env", "docs/a.md", "src/lib/z.js", "index.html" }).Select(r => $"{r.Depth} {r.Name}"));

    [Theory]
    [InlineData("src/app.js", 20, "src/app.js")]
    [InlineData("src/pages/menu/prices-table.js", 22, "src/…/prices-table.js")]
    [InlineData("components/menu/prices-table.js", 20, "…/prices-table.js")]
    [InlineData("src/pages/a-rather-long-name-for-a-table.js", 20, "…/a-rather-…table.js")]
    [InlineData("a-rather-long-name-for-a-table.js", 20, "a-rather-lo…table.js")]
    [InlineData("a-rather-long-name-without-an-end", 16, "a-rather-l…n-end")]
    public void A_long_path_keeps_the_end_of_its_name(string path, int most, string shown)
    {
        Assert.Equal(shown, HistoryFamily.ShortPath(path, most));
        Assert.True(shown.Length <= most);
    }

    // ------------------------------------------------------------------ messages

    [Fact]
    public void A_messages_checks_count_letters_as_a_reader_does()
    {
        Assert.Equal(HistoryFamily.Sign.Good, HistoryFamily.FirstLineSign(new string('a', 50), 50, 72));
        Assert.Equal(HistoryFamily.Sign.Warn, HistoryFamily.FirstLineSign(new string('a', 51), 50, 72));
        Assert.Equal(HistoryFamily.Sign.Warn, HistoryFamily.FirstLineSign(new string('a', 72), 50, 72));
        Assert.Equal(HistoryFamily.Sign.Bad, HistoryFamily.FirstLineSign(new string('a', 73), 50, 72));
        Assert.Equal(4, HistoryFamily.Letters("Cafe\u0301"));
        var signs = HistoryFamily.Checks(new HistoryMessage { Lines = { "Add a menu.", "every page has it", new string('b', 73) } }, "Add a menu.").Select(c => c.Sign);
        Assert.Equal(new[] { HistoryFamily.Sign.Good, HistoryFamily.Sign.Bad, HistoryFamily.Sign.Bad, HistoryFamily.Sign.Bad }, signs);
    }
}
