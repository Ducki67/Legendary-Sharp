using Legendary_Sharp.Downloader.Manifest;
using Legendary_Sharp.Fortnite;
using Legendary_Sharp.Interface;

namespace Legendary_Sharp.Application;

internal sealed class InteractiveShell(Session session, bool fromTray = false)
{
    private const string VerifiedOnly = "confirmed";
    private const string UefnOnly = "uefn";

    private readonly string? _here = LaunchFolder.Detect();

    private readonly Task<string?> _update = UpdateCheck.StartAsync(session);

    private readonly Dashboard _dashboard = new(session);

    public string? Farewell { get; private set; }

    private enum MainAction
    {
        Update,
        Download,
        Downloads,
        Library,
        Browse,
        Settings,
        Background,
        Quit
    }

    public async Task<int> RunAsync()
    {
        if (session.Settings.StartAnimation && !fromTray) Logo.Intro();

        if (BackgroundMode.IsRunning() && (fromTray || AskBringOver()))
        {
            bool moved;
            using (Spinner.Start("Bringing your downloads over from the background"))
                moved = await Task.Run(() => BackgroundMode.TakeOver(TimeSpan.FromSeconds(30))).ConfigureAwait(false);

            if (!moved)
            {
                Output.Warn("The background downloads did not stop in time, they keep going there.");
                ConsoleEx.PauseForKey("Press any key to continue.");
            }
        }

        try
        {
            await new QueueRestore(session).RunAsync(Interrupt.Begin()).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
        }

        WhatsNew.ShowOnce(session);

        var jump = _here is not null;

        while (true)
        {
            if (session.SendToBackground)
            {
                Farewell = "Your downloads carry on in the background. Look for the icon next to the clock.";
                return 0;
            }

            Header();

            var action = MainAction.Download;
            if (!jump && !PickMain(out action))
            {
                if (ConfirmQuit()) return 0;
                continue;
            }

            jump = false;
            var cancellation = Interrupt.Begin();

            try
            {
                switch (action)
                {
                    case MainAction.Update:
                        if (await UpdateAsync(cancellation).ConfigureAwait(false)) return 0;
                        break;
                    case MainAction.Download:
                        await DownloadAsync(cancellation).ConfigureAwait(false);
                        break;
                    case MainAction.Downloads:
                        await new DownloadsScreen(session).RunAsync(null, cancellation).ConfigureAwait(false);
                        break;
                    case MainAction.Library:
                        await new LibraryScreen(session).RunAsync(cancellation).ConfigureAwait(false);
                        break;
                    case MainAction.Browse:
                        await new BrowseScreen(session, DownloadEntryAsync).RunAsync(cancellation).ConfigureAwait(false);
                        break;
                    case MainAction.Settings:
                        Settings();
                        break;
                    case MainAction.Background:
                        Output.Blank();
                        if (Prompt.Ask("Close the window and keep downloading in the background?") == true)
                            session.SendToBackground = true;
                        break;
                }
            }
            catch (OperationCanceledException)
            {
                Output.Blank();
                Output.Warn("Cancelled.");
                ConsoleEx.PauseForKey("Press any key to go back.");
            }
            catch (Exception error)
            {
                Output.Blank();
                Output.Error(error.Message);
                if (ErrorLog.Write(error, action.ToString()) is { } log) Output.Hint($"Details were saved to {log}");
                ErrorReport.Offer(session, action.ToString(), error, "any other key goes back");
            }
        }
    }

    private static bool AskBringOver()
    {
        Header();
        Output.Section("Background downloads");
        Output.Info("Some downloads are running in the background.");
        Output.Blank();
        return Prompt.Ask("Bring them here?") == true;
    }

    public static void Header(string place) => ConsoleEx.Screen(() => Place(place));

    public static IReadOnlyList<string> Place(string place)
    {
        var width = Math.Min(ConsoleEx.Width - Output.Indent.Length - 1, 110);
        return
        [
            string.Empty,
            Output.Indent + Logo.Mark() + "  " + Theme.Paint("v" + AppInfo.Label, Theme.Muted) +
            Theme.Paint("   ›   ", Theme.Line) + Theme.Emphasis(place, Theme.Text),
            Output.Indent + Output.GradientRule(width, 0.35d),
            string.Empty
        ];
    }

