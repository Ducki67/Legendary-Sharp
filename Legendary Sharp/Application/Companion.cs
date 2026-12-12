using System.Diagnostics;
using Legendary_Sharp.Interface;

namespace Legendary_Sharp.Application;

internal sealed class Companion : IDisposable
{
    private const string GameProcess = "FortniteClient-Win64-Shipping";

    private static readonly TimeSpan Tick = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan Countdown = TimeSpan.FromSeconds(60);
    private const long LingerMilliseconds = 20000;

    private static long _notifiedAt = -LingerMilliseconds;

    private readonly Session _session;
    private readonly bool _background;
    private readonly Action _open;
    private readonly Action? _quit;
    private readonly Action _close;
    private readonly Lock _gate = new();
    private readonly CancellationTokenSource _stop = new();
    private readonly Dictionary<Guid, Seen> _seen = [];
    private readonly List<Note> _held = [];
    private readonly Task _loop;

    private string? _clickFolder;
    private CancellationTokenSource? _countdown;
    private bool _wasBusy;
    private int _finished;
    private long _finishedBytes;
    private string? _finishedRoot;
    private bool _offlineTold;
    private int _ticks;
    private bool _gameRunning;
    private int _disposed;

    public Companion(Session session, bool background, Action open, Action close, Action? quit = null)
    {
        _session = session;
        _background = background;
        _open = open;
        _close = close;
        _quit = quit;

        if (Tray.Supported)
        {
            Tray.Clicked += _open;
            Tray.NotificationClicked += NotificationClicked;
            Tray.Menu = BuildMenu;
        }

        _loop = Task.Run(RunAsync);
    }

    public bool IsCounting
    {
        get
        {
            lock (_gate) return _countdown is not null;
        }
    }

    private sealed class Seen
    {
        public JobState State;
        public int Percent;
        public string Message = string.Empty;
    }

    private sealed record Note(string Title, string Text, string? Folder);

    public static void Test(AppSettings settings)
    {
        Interlocked.Exchange(ref _notifiedAt, Environment.TickCount64);
        Tray.Notify(AppInfo.Name, "Notifications work. This is how a finished build will look.", settings.NotifySound);
    }

    private async Task RunAsync()
    {
        using var ticker = new PeriodicTimer(Tick);

        try
        {
            do
            {
                try
                {
                    Step();
                }
                catch (Exception error)
                {
                    ErrorLog.Write(error, "tray");
                }
            } while (await ticker.WaitForNextTickAsync(_stop.Token).ConfigureAwait(false));
        }
        catch (OperationCanceledException)
        {
        }
    }

    private void Step()
    {
        var settings = _session.Settings;
        var jobs = _session.Downloads.Snapshot();
        var busy = jobs.Any(job => job.IsActive);

        SystemPower.KeepAwake(busy);

        if (_ticks++ % 5 == 0) _gameRunning = settings.Notify && GameRunning();

        Watch(jobs, settings);

        if (busy != _wasBusy)
        {
            if (!busy) Drained(settings);
            _wasBusy = busy;
        }

        Flush(settings);

        bool counting;
        lock (_gate) counting = _countdown is not null;

        var wanted = Tray.Supported &&
                     (_background || settings.TrayIcon || counting || (settings.Notify && (busy || _held.Count > 0)) ||
                      Environment.TickCount64 - Interlocked.Read(ref _notifiedAt) < LingerMilliseconds);

        if (wanted) Tray.Show(Tip(jobs));
        else Tray.Hide();
    }

