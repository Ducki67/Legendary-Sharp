using System.Diagnostics;
using Legendary_Sharp.Interface;

namespace Legendary_Sharp.Application;

internal sealed class DownloadsScreen(Session session)
{
    private static readonly TimeSpan Refresh = TimeSpan.FromMilliseconds(250);

    private enum JobAction
    {
        Pause,
        Resume,
        CarryOn,
        StartLater,
        StartNow,
        Retry,
        Up,
        Down,
        Result,
        Uefn,
        Report,
        Open,
        Cancel,
        Discard,
        Remove,
        Back
    }

    private const int SpeedSamples = 60;

    private readonly Dictionary<Guid, List<double>> _speeds = [];
    private DateTime _sampled = DateTime.MinValue;

    private Guid? _selected;
    private int _rendered;
    private int _frameTop;
    private int _listTop;
    private int _offset;
    private int _room;
    private int _rows = 12;
    private string _last = string.Empty;
    private bool _background;
    private Outcome _ask;

    public async Task ShowQueuedAsync(DownloadJob? job, CancellationToken cancellation)
    {
        if (job is null)
        {
            ConsoleEx.PauseForKey("Press any key to go back to the menu.");
            return;
        }

        await RunAsync(job.Id, cancellation).ConfigureAwait(false);
    }

    public async Task RunAsync(Guid? focus, CancellationToken cancellation)
    {
        _selected = focus;

        while (true)
        {
            InteractiveShell.Header("Downloads");
            _rendered = 0;
            _last = string.Empty;

            var chosen = Watch(cancellation);

            if (_background)
            {
                _background = false;
                Output.Blank();
                if (Prompt.Ask("Close the window and keep downloading in the background?") != true) continue;

                session.SendToBackground = true;
                return;
            }

            if (_ask == Outcome.Limit)
            {
                AskLimit();
                continue;
            }

            if (chosen is null) return;

            if (_ask == Outcome.Later)
            {
                AskStart(chosen);
                continue;
            }

            await ActAsync(chosen, cancellation).ConfigureAwait(false);
        }
    }

    private JobView? Watch(CancellationToken cancellation)
    {
        _ask = Outcome.Stay;
        using var selection = ConsoleInput.SuspendSelection();
        ConsoleEx.HideCursor();

        try
        {
            while (!cancellation.IsCancellationRequested)
            {
                var jobs = session.Downloads.Snapshot();
                var index = Math.Max(0, jobs.ToList().FindIndex(job => job.Id == _selected));
                if (jobs.Count > 0) _selected = jobs[Math.Min(index, jobs.Count - 1)].Id;

                Render(jobs);

                var deadline = DateTime.UtcNow + Refresh;
                while (DateTime.UtcNow < deadline && !cancellation.IsCancellationRequested)
                {
                    if (!ConsoleEx.TryReadInput(out var input))
                    {
                        ConsoleEx.Rest();
                        continue;
                    }

                    var outcome = Handle(input, jobs);
                    if (outcome == Outcome.Leave) return Erase(null);
                    if (outcome == Outcome.Background)
                    {
                        _background = true;
                        return Erase(null);
                    }
                    if (outcome is Outcome.Limit or Outcome.Later) _ask = outcome;
                    if (outcome == Outcome.Limit) return Erase(null);
                    if (outcome is Outcome.Open or Outcome.Later) return Erase(jobs.FirstOrDefault(job => job.Id == _selected));
                    break;
                }
            }

            return Erase(null);
        }
        finally
        {
            ConsoleEx.ShowCursor();
        }
    }

    private enum Outcome
    {
        Stay,
        Open,
        Leave,
        Background,
        Limit,
        Later
    }

