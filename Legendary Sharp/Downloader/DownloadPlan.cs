using Legendary_Sharp.Downloader.Manifest;

namespace Legendary_Sharp.Downloader;

internal sealed class DownloadPlan
{
    public required BuildManifest Manifest { get; init; }

    public required IReadOnlyList<FileEntry> Files { get; init; }

    public required IReadOnlyList<ChunkGuid> ChunkOrder { get; init; }

    public required IReadOnlyDictionary<ChunkGuid, int> References { get; init; }

    public required IReadOnlyList<string> SelectedTags { get; init; }

    public required int SkippedByTag { get; init; }

    public required int AlreadyComplete { get; init; }

    public required long DownloadSize { get; init; }

    public required long WriteSize { get; init; }

    public required long SelectedInstallSize { get; init; }

    public required long PeakCacheBytes { get; init; }

    public PartialFile? Partial { get; init; }

    public IReadOnlySet<ChunkGuid> Local { get; init; } = new HashSet<ChunkGuid>();

    public long ReusedSize => ChunkOrder.Where(Local.Contains).Sum(guid => Manifest.Chunk(guid).CompressedSize);

    public IReadOnlyList<ChunkGuid> RemoteChunks => Local.Count == 0 ? ChunkOrder : [.. ChunkOrder.Where(guid => !Local.Contains(guid))];

    public long EarlierDownload { get; init; }

    public long EarlierWritten { get; init; }

    public long TotalDownload => EarlierDownload + DownloadSize;

    public long TotalWrite => EarlierWritten + WriteSize;

    public int TotalFiles => AlreadyComplete + Files.Count;

    public double StartFraction => IsEmpty
        ? 1d
        : DownloadProgress.Share(EarlierDownload, TotalDownload, EarlierWritten, TotalWrite, AlreadyComplete, TotalFiles);

    public int ChunkCount => ChunkOrder.Count;

    public bool IsEmpty => Files.Count == 0;
}
