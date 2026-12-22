using Legendary_Sharp.Interface;

namespace Legendary_Sharp.Application;

internal sealed class BackgroundSettingsScreen(Session session)
{
    private enum Field
    {
        TrayIcon,
        Notify,
        When,
        Steps,
        Problems,
        Sound,
        Click,
        Done,
        Workers,
        Speed,
        Test,
        Back
    }

    private static readonly List<(string Name, int[] Steps)> StepChoices =
    [
        ("off", []),
        ("at 50%", [50]),
        ("at 25, 50 and 75%", [25, 50, 75]),
        ("at 25, 50, 75 and 90%", [25, 50, 75, 90])
    ];

    public void Run()
    {
        if (!Tray.Supported)
        {
            Output.Blank();
            Output.Info("The tray icon, notifications and background downloads only work on Windows.");
            ConsoleEx.PauseForKey("Press any key to go back.");
            return;
        }

        var last = Field.TrayIcon;

        while (true)
        {
            InteractiveShell.Header("Settings  ›  Background");
            var settings = session.Settings;

            var choices = new List<Choice<Field>>
            {
                Choice<Field>.Group("Tray"),
                Switch(Field.TrayIcon, "Tray icon", settings.TrayIcon, "next to the clock while the app is open"),
                Choice<Field>.Group("Notifications"),
                Switch(Field.Notify, "Notifications", settings.Notify, "pop-ups when downloads finish"),
                new(Field.When, "Notify when", settings.NotifyWhen == AppSettings.NotifyAll
                    ? "the whole queue is done"
                    : "each build is done"),
                new(Field.Steps, "Also notify", DescribeSteps(settings.NotifyAt)),
                Switch(Field.Problems, "Problems", settings.NotifyProblems, "fails, pauses or needs you"),
                Switch(Field.Sound, "Sound", settings.NotifySound, "plays the Windows sound"),
                new(Field.Click, "Clicking a notification", DescribeClick(settings.NotifyClick)),
                new(Field.Test, "Send a test notification", "see how it looks") { Tint = Theme.Cyan },
                Choice<Field>.Group("Afterwards"),
                new(Field.Done, "When everything is done", DescribeDone(settings.WhenDone))
                {
                    Tint = settings.WhenDone == AppSettings.DoneNothing ? null : Theme.Warning
                },
                Choice<Field>.Group("In the background"),
                new(Field.Workers, "Workers", $"{settings.BackgroundWorkers}, the window uses {settings.Workers}"),
                new(Field.Speed, "Speed limit", settings.BackgroundSpeedLimitMiB is { } limit
                    ? AppSettings.DescribeSpeed(limit)
                    : $"same as the window, {AppSettings.DescribeSpeed(settings.SpeedLimitMiB)}")
                {
                    Tint = settings.BackgroundSpeedLimitMiB > 0d ? Theme.Warning : null
                },
                new(Field.Back, "Back", string.Empty)
            };

            if (!SelectionList<Field>.TryPick("How should it behave?", choices, out var field,
                    $"{Hints.Move}   {Hints.Edit}   esc back", details: Explain, start: value => value == last)) return;

            last = field;

            if (field == Field.Back) return;
            if (!Edit(field, settings)) continue;

            settings.Save(session.Paths);
        }
    }