    private Outcome Handle(InputEvent input, IReadOnlyList<JobView> jobs)
    {
        var index = jobs.ToList().FindIndex(job => job.Id == _selected);

        if (!input.IsKey)
        {
            switch (input.Pointer)
            {
                case PointerAction.ScrollUp:
                    Select(jobs, index - input.Steps);
                    return Outcome.Stay;
                case PointerAction.ScrollDown:
                    Select(jobs, index + input.Steps);
                    return Outcome.Stay;
                case PointerAction.Click:
                    var row = input.Row - _frameTop - _listTop;
                    if (row < 0 || row >= Math.Min(_rows, jobs.Count - _offset)) return Outcome.Stay;
                    _selected = jobs[_offset + row].Id;
                    return Outcome.Open;
                default:
                    return Outcome.Stay;
            }
        }

        switch (input.Key.Key)
        {
            case ConsoleKey.Escape:
                return Outcome.Leave;
            case ConsoleKey.UpArrow:
                Select(jobs, index - 1);
                return Outcome.Stay;
            case ConsoleKey.DownArrow:
                Select(jobs, index + 1);
                return Outcome.Stay;
            case ConsoleKey.Home:
                Select(jobs, 0);
                return Outcome.Stay;
            case ConsoleKey.End:
                Select(jobs, jobs.Count - 1);
                return Outcome.Stay;
            case ConsoleKey.Tab:
                Select(jobs, index == jobs.Count - 1 ? 0 : jobs.Count - 1);
                return Outcome.Stay;
            case ConsoleKey.Enter when index >= 0:
                return Outcome.Open;
            case ConsoleKey.Spacebar when index >= 0:
                Toggle(jobs[index]);
                return Outcome.Stay;
            case ConsoleKey.C:
                session.Downloads.ClearFinished();
                return Outcome.Stay;
            case ConsoleKey.L:
                return Outcome.Limit;
            case ConsoleKey.S when index >= 0 && CanStartLater(jobs[index]):
                return Outcome.Later;
            case ConsoleKey.B when input.Key.Modifiers.HasFlag(ConsoleModifiers.Control) && Tray.Supported &&
                                   jobs.Any(job => !job.IsFinished):
                return Outcome.Background;
            default:
                return Outcome.Stay;
        }
    }

    private void Select(IReadOnlyList<JobView> jobs, int index)
    {
        if (jobs.Count == 0) return;
        _selected = jobs[Math.Clamp(index, 0, jobs.Count - 1)].Id;
    }

    private static bool CanStartLater(JobView job) => job.State is not (JobState.Done or JobState.NeedsAttention) &&
        !(job.IsSwitch && job.State == JobState.Cancelled);

    private void AskLimit()
    {
        Output.Blank();
        if (Prompt.Speed("Speed limit", session.Settings.SpeedLimitMiB) is not { } limit) return;

        session.Settings.SpeedLimitMiB = limit;
        session.Settings.Save(session.Paths);
        session.ApplySpeedLimit();
    }

    private void AskStart(JobView job)
    {
        Output.Blank();
        if (DownloadWorkflow.AskStart() is not { } start) return;

        var active = session.Downloads.Snapshot().Where(other => other.IsActive).Select(other => other.Id).ToList();
        List<Guid> ids = [job.Id];

        if (active.Any(id => id != job.Id))
        {
            var all = active.Union(ids).ToList();
            var answer = Prompt.Pick("Start which downloads then?", ["Only this one", $"All {all.Count}"]);
            if (answer is null) return;
            if (answer == 1) ids = all;
        }

        session.Downloads.Schedule(ids, start);
    }

    private void Toggle(JobView job)
    {
        switch (job.State)
        {
            case JobState.Running or JobState.Waiting or JobState.Queued:
                session.Downloads.Pause(job.Id);
                break;
            case JobState.Paused:
                session.Downloads.Resume(job.Id);
                break;
            case JobState.NeedsAttention:
                session.Downloads.CarryOn(job.Id);
                break;
        }
    }

    private JobView? Erase(JobView? result)
    {
        ConsoleEx.Erase(_rendered);
        _rendered = 0;
        _last = string.Empty;
        return result;
    }

    private void Render(IReadOnlyList<JobView> jobs)
    {
        _room = ConsoleEx.RoomFor(_rendered);
        var lines = Frame(jobs);
        var signature = string.Join('\n', lines);
        if (_rendered > 0 && signature == _last && !ConsoleEx.FrameLost) return;

        _last = signature;
        _rendered = ConsoleEx.Repaint(_rendered, lines);
        _frameTop = ConsoleEx.CursorRow() - _rendered;
    }