    public static void Header()
    {
        ConsoleEx.Screen(() =>
        {
            var lines = Logo.Lines(AppInfo.Tagline);
            lines.Add(string.Empty);
            return lines;
        });
    }

    private bool PickMain(out MainAction action)
    {
        var download = _here is null
            ? "pick a version and pull it from the CDN"
            : $"pick a version, it goes into {_here}";

        var choices = new List<Choice<MainAction>>
        {
            new(MainAction.Download, "Download a build", download),
            new(MainAction.Downloads, "Downloads", DownloadsNote()),
            new(MainAction.Library, "My builds", "verify, repair, switch version, change tags, uninstall or add UEFN"),
            new(MainAction.Browse, "Browse releases", "every known build across the manifest archives"),
            new(MainAction.Settings, "Settings", "downloads, background, notifications and how it looks"),
            new(MainAction.Quit, "Quit", string.Empty)
        };

        Choice<MainAction>? update = null;

        if (_update is { IsCompletedSuccessfully: true, Result: { } latest } && Updater.CanUpdate)
        {
            update = new(MainAction.Update, $"Update to v{latest}", Updater.IsInstalled
                ? "runs the new installer, the app closes while it updates"
                : "downloads the new exe and swaps it in");
            choices.Insert(0, update);
        }

        var background = new Choice<MainAction>(MainAction.Background, "Background", string.Empty);

        return SelectionList<MainAction>.TryPick("What would you like to do?", choices, out action, banner: Banner,
                   shortcut: key => Updater.IsInstalled && IsUpdateShortcut(key) ? update
                       : IsBackgroundShortcut(key) && CanGoToBackground() ? background
                       : null,
                   icon: Icon)
               && action != MainAction.Quit;
    }

    private static MarkerInfo Icon(MainAction action) => action switch
    {
        MainAction.Update => new("↑", Theme.Cyan),
        MainAction.Download => new("↓", Theme.BrandStart),
        MainAction.Downloads => new("≡", Theme.BrandMiddle),
        MainAction.Library => new("■", Theme.Accent),
        MainAction.Browse => new("◊", Theme.Accent),
        MainAction.Settings => new("☼", Theme.Dim),
        _ => new("×", Theme.Muted)
    };

    private static bool IsBackgroundShortcut(ConsoleKeyInfo key) =>
        key.Key == ConsoleKey.B &&
        key.Modifiers.HasFlag(ConsoleModifiers.Control) &&
        !key.Modifiers.HasFlag(ConsoleModifiers.Shift);

    private bool CanGoToBackground() =>
        Tray.Supported && session.Downloads.Snapshot().Any(job => !job.IsFinished);

    private static bool IsUpdateShortcut(ConsoleKeyInfo key) =>
        key.Key == ConsoleKey.U &&
        key.Modifiers.HasFlag(ConsoleModifiers.Control) &&
        key.Modifiers.HasFlag(ConsoleModifiers.Shift);

    private async Task DownloadAsync(CancellationToken cancellation)
    {
        Header("Download a build");

        if (_here is not null)
        {
            Output.Info($"New builds go into {_here}");
            Output.Blank();
        }

        var season = await PickSeasonAsync(cancellation).ConfigureAwait(false);
        if (season is null) return;

        if (season.Value.Key == UefnOnly)
        {
            await DownloadUefnAsync(cancellation).ConfigureAwait(false);
            return;
        }

        var builds = season.Value.Builds
            .Select(entry => new Choice<ReleaseEntry>(entry, entry.Version, Describe(entry)))
            .ToList();

        if (!SelectionList<ReleaseEntry>.TryPick("Which build?", builds, out var release,
                icon: entry => Theme.ChapterDot(Chapters.OfSeason(entry.Season)))) return;

        await DownloadEntryAsync(release, cancellation).ConfigureAwait(false);
    }

    private async Task<bool> UpdateAsync(CancellationToken cancellation)
    {
        if (session.Downloads.Snapshot().Any(job => job.State is JobState.Running or JobState.Queued or JobState.Waiting))
        {
            Output.Warn("Downloads are still going. Updating closes the app, and they are offered back next time.");
            if (Prompt.Ask("Update now anyway?", false) != true) return false;
        }

        var release = await Spinner
            .Run("Checking the latest release", () => Updater.FindAsync(session, cancellation))
            .ConfigureAwait(false);

        if (release is null)
        {
            Output.Success($"You already have the latest version, v{AppInfo.Version}.");
            ConsoleEx.PauseForKey("Press any key to go back.");
            return false;
        }

        var file = await Spinner
            .Run($"Downloading {release.FileName}", () => Updater.DownloadAsync(session, release, cancellation))
            .ConfigureAwait(false);

        Updater.Install(file);

        Farewell = Updater.IsInstalled
            ? $"The v{release.Version} installer is running. Open {AppInfo.Name} again once it finishes."
            : $"Updated to v{release.Version}. Open {AppInfo.Name} again to use it.";
        return true;
    }

