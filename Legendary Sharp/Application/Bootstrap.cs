using Legendary_Sharp.Interface;

namespace Legendary_Sharp.Application;

internal static class Bootstrap
{
    private static void CloseFromTray()
    {
        ConsoleEx.LeaveAppScreen();
        ConsoleEx.ShowCursor();
        ConsoleInput.Restore();
        Output.Line(Theme.Paint("Every download is done, so " + AppInfo.Name + " closed itself.", Theme.Cyan));
        Environment.Exit(0);
    }

    public static async Task<int> RunAsync(string[] args)
    {
        ConsoleEx.Initialise();

        Console.CancelKeyPress += (_, eventArgs) =>
        {
            eventArgs.Cancel = true;
            Interrupt.Signal();
        };

        if (args is [BackgroundMode.Flag]) return await BackgroundMode.RunAsync().ConfigureAwait(false);

        var fromTray = args is [BackgroundMode.OpenFlag];
        if (fromTray) args = [];

        if (args.Length > 0) return await CommandLine.RunAsync(args).ConfigureAwait(false);

        try
        {
            Console.Title = AppInfo.Name;
        }
        catch (IOException)
        {
        }

        if (!ConsoleEx.IsInteractive)
        {
            Logo.Render(AppInfo.Tagline);
            Output.Blank();
            Output.Warn($"The menu needs a real console window. Scripts can use commands, see {AppInfo.Command} --help.");
            Output.Hint("Double click the exe, or run it from Terminal, PowerShell or cmd.");
            Output.Blank();
            return CommandLine.UsageError;
        }

        ConsoleEx.EnterAppScreen();

        try
        {
            using var session = Session.Create();
            using var companion = new Companion(session, false, Tray.FocusConsole, CloseFromTray);
            ConsoleEx.Overlay = () => companion.Pending;
            ConsoleEx.ApplyPointer(session.Settings.Pointer);
            Updater.CleanUp(session.Paths);

            var shell = new InteractiveShell(session, fromTray);
            var code = await shell.RunAsync().ConfigureAwait(false);

            if (session.SendToBackground)
            {
                companion.Dispose();
                session.Dispose();
                QueueStore.MarkHandover(session.Paths);
                if (!BackgroundMode.IsRunning()) BackgroundMode.Launch();
            }

            ConsoleEx.LeaveAppScreen();
            if (shell.Farewell is { } farewell) Output.Line(Theme.Paint(farewell, Theme.Cyan));
            Output.Line(Theme.Paint("Thanks for using " + AppInfo.Name + " v" + AppInfo.Label + ", made by " + AppInfo.Author + ".", Theme.Muted));
            Output.Line(Theme.Paint(AppInfo.Repository, Theme.Dim));
            return code;
        }
        catch (OperationCanceledException)
        {
            ConsoleEx.LeaveAppScreen();
            Output.Warn("Cancelled.");
            return 130;
        }
        catch (Exception error)
        {
            ConsoleEx.LeaveAppScreen();
            Output.Blank();
            Output.Error(error.Message);
            if (ErrorLog.Write(error, "startup") is { } log) Output.Hint($"Details were saved to {log}");

            if (Environment.GetEnvironmentVariable("LGS_DEBUG") is not null)
                Output.Detail(error.ToString());

            ConsoleEx.PauseForKey("Press any key to close.");
            return 1;
        }
        finally
        {
            ConsoleEx.LeaveAppScreen();
            ConsoleEx.ShowCursor();
            ConsoleInput.Restore();
        }
    }
}
