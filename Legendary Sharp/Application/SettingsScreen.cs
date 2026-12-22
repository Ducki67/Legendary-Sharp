using Legendary_Sharp.Fortnite;
using Legendary_Sharp.Interface;

namespace Legendary_Sharp.Application;

internal sealed class SettingsScreen(Session session)
{
    private enum Field
    {
        InstallRoot,
        LibraryFolders,
        Workers,
        Speed,
        Memory,
        Preset,
        CatalogAge,
        OfferUefn,
        EaseOff,
        Background,
        DiskGuard,
        Animation,
        Mouse,
        Report,
        Reset,
        Back
    }

    public void Run()
    {
        var last = Field.InstallRoot;

        while (true)
        {
            InteractiveShell.Header("Settings");
            var settings = session.Settings;
            var problem = ErrorLog.Last(session.Paths);

            var choices = new List<Choice<Field>>
            {
                Choice<Field>.Group("Where builds go"),
                new(Field.InstallRoot, "Install folder",
                    settings.EffectiveInstallRoot + (settings.UsesDefaultInstallRoot ? "   default" : string.Empty)),
                new(Field.LibraryFolders, "Build folders", settings.LibraryRoots.Count switch
                {
                    0 => "none",
                    1 => settings.LibraryRoots[0],
                    var count => $"{count} folders"
                }),
                Choice<Field>.Group("Downloading"),
                new(Field.Workers, "Parallel workers", settings.Workers.ToString()),
                new(Field.Speed, "Speed limit", AppSettings.DescribeSpeed(settings.SpeedLimitMiB))
                {
                    Tint = settings.SpeedLimitMiB > 0d ? Theme.Warning : null
                },
                new(Field.Memory, "Memory budget", $"{settings.CacheBudgetMiB} MiB"),
                new(Field.Preset, "Default preset", Describe(settings.Preset)),
                Switch(Field.EaseOff, "Ease off when busy", settings.EaseOff, "fewer workers while you play"),
                Switch(Field.DiskGuard, "Disk guard", settings.DiskGuardGiB > 0, $"pauses under {settings.DiskGuardGiB} GiB free"),
                Switch(Field.OfferUefn, "Offer UEFN", settings.OfferUefn, "after a matching download"),
                Choice<Field>.Group("Background"),
                new(Field.Background, "Background and notifications", DescribeBackground(settings))
                {
                    Tint = DescribeBackground(settings) == "off" ? null : Theme.Success
                },
                Choice<Field>.Group("Look and feel"),
                Switch(Field.Animation, "Logo animation", settings.StartAnimation, "at start"),
                new(Field.Mouse, "Mouse and scrolling", DescribePointer(settings)),
                Choice<Field>.Group("Advanced"),
                new(Field.CatalogAge, "Release index max age", $"{settings.CatalogMaxAgeHours} hours"),
                new(Field.Report, "Copy the last error", problem is null
                    ? "nothing has gone wrong yet"
                    : $"{problem.When:yyyy-MM-dd HH:mm}   {ErrorReport.Clean(problem.Context)}", problem is not null),
                new(Field.Reset, "Reset to defaults", "restore every setting") { Tint = Theme.Warning },
                new(Field.Back, "Back", string.Empty)
            };

            if (!SelectionList<Field>.TryPick("What would you like to change?", choices, out var field,
                    $"{Hints.Move}   {Hints.Edit}   type to filter   esc back", details: Explain, start: value => value == last)) return;

            last = field;

            if (field == Field.Back) return;
            if (!Edit(field, settings)) continue;

            settings.Save(session.Paths);
            session.ApplySpeedLimit();
        }
    }

    private bool Edit(Field field, AppSettings settings)
    {
        switch (field)
        {
            case Field.InstallRoot:
            {
                var value = Prompt.Path("Install root", settings.EffectiveInstallRoot);

                if (value is null) return false;
                settings.InstallRoot = value;
                return true;
            }

            case Field.LibraryFolders:
                return EditLibrary(settings, session.Paths);

            case Field.Workers:
            {
                var value = Prompt.Number("Parallel workers", settings.Workers, 1, 64);
                if (value is null) return false;
                settings.Workers = value.Value;
                return true;
            }

            case Field.Speed:
            {
                var value = Prompt.Speed("Speed limit", settings.SpeedLimitMiB);
                if (value is null) return false;
                settings.SpeedLimitMiB = value.Value;
                return true;
            }

            case Field.Memory:
            {
                var value = Prompt.Number("Memory budget in MiB", settings.CacheBudgetMiB, 64, 16384);
                if (value is null) return false;
                settings.CacheBudgetMiB = value.Value;
                return true;
            }

            case Field.Preset:
            {
                var presets = TagPresets.All
                    .Select(preset => new Choice<string>(preset.Key, preset.Name, preset.Description))
                    .ToList();

                if (!SelectionList<string>.TryPick("Default install preset", presets, out var chosen)) return false;
                settings.Preset = chosen;
                return true;
            }

            case Field.CatalogAge:
            {
                var value = Prompt.Number("Refresh the release index after how many hours",
                    settings.CatalogMaxAgeHours, 1, 720);

                if (value is null) return false;
                settings.CatalogMaxAgeHours = value.Value;
                return true;
            }

            case Field.OfferUefn:
                settings.OfferUefn = !settings.OfferUefn;
                return true;

            case Field.EaseOff:
                settings.EaseOff = !settings.EaseOff;
                return true;

            case Field.Animation:
                settings.StartAnimation = !settings.StartAnimation;
                return true;

            case Field.Background:
                new BackgroundSettingsScreen(session).Run();
                return false;

            case Field.DiskGuard:
            {
                var value = Prompt.Number("Pause downloads when less than this many GiB are free, 0 turns it off",
                    settings.DiskGuardGiB, 0, 1024);
                if (value is null) return false;
                settings.DiskGuardGiB = value.Value;
                return true;
            }

            case Field.Mouse:
            {
                var modes = new List<Choice<PointerMode>>
                {
                    new(PointerMode.Full, "Scroll and click",
                        "the wheel moves the highlight and a left click picks the row"),
                    new(PointerMode.Scroll, "Scroll only",
                        "the wheel moves the highlight, clicks are ignored"),
                    new(PointerMode.Off, "Arrow keys only",
                        "no mouse, and the console keeps its own text selection")
                };

                if (!SelectionList<PointerMode>.TryPick("Mouse and scrolling", modes, out var mode,
                        $"{Hints.Move}   {Hints.Choose}   esc back")) return false;

                settings.Mouse = AppSettings.NameOf(mode);
                ConsoleEx.ApplyPointer(mode);
                return true;
            }

            case Field.Report:
                if (ErrorLog.Last(session.Paths) is { } last)
                {
                    ErrorReport.Copy(ErrorReport.Compose(settings, last.Context, last.Details, last.When), session.Paths);
                    ConsoleEx.PauseForKey("Press any key to go back.");
                }
                return false;

            case Field.Reset:
            {
                if (Prompt.Ask("Reset every setting to its default?", false) != true) return false;

                settings.ResetToDefaults();
                settings.Save(session.Paths);
                session.ApplySpeedLimit();
                ConsoleEx.ApplyPointer(settings.Pointer);

                Output.Blank();
                Output.Success("Settings reset.");
                ConsoleEx.PauseForKey("Press any key to continue.");
                return false;
            }

            default:
                return false;
        }
    }