    private void Watch(IReadOnlyList<JobView> jobs, AppSettings settings)
    {
        foreach (var job in jobs)
        {
            var percent = (int)Math.Floor(job.Fraction * 100d);

            if (!_seen.TryGetValue(job.Id, out var seen))
            {
                _seen[job.Id] = new Seen { State = job.State, Percent = percent, Message = job.Message };
                continue;
            }

            if (job.State != seen.State)
            {
                switch (job.State)
                {
                    case JobState.Done:
                        _finished++;
                        _finishedBytes += job.DownloadSize;
                        _finishedRoot = job.Root;
                        if (settings.NotifyWhen == AppSettings.NotifyEach)
                            Post(settings, $"{job.Title} is ready", job.IsComplete
                                ? $"Finished downloading into {job.Root}"
                                : $"Done, but {job.Message.ToLowerInvariant().TrimEnd('.')}.", job.Root);
                        break;
                    case JobState.Failed when settings.NotifyProblems:
                        Post(settings, $"{job.Title} stopped", job.Message.Length > 0 ? job.Message : "The download failed.", job.Root);
                        break;
                    case JobState.NeedsAttention when settings.NotifyProblems:
                        Post(settings, $"{job.Title} needs you", "Part of it is missing from Epic's CDN. Open the app to carry on.", null);
                        break;
                }
            }

            if (job.State == JobState.Paused && job.Message != seen.Message &&
                job.Message.StartsWith(DownloadManager.DiskGuardNote, StringComparison.Ordinal) && settings.NotifyProblems)
                Post(settings, $"{job.Title} paused", job.Message, null);

            if (job.State == JobState.Running && settings.NotifyAt.Count > 0)
            {
                var crossed = settings.NotifyAt.Where(step => step > seen.Percent && step <= percent && step < 100).DefaultIfEmpty(0).Max();
                if (crossed > 0 && job.Progress is { } progress)
                    Post(settings, $"{job.Title} is at {crossed}%",
                        $"{Format.Duration(progress.Eta)} left at {Format.Rate(progress.BytesPerSecond)}", job.Root);
            }

            seen.State = job.State;
            seen.Percent = Math.Max(seen.Percent, percent);
            seen.Message = job.Message;
        }

        foreach (var gone in _seen.Keys.Where(id => jobs.All(job => job.Id != id)).ToList()) _seen.Remove(gone);

        var offline = _session.Http.IsOffline;
        if (offline && !_offlineTold && settings.NotifyProblems)
            Post(settings, "Waiting for the internet", "Downloads carry on by themselves when the connection is back.", null);
        _offlineTold = offline;
    }

    private void Drained(AppSettings settings)
    {
        if (_finished == 0) return;

        if (settings.NotifyWhen == AppSettings.NotifyAll)
            Post(settings, _finished == 1 ? "Your download is done" : "All downloads are done",
                $"{_finished} {(_finished == 1 ? "build" : "builds")}, {Format.Bytes(_finishedBytes)} downloaded",
                _finished == 1 ? _finishedRoot : settings.EffectiveInstallRoot);

        _finished = 0;
        _finishedBytes = 0;
        _finishedRoot = null;

        switch (settings.WhenDone)
        {
            case AppSettings.DoneClose:
                Task.Run(async () =>
                {
                    await Task.Delay(TimeSpan.FromSeconds(5)).ConfigureAwait(false);
                    _close();
                });
                break;
            case AppSettings.DoneSleep:
                StartCountdown(settings, "Going to sleep in 60 seconds", SystemPower.Sleep);
                break;
            case AppSettings.DoneShutDown:
                StartCountdown(settings, "Shutting down in 60 seconds", SystemPower.ShutDown);
                break;
        }
    }

    private void StartCountdown(AppSettings settings, string title, Action action)
    {
        var countdown = new CancellationTokenSource();

        lock (_gate)
        {
            _countdown?.Cancel();
            _countdown = countdown;
        }

        Tray.Show(title);
        Tray.Notify(title, "Every download is done. Click here to cancel.", settings.NotifySound);

        Task.Run(async () =>
        {
            try
            {
                await Task.Delay(Countdown, countdown.Token).ConfigureAwait(false);
                action();
            }
            catch (OperationCanceledException)
            {
            }
            finally
            {
                lock (_gate)
                    if (ReferenceEquals(_countdown, countdown))
                        _countdown = null;
                countdown.Dispose();
            }
        });
    }

    private void Post(AppSettings settings, string title, string text, string? folder)
    {
        if (!settings.Notify || !Tray.Supported) return;

        var note = new Note(title, text, folder);

        if (_gameRunning || Tray.UserIsBusy())
        {
            _held.Add(note);
            return;
        }

        Show(settings, note);
    }

