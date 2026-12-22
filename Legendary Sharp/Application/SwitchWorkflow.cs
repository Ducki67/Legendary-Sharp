using Legendary_Sharp.Downloader;
using Legendary_Sharp.Downloader.Manifest;
using Legendary_Sharp.Fortnite;
using Legendary_Sharp.Interface;

namespace Legendary_Sharp.Application;

internal sealed record TagMatch(List<string>? Tags, bool IsCertain);

internal static class SwitchWorkflow
{
    private enum PendingAction
    {
        CarryOn,
        Discard,
        Back
    }

    public static async Task<DownloadJob?> RunAsync(Session session, string root, CancellationToken cancellation)
    {
        var build = await Spinner
            .Run("Opening the build", () => InstalledBuildLoader.OpenAsync(session, root, cancellation))
            .ConfigureAwait(false);

        var catalog = await session.CatalogAsync(false, cancellation).ConfigureAwait(false);
        string? reference = null;
        List<string>? tags = null;

        if (VersionSwitch.Load(build.Root) is { } pending && pending.From == build.Record.ManifestId)
        {
            var choices = new List<Choice<PendingAction>>
            {
                new(PendingAction.CarryOn, $"Carry on to {pending.ToVersion}", "what is already downloaded is used"),
                new(PendingAction.Discard, "Delete what it downloaded", "this build stays as it is"),
                new(PendingAction.Back, "Back", string.Empty)
            };

            if (!SelectionList<PendingAction>.TryPick($"A switch to {pending.ToVersion} was not finished", choices, out var action) ||
                action == PendingAction.Back) return null;

            if (action == PendingAction.Discard)
            {
                Output.Blank();
                if (VersionSwitch.Discard(build.Root).Failed == 0) Output.Success("Deleted. Your build is as it was.");
                else Output.Warn("Some files are in use. Close whatever has them open and try again.");
                return null;
            }

            reference = pending.To;
            tags = pending.Tags;
        }

        var picked = reference is null;

        if (reference is null)
        {
            var entries = catalog.Downloadable
                .Where(entry => entry.ManifestId != build.Record.ManifestId)
                .Where(entry => !VerifiedBuilds.IsUnavailable(entry.Version) && !VerifiedBuilds.IsOtherPlatform(entry.Version))
                .Select(entry => new Choice<ReleaseEntry>(entry, entry.Version, InteractiveShell.Describe(entry)))
                .ToList();

            var current = Naming.ShortenBuildVersion(build.Record.BuildVersion).Split("-CL-")[0];
            var near = Nearest(entries.Select(choice => choice.Value).ToList(), current);

            if (!SelectionList<ReleaseEntry>.TryPick($"Switch {current} to which version?", entries, out var chosen,
                    icon: entry => Theme.ChapterDot(Chapters.OfSeason(entry.Season)),
                    start: near is null ? null : entry => ReferenceEquals(entry, near))) return null;

            reference = chosen.ManifestId;
        }

        var target = await Spinner
            .Run("Reading the manifest", () => ManifestResolver.ResolveAsync(reference, session.Http, session.Paths, catalog, cancellation))
            .ConfigureAwait(false);

        if (picked)
        {
            var match = MatchTags(build.Manifest, build.Record.TagFilter, target.Manifest);
            tags = match.Tags;

            if (!match.IsCertain)
            {
                Output.Blank();
                Output.Hint("The parts of this version are split up differently, so pick what you want.");
                tags = TagPicker.Pick(target.Manifest, match.Tags);
                if (tags is null) return null;
            }
        }

        return await PrepareAsync(session, build, target, tags, false, false, cancellation).ConfigureAwait(false);
    }

    public static ReleaseEntry? Nearest(IReadOnlyList<ReleaseEntry> entries, string current)
    {
        if (!Version.TryParse(current, out var wanted)) return null;

        var known = entries
            .Select(entry => (Entry: entry, Version: Version.TryParse(entry.ShortVersion, out var version) ? version : null))
            .Where(item => item.Version is not null)
            .ToList();

        return known.Where(item => item.Version! >= wanted).OrderBy(item => item.Version).FirstOrDefault().Entry
               ?? known.OrderByDescending(item => item.Version).FirstOrDefault().Entry;
    }