    private static bool EditLibrary(AppSettings settings, AppPaths paths)
    {
        var actions = new List<Choice<int>> { new(0, "Add a folder", "scanned for builds, also ones not downloaded by " + AppInfo.Name) };

        actions.AddRange(settings.LibraryRoots
            .Select((root, index) => new Choice<int>(index + 1, "Remove", root)));

        if (!SelectionList<int>.TryPick("Build folders", actions, out var action)) return false;

        if (action == 0)
        {
            var added = Prompt.Path("Folder to scan", mustExist: true);
            if (added is null) return false;
            if (settings.TryAddLibrary(added, paths, out var error)) return true;

            Output.Blank();
            Output.Error(error);
            ConsoleEx.PauseForKey("Press any key to continue.");
            return false;
        }

        settings.LibraryRoots.RemoveAt(action - 1);
        return true;
    }

    private static Choice<Field> Switch(Field field, string label, bool on, string note) =>
        new(field, label, on ? $"● on    {note}" : "○ off") { Tint = on ? Theme.Success : Theme.Muted };

    private static string? Explain(Field field) => field switch
    {
        Field.InstallRoot => "New builds go into a folder named after the version inside this one. Builds you already have stay where they are.",
        Field.LibraryFolders => "Extra folders to look in for builds you got somewhere else. They show up in My builds and can be added from there.",
        Field.Workers => "How many chunks download at the same time. More is faster on a good connection, fewer is lighter on the PC.",
        Field.Speed => "Keeps downloads under this speed so the rest of your internet stays usable. Works right away, also on a running download. Background downloads can have their own.",
        Field.Memory => "How much memory is used to keep chunks that more than one file needs, so they are not downloaded twice.",
        Field.Preset => "Which parts of a build are picked by default when you download one. You can still change them every time.",
        Field.EaseOff => "Uses fewer workers while a game is running or the PC is busy, then speeds back up.",
        Field.DiskGuard => "Pauses a download before the drive fills up. Free some space, then resume it from Downloads.",
        Field.OfferUefn => "After a build finishes, asks if you want the matching UEFN release too.",
        Field.Background => "Tray icon, pop-up notifications, what happens when everything is done, and downloading with the window closed (ctrl+b).",
        Field.Animation => "The logo sweeps in when the app starts. Any key skips it.",
        Field.Mouse => "Scroll the lists with the mouse wheel and click to pick, or stick to the keyboard.",
        Field.CatalogAge => "How old the list of known builds can get before it is downloaded again.",
        Field.Report => "Copies the last thing that went wrong, ready to paste into Discord or a GitHub issue. Your username and PC name are left out.",
        Field.Reset => "Puts every setting back to how it was on a fresh install. Your builds are not touched.",
        _ => null
    };

    private static string DescribeBackground(AppSettings settings)
    {
        if (!Tray.Supported) return "only on Windows";

        var parts = new List<string>();
        if (settings.TrayIcon) parts.Add("tray icon");
        if (settings.Notify) parts.Add("notifications");
        if (settings.WhenDone != AppSettings.DoneNothing) parts.Add(BackgroundSettingsScreen.DescribeDone(settings.WhenDone));
        return parts.Count == 0 ? "off" : string.Join(", ", parts);
    }

    private static string Describe(string key) => TagPresets.Find(key)?.Name ?? key;

    private static string DescribePointer(AppSettings settings) => settings.Pointer switch
    {
        PointerMode.Off => "arrow keys only",
        _ when !ConsoleInput.ScrollAvailable => "this console has no mouse support",
        PointerMode.Scroll => "scroll to move, arrows and enter to pick",
        _ => "scroll to move, click to pick"
    };
}
