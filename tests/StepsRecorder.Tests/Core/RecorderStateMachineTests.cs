using StepsRecorder.Core.State;
using Xunit;

namespace StepsRecorder.Tests.Core;

public class RecorderStateMachineTests
{
    private static RecorderStateMachine In(params RecorderTrigger[] path)
    {
        var m = new RecorderStateMachine();
        foreach (var t in path) m.Fire(t);
        return m;
    }

    [Fact]
    public void Starts_idle() => Assert.Equal(RecorderState.Idle, new RecorderStateMachine().State);

    [Fact]
    public void Full_happy_path()
    {
        var m = new RecorderStateMachine();
        Assert.Equal(RecorderState.Recording, m.Fire(RecorderTrigger.Start));
        Assert.Equal(RecorderState.Paused, m.Fire(RecorderTrigger.Pause));
        Assert.Equal(RecorderState.Recording, m.Fire(RecorderTrigger.Resume));
        Assert.Equal(RecorderState.Finalizing, m.Fire(RecorderTrigger.Stop));
        Assert.Equal(RecorderState.Review, m.Fire(RecorderTrigger.Finalized));
        Assert.Equal(RecorderState.Exporting, m.Fire(RecorderTrigger.BeginExport));
        Assert.Equal(RecorderState.Review, m.Fire(RecorderTrigger.EndExport));
        Assert.Equal(RecorderState.Idle, m.Fire(RecorderTrigger.Reset));
    }

    [Theory]
    [InlineData(RecorderTrigger.Start)]
    [InlineData(RecorderTrigger.Pause)]
    public void Comment_returns_to_the_state_it_started_from(RecorderTrigger second)
    {
        var m = In(RecorderTrigger.Start);
        if (second == RecorderTrigger.Pause) m.Fire(RecorderTrigger.Pause);
        var before = m.State;
        m.Fire(RecorderTrigger.BeginComment);
        Assert.Equal(RecorderState.Commenting, m.State);
        Assert.Equal(before, m.StateBeforeComment);
        m.Fire(RecorderTrigger.EndComment);
        Assert.Equal(before, m.State);
    }

    [Fact]
    public void Invalid_triggers_are_rejected_without_changing_state()
    {
        var m = new RecorderStateMachine();
        foreach (var t in new[] { RecorderTrigger.Pause, RecorderTrigger.Resume, RecorderTrigger.Stop, RecorderTrigger.BeginComment,
                     RecorderTrigger.BeginExport, RecorderTrigger.Finalized, RecorderTrigger.Reset })
        {
            Assert.False(m.TryFire(t));
            Assert.Equal(RecorderState.Idle, m.State);
        }
        Assert.Throws<InvalidOperationException>(() => m.Fire(RecorderTrigger.Stop));
    }

    [Fact]
    public void Rapid_repeated_triggers_apply_once()
    {
        var m = new RecorderStateMachine();
        int changes = 0;
        m.StateChanged += (_, _) => changes++;
        Assert.True(m.TryFire(RecorderTrigger.Start));
        Assert.False(m.TryFire(RecorderTrigger.Start));
        Assert.True(m.TryFire(RecorderTrigger.Stop));
        Assert.False(m.TryFire(RecorderTrigger.Stop));
        Assert.Equal(2, changes);
    }

    [Fact]
    public void Cannot_export_or_comment_while_finalizing()
    {
        var m = In(RecorderTrigger.Start, RecorderTrigger.Stop);
        Assert.False(m.CanFire(RecorderTrigger.BeginExport));
        Assert.False(m.CanFire(RecorderTrigger.BeginComment));
        Assert.False(m.CanFire(RecorderTrigger.Start));
    }

    [Fact]
    public void Cannot_stop_while_commenting()
    {
        var m = In(RecorderTrigger.Start, RecorderTrigger.BeginComment);
        Assert.False(m.CanFire(RecorderTrigger.Stop));
        Assert.False(m.CanFire(RecorderTrigger.Pause));
    }

    [Theory]
    [InlineData(RecorderTrigger.RecoverToIdle, RecorderState.Idle)]
    [InlineData(RecorderTrigger.RecoverToReview, RecorderState.Review)]
    public void Faulted_recovers(RecorderTrigger recover, RecorderState expected)
    {
        var m = In(RecorderTrigger.Start, RecorderTrigger.Fail);
        Assert.Equal(RecorderState.Faulted, m.State);
        Assert.Equal(expected, m.Fire(recover));
    }

    [Fact]
    public void Transition_table_has_no_exits_from_exporting_except_end_export()
    {
        var exits = RecorderStateMachine.Transitions.Keys.Where(k => k.From == RecorderState.Exporting).Select(k => k.Trigger).ToList();
        Assert.Equal(new[] { RecorderTrigger.EndExport }, exits);
    }

    [Fact]
    public void Every_state_except_faulted_and_exporting_can_reach_review_or_idle()
    {
        foreach (var state in Enum.GetValues<RecorderState>())
        {
            Assert.True(Reachable(state, RecorderState.Idle) || Reachable(state, RecorderState.Review), $"{state} is a dead end");
        }
    }

    private static bool Reachable(RecorderState from, RecorderState to)
    {
        var seen = new HashSet<RecorderState> { from };
        var queue = new Queue<RecorderState>(new[] { from });
        while (queue.Count > 0)
        {
            var s = queue.Dequeue();
            if (s == to) return true;
            foreach (var next in RecorderStateMachine.Transitions.Where(t => t.Key.From == s).Select(t => t.Value)
                         .Concat(s == RecorderState.Commenting ? new[] { RecorderState.Recording, RecorderState.Paused } : Array.Empty<RecorderState>()))
                if (seen.Add(next)) queue.Enqueue(next);
        }
        return false;
    }
}
