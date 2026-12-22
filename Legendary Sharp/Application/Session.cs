using Legendary_Sharp.Downloader;
using Legendary_Sharp.Fortnite;

namespace Legendary_Sharp.Application;

internal sealed class Session : IDisposable
{
    private ReleaseCatalog? _catalog;
    private UefnCatalog? _uefnCatalog;
    private int _disposed;

    private Session(AppPaths paths, AppSettings settings, ChunkSource http)
    {
        Paths = paths;
        Settings = settings;
        Http = http;
        ApplySpeedLimit();
        Downloads = new DownloadManager(this);
    }

    public AppPaths Paths { get; }

    public AppSettings Settings { get; }

    public ChunkSource Http { get; }

    public DownloadManager Downloads { get; }

    public SpeedLimiter Limiter { get; } = new();

    public int? WorkerCap { get; set; }

    public bool IsBackground { get; set; }

    public bool SendToBackground { get; set; }

    public void ApplySpeedLimit() => Limiter.MiBPerSecond = IsBackground
        ? Settings.BackgroundSpeedLimitMiB ?? Settings.SpeedLimitMiB
        : Settings.SpeedLimitMiB;

    public static Session Create()
    {
        var paths = AppPaths.Create();
        var settings = AppSettings.Load(paths);
        return Create(paths, settings);
    }

    internal static Session Create(AppPaths paths, AppSettings settings) =>
        new(paths, settings, new ChunkSource(settings.EffectiveMirrors, settings.Workers, TimeSpan.FromSeconds(30)));

    public async Task<ReleaseCatalog> CatalogAsync(bool refresh, CancellationToken cancellation)
    {
        if (_catalog is not null && !refresh) return _catalog;

        _catalog = await ReleaseCatalog
            .LoadAsync(Http, Paths, TimeSpan.FromHours(Settings.CatalogMaxAgeHours), refresh, cancellation)
            .ConfigureAwait(false);

        return _catalog;
    }

    public async Task<UefnCatalog> UefnCatalogAsync(bool refresh, CancellationToken cancellation)
    {
        if (_uefnCatalog is not null && !refresh) return _uefnCatalog;

        _uefnCatalog = await UefnCatalog
            .LoadAsync(Http, Paths, TimeSpan.FromHours(Settings.CatalogMaxAgeHours), refresh, cancellation)
            .ConfigureAwait(false);

        return _uefnCatalog;
    }

    public DownloadOptions BuildDownloadOptions(
        string installRoot,
        int? workers,
        int? cacheBudgetMiB,
        bool skipMissing = false) =>
        new()
        {
            InstallRoot = installRoot,
            Mirrors = Settings.EffectiveMirrors,
            Workers = Math.Clamp(Math.Min(workers ?? Settings.Workers, WorkerCap ?? int.MaxValue), 1, 64),
            CacheBudgetBytes = Math.Max(64, cacheBudgetMiB ?? Settings.CacheBudgetMiB) * 1024L * 1024L,
            SkipMissing = skipMissing,
            Limiter = Limiter
        };

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) == 1) return;

        Downloads.Dispose();
        Http.Dispose();
    }
}
