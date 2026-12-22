using Legendary_Sharp.Downloader;
using Legendary_Sharp.Fortnite;
using Legendary_Sharp.Interface;

namespace Legendary_Sharp.Application;

internal sealed class DownloadManager : IDisposable
{
    internal const string DeletingMessage = "Deleting the files it created...";
    internal const string DiskGuardNote = "Paused, the drive is almost full";

    private static readonly TimeSpan TurnCheck = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan ShutdownGrace = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan ClockCheck = TimeSpan.FromSeconds(20);
    private static readonly long DiskCheckMilliseconds = 5000;
    private const int SwitchRounds = 3;
    private const long SwitchCacheBytes = 256L << 20;

    private readonly Session _session;
    private readonly Lock _gate = new();
    private readonly List<DownloadJob> _jobs = [];
    private readonly SemaphoreSlim _wake = new(0, int.MaxValue);
    private readonly CancellationTokenSource _shutdown = new();
    private readonly Task _runner;

    private int _version;

    public DownloadManager(Session session)
    {
        _session = session;
        _runner = Task.Run(RunAsync);
    }

    public int Version => Volatile.Read(ref _version);

    public IReadOnlyList<JobView> Snapshot()
    {
        lock (_gate) return [.. _jobs.Select(job => job.View())];
    }

    public bool Holds(string folder) => Any(folder, job => job.IsActive);

    public bool Claims(string folder) => Any(folder, job => !job.IsFinished);

    private bool Any(string folder, Func<JobView, bool> state, Guid except = default) =>
        Snapshot().Any(job => job.Id != except && state(job) && FolderPath.Same(job.Root, folder));

    public bool IsSwitching(string folder) => Any(folder, job => job.IsSwitch && !job.IsFinished);

    public long Reserved(string folder)
    {
        List<DownloadJob> waiting;

        lock (_gate)
            waiting = [.. _jobs.Where(job => job.State is not (JobState.Done or JobState.Failed or JobState.Cancelled))];

        return waiting
            .Where(job => !FolderPath.Same(job.Root, folder) && DiskRoom.SameDrive(job.Root, folder))
            .Sum(job => DiskRoom.Needed(job.Plan, job.Options.InstallRoot));
    }

    public void Enqueue(DownloadJob job)
    {
        lock (_gate) _jobs.Add(job);
        Changed();
    }

    public void Pause(Guid id)
    {
        var job = Find(id);
        if (job is null) return;

        job.UserPaused = true;
        if (job.State is JobState.Running or JobState.Waiting && job.Stop(cancel: false)) return;
        if (job.State == JobState.Queued) job.Move(JobState.Paused);
        Changed();
    }

    public void Resume(Guid id)
    {
        var job = Find(id);
        if (job?.State is not (JobState.Paused or JobState.Failed or JobState.Cancelled)) return;

        job.Move(JobState.Queued);
        Changed();
    }

    public void Schedule(IReadOnlyCollection<Guid> ids, DateTime? startUtc)
    {
        var jobs = ids.Select(Find).OfType<DownloadJob>()
            .Where(job => job.State is not (JobState.Done or JobState.NeedsAttention))
            .ToList();

        foreach (var job in jobs) job.StartAt = startUtc;

        foreach (var job in jobs)
        {
            if (job.State is JobState.Running or JobState.Waiting)
            {
                if (startUtc is not null) job.Stop(cancel: false, hold: true);
            }
            else if (job.State != JobState.Queued) job.Move(JobState.Queued);
        }

        Changed();
    }

    public void CarryOn(Guid id)
    {
        var job = Find(id);
        if (job?.State != JobState.NeedsAttention) return;

        job.Options = job.Options with { SkipMissing = true };
        job.Move(JobState.Queued);
        Changed();
    }

    public async Task CancelAsync(Guid id, bool discard = false)
    {
        var job = Find(id);
        if (job is null || job.State is JobState.Done or JobState.Cancelled) return;

        if (job.State is JobState.Running or JobState.Waiting && job.Stop(cancel: true, discard)) return;

        await DiscardAsync(job, discard).ConfigureAwait(false);
        Changed();
    }

