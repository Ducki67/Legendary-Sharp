using System.Runtime.InteropServices;
using Legendary_Sharp.Downloader.Manifest;

namespace Legendary_Sharp.Downloader;

internal static class DownloadPlanner
{
    public static DownloadPlan Create(
        BuildManifest manifest,
        IReadOnlyList<string>? tags,
        IReadOnlySet<string>? alreadyComplete = null,
        PartialFile? partial = null,
        IReadOnlySet<string>? kept = null,
        IReadOnlySet<ChunkGuid>? local = null)
    {
        var selected = SelectFiles(manifest, tags);
        if (kept is { Count: > 0 }) selected.RemoveAll(file => kept.Contains(file.FileName));

        var selectedInstallSize = selected.Sum(file => file.Size);

        var pending = alreadyComplete is null or { Count: 0 }
            ? selected
            : [.. selected.Where(file => !alreadyComplete.Contains(file.FileName))];

        return Build(manifest, pending, tags ?? [], manifest.Files.Count - selected.Count,
            selected.Count - pending.Count, selectedInstallSize, partial, ChunkSize(manifest, selected, local), local);
    }

    public static DownloadPlan CreateForFiles(
        BuildManifest manifest,
        IReadOnlyList<FileEntry> files,
        IReadOnlyList<string> tags,
        PartialFile? partial = null)
    {
        var ordered = files.ToList();
        ordered.Sort(static (left, right) => string.CompareOrdinal(left.FileName, right.FileName));
        return Build(manifest, ordered, tags, 0, 0, ordered.Sum(file => file.Size), partial, ChunkSize(manifest, ordered));
    }

    public static List<FileEntry> SelectFiles(BuildManifest manifest, IReadOnlyList<string>? tags)
    {
        var files = tags is null
            ? manifest.Files.ToList()
            : [.. manifest.Files.Where(file => Matches(file, tags))];

        files.Sort(static (left, right) => string.CompareOrdinal(left.FileName, right.FileName));
        return files;
    }

    public static bool Matches(FileEntry file, IReadOnlyList<string> tags)
    {
        foreach (var tag in tags)
        {
            if (tag.Length == 0)
            {
                if (file.InstallTags.Length == 0) return true;
                continue;
            }

            if (Array.IndexOf(file.InstallTags, tag) >= 0) return true;
        }

        return false;
    }

    private static DownloadPlan Build(
        BuildManifest manifest,
        List<FileEntry> pending,
        IReadOnlyList<string> tags,
        int skippedByTag,
        int alreadyComplete,
        long selectedInstallSize,
        PartialFile? partial,
        long selectedDownloadSize,
        IReadOnlySet<ChunkGuid>? local = null)
    {
        if (partial is not null && !pending.Any(file => file.FileName == partial.FileName)) partial = null;

        IEnumerable<ChunkPart> PendingParts(FileEntry file) =>
            partial is not null && file.FileName == partial.FileName ? file.Parts.Skip(partial.Parts) : file.Parts;

        var order = new List<ChunkGuid>();
        var references = new Dictionary<ChunkGuid, int>();

        foreach (var part in pending.SelectMany(PendingParts))
        {
            ref var count = ref CollectionsMarshal.GetValueRefOrAddDefault(references, part.Guid, out var existed);
            count++;
            if (!existed) order.Add(part.Guid);
        }

        var downloadSize = order.Where(guid => local?.Contains(guid) != true).Sum(guid => manifest.Chunk(guid).CompressedSize);
        var writeSize = pending.Sum(file => file.Size) - (partial?.Bytes ?? 0);

        return new DownloadPlan
        {
            Manifest = manifest,
            Files = pending,
            ChunkOrder = order,
            References = references,
            SelectedTags = tags,
            SkippedByTag = skippedByTag,
            AlreadyComplete = alreadyComplete,
            DownloadSize = downloadSize,
            WriteSize = writeSize,
            EarlierDownload = Math.Max(0, selectedDownloadSize - downloadSize),
            EarlierWritten = Math.Max(0, selectedInstallSize - writeSize),
            Partial = partial,
            Local = local ?? new HashSet<ChunkGuid>(),
            SelectedInstallSize = selectedInstallSize,
            PeakCacheBytes = PeakCacheBytes(manifest, pending, references, PendingParts)
        };
    }

    private static long ChunkSize(BuildManifest manifest, IEnumerable<FileEntry> files, IReadOnlySet<ChunkGuid>? local = null)
    {
        var counted = new HashSet<ChunkGuid>();
        long size = 0;

        foreach (var part in files.SelectMany(file => file.Parts))
            if (counted.Add(part.Guid) && local?.Contains(part.Guid) != true)
                size += manifest.Chunk(part.Guid).CompressedSize;

        return size;
    }

    private static long PeakCacheBytes(
        BuildManifest manifest,
        IReadOnlyList<FileEntry> files,
        IReadOnlyDictionary<ChunkGuid, int> references,
        Func<FileEntry, IEnumerable<ChunkPart>> pendingParts)
    {
        var remaining = new Dictionary<ChunkGuid, int>(references);
        var resident = new HashSet<ChunkGuid>();
        long live = 0;
        long peak = 0;

        foreach (var part in files.SelectMany(pendingParts))
        {
            var size = manifest.Chunk(part.Guid).WindowSize;

            if (resident.Add(part.Guid))
            {
                live += size;
                if (live > peak) peak = live;
            }

            ref var count = ref CollectionsMarshal.GetValueRefOrNullRef(remaining, part.Guid);
            if (--count > 0) continue;

            resident.Remove(part.Guid);
            live -= size;
        }

        return peak;
    }
}
