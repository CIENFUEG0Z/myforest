using MyForest.Core;

namespace MyForest.Core.Tests;

public class FocusEngineTests
{
    static readonly DateTime T0 = new(2026, 12, 17, 15, 0, 0, DateTimeKind.Utc);
    static readonly Guid Task = Guid.NewGuid();

    static FocusEngine Timer(int minutes, bool pomodoro = false, int work = 25, int rest = 5)
    {
        var e = new FocusEngine();
        e.Configure(minutes, Mode.Timer, pomodoro, work, rest, Species.Oak);
        e.Start(Task, null, T0);
        return e;
    }

    [Fact]
    public void Timer_completes_and_records_planned_duration()
    {
        var e = Timer(25);
        Assert.Null(e.Tick(T0.AddMinutes(10)));
        Assert.Equal("sapling", e.Stage(null)); // 10/25 = 0.4
        var outcome = e.Tick(T0.AddMinutes(25).AddSeconds(3));
        Assert.NotNull(outcome);
        Assert.Equal(SessionStatus.Completed, outcome.Status);
        Assert.Equal(1500, outcome.Actual);
        Assert.Equal(1500, outcome.Work);
        Assert.Equal(Species.Oak, outcome.Species);
        Assert.Equal(Phase.Idle, e.Phase);
    }

    [Fact]
    public void Cancel_within_grace_records_nothing()
    {
        var e = Timer(25);
        e.Tick(T0.AddSeconds(9));
        Assert.True(e.InGrace);
        Assert.True(e.CancelWithinGrace());
        Assert.Equal(Phase.Idle, e.Phase);
    }

    [Fact]
    public void After_grace_cancel_is_refused_and_give_up_withers()
    {
        var e = Timer(25);
        e.Tick(T0.AddSeconds(10));
        Assert.False(e.CancelWithinGrace());
        Assert.Equal(Phase.Focusing, e.Phase);
        var outcome = e.GiveUp(T0.AddSeconds(300));
        Assert.Equal(SessionStatus.Withered, outcome!.Status);
        Assert.Equal(300, outcome.Actual);
        Assert.Equal(1500, outcome.Planned);
    }

    [Fact]
    public void Pomodoro_alternates_work_and_rest_and_splits_time()
    {
        var e = Timer(60, pomodoro: true, work: 25, rest: 5);
        e.Tick(T0.AddMinutes(26));
        Assert.Equal(SubPhase.Resting, e.SubPhase);
        e.Tick(T0.AddMinutes(31));
        Assert.Equal(SubPhase.Working, e.SubPhase);
        var outcome = e.Tick(T0.AddMinutes(60));
        Assert.Equal(50 * 60, outcome!.Work);
        Assert.Equal(10 * 60, outcome.Break);
    }

    [Fact]
    public void Stopwatch_finishes_on_demand()
    {
        var e = new FocusEngine();
        e.Configure(60, Mode.Stopwatch, false, 25, 5, Species.Pine);
        e.Start(Task, null, T0);
        var outcome = e.FinishStopwatch(T0.AddMinutes(42));
        Assert.Equal(SessionStatus.Completed, outcome!.Status);
        Assert.Equal(42 * 60, outcome.Actual);
        Assert.Equal(42 * 60, outcome.Planned);
    }

    [Fact]
    public void Restore_after_short_restart_continues()
    {
        var e = Timer(25);
        e.Tick(T0.AddMinutes(5));
        var snap = e.Snapshot(T0.AddMinutes(5))!;

        var restored = new FocusEngine();
        Assert.Null(restored.Restore(snap, T0.AddMinutes(6)));
        Assert.Equal(Phase.Focusing, restored.Phase);
        Assert.Equal(6 * 60, restored.Elapsed);
    }

    [Fact]
    public void Restore_after_long_downtime_withers()
    {
        var e = Timer(25);
        e.Tick(T0.AddMinutes(5));
        var snap = e.Snapshot(T0.AddMinutes(5))!;

        var restored = new FocusEngine();
        var outcome = restored.Restore(snap, T0.AddMinutes(5) + FocusEngine.MaxDowntime + TimeSpan.FromSeconds(1));
        Assert.Equal(SessionStatus.Withered, outcome!.Status);
        Assert.Equal(Phase.Idle, restored.Phase);
    }
}