    private bool Edit(Field field, AppSettings settings)
    {
        switch (field)
        {
            case Field.TrayIcon:
                settings.TrayIcon = !settings.TrayIcon;
                return true;

            case Field.Notify:
                settings.Notify = !settings.Notify;
                return true;

            case Field.When:
                settings.NotifyWhen = settings.NotifyWhen == AppSettings.NotifyAll ? AppSettings.NotifyEach : AppSettings.NotifyAll;
                return true;

            case Field.Steps:
            {
                var options = StepChoices
                    .Select((choice, index) => new Choice<int>(index, choice.Name, index == 0 ? "only when it is done" : "while a build downloads"))
                    .ToList();

                if (!SelectionList<int>.TryPick("Also notify", options, out var picked)) return false;
                settings.NotifyAt = [.. StepChoices[picked].Steps];
                return true;
            }

            case Field.Problems:
                settings.NotifyProblems = !settings.NotifyProblems;
                return true;

            case Field.Sound:
                settings.NotifySound = !settings.NotifySound;
                return true;

            case Field.Click:
            {
                var options = new List<Choice<string>>
                {
                    new(AppSettings.ClickFolder, "Open the build folder", "Explorer opens where it was downloaded"),
                    new(AppSettings.ClickApp, "Open the app", "brings " + AppInfo.Name + " to the front"),
                    new(AppSettings.ClickNothing, "Nothing", "the notification only closes")
                };

                if (!SelectionList<string>.TryPick("Clicking a notification", options, out var picked)) return false;
                settings.NotifyClick = picked;
                return true;
            }

            case Field.Done:
            {
                var options = new List<Choice<string>>
                {
                    new(AppSettings.DoneNothing, "Nothing", "the app stays open"),
                    new(AppSettings.DoneClose, "Close the app", "a few seconds after the last download"),
                    new(AppSettings.DoneSleep, "Put the PC to sleep", "after 60 seconds, click the notification to cancel"),
                    new(AppSettings.DoneShutDown, "Shut the PC down", "after 60 seconds, click the notification to cancel")
                };

                if (!SelectionList<string>.TryPick("When everything is done", options, out var picked)) return false;
                settings.WhenDone = picked;
                return true;
            }

            case Field.Workers:
            {
                var value = Prompt.Number("Workers while downloading in the background", settings.BackgroundWorkers, 1, 64);
                if (value is null) return false;
                settings.BackgroundWorkers = value.Value;
                return true;
            }

            case Field.Speed:
            {
                var options = new List<Choice<int>>
                {
                    new(0, "Same as the window", AppSettings.DescribeSpeed(settings.SpeedLimitMiB)),
                    new(1, "Its own limit", "pick a speed for the background"),
                    new(2, "No limit", "full speed while the window is closed")
                };

                if (!SelectionList<int>.TryPick("Speed limit in the background", options, out var picked)) return false;

                if (picked == 1)
                {
                    var value = Prompt.Speed("Speed limit in the background",
                        settings.BackgroundSpeedLimitMiB is > 0d and var current ? current : 10d);
                    if (value is null) return false;
                    settings.BackgroundSpeedLimitMiB = value.Value;
                }
                else settings.BackgroundSpeedLimitMiB = picked == 0 ? null : 0d;

                return true;
            }

            case Field.Test:
                Companion.Test(settings);
                Output.Blank();
                Output.Success("Sent. It shows in the corner and stays in the notification centre.");
                ConsoleEx.PauseForKey("Press any key to continue.");
                return false;

            default:
                return false;
        }
    }

    private static string DescribeSteps(List<int> steps) =>
        steps.Count == 0 ? "off" : "at " + string.Join(", ", steps.Order()) + "%";

    private static string DescribeClick(string click) => click switch
    {
        AppSettings.ClickApp => "opens the app",
        AppSettings.ClickNothing => "does nothing",
        _ => "opens the build folder"
    };

    private static Choice<Field> Switch(Field field, string label, bool on, string note) =>
        new(field, label, on ? $"● on    {note}" : "○ off") { Tint = on ? Theme.Success : Theme.Muted };

    private static string? Explain(Field field) => field switch
    {
        Field.TrayIcon => "Keeps the icon next to the clock while the window is open. Hover it to see the queue, click it to come back. It always shows while downloading in the background.",
        Field.Notify => "Pop-ups when a build is ready. They wait while you play a game fullscreen and show once you are back.",
        Field.When => "Get one pop-up per build, or a single one when the whole queue is finished.",
        Field.Steps => "Extra pop-ups as a download passes these percentages.",
        Field.Problems => "A pop-up when a download fails, is paused by the disk guard or needs you to decide something.",
        Field.Sound => "Plays the normal Windows notification sound with each pop-up.",
        Field.Click => "What happens when you click a pop-up.",
        Field.Test => "Shows a sample pop-up right now so you can see where it appears.",
        Field.Done => "Close the app, sleep or shut down once every download is finished. Sleep and shut down wait 60 seconds first, click the pop-up to cancel.",
        Field.Workers => "Fewer workers while downloading in the background keeps the PC smooth. Press ctrl+b with downloads running to send them there.",
        Field.Speed => "A separate speed limit for when the window is closed, so downloads never get in the way of what you are doing.",
        _ => null
    };

    public static string DescribeDone(string done) => done switch
    {
        AppSettings.DoneClose => "closes the app",
        AppSettings.DoneSleep => "puts the PC to sleep",
        AppSettings.DoneShutDown => "shuts the PC down",
        _ => "nothing"
    };
}