    private List<string> Frame(IReadOnlyList<JobView> jobs)
    {
        var lines = new List<string> { Title(jobs), string.Empty };

        if (jobs.Count == 0)
        {
            _listTop = lines.Count;
            lines.Add(Output.Indent + Theme.Paint("  Nothing in your downloads yet.", Theme.Muted));
            lines.Add(string.Empty);
            lines.Add(Output.Indent + Theme.Paint("Pick Download a build to add one.   esc back", Theme.Muted));
            return lines;
        }

        var selected = jobs.FirstOrDefault(job => job.Id == _selected) ?? jobs[0];
        Sample(jobs);
        lines.AddRange(Detail(selected, _speeds.GetValueOrDefault(selected.Id),
            session.Http.IsOffline && selected.State == JobState.Running));
        lines.Add(string.Empty);

        _listTop = lines.Count;
        var width = Math.Min(Math.Max(16, jobs.Max(job => job.Title.Length)), Math.Max(16, ConsoleEx.Width / 2 - 10));

        var position = Math.Max(0, jobs.ToList().FindIndex(job => job.Id == selected.Id));
        _rows = Math.Clamp(_room - 1 - lines.Count - 3, 3, 12);
        var rows = Math.Min(_rows, jobs.Count);
        _offset = Math.Clamp(_offset, Math.Max(0, position - rows + 1), position);
        _offset = Math.Clamp(_offset, 0, jobs.Count - rows);

        for (var index = _offset; index < _offset + rows; index++)
            lines.Add(Row(jobs[index], jobs[index].Id == selected.Id, width));

        if (jobs.Count > rows)
            lines.Add(Output.Indent + Theme.Paint($"   {_offset + 1} to {_offset + rows} of {jobs.Count}", Theme.Muted));

        lines.Add(string.Empty);
        var room = ConsoleEx.Width - Output.Indent.Length - 1;
        lines.Add(Output.Indent + Output.KeyHint(Keys(room), room));
        return lines;
    }

    private static string Keys(int width)
    {
        var keys = new List<string> { Hints.Move, "⏎ actions", "space pause", "s start later", "l limit", "c clear done" };
        if (Tray.Supported) keys.Add("ctrl+b background");
        keys.Add("esc back");

        foreach (var optional in new[] { "c clear done", "s start later", "l limit" })
        {
            if (string.Join("   ", keys).Length <= width) break;
            keys.Remove(optional);
        }

        return string.Join("   ", keys);
    }

    private static string Title(IReadOnlyList<JobView> jobs)
    {
        var queued = jobs.Count(job => job.State is JobState.Queued or JobState.Waiting);
        var paused = jobs.Count(job => job.State == JobState.Paused);
        var waiting = jobs.Where(job => job.State is JobState.Queued or JobState.Waiting or JobState.Running)
            .Sum(job => job.Remaining);

        var parts = new List<string>();
        if (queued > 0) parts.Add($"{queued} queued");
        if (paused > 0) parts.Add($"{paused} paused");
        if (waiting > 0) parts.Add($"{Format.Bytes(waiting)} left to download");

        return Output.Heading("Downloads", string.Join("  ·  ", parts));
    }

    private void Sample(IReadOnlyList<JobView> jobs)
    {
        if (DateTime.UtcNow - _sampled < TimeSpan.FromSeconds(1)) return;
        _sampled = DateTime.UtcNow;

        foreach (var job in jobs)
        {
            if (job is not { State: JobState.Running, Progress: { IsWriting: false, IsChecking: false } progress }) continue;

            if (!_speeds.TryGetValue(job.Id, out var samples)) _speeds[job.Id] = samples = [];
            samples.Add(progress.BytesPerSecond);
            if (samples.Count > SpeedSamples) samples.RemoveAt(0);
        }
    }