    public static TagMatch MatchTags(BuildManifest from, IReadOnlyList<string>? current, BuildManifest to)
    {
        var after = InstallTagCatalog.Summarise(to);
        if (current is null || after.Count <= 1) return new TagMatch(null, true);

        var before = InstallTagCatalog.Summarise(from);
        var chosen = current.ToHashSet(StringComparer.Ordinal);

        var results = TagPresets.All
            .Where(preset => chosen.SetEquals(TagPresets.Intersect(preset.Resolve(before), from)))
            .Select(preset => TagPresets.Intersect(preset.Resolve(after), to))
            .ToList();

        if (results.Count > 0 && results.All(tags => results[0].ToHashSet(StringComparer.Ordinal).SetEquals(tags)))
            return new TagMatch(results[0], true);

        if (results.Count > 0) return new TagMatch(null, false);

        var required = after.Where(group => group.Kind is TagKind.Untagged or TagKind.Core).SelectMany(group => group.Tags);
        return new TagMatch([.. required.Union(TagPresets.Intersect(current, to), StringComparer.Ordinal)], false);
    }

    public static async Task<DownloadJob?> PrepareAsync(
        Session session,
        OpenedBuild build,
        ResolvedManifest target,
        List<string>? tags,
        bool skipMissing,
        bool assumeYes,
        CancellationToken cancellation)
    {
        var root = build.Root;
        var manifest = target.Manifest;

        Output.Blank();

        if (!build.Record.IsComplete)
        {
            Output.Warn("This build is not complete yet. Finish or repair it first, then switch it.");
            return null;
        }

        if (build.Record.IsUefn || manifest.IsUefn)
        {
            Output.Warn("Only game builds can be switched, not UEFN.");
            return null;
        }

        if (target.ManifestId == build.Record.ManifestId || manifest.BuildVersion == build.Record.BuildVersion)
        {
            Output.Info($"This build already is {build.Record.DisplayName}.");
            return null;
        }

        var addon = await UefnWorkflow.LoadAddonAsync(session, build, cancellation).ConfigureAwait(false);

        if (build.Record.HasUefn && addon is null)
        {
            Output.Warn("The UEFN files in this build could not be read, so it was left as it is.");
            return null;
        }

        var pending = VersionSwitch.Load(root);
        var carriesOn = pending?.Matches(build.Record.ManifestId, target.ManifestId, tags) == true;

        if (!carriesOn && VersionSwitch.Discard(root).Failed > 0)
        {
            Output.Error("An earlier switch left files behind that are in use. Close whatever has them open and try again.");
            return null;
        }

        try
        {
            var job = await PrepareAsync(session, build, target, tags, addon, carriesOn ? pending : null, skipMissing,
                assumeYes, cancellation).ConfigureAwait(false);

            if (job is null && !carriesOn) VersionSwitch.Discard(root);
            return job;
        }
        catch when (!carriesOn)
        {
            VersionSwitch.Discard(root);
            throw;
        }
    }

