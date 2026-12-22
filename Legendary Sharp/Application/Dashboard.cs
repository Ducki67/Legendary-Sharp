using Legendary_Sharp.Downloader;
using Legendary_Sharp.Fortnite;
using Legendary_Sharp.Interface;

namespace Legendary_Sharp.Application;

internal sealed class Dashboard(Session session)
{
    private static readonly TimeSpan LibraryRefresh = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan DiskRefresh = TimeSpan.FromSeconds(5);
    private const long Gibibyte = 1L << 30;

    private LibraryStats? _library;
    private Task? _scan;
    private DateTime _scanned = DateTime.MinValue;
    private string _jobsSeen = "?";

    private DiskStats? _disk;
    private DateTime _measured = DateTime.MinValue;

    public static bool Fits => ConsoleEx.SupportsColor && ConsoleEx.Height >= 28 && ConsoleEx.Width >= 64;

    public List<string> Lines()
    {
        var jobs = session.Downloads.Snapshot();
        Refresh(jobs);

        var width = Math.Min(ConsoleEx.Width - Output.Indent.Length - 1, 108);
        var count = width >= 74 && _disk is not null ? 3 : 2;
        var inner = Card.Inner(count, width);
        var cards = new List<Card> { Library(), Downloads(jobs, inner) };
        if (count == 3 && Disk(inner) is { } disk) cards.Add(disk);

        var lines = Card.Row(cards, width);
        lines.Add(string.Empty);
        return lines;
    }

    private void Refresh(IReadOnlyList<JobView> jobs)
    {
        var signature = string.Join('|', jobs.Select(job => $"{job.Id}:{job.IsFinished}"));
        var stale = DateTime.UtcNow - _scanned > LibraryRefresh || signature != _jobsSeen;

        if (stale && _scan is null or { IsCompleted: true })
        {
            _jobsSeen = signature;
            _scanned = DateTime.UtcNow;
            var roots = session.Settings.ScanRoots().ToList();
            var active = new HashSet<string>(jobs.Where(job => !job.IsFinished).Select(job => FolderPath.Normalize(job.Root)),
                StringComparer.OrdinalIgnoreCase);
            _scan = Task.Run(() => _library = LibraryStats.Read(roots, active));
        }

        if (DateTime.UtcNow - _measured < DiskRefresh) return;
        _measured = DateTime.UtcNow;
        _disk = DiskStats.Read(session.Settings.EffectiveInstallRoot);
    }

    private Card Library()
    {
        var card = new Card("My builds", Theme.Cyan);

        if (_library is not { } library)
            return card.Line("Looking for builds", Theme.Dim).Line(string.Empty, Theme.Dim);

        if (library.Count == 0)
            return card.Line("No builds yet", Theme.Dim).Line("download one below", Theme.Muted);

        card.Line(new StyledLine()
            .Add(library.Count == 1 ? "1 build" : $"{library.Count} builds", Theme.Text, bold: true)
            .Add("  " + Format.Bytes(library.Size), Theme.Dim));

        return library.Unfinished > 0
            ? card.Line(library.Unfinished == 1 ? "1 not finished" : $"{library.Unfinished} not finished", Theme.Warning)
            : card.Line(new StyledLine().Add("newest ", Theme.Muted).Add(library.Newest, Theme.Dim));
    }