    private static List<string> Detail(JobView job, IReadOnlyList<double>? speeds, bool offline)
    {
        var width = Math.Min(ConsoleEx.Width - Output.Indent.Length - 1, 110);
        var inner = Card.Inner(1, width);
        var card = new Card(job.Title, job.State == JobState.Running ? Theme.Cyan : Colour(job));

        if (job is { State: JobState.Running, Progress: { } p })
        {
            var easing = p.Easing.Length > 0 ? $", eased off because {p.Easing}" : string.Empty;
            var percent = Format.Percent(p.Fraction);
            var left = $"   {Format.Duration(p.Eta)} left";
            var bar = Math.Max(10, inner - percent.Length - left.Length - 2);

            card.Line(new StyledLine()
                .Raw(Output.ProgressBar(p.Fraction, bar), new string(' ', bar))
                .Add("  " + percent, Theme.Text, bold: true)
                .Add(left, Theme.Muted));
            card.Line(string.Empty, Theme.Text);
            if (p.IsChecking)
            {
                card.Line(Field("Checked", $"{Format.Bytes(p.DownloadedBytes)} of {Format.Bytes(p.TotalDownloadBytes)}", Theme.Text));
                card.Line(Field("Files", $"{Format.Count(p.FilesDone)} of {Format.Count(p.FilesTotal)}", Theme.Text));
                card.Line(Field("Status", "checking every new file before it replaces the old one", Theme.Muted));
                card.Line(Field("Folder", job.Root, Theme.Dim));
                return card.Box(width);
            }

            card.Line(Field("Downloaded", $"{Format.Bytes(p.DownloadedBytes)} of {Format.Bytes(p.TotalDownloadBytes)}" +
                                          $"   at {Format.Rate(p.BytesPerSecond)}" +
                                          (p.SpeedLimit > 0d ? $", limited to {Format.Rate(p.SpeedLimit)}" : string.Empty), Theme.Text));

            if (speeds is { Count: > 1 })
            {
                var peak = $"  peak {Format.Rate(speeds.Max())}";
                var spark = Math.Clamp(inner - 12 - peak.Length, 8, SpeedSamples);
                card.Line(new StyledLine()
                    .Add("Speed".PadRight(12), Theme.Muted)
                    .Raw(Output.Sparkline(speeds, spark), new string(' ', spark))
                    .Add(peak, Theme.Muted));
            }

            card.Line(Field("Files", $"{Format.Count(p.FilesDone)} of {Format.Count(p.FilesTotal)}" +
                                     $"   disk {Format.Rate(p.WriteBytesPerSecond)}", Theme.Text));
            if (p.IsWriting)
                card.Line(Field("Status", "everything is downloaded, writing the last files to disk", Theme.Muted));
            if (job.IsSwitch)
                card.Line(Field("Status", "your current build keeps working until this is done", Theme.Muted));
            card.Line(Field("Workers", $"{p.ActiveWorkers} busy, {p.WorkerLimit} allowed{easing}",
                p.Easing.Length > 0 ? Theme.Warning : Theme.Text));
            if (offline)
                card.Line(Field("Internet", "no connection, it carries on by itself when it is back", Theme.Warning));
        }
        else if (job is { State: JobState.Waiting, Blocker: { } blocker })
        {
            var progress = blocker.StartedUtc is null ? "getting ready" : Format.Percent(blocker.Fraction);
            card.Line(Field("Status", $"waiting for another window, it is downloading {blocker.Build} ({progress})",
                Theme.Muted));
        }
        else if (job is { IsScheduled: true, StartAt: { } start })
        {
            card.Line(Field("Starts", $"{StartTime.Describe(start)}, {StartTime.Left(start - DateTime.UtcNow)}", Theme.Cyan));
            card.Line(Field("Size", job.IsChecking
                ? "everything is downloaded, only the check is left"
                : $"{Format.Bytes(job.Remaining)} to download", Theme.Text));
            card.Line(Field("", Tray.Supported
                ? "The PC stays awake until then. Leave the app open or send it to the background."
                : "Leave the app open until then.", Theme.Muted));
        }
        else
        {
            card.Line(Field("Status", Describe(job), Colour(job)));
            if (job.Message.Length > 0) card.Line(Field("", job.Message, Theme.Dim));
            if (job.Uefn is { } uefn) card.Line(Field("", $"{uefn.Display} is available, open actions to add it", Theme.Cyan));
        }

        card.Line(Field("Folder", job.Root, Theme.Dim));
        return card.Box(width);
    }

    private static StyledLine Field(string key, string value, Color color) =>
        new StyledLine().Add(key.PadRight(12), Theme.Muted).Add(value, color);

    private static string Row(JobView job, bool active, int width)
    {
        var (glyph, color) = Glyph(job);
        var line = new StyledLine()
            .Add(active ? " ❯ " : "   ", Theme.Accent, bold: true)
            .Add(glyph + " ", color)
            .Add(Format.Truncate(job.Title, width).PadRight(width + 3), active ? Theme.Text : Theme.Dim, active)
            .Add(Describe(job), Colour(job));

        line.Pad(Math.Max(24, ConsoleEx.Width - Output.Indent.Length - 3));
        return Output.Indent + line.Build(active ? Theme.Highlight : null);
    }