    private async Task DownloadUefnAsync(CancellationToken cancellation)
    {
        var catalog = await Spinner
            .Run("Loading the UEFN releases", () => session.UefnCatalogAsync(false, cancellation))
            .ConfigureAwait(false);

        if (catalog.Releases.Count == 0)
        {
            Output.Error("The UEFN release list is empty right now.");
            ConsoleEx.PauseForKey("Press any key to go back.");
            return;
        }

        var choices = catalog.Releases
            .Select(release => new Choice<UefnRelease>(release, release.Name, release.Status))
            .ToList();

        if (!SelectionList<UefnRelease>.TryPick("Which UEFN release?", choices, out var chosen)) return;

        var resolved = await UefnWorkflow.ResolveAsync(session, chosen, cancellation).ConfigureAwait(false);

        var root = _here ?? session.Settings.EffectiveInstallRoot;
        var suggestion = Path.Combine(root, Naming.SanitiseFolder(chosen.Name));
        string? folder = suggestion;

        if (_here is null)
        {
            Output.Blank();
            Output.Hint("Pick the folder of a matching build to add UEFN to it instead.");
            folder = Prompt.Path("Install folder", suggestion);
        }

        if (folder is null) return;

        var request = UefnWorkflow.RequestFor(resolved, folder);
        if (request.IsAddon)
        {
            Output.Blank();
            Output.Info($"That folder holds {InstallRecord.TryLoad(folder)!.DisplayName}, UEFN goes into it.");
        }

        await new DownloadsScreen(session)
            .ShowQueuedAsync(await DownloadWorkflow.QueueAsync(session, request, cancellation).ConfigureAwait(false),
                cancellation)
            .ConfigureAwait(false);
    }

    private async Task DownloadEntryAsync(ReleaseEntry release, CancellationToken cancellation)
    {
        var catalog = await session.CatalogAsync(false, cancellation).ConfigureAwait(false);

        ResolvedManifest resolved;
        using (Spinner.Start($"Reading the manifest for {release.Version}"))
        {
            resolved = await ManifestResolver
                .ResolveAsync(release.ManifestId, session.Http, session.Paths, catalog, cancellation)
                .ConfigureAwait(false);
        }

        var tags = TagPicker.Pick(resolved.Manifest);
        if (tags is null) return;

        var folder = PickFolder(release, resolved);
        if (folder is null) return;

        var request = new DownloadRequest
        {
            Source = resolved,
            InstallRoot = folder,
            Tags = tags
        };

        await new DownloadsScreen(session)
            .ShowQueuedAsync(await DownloadWorkflow.QueueAsync(session, request, cancellation).ConfigureAwait(false),
                cancellation)
            .ConfigureAwait(false);
    }

