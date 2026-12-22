using System.Diagnostics;

namespace Legendary_Sharp.Application;

internal static class BackgroundMode
{
    public const string Flag = "--background";
    public const string OpenFlag = "--open";

    private const string LockName = @"Local\LegendarySharp.Background";
    private const string TakeOverName = @"Local\LegendarySharp.TakeOver";

    private static readonly TimeSpan Tick = TimeSpan.FromSeconds(2);
    private static readonly TimeSpan IdleExit = TimeSpan.FromMinutes(2);

    private enum Leave
    {
        Done,
        HandOver,
        Quit
    }

    public static bool IsRunning()
    {
        if (!Mutex.TryOpenExisting(LockName, out var existing)) return false;
        existing.Dispose();
        return true;
    }

    public static bool Launch()
    {
        var exe = Environment.ProcessPath;
        if (string.IsNullOrEmpty(exe)) return false;

        try
        {
            Process.Start(new ProcessStartInfo(exe, Flag)
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                WorkingDirectory = AppContext.BaseDirectory
            })?.Dispose();
            return true;
        }
        catch (Exception error) when (error is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            ErrorLog.Write(error, "background launch");
            return false;
        }
    }

    public static bool TakeOver(TimeSpan wait)
    {
        if (!Mutex.TryOpenExisting(LockName, out var existing)) return true;

        using (existing)
        {
            if (OperatingSystem.IsWindows() && EventWaitHandle.TryOpenExisting(TakeOverName, out var signal))
                using (signal)
                    signal.Set();

            try
            {
                if (!existing.WaitOne(wait)) return false;
            }
            catch (AbandonedMutexException)
            {
            }

            existing.ReleaseMutex();
            return true;
        }
    }

    public static async Task<int> RunAsync()
    {
        using var owner = new Mutex(true, LockName, out var created);
        if (!created) return 0;

        SystemPower.Lighten();

        AppPaths paths;
        var leave = Leave.Done;

        using (var signal = new EventWaitHandle(false, EventResetMode.AutoReset, TakeOverName))
        {
            var session = Session.Create();
            paths = session.Paths;
            session.IsBackground = true;
            session.ApplySpeedLimit();
            session.WorkerCap = Math.Clamp(session.Settings.BackgroundWorkers, 1, 64);

            var exit = new TaskCompletionSource<Leave>(TaskCreationOptions.RunContinuationsAsynchronously);

            var companion = new Companion(session, true,
                () =>
                {
                    OpenWindow();
                    exit.TrySetResult(Leave.HandOver);
                },
                () => exit.TrySetResult(Leave.Done),
                () => exit.TrySetResult(Leave.Quit));

            try
            {
                leave = await LoopAsync(session, signal, companion, exit.Task).ConfigureAwait(false);
            }
            catch (Exception error)
            {
                ErrorLog.Write(error, "background");
                leave = Leave.Quit;
            }
            finally
            {
                companion.Dispose();
                session.Dispose();
            }
        }

        if (leave == Leave.HandOver) QueueStore.MarkHandover(paths);
        return 0;
    }

    private static async Task<Leave> LoopAsync(Session session, EventWaitHandle signal, Companion companion, Task<Leave> exit)
    {
        var restore = new QueueRestore(session);
        DateTime? idleSince = null;

        while (true)
        {
            var handed = QueueStore.TakeHandovers(session.Paths, out var claims);

            if (handed.Count > 0)
            {
                await restore.AdoptAsync(handed, CancellationToken.None).ConfigureAwait(false);
                QueueStore.Release(claims);
                idleSince = null;
            }

            if (signal.WaitOne(0)) return Leave.HandOver;
            if (exit.IsCompleted) return await exit.ConfigureAwait(false);

            var unfinished = session.Downloads.Snapshot().Any(job => !job.IsFinished);

            if (unfinished || companion.IsCounting) idleSince = null;
            else if ((idleSince ??= DateTime.UtcNow) + IdleExit < DateTime.UtcNow) return Leave.Done;

            await Task.WhenAny(exit, Task.Delay(Tick)).ConfigureAwait(false);
        }
    }

    private static void OpenWindow()
    {
        var exe = Environment.ProcessPath;
        if (string.IsNullOrEmpty(exe)) return;

        try
        {
            Process.Start(new ProcessStartInfo(exe, OpenFlag)
            {
                UseShellExecute = true,
                WorkingDirectory = AppContext.BaseDirectory
            })?.Dispose();
        }
        catch (Exception error) when (error is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            ErrorLog.Write(error, "background open");
        }
    }
}
