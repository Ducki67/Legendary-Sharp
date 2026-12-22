using Legendary_Sharp.Downloader.Manifest;
using Legendary_Sharp.Fortnite;
using Legendary_Sharp.Interface;

namespace Legendary_Sharp.Application;

internal static class UefnWorkflow
{
    public static async Task<UefnRelease?> MatchAsync(
        Session session,
        string buildVersion,
        CancellationToken cancellation)
    {
        var catalog = await session.UefnCatalogAsync(false, cancellation).ConfigureAwait(false);
        return catalog.MatchBuild(buildVersion);
    }

    public static async Task<DownloadJob?> InstallForBuildAsync(
        Session session,
        string installRoot,
        CancellationToken cancellation)
    {
        var build = await InstalledBuildLoader.OpenAsync(session, installRoot, cancellation).ConfigureAwait(false);
        var release = await MatchAsync(session, build.Record.BuildVersion, cancellation).ConfigureAwait(false);

        if (release is null)
        {
            Output.Blank();
            Output.Warn($"No archived UEFN release matches {build.Manifest.ShortVersion}.");
            Output.Hint($"UEFN releases start at 24.01, Epic hosts them in full from {UefnSurvey.FirstComplete}.");
            Output.Blank();
            return null;
        }

        if (build.Record.UefnInstalledUtc is not null)
        {
            Output.Blank();
            Output.Info($"UEFN was installed here on {build.Record.UefnInstalledUtc:yyyy-MM-dd}.");
            Output.Hint("Running again restores anything missing.");
        }

        return await InstallAsync(session, build.Root, release, cancellation).ConfigureAwait(false);
    }

    public static async Task<BuildManifest?> LoadAddonAsync(Session session, OpenedBuild build, CancellationToken cancellation)
    {
        if (!build.Record.HasUefn) return null;

        using var spinner = Spinner.Start("Reading the UEFN files");

        try
        {
            var local = InstallRecord.UefnManifestPath(build.Root);

            if (File.Exists(local))
                return await ManifestLoader.LoadFileAsync(local, cancellation).ConfigureAwait(false);

            if (build.Record.UefnManifestId.Length == 0) return null;

            var resolved = await ManifestResolver
                .ResolveAsync(build.Record.UefnManifestId, session.Http, session.Paths, null, cancellation)
                .ConfigureAwait(false);

            return resolved.Manifest;
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            return null;
        }
    }

    public static async Task<ResolvedManifest> ResolveAsync(Session session, UefnRelease release, CancellationToken cancellation) =>
        await Spinner
            .Run($"Reading the UEFN manifest for {release.Display}",
                () => ManifestResolver.ResolveAsync(release.ManifestId, session.Http, session.Paths, null, cancellation))
            .ConfigureAwait(false);

    public static DownloadRequest RequestFor(ResolvedManifest resolved, string folder) => new()
    {
        Source = resolved,
        InstallRoot = folder,
        Tags = null,
        IsAddon = InstallRecord.TryLoad(folder) is { BuildVersion.Length: > 0, IsUefn: false }
    };

    public static async Task<DownloadJob?> InstallAsync(
        Session session,
        string installRoot,
        UefnRelease release,
        CancellationToken cancellation)
    {
        var resolved = await ResolveAsync(session, release, cancellation).ConfigureAwait(false);

        var request = new DownloadRequest
        {
            Source = resolved,
            InstallRoot = installRoot,
            Tags = null,
            IsAddon = true
        };

        return await DownloadWorkflow.QueueAsync(session, request, cancellation).ConfigureAwait(false);
    }
}