    private IReadOnlyList<string> Banner()
    {
        var lines = new List<string>();

        if (_update is { IsCompletedSuccessfully: true, Result: { } latest })
            lines.Add(Output.Indent + Theme.Emphasis("↑ ", Theme.Cyan) +
                      Theme.Paint(Updater.IsInstalled
                          ? $"v{latest} is out, press Ctrl+Shift+U to install it"
                          : $"v{latest} is out, get it from {AppInfo.Repository}/releases", Theme.Cyan));

        if (Dashboard.Fits)
        {
            if (lines.Count > 0) lines.Add(string.Empty);
            lines.AddRange(_dashboard.Lines());
            return lines;
        }

        var jobs = session.Downloads.Snapshot();
        if (jobs.Count == 0)
        {
            if (lines.Count > 0) lines.Add(string.Empty);
            return lines;
        }

        var running = jobs.FirstOrDefault(job => job.State == JobState.Running);
        var queued = jobs.Count(job => job.State is JobState.Queued or JobState.Waiting);
        var bar = Math.Clamp(ConsoleEx.Width - 60, 10, 28);

        if (running is { Progress: { } progress })
        {
            lines.Add(Output.Indent + Theme.Emphasis("▌", Theme.Accent) + " " +
                      Theme.Paint(progress.IsChecking ? "Checking " : progress.IsWriting ? "Writing files " : "Downloading ", Theme.Dim) + Theme.Emphasis(running.Title, Theme.Cyan) + "  " +
                      Output.ProgressBar(progress.Fraction, bar) + "  " +
                      Theme.Emphasis(Format.Percent(progress.Fraction), Theme.Text) +
                      Theme.Paint($"  {Format.Duration(progress.Eta)} left", Theme.Muted));

            var extra = new List<string>();
            if (queued > 0) extra.Add(queued == 1 ? "1 more queued" : $"{queued} more queued");
            if (progress.Easing.Length > 0) extra.Add($"eased off, {progress.Easing}");
            if (extra.Count > 0) lines.Add(Output.Indent + Theme.Paint("  " + string.Join("  ·  ", extra), Theme.Muted));
        }
        else if (jobs.FirstOrDefault(job => job.State == JobState.Waiting) is { } waiting)
        {
            lines.Add(Output.Indent + Theme.Paint("◌ ", Theme.Muted) +
                      Theme.Paint($"{waiting.Title} is waiting for another window to finish " +
                                  $"{waiting.Blocker?.Build ?? "its download"}", Theme.Dim));
        }
        else if (running is null && queued > 0 && jobs.Where(job => job.IsActive).All(job => job.IsScheduled))
        {
            var start = jobs.Where(job => job.IsScheduled).Select(job => job.StartAt).Min() ?? DateTime.UtcNow;
            lines.Add(Output.Indent + Theme.Paint("○ ", Theme.Cyan) +
                      Theme.Paint($"{queued} queued, starting {StartTime.Describe(start)}", Theme.Dim));
        }
        else if (running is not null || queued > 0)
        {
            lines.Add(Output.Indent + Theme.Paint("◌ ", Theme.Muted) + Theme.Paint("Starting the next download", Theme.Dim));
        }

        if (jobs.FirstOrDefault(job => job.State == JobState.NeedsAttention) is { } attention)
            lines.Add(Output.Indent + Theme.Emphasis("! ", Theme.Warning) +
                      Theme.Paint($"{attention.Title} needs you, part of it is missing. Open Downloads.", Theme.Warning));

        if (jobs.FirstOrDefault(job => job.State == JobState.Failed) is { } failed)
            lines.Add(Output.Indent + Theme.Emphasis("✗ ", Theme.Danger) +
                      Theme.Paint($"{failed.Title} failed. Open Downloads to try again.", Theme.Danger));

        var finished = jobs
            .Where(job => job is { State: JobState.Done, Finished: { } at } && DateTime.UtcNow - at < TimeSpan.FromMinutes(30))
            .MaxBy(job => job.Finished);

        if (finished is not null)
            lines.Add(Output.Indent + (finished.IsComplete
                ? Theme.Emphasis("✓ ", Theme.Success) + Theme.Paint($"{finished.Title} finished", Theme.Success)
                : Theme.Emphasis("! ", Theme.Warning) + Theme.Paint($"{finished.Title} finished with files missing", Theme.Warning)) +
                (finished.Uefn is not null ? Theme.Paint("  ·  UEFN is available for it in Downloads", Theme.Cyan) : string.Empty));

        var paused = jobs.Count(job => job.State == JobState.Paused);
        if (paused > 0 && running is null)
            lines.Add(Output.Indent + Theme.Paint("‖ ", Theme.Warning) +
                      Theme.Paint(paused == 1 ? "1 download is paused" : $"{paused} downloads are paused", Theme.Dim));

        if (lines.Count > 0) lines.Add(string.Empty);
        return lines;
    }

    private string DownloadsNote()
    {
        var jobs = session.Downloads.Snapshot();
        var active = jobs.Count(job => job.IsActive);
        var paused = jobs.Count(job => job.State is JobState.Paused or JobState.NeedsAttention);

        if (active == 0 && paused == 0)
            return jobs.Count == 0 ? "watch, pause and reorder what is downloading" : "nothing running right now";

        var parts = new List<string>();
        if (active > 0) parts.Add(active == 1 ? "1 in the queue" : $"{active} in the queue");
        if (paused > 0) parts.Add($"{paused} waiting on you");
        if (active > 0 && Tray.Supported) parts.Add("ctrl+b keeps them going in the background");
        return string.Join(", ", parts);
    }

