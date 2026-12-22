using Legendary_Sharp.Application;

namespace Legendary_Sharp.Tests;

public sealed class QueueDrainTests
{
    private readonly QueueDrain _drain = new();
    private readonly Guid _first = Guid.NewGuid();
    private readonly Guid _second = Guid.NewGuid();

    private DrainOutcome Step(params (Guid Id, JobState State)[] jobs) =>
        _drain.Update([.. jobs.Select(job => Samples.Job(job.Id, job.State))]);

    [Fact]
    public void FinishingEverythingIsDone()
    {
        Step((_first, JobState.Running), (_second, JobState.Queued));
        Assert.Equal(DrainOutcome.None, Step((_first, JobState.Done), (_second, JobState.Running)));
        Assert.Equal(DrainOutcome.Done, Step((_first, JobState.Done), (_second, JobState.Done)));

        var summary = _drain.Take();
        Assert.Equal(2, summary.Builds);
        Assert.Equal(200, summary.Bytes);
        Assert.Equal(DrainOutcome.None, Step((_first, JobState.Done), (_second, JobState.Done)));
    }

    [Theory]
    [InlineData((int)JobState.Paused)]
    [InlineData((int)JobState.Failed)]
    [InlineData((int)JobState.NeedsAttention)]
    public void AnUnfinishedBuildKeepsThePcOn(int stuck)
    {
        Step((_first, JobState.Running), (_second, JobState.Queued));
        Step((_first, JobState.Done), (_second, JobState.Running));
        Assert.Equal(DrainOutcome.Stalled, Step((_first, JobState.Done), (_second, (JobState)stuck)));
        Assert.Equal(DrainOutcome.None, Step((_first, JobState.Done), (_second, (JobState)stuck)));
    }

    [Fact]
    public void PausingTheQueuedBuildKeepsThePcOn()
    {
        Step((_first, JobState.Running), (_second, JobState.Queued));
        Step((_first, JobState.Running), (_second, JobState.Paused));
        Assert.Equal(DrainOutcome.Stalled, Step((_first, JobState.Done), (_second, JobState.Paused)));
    }

    [Fact]
    public void ResumingThePausedBuildFinishesTheRun()
    {
        Step((_first, JobState.Running), (_second, JobState.Queued));
        Step((_first, JobState.Done), (_second, JobState.Running));
        Step((_first, JobState.Done), (_second, JobState.Paused));
        Step((_first, JobState.Done), (_second, JobState.Running));
        Assert.Equal(DrainOutcome.Done, Step((_first, JobState.Done), (_second, JobState.Done)));
        Assert.Equal(2, _drain.Take().Builds);
    }

    [Fact]
    public void ABuildPausedBeforehandDoesNotBlock()
    {
        Step((_first, JobState.Paused));
        Step((_first, JobState.Paused), (_second, JobState.Running));
        Assert.Equal(DrainOutcome.Done, Step((_first, JobState.Paused), (_second, JobState.Done)));
    }

    [Fact]
    public void CancellingTheLastBuildKeepsThePcOn()
    {
        Step((_first, JobState.Running), (_second, JobState.Queued));
        Step((_first, JobState.Done), (_second, JobState.Running));
        Assert.Equal(DrainOutcome.None, Step((_first, JobState.Done), (_second, JobState.Cancelled)));
        Assert.Equal(0, _drain.Take().Builds);
    }

    [Fact]
    public void CancellingEarlierStillFinishesLater()
    {
        Step((_first, JobState.Running), (_second, JobState.Queued));
        Step((_first, JobState.Running), (_second, JobState.Cancelled));
        Assert.Equal(DrainOutcome.Done, Step((_first, JobState.Done), (_second, JobState.Cancelled)));
        Assert.Equal(1, _drain.Take().Builds);
    }

    [Fact]
    public void NothingFinishedMeansNothingHappens()
    {
        Step((_first, JobState.Running));
        Assert.Equal(DrainOutcome.None, Step((_first, JobState.Cancelled)));
    }
}