    private static (string Glyph, Color Color) Glyph(JobView job) => job.State switch
    {
        JobState.Running => ("●", Theme.Accent),
        JobState.Waiting => ("◌", Theme.Muted),
        JobState.Queued => ("○", Theme.Dim),
        JobState.Paused => ("‖", Theme.Warning),
        JobState.NeedsAttention => ("!", Theme.Warning),
        JobState.Done when job.IsComplete => ("✓", Theme.Success),
        JobState.Done => ("!", Theme.Warning),
        JobState.Failed => ("✗", Theme.Danger),
        _ => ("–", Theme.Muted)
    };

    private static Color Colour(JobView job) => job.State switch
    {
        JobState.Running => Theme.Cyan,
        JobState.Queued when job.IsScheduled => Theme.Cyan,
        JobState.NeedsAttention or JobState.Paused => Theme.Warning,
        JobState.Done when job.IsComplete => Theme.Success,
        JobState.Done => Theme.Warning,
        JobState.Failed => Theme.Danger,
        _ => Theme.Muted
    };

    private static string Describe(JobView job) => job.State switch
    {
        JobState.Running => $"{job.Progress?.Activity ?? "downloading"}  {Format.Percent(job.Fraction)}",
        JobState.Waiting => "waiting for another window",
        JobState.Queued when job is { IsScheduled: true, StartAt: { } start } => $"starts {StartTime.Describe(start)}",
        JobState.Queued when job.IsChecking => "queued, only the check is left",
        JobState.Queued => $"queued  {Format.Bytes(job.Remaining)}",
        JobState.Paused when job.IsChecking => "paused while checking the new files",
        JobState.Paused => job.Fraction <= 0d ? "paused" : $"paused at {Format.Percent(job.Fraction)}",
        JobState.NeedsAttention => "needs you, part of it is missing",
        JobState.Done when job.Result is { Failures.Count: > 0 } result =>
            $"done, {Format.Files(result.Failures.Count)} missing",
        JobState.Done => "done",
        JobState.Failed => "failed",
        _ => "cancelled"
    };

    private async Task ActAsync(JobView job, CancellationToken cancellation)
    {
        var actions = Actions(job);

        if (!SelectionList<JobAction>.TryPick(job.Title, actions, out var action)) return;

        switch (action)
        {
            case JobAction.Pause:
                session.Downloads.Pause(job.Id);
                break;
            case JobAction.Resume or JobAction.Retry:
                session.Downloads.Resume(job.Id);
                break;
            case JobAction.StartLater:
                AskStart(job);
                break;
            case JobAction.StartNow:
                session.Downloads.Schedule([job.Id], null);
                break;
            case JobAction.CarryOn:
                session.Downloads.CarryOn(job.Id);
                break;
            case JobAction.Up:
                session.Downloads.Shift(job.Id, -1);
                break;
            case JobAction.Down:
                session.Downloads.Shift(job.Id, 1);
                break;
            case JobAction.Remove:
                session.Downloads.Remove(job.Id);
                break;
            case JobAction.Cancel:
                Output.Blank();
                if (Prompt.Ask($"Stop {job.Title} and take it off the list? What is downloaded stays in the folder.", false) == true)
                    await session.Downloads.CancelAsync(job.Id).ConfigureAwait(false);
                break;
            case JobAction.Discard:
                Output.Blank();
                if (Prompt.Ask(job.IsSwitch
                        ? "Cancel the switch? Your build stays as it is, only what was downloaded for the new version is deleted."
                        : $"Stop {job.Title} and delete the files it created? Files that were already in the folder are kept.", false) != true)
                    break;

                using (Spinner.Start(DownloadManager.DeletingMessage))
                    await session.Downloads.CancelAsync(job.Id, true).ConfigureAwait(false);
                break;
            case JobAction.Report:
                ErrorReport.Copy(ErrorReport.Compose(session.Settings, $"{job.Action} {job.Title}",
                    job.Error.Length > 0 ? job.Error : job.Message, job.Finished?.ToLocalTime()), session.Paths);
                ConsoleEx.PauseForKey("Press any key to go back.");
                break;
            case JobAction.Open:
                OpenFolder(job.Root);
                break;
            case JobAction.Result:
                ShowResult(job);
                break;
            case JobAction.Uefn when job.Uefn is { } release:
                var queued = await UefnWorkflow.InstallAsync(session, job.Root, release, cancellation).ConfigureAwait(false);
                if (queued is not null) _selected = queued.Id;
                else ConsoleEx.PauseForKey("Press any key to go back.");
                break;
        }
    }