    private async Task DiscardAsync(DownloadJob job, bool discard)
    {
        if (!discard || !job.DiscardAllowed || Any(job.Root, other => other.IsActive, job.Id))
        {
            job.Move(JobState.Cancelled, "Cancelled, progress is kept in the folder.");
            return;
        }

        job.Note(DeletingMessage);
        Changed();
        var outcome = await Task.Run(() => InstallDiscard.Run(job.Request, job.Root)).ConfigureAwait(false);

        job.Move(JobState.Cancelled, !job.Request.IsSwitch ? DiscardMessage(outcome)
            : outcome.Failed == 0 ? "Cancelled, your build stays as it was."
            : "Cancelled, but some of the new files are in use and were left behind.");
    }

    private static string DiscardMessage(DiscardOutcome outcome) => outcome.Failed > 0
        ? $"Cancelled, but {Format.Files(outcome.Failed)} {(outcome.Failed == 1 ? "is" : "are")} in use and left in the folder."
        : $"Cancelled, {Format.Files(outcome.Deleted)} deleted.";

    public void Remove(Guid id)
    {
        lock (_gate) _jobs.RemoveAll(job => job.Id == id && job.State is not (JobState.Running or JobState.Waiting));
        Changed();
    }

    public void ClearFinished()
    {
        lock (_gate) _jobs.RemoveAll(job => job.State is JobState.Done or JobState.Cancelled);
        Changed();
    }

    public void Shift(Guid id, int delta)
    {
        lock (_gate)
        {
            var index = _jobs.FindIndex(job => job.Id == id);
            if (index < 0) return;

            var target = Math.Clamp(index + delta, 0, _jobs.Count - 1);
            if (target == index) return;

            var job = _jobs[index];
            _jobs.RemoveAt(index);
            _jobs.Insert(target, job);
        }

        Changed();
    }

    private DownloadJob? Find(Guid id)
    {
        lock (_gate) return _jobs.FirstOrDefault(job => job.Id == id);
    }

    private DownloadJob? Next()
    {
        lock (_gate) return _jobs.FirstOrDefault(job => job.IsDue);
    }

    private TimeSpan NextCheck()
    {
        List<DateTime> starts;
        lock (_gate) starts = [.. _jobs.Where(job => job.State == JobState.Queued).Select(job => job.StartAt).OfType<DateTime>()];
        if (starts.Count == 0) return Timeout.InfiniteTimeSpan;

        var left = starts.Min() - DateTime.UtcNow;
        return left <= TimeSpan.Zero ? TimeSpan.Zero : left < ClockCheck ? left : ClockCheck;
    }

    private void Changed()
    {
        Interlocked.Increment(ref _version);

        List<DownloadJob> jobs;
        lock (_gate) jobs = [.. _jobs];

        QueueStore.Save(_session.Paths, jobs);
        _wake.Release();
    }

    private async Task RunAsync()
    {
        var worked = false;

        while (!_shutdown.IsCancellationRequested)
        {
            var job = Next();

            if (job is null)
            {
                Taskbar.Clear();

                if (worked) GC.Collect(GC.MaxGeneration, GCCollectionMode.Aggressive, blocking: true, compacting: true);
                worked = false;

                try
                {
                    await _wake.WaitAsync(NextCheck(), _shutdown.Token).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    return;
                }

                continue;
            }

            await RunJobAsync(job).ConfigureAwait(false);
            worked = true;
        }
    }