    private void Flush(AppSettings settings)
    {
        if (_held.Count == 0 || _gameRunning || Tray.UserIsBusy()) return;

        if (_held.Count == 1) Show(settings, _held[0]);
        else
            Show(settings, new Note($"{_held.Count} updates while you were busy",
                string.Join(" · ", _held.Select(note => note.Title)), _held[^1].Folder));

        _held.Clear();
    }

    private void Show(AppSettings settings, Note note)
    {
        lock (_gate) _clickFolder = note.Folder;
        Interlocked.Exchange(ref _notifiedAt, Environment.TickCount64);
        Tray.Notify(note.Title, note.Text, settings.NotifySound);
    }

    private void NotificationClicked()
    {
        string? folder;

        lock (_gate)
        {
            if (_countdown is { } countdown)
            {
                countdown.Cancel();
                _countdown = null;
                Tray.Notify("Cancelled", "The PC stays on.", false);
                return;
            }

            folder = _clickFolder;
        }

        switch (_session.Settings.NotifyClick)
        {
            case AppSettings.ClickFolder:
                OpenFolder(folder ?? _session.Settings.EffectiveInstallRoot);
                break;
            case AppSettings.ClickApp:
                _open();
                break;
        }
    }

    private IReadOnlyList<TrayItem> BuildMenu()
    {
        var jobs = _session.Downloads.Snapshot();
        var active = jobs.Where(job => job.IsActive).ToList();
        var paused = jobs.Where(job => job.State == JobState.Paused).ToList();

        var items = new List<TrayItem> { new("Open " + AppInfo.Name, _open) };

        if (active.Count > 0)
            items.Add(new("Pause all", () =>
            {
                foreach (var job in active) _session.Downloads.Pause(job.Id);
            }));
        else if (paused.Count > 0)
            items.Add(new("Resume all", () =>
            {
                foreach (var job in paused) _session.Downloads.Resume(job.Id);
            }));

        items.Add(new("Open the builds folder", () => OpenFolder(_session.Settings.EffectiveInstallRoot)));

        if (_quit is not null)
        {
            items.Add(TrayItem.Separator);
            items.Add(new("Stop and quit", _quit));
        }

        return items;
    }

    private string Tip(IReadOnlyList<JobView> jobs)
    {
        var lines = new List<string> { AppInfo.Name + (_background ? " (background)" : string.Empty) };

        var running = jobs.FirstOrDefault(job => job.State == JobState.Running);
        if (running is { Progress: { } progress })
            lines.Add($"{running.Title}  {Format.Percent(running.Fraction)} · {Format.Rate(progress.BytesPerSecond)}");
        else if (running is not null)
            lines.Add($"{running.Title}  getting ready");

        if (_session.Http.IsOffline) lines.Add("Waiting for the internet");

        var queued = jobs.Count(job => job.State is JobState.Queued or JobState.Waiting);
        var paused = jobs.Count(job => job.State == JobState.Paused);
        var parts = new List<string>();
        if (queued > 0) parts.Add($"{queued} queued");
        if (paused > 0) parts.Add($"{paused} paused");
        if (parts.Count > 0) lines.Add(string.Join(", ", parts));

        if (lines.Count == 1) lines.Add("Nothing downloading");
        return string.Join('\n', lines);
    }

    private static bool GameRunning()
    {
        try
        {
            var found = Process.GetProcessesByName(GameProcess);
            foreach (var process in found) process.Dispose();
            return found.Length > 0;
        }
        catch (InvalidOperationException)
        {
            return false;
        }
    }

    public static void OpenFolder(string folder)
    {
        if (!Directory.Exists(folder) || !OperatingSystem.IsWindows()) return;

        try
        {
            Process.Start(new ProcessStartInfo("explorer.exe", $"\"{folder}\"") { UseShellExecute = false })?.Dispose();
        }
        catch (Exception error) when (error is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
        }
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) == 1) return;

        _stop.Cancel();

        try
        {
            _loop.Wait(TimeSpan.FromSeconds(2));
        }
        catch (AggregateException)
        {
        }

        if (Tray.Supported)
        {
            Tray.Clicked -= _open;
            Tray.NotificationClicked -= NotificationClicked;
            Tray.Menu = null;
        }

        Tray.Hide();
        SystemPower.KeepAwake(false);
        _stop.Dispose();
    }
}