    private bool ConfirmQuit()
    {
        var active = session.Downloads.Snapshot().Count(job => job.IsActive);
        if (active == 0) return true;

        Output.Blank();
        Output.Warn(active == 1 ? "A download is still going." : $"{active} downloads are still going.");
        Output.Hint("Progress is saved, and they are offered again the next time you open the app.");
        Output.Blank();
        return Prompt.Ask("Quit anyway?", false) == true;
    }

    private async Task<(string Key, IReadOnlyList<ReleaseEntry> Builds)?> PickSeasonAsync(CancellationToken cancellation)
    {
        var catalog = await Spinner
            .Run("Loading the release index", () => session.CatalogAsync(false, cancellation))
            .ConfigureAwait(false);

        var downloadable = catalog.Downloadable.ToList();

        if (downloadable.Count == 0)
        {
            Output.Error("The release index has no downloadable builds.");
            ConsoleEx.PauseForKey("Press any key to go back.");
            return null;
        }

        var confirmed = downloadable.Where(entry => entry.IsVerified).ToList();

        var seasons = new List<Choice<string>>
        {
            new(VerifiedOnly, "Confirmed complete",
                $"{Format.Count(confirmed.Count)} builds known to download in full"),
            new(string.Empty, "All builds", $"{Format.Count(downloadable.Count)} with a manifest"),
            new(UefnOnly, "UEFN only", $"the Unreal Editor for Fortnite on its own, complete from {UefnSurvey.FirstComplete}")
        };

        seasons.AddRange(catalog.Seasons
            .Select(season => new
            {
                Season = season,
                Builds = downloadable.Where(entry => entry.Season == season).ToList()
            })
            .Where(item => item.Builds.Count > 0)
            .Select(item => new Choice<string>(item.Season, item.Season,
                (Chapters.Label(item.Season) is { } label ? label.PadRight(6) + "   " : string.Empty) + SeasonNote(item.Builds))));

        if (!SelectionList<string>.TryPick("Which season?", seasons, out var chosenSeason, icon: SeasonIcon)) return null;

        IReadOnlyList<ReleaseEntry> pool = chosenSeason switch
        {
            VerifiedOnly => confirmed,
            UefnOnly => [],
            "" => downloadable,
            _ => [.. downloadable.Where(entry => entry.Season == chosenSeason)]
        };

        return (chosenSeason, pool);
    }

    private static MarkerInfo SeasonIcon(string season) => season switch
    {
        VerifiedOnly => new("✓", Theme.Success),
        UefnOnly => new("◆", Theme.Cyan),
        "" => new("≡", Theme.Dim),
        _ => Theme.ChapterDot(Chapters.OfSeason(season))
    };

    private static string SeasonNote(IReadOnlyList<ReleaseEntry> builds)
    {
        var count = $"{Format.Count(builds.Count)} builds".PadRight(9);
        var confirmed = builds.Count(entry => entry.IsVerified);

        if (confirmed > 0) return $"{count}   ✓ {confirmed} confirmed";
        return builds.All(entry => entry.IsKnownPatchy) ? $"{count}   ! none download in full" : count;
    }

    internal static string Describe(ReleaseEntry entry)
    {
        var parts = new List<string>();

        if (entry.IsVerified) parts.Add("✓ confirmed complete");
        else if (entry.IsKnownPatchy) parts.Add("! " + (VerifiedBuilds.MissingNote(entry.Version) ?? "expect missing files"));

        if (entry.BuildDate.Length > 0) parts.Add(entry.BuildDate);
        if (entry.EngineVersion.Length > 0) parts.Add("UE " + entry.EngineVersion);
        if (entry.Notes.Length > 0) parts.Add(entry.Notes);
        return string.Join("   ", parts);
    }

    private string? PickFolder(ReleaseEntry release, ResolvedManifest resolved)
    {
        var root = _here ?? session.Settings.EffectiveInstallRoot;

        var suggestion = Path.Combine(root,
            Naming.SanitiseFolder(release.SuggestedFolderName.Length > 0
                ? release.SuggestedFolderName
                : resolved.Manifest.ShortVersion));

        if (_here is not null) return suggestion;

        Output.Blank();
        return Prompt.Path("Install folder", suggestion);
    }

    private void Settings() => new SettingsScreen(session).Run();
}