    private async Task RunJobAsync(DownloadJob job)
    {
        using var run = CancellationTokenSource.CreateLinkedTokenSource(_shutdown.Token);
        job.Begin(run);
        Changed();

        var request = job.Request;
        var manifest = request.Source.Manifest;

        try
        {
            Directory.CreateDirectory(job.Root);

            using var resume = ResumeLog.Open(InstallRecord.StateDirectory(job.Root),
                request.IsAddon ? ResumeLog.AddonLog : ResumeLog.BaseLog);

            using var lease = DownloadQueue.Join(_session.Paths, new QueueTicket
            {
                Build = job.Title,
                Folder = job.Root,
                Action = request.Action
            });

            await TakeTurnAsync(job, lease, run.Token).ConfigureAwait(false);

            if (request.IsSwitch)
            {
                await SwitchAsync(job, lease, run.Token).ConfigureAwait(false);
                await AfterAsync(job, run.Token).ConfigureAwait(false);
                return;
            }

            if (request.RepairFiles is null)
                job.Plan = DownloadWorkflow.BuildPlan(request, manifest, job.Root, resume, announce: false);

            if (job.Plan.IsEmpty)
            {
                DownloadWorkflow.SaveRecord(request, job.Root, job.Plan, complete: true);
                job.Finish(null, "Every file was already in place.");
                await AfterAsync(job, run.Token).ConfigureAwait(false);
                return;
            }

            DownloadWorkflow.SaveRecord(request, job.Root, job.Plan, complete: false);
            lease.Start();
            job.Move(JobState.Running);
            Changed();

            var result = await DownloadAsync(job, job.Options, lease, resume, run.Token).ConfigureAwait(false);

            lease.Dispose();

            var complete = result.Failures.All(failure => failure.NotHosted);
            DownloadWorkflow.SaveRecord(request, job.Root, job.Plan, complete, result.Failures);
            job.Finish(result, result.Failures.Count == 0
                ? $"Finished in {Format.Duration(result.Elapsed)}."
                : $"{Format.Files(result.Failures.Count)} could not be downloaded, Epic no longer hosts them.");

            await AfterAsync(job, run.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (run.IsCancellationRequested)
        {
            if (job.CancelRequested)
                await DiscardAsync(job, job.DiscardRequested).ConfigureAwait(false);
            else if (job.HoldRequested) job.Move(JobState.Queued);
            else
            {
                job.Move(JobState.Paused, job.TakePauseNote() ?? "Paused, progress is saved.");
                Taskbar.Paused(job.View().Fraction);
            }
        }
        catch (ChunkMissingException) when (!job.Options.SkipMissing)
        {
            job.Move(JobState.NeedsAttention, request.IsSwitch
                ? "Part of the new version is missing from Epic's CDN. Cancel to keep the build you have, or carry on without those files."
                : "Part of this build is missing from Epic's CDN. Carry on to get the rest and list what is missing.");
        }
        catch (Exception error)
        {
            ErrorLog.Write(error, $"{request.Action} {manifest.ShortVersion}");
            job.Fail(error);
            Taskbar.Error(job.View().Fraction);
        }
        finally
        {
            job.End();
            Changed();
        }
    }

    private async Task<DownloadResult> DownloadAsync(
        DownloadJob job,
        DownloadOptions options,
        QueueLease lease,
        ResumeLog resume,
        CancellationToken cancellation)
    {
        var throttle = new Throttle(options.Workers, () => _session.Limiter.WorkerCap);
        using var monitor = _session.Settings.EaseOff ? LoadMonitor.Watch(throttle) : null;

        var guard = _session.Settings.DiskGuardGiB * 1024L * 1024L * 1024L;
        var nextDiskCheck = 0L;

        return await new DownloadEngine(options)
            .RunAsync(job.Plan, resume, progress =>
            {
                job.Report(progress);
                lease.Report(progress);
                Taskbar.Progress(progress.Fraction);

                var now = Environment.TickCount64;
                if (guard <= 0 || now < Interlocked.Read(ref nextDiskCheck)) return;

                Interlocked.Exchange(ref nextDiskCheck, now + DiskCheckMilliseconds);
                if (DiskRoom.Free(job.Root) is not { } free || free >= guard) return;

                job.PauseFor($"{DiskGuardNote}, {Format.Bytes(free)} left. Free up some space, then resume it.");
                job.Stop(cancel: false);
            }, cancellation, throttle)
            .ConfigureAwait(false);
    }

    private async Task SwitchAsync(DownloadJob job, QueueLease lease, CancellationToken cancellation)
    {
        var request = job.Request;
        var root = job.Root;

        if (VersionSwitch.Load(root) is { Ready: true })
        {
            VersionSwitch.Finish(root);
            job.Finish(null, SwitchDone(request, 0));
            return;
        }

        using var resume = ResumeLog.Open(VersionSwitch.Folder(root));
        DownloadResult? result = null;

        for (var round = 1; ; round++)
        {
            using (var local = VersionSwitch.OpenLocal(request, root))
            {
                job.Plan = VersionSwitch.BuildPlan(request, root, resume, local);

                lease.Start();
                job.Move(JobState.Running);
                Changed();

                result = job.Plan.IsEmpty
                    ? null
                    : await DownloadAsync(job, job.Options with
                    {
                        Local = local,
                        CacheBudgetBytes = Math.Min(job.Options.CacheBudgetBytes, SwitchCacheBytes)
                    }, lease, resume, cancellation).ConfigureAwait(false);
            }

            resume.Dispose();
            var failures = result?.Failures ?? [];
            var missing = failures.Select(failure => failure.FileName).ToHashSet(StringComparer.Ordinal);

            var healthy = await VersionSwitch.CheckAsync(request, root, resume, missing, checkedSoFar =>
            {
                var progress = Checking(checkedSoFar);
                job.Report(progress);
                lease.Report(progress);
                Taskbar.Progress(progress.Fraction);
            }, cancellation).ConfigureAwait(false);

            if (!healthy)
            {
                if (round >= SwitchRounds)
                    throw new IOException("The new files don't pass their check, so your build was left as it was. The drive may have a problem.");
                continue;
            }

            cancellation.ThrowIfCancellationRequested();

            var state = VersionSwitch.Load(root) ?? throw new InvalidOperationException("What this switch had prepared is gone.");
            state.Missing = [.. missing];
            state.Ready = true;
            VersionSwitch.Save(root, state);

            var tidy = VersionSwitch.Finish(root);
            job.Finish(result, SwitchDone(request, missing.Count) +
                               (tidy ? string.Empty : " Some old files are in use, they are deleted next time."));
            return;
        }
    }

    private static string SwitchDone(DownloadRequest request, int missing) =>
        $"This build is now {request.Source.Manifest.ShortVersion}." +
        (missing > 0 ? $" {Format.Files(missing)} could not be downloaded, Epic no longer hosts them." : string.Empty);

    private static DownloadProgress Checking(VerifyProgress progress)
    {
        var rate = progress.Elapsed.TotalSeconds > 0.5d ? progress.BytesDone / progress.Elapsed.TotalSeconds : 0d;
        var left = progress.BytesTotal - progress.BytesDone;

        return new DownloadProgress(progress.BytesDone, progress.BytesTotal, progress.BytesDone, progress.BytesTotal,
            progress.FilesDone, progress.FilesTotal, 0, 0, 0, 0, 0d, 0d, progress.Elapsed,
            TimeSpan.FromSeconds(rate > 1024d ? left / rate : 0d), progress.CurrentFile, Step: "checking the new files");
    }

    private static async Task TakeTurnAsync(DownloadJob job, QueueLease lease, CancellationToken cancellation)
    {
        while (true)
        {
            var status = lease.Check();

            if (status.IsMyTurn)
            {
                job.Block(null);
                return;
            }

            job.Block(status.Running ?? new QueueTicket { Build = "another build" });
            Taskbar.Waiting();
            await Task.Delay(TurnCheck, cancellation).ConfigureAwait(false);
        }
    }

    private async Task AfterAsync(DownloadJob job, CancellationToken cancellation)
    {
        var request = job.Request;

        if (request.IsAddon)
        {
            var editor = Path.Combine(job.Root, FortniteConstants.BinariesFolder, FortniteConstants.UefnExecutable);

            if (!File.Exists(editor))
                job.Note($"{FortniteConstants.UefnExecutable} is missing after the install, Epic no longer hosts all of it.");

            return;
        }

        if (request.RepairFiles is not null || request.Source.Manifest.IsUefn || !_session.Settings.OfferUefn) return;
        if (InstallRecord.TryLoad(job.Root)?.UefnInstalledUtc is not null) return;

        try
        {
            job.Offer(await UefnWorkflow.MatchAsync(_session, request.Source.Manifest.BuildVersion, cancellation)
                .ConfigureAwait(false));
        }
        catch (Exception)
        {
        }
    }

    public void Dispose()
    {
        _shutdown.Cancel();

        try
        {
            _runner.Wait(ShutdownGrace);
        }
        catch (AggregateException)
        {
        }

        Taskbar.Clear();
        _shutdown.Dispose();
    }
}
