namespace Legendary_Sharp.Application;

internal enum DrainOutcome
{
    None,
    Stalled,
    Done
}

internal readonly record struct DrainSummary(int Builds, long Bytes, string? Root);

internal sealed class QueueDrain
{
    private readonly Dictionary<Guid, JobState> _states = [];
    private readonly HashSet<Guid> _leftBehind = [];

    private bool _busy;
    private bool _stoppedByHand;
    private DrainSummary _finished;

    public DrainOutcome Update(IReadOnlyList<JobView> jobs)
    {
        var busy = jobs.Any(job => job.IsActive);

        if (busy && !_busy)
        {
            _leftBehind.Clear();
            _leftBehind.UnionWith(jobs.Where(IsStuck).Select(job => job.Id));
        }

        Track(jobs);

        var drained = _busy && !busy;
        _busy = busy;

        if (!drained || _finished.Builds == 0) return DrainOutcome.None;
        if (jobs.Any(job => IsStuck(job) && !_leftBehind.Contains(job.Id))) return DrainOutcome.Stalled;
        if (!_stoppedByHand) return DrainOutcome.Done;

        _finished = default;
        return DrainOutcome.None;
    }

    public DrainSummary Take()
    {
        var summary = _finished;
        _finished = default;
        return summary;
    }

    private void Track(IReadOnlyList<JobView> jobs)
    {
        var finished = false;
        var cancelled = false;

        foreach (var job in jobs)
        {
            if (job.IsActive) _leftBehind.Remove(job.Id);

            var known = _states.TryGetValue(job.Id, out var previous);
            _states[job.Id] = job.State;
            if (known && previous == job.State) continue;

            if (job.State == JobState.Done)
            {
                finished = true;
                _finished = new DrainSummary(_finished.Builds + 1, _finished.Bytes + job.DownloadSize, job.Root);
            }
            else if (job.State == JobState.Cancelled && known) cancelled = true;
        }

        foreach (var gone in _states.Keys.Where(id => jobs.All(job => job.Id != id)).ToList())
        {
            if (_states[gone] is JobState.Queued or JobState.Waiting or JobState.Running) cancelled = true;
            _states.Remove(gone);
        }

        if (cancelled) _stoppedByHand = true;
        else if (finished) _stoppedByHand = false;
    }

    private static bool IsStuck(JobView job) =>
        job.State is JobState.Paused or JobState.NeedsAttention or JobState.Failed;
}