    private static async Task<DownloadJob?> PrepareAsync(
        Session session,
        OpenedBuild build,
        ResolvedManifest target,
        List<string>? tags,
        BuildManifest? addon,
        SwitchState? pending,
        bool skipMissing,
        bool assumeYes,
        CancellationToken cancellation)
    {
        var root = build.Root;
        var manifest = target.Manifest;
        var old = InstalledBuildLoader.SelectedFiles(build);
        var wanted = DownloadPlanner.SelectFiles(manifest, tags);

        if (wanted.Count == 0) throw new InvalidOperationException("None of those parts exist in that version.");

        var state = pending ?? new SwitchState
        {
            From = build.Record.ManifestId,
            FromVersion = build.Manifest.ShortVersion,
            To = target.ManifestId,
            ToVersion = manifest.ShortVersion,
            Tags = tags
        };

        state.Old = [.. old.Concat(addon?.Files ?? []).Select(file => file.FileName).Distinct(StringComparer.Ordinal)];
        VersionSwitch.Save(root, state);
        StoreManifest(build.Source, InstallRecord.ManifestPath(root), VersionSwitch.SourceManifest(root));
        StoreManifest(target, null, VersionSwitch.TargetManifest(root));

        var known = VersionSwitch.StillKept(state, manifest, root);
        var shared = VersionSwitch.Unchanged(old, wanted).Where(file => !known.Contains(file.FileName)).ToList();
        var damaged = 0;

        if (shared.Count > 0)
        {
            Output.Info($"Checking the {Format.Files(shared.Count)} that both versions share.");
            Output.Blank();

            var stamps = shared.ToDictionary(file => file.FileName, file => VersionSwitch.Stamp(root, file));
            VerifyReport report;

            using (var display = new ProgressDisplay("Check", build.Manifest.ShortVersion))
            {
                report = await InstallVerifier.VerifyAsync(shared, root,
                    progress => display.Update(VerifyWorkflow.ToDownloadProgress(progress, shared.Count)), cancellation)
                    .ConfigureAwait(false);
                display.Finish();
            }

            damaged = report.Damaged.Count;
            var broken = report.NeedsRepair.Select(file => file.FileName).ToHashSet(StringComparer.Ordinal);
            state.Kept.AddRange(shared.Where(file => !broken.Contains(file.FileName))
                .Select(file => new KeptFile { Name = file.FileName, Ticks = stamps[file.FileName] }));
            VersionSwitch.Save(root, state);
        }

        var request = new DownloadRequest
        {
            Source = target,
            InstallRoot = root,
            Tags = tags,
            SwitchFrom = build.Manifest,
            SkipMissing = skipMissing,
            AssumeYes = assumeYes
        };

        DownloadJob job;
        using (Spinner.Start("Working out what changed"))
            job = await Task.Run(() => DownloadWorkflow.CreateQuietly(session, request), cancellation).ConfigureAwait(false);

        var plan = job.Plan;
        var needed = DiskRoom.Needed(plan, VersionSwitch.NewFiles(root));
        var free = DiskRoom.Free(root) ?? long.MaxValue;

        Summarise(build, request, state, plan, needed, addon is not null);

        if (damaged > 0)
            Output.Hint($"{Format.Files(damaged)} in this build {(damaged == 1 ? "was" : "were")} changed or damaged and will be replaced.");

        if (free < needed)
        {
            Output.Blank();
            Output.Error($"Not enough free space: {Format.Bytes(needed)} needed, {Format.Bytes(free)} available.");
            Output.Hint("Both versions are on the drive until the switch is done. Free some space, or uninstall this one and download the other.");
            return null;
        }

        if (!DownloadWorkflow.AcceptsQueueShortage(session, request, root, needed, free))
        {
            Output.Hint("Cancelled.");
            return null;
        }

        if (VerifiedBuilds.IsKnownPatchy(target.Release?.Version ?? manifest.ShortVersion))
        {
            Output.Blank();
            Output.Warn(DownloadWorkflow.KnownMissing(request, manifest) is { } files
                ? $"Epic no longer hosts all of {manifest.ShortVersion}, about {Format.Files(files)} will be missing."
                : $"Epic no longer hosts all of {manifest.ShortVersion}, it will be missing files.");
        }

        if (plan.RemoteChunks.Count > 0)
        {
            var availability = await DownloadWorkflow.ProbeAsync(session, plan, cancellation).ConfigureAwait(false);
            if (availability.IsOffline) return null;

            if (!availability.IsComplete && !skipMissing)
            {
                Output.Blank();
                Output.Warn("Switching would leave you with an incomplete build in place of one that works.");

                if (assumeYes || Prompt.Ask("Switch to it anyway?", false) != true)
                {
                    Output.Hint("Cancelled, your build stays as it is.");
                    return null;
                }

                job.Options = job.Options with { SkipMissing = true };
            }
        }

        var busy = DownloadWorkflow.AnnounceQueue(session);

        if (!assumeYes && ConsoleEx.IsInteractive)
        {
            if (!DownloadWorkflow.AskWhen(request, busy, out var startAt)) return null;
            job.StartAt = startAt;
        }

        return job;
    }

    private static void StoreManifest(ResolvedManifest source, string? stored, string target)
    {
        if (File.Exists(target)) File.Delete(target);

        if (stored is not null && File.Exists(stored)) File.Copy(stored, target);
        else DownloadWorkflow.CopyManifest(source, target);

        if (!File.Exists(target)) throw new IOException("The manifest could not be stored next to the build. Try again.");
    }

    private static void Summarise(OpenedBuild build, DownloadRequest request, SwitchState state, DownloadPlan plan, long needed, bool uefn)
    {
        var manifest = request.Source.Manifest;
        var wanted = DownloadPlanner.SelectFiles(manifest, request.Tags);
        var names = wanted.Select(file => file.FileName).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var removed = state.Old.Count(name => !names.Contains(name));
        var whole = wanted.SelectMany(file => file.Parts).Select(part => part.Guid).Distinct()
            .Sum(guid => manifest.Chunk(guid).CompressedSize);

        Output.Section("Switch version");

        var panel = new Panel()
            .Row("From", build.Manifest.ShortVersion)
            .Row("To", manifest.ShortVersion, Theme.Cyan)
            .Row("Folder", build.Root)
            .Gap()
            .Row("Download", $"{Format.Bytes(plan.DownloadSize)} instead of {Format.Bytes(whole)}", Theme.Success)
            .Row("Files", $"{Format.Count(state.Kept.Count)} stay, {Format.Count(wanted.Count - state.Kept.Count)} change or are new, " +
                          $"{Format.Count(removed)} go")
            .Row("Size afterwards", Format.Bytes(wanted.Sum(file => file.Size)))
            .Row("Space it needs", $"{Format.Bytes(needed)} until it is done");

        if (uefn) panel.Row("UEFN", "is removed, it only works with the same version", Theme.Warning);
        panel.Render();

        Output.Blank();
        Output.Hint($"{build.Manifest.ShortVersion} keeps working until everything is ready. The folder keeps its name.");
    }
}