    private static Card Downloads(IReadOnlyList<JobView> jobs, int inner)
    {
        var card = new Card("Downloads", Theme.Accent);
        var queued = jobs.Count(job => job.State is JobState.Queued or JobState.Waiting);
        var problem = jobs.FirstOrDefault(job => job.State is JobState.NeedsAttention or JobState.Failed);
        var running = jobs.FirstOrDefault(job => job.State == JobState.Running);

        if (running is { Progress: { } progress })
        {
            var name = Format.Truncate(Short(running.Title), 12);
            var percent = $"{Math.Clamp(progress.Fraction, 0d, 1d) * 100d:0}%";
            var bar = Math.Max(4, inner - name.Length - percent.Length - 2);

            card.Line(new StyledLine()
                .Add(name + " ", Theme.Cyan, bold: true)
                .Raw(Output.ProgressBar(progress.Fraction, bar), new string(' ', bar))
                .Add(" " + percent, Theme.Text, bold: true));

            if (problem is not null) return card.Line(Problem(problem), Theme.Warning);

            var speed = progress.IsChecking ? "checking" : progress.IsWriting ? "writing" : Format.Rate(progress.BytesPerSecond);
            var eta = $"  {Format.Duration(progress.Eta)}";
            var more = queued > 0 ? $"  +{queued}" : string.Empty;
            if (speed.Length + eta.Length + more.Length + 5 <= inner) eta += " left";

            return card.Line(new StyledLine().Add(speed, Theme.Dim).Add(eta, Theme.Muted).Add(more, Theme.Accent));
        }

        if (problem is not null)
            return card.Line(Problem(problem), problem.State == JobState.Failed ? Theme.Danger : Theme.Warning)
                .Line("open Downloads", Theme.Muted);

        if (jobs.FirstOrDefault(job => job.State == JobState.Waiting) is { } waiting)
            return card.Line($"{waiting.Title} is waiting", Theme.Dim)
                .Line($"another window has {waiting.Blocker?.Build ?? "it"}", Theme.Muted);

        if (running is null && queued > 0 && jobs.Where(job => job.IsActive).All(job => job.IsScheduled))
        {
            var start = jobs.Where(job => job.IsScheduled).Select(job => job.StartAt).Min() ?? DateTime.UtcNow;
            return card.Line($"Starts {StartTime.Describe(start)}", Theme.Cyan)
                .Line($"{queued} queued, {StartTime.Left(start - DateTime.UtcNow)}", Theme.Muted);
        }

        if (running is not null || queued > 0)
            return card.Line("Starting the next one", Theme.Dim)
                .Line(queued > 1 ? $"{queued} queued" : string.Empty, Theme.Muted);

        var paused = jobs.Count(job => job.State == JobState.Paused);
        if (paused > 0)
            return card.Line(paused == 1 ? "1 paused" : $"{paused} paused", Theme.Warning)
                .Line("resume it in Downloads", Theme.Muted);

        var finished = jobs
            .Where(job => job is { State: JobState.Done, Finished: { } at } && DateTime.UtcNow - at < TimeSpan.FromMinutes(30))
            .MaxBy(job => job.Finished);

        if (finished is not null)
            return card.Line(new StyledLine()
                    .Add("✓ ", finished.IsComplete ? Theme.Success : Theme.Warning, bold: true)
                    .Add(finished.Title + (finished.IsComplete ? " is ready" : " has gaps"),
                        finished.IsComplete ? Theme.Success : Theme.Warning))
                .Line(finished.Uefn is not null ? "UEFN is available for it" : "find it in My builds",
                    finished.Uefn is not null ? Theme.Cyan : Theme.Muted);

        return card.Line("Nothing downloading", Theme.Dim).Line("pick a build below", Theme.Muted);
    }

    private static string Short(string title)
    {
        var cut = title.IndexOf("-CL-", StringComparison.Ordinal);
        return cut > 0 ? title[..cut] : title;
    }

    private static string Problem(JobView job) =>
        job.State == JobState.Failed ? $"{job.Title} failed" : $"{job.Title} needs you";

    private Card? Disk(int inner)
    {
        if (_disk is not { } disk) return null;

        var guard = session.Settings.DiskGuardGiB * Gibibyte;
        var used = disk.Total <= 0 ? 0d : 1d - (double)disk.Free / disk.Total;
        var low = used >= 0.9d || (guard > 0 && disk.Free < guard * 2);
        var percent = $"{used * 100d:0}%";
        var bar = Math.Max(4, inner - percent.Length - 1);

        return new Card($"Disk {disk.Name}", low ? Theme.Warning : Theme.BrandMiddle)
            .Line(new StyledLine()
                .Raw(Output.ProgressBar(used, bar), new string(' ', bar))
                .Add(" " + percent, Theme.Text, bold: true))
            .Line(new StyledLine()
                .Add(Format.Bytes(disk.Free), low ? Theme.Warning : Theme.Text, bold: true)
                .Add(" free", Theme.Muted));
    }

    private sealed record LibraryStats(int Count, long Size, int Unfinished, string Newest)
    {
        public static LibraryStats Read(IEnumerable<string> roots, IReadOnlySet<string> active)
        {
            try
            {
                var builds = BuildLibrary.Scan(roots).Where(build => !active.Contains(build.Path)).ToList();
                var newest = builds.MaxBy(build => build.Record.CompletedUtc ?? build.Record.StartedUtc);

                return new LibraryStats(
                    builds.Count,
                    builds.Sum(build => build.Record.InstallSize),
                    builds.Count(build => !build.Record.IsComplete),
                    newest?.Record.DisplayName ?? string.Empty);
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                return new LibraryStats(0, 0, 0, string.Empty);
            }
        }
    }

    private sealed record DiskStats(string Name, long Total, long Free)
    {
        public static DiskStats? Read(string folder)
        {
            try
            {
                var root = Path.GetPathRoot(Path.GetFullPath(folder));
                if (string.IsNullOrEmpty(root)) return null;

                var drive = new DriveInfo(root);
                if (!drive.IsReady) return null;

                return new DiskStats(drive.Name.TrimEnd('\\', '/'), drive.TotalSize, drive.AvailableFreeSpace);
            }
            catch (Exception error) when (error is IOException or ArgumentException or UnauthorizedAccessException)
            {
                return null;
            }
        }
    }
}