    private static List<Choice<JobAction>> Actions(JobView job)
    {
        var actions = new List<Choice<JobAction>>();

        switch (job.State)
        {
            case JobState.Running or JobState.Waiting:
                actions.Add(new(JobAction.Pause, "Pause", "stop for now, it keeps its place and carries on later"));
                break;
            case JobState.Queued:
                if (job.IsScheduled)
                    actions.Add(new(JobAction.StartNow, "Start now", "do not wait, download it as soon as it is its turn"));
                actions.Add(new(JobAction.Up, "Move up", "download it sooner"));
                actions.Add(new(JobAction.Down, "Move down", "download it later"));
                actions.Add(new(JobAction.Pause, "Pause", "skip it until you resume it"));
                break;
            case JobState.Paused:
                actions.Add(new(JobAction.Resume, "Resume", "put it back in the queue"));
                actions.Add(new(JobAction.Up, "Move up", "resume it sooner"));
                actions.Add(new(JobAction.Down, "Move down", "resume it later"));
                break;
            case JobState.NeedsAttention:
                actions.Add(new(JobAction.CarryOn, "Carry on without the missing files", job.IsSwitch
                    ? "replaces your build with one that is missing files"
                    : "download everything Epic still hosts and list the rest"));
                break;
            case JobState.Failed:
                actions.Add(new(JobAction.Retry, "Try again", "carries on from where it stopped"));
                actions.Add(new(JobAction.Report, "Copy an error report", "to paste into Discord or a GitHub issue"));
                break;
            case JobState.Cancelled when !job.IsSwitch:
                actions.Add(new(JobAction.Retry, "Start again", "carries on from what is already in the folder"));
                break;
            case JobState.Done:
                actions.Add(new(JobAction.Result, "Show the result", "files written, speed and anything missing"));
                if (job.Uefn is { } uefn) actions.Add(new(JobAction.Uefn, "Install UEFN", uefn.Display));
                break;
        }

        if (CanStartLater(job))
            actions.Add(new(JobAction.StartLater, job.IsScheduled ? "Change the start time" : "Start later",
                "at a time you pick, like 01:00"));

        actions.Add(new(JobAction.Open, "Open the folder", job.Root));

        if (job.State is JobState.Done or JobState.Failed or JobState.Cancelled)
            actions.Add(new(JobAction.Remove, "Remove from the list", "the files stay where they are"));
        else if (job.IsSwitch)
            actions.Add(new(JobAction.Discard, "Cancel the switch", "your build stays as it is, the new files are deleted"));
        else
        {
            actions.Add(new(JobAction.Cancel, "Cancel", "stop and take it off the list, the files stay"));
            if (job.DiscardAllowed)
                actions.Add(new(JobAction.Discard, "Cancel and delete", "stop and delete the files it created, nothing else"));
        }

        actions.Add(new(JobAction.Back, "Back", string.Empty));
        return actions;
    }

    private static void ShowResult(JobView job)
    {
        if (job.Result is { } result) DownloadWorkflow.Report(result, job.Root);
        else
        {
            Output.Blank();
            Output.Success(job.Message.Length > 0 ? job.Message : "Done.");
        }

        ConsoleEx.PauseForKey("Press any key to go back.");
    }

    private static void OpenFolder(string folder)
    {
        try
        {
            if (Directory.Exists(folder))
            {
                if (OperatingSystem.IsWindows())
                {
                    Process.Start(new ProcessStartInfo("explorer.exe", $"\"{folder}\"") { UseShellExecute = false });
                }
                else
                {
                    var start = new ProcessStartInfo(OperatingSystem.IsMacOS() ? "open" : "xdg-open") { UseShellExecute = false };
                    start.ArgumentList.Add(folder);
                    Process.Start(start);
                }
            }
        }
        catch (Exception error) when (error is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            Output.Blank();
            Output.Pair("Folder", folder);
            ConsoleEx.PauseForKey("Press any key to go back.");
        }
    }
}
