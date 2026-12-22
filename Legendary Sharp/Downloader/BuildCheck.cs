using Legendary_Sharp.Downloader.Manifest;

namespace Legendary_Sharp.Downloader;

internal enum CheckAnswer
{
    Complete,
    Partial,
    Gone,
    Unsure,
    Offline
}

internal readonly record struct CheckProgress(int Done, int Total, int Gone);

internal sealed class CheckResult(BuildManifest manifest, IReadOnlySet<ChunkGuid> gone, int unreachable, bool allGone = false)
{
    public BuildManifest Manifest { get; } = manifest;

    public int Chunks => Manifest.Chunks.Count;

    public int Unreachable { get; } = unreachable;

    public int GoneChunks => allGone ? Chunks : gone.Count;

    public CheckAnswer Answer =>
        Chunks > 0 && GoneChunks == Chunks ? CheckAnswer.Gone
        : Chunks > 0 && Unreachable == Chunks ? CheckAnswer.Offline
        : GoneChunks > 0 ? CheckAnswer.Partial
        : Unreachable > 0 ? CheckAnswer.Unsure
        : CheckAnswer.Complete;

    public List<FileEntry> MissingFiles(IReadOnlyList<string>? tags = null) =>
        [.. DownloadPlanner.SelectFiles(Manifest, tags)
            .Where(file => file.Parts.Any(part => allGone || gone.Contains(part.Guid)))];
}

internal static class BuildCheck
{
    private const int Rounds = 3;

    public static async Task<CheckResult> RunAsync(
        BuildManifest manifest,
        Func<ChunkInfo, CancellationToken, Task<ChunkPresence>> probe,
        int workers,
        int sampleSize,
        Action<CheckProgress> onProgress,
        CancellationToken cancellation)
    {
        var chunks = manifest.Chunks;
        var states = new ChunkPresence?[chunks.Count];
        var done = 0;
        var gone = 0;

        Task ProbeAsync(IEnumerable<int> indexes) => Parallel.ForEachAsync(indexes,
            new ParallelOptions { MaxDegreeOfParallelism = workers, CancellationToken = cancellation },
            async (index, token) =>
            {
                var first = states[index] is null;
                var state = await probe(chunks[index], token).ConfigureAwait(false);
                states[index] = state;

                if (state == ChunkPresence.Gone) Interlocked.Increment(ref gone);
                if (first) Interlocked.Increment(ref done);
                onProgress(new CheckProgress(Volatile.Read(ref done), chunks.Count, Volatile.Read(ref gone)));
            });

        List<int> Those(ChunkPresence? wanted) =>
            [.. Enumerable.Range(0, chunks.Count).Where(index => states[index] == wanted)];

        var stride = Math.Max(1, chunks.Count / sampleSize);
        var sample = Enumerable.Range(0, chunks.Count).Where(index => index % stride == 0).ToList();
        await ProbeAsync(sample).ConfigureAwait(false);

        if (sample.Count > 0 && Those(ChunkPresence.Unreachable).Count == sample.Count)
            return new CheckResult(manifest, new HashSet<ChunkGuid>(), chunks.Count);

        if (sample.Count >= sampleSize && Those(ChunkPresence.Gone).Count == sample.Count)
            return new CheckResult(manifest, new HashSet<ChunkGuid>(), 0, allGone: true);

        await ProbeAsync(Those(null)).ConfigureAwait(false);

        for (var round = 1; round < Rounds && Those(ChunkPresence.Unreachable) is { Count: > 0 } again; round++)
            await ProbeAsync(again).ConfigureAwait(false);

        return new CheckResult(manifest,
            Those(ChunkPresence.Gone).Select(index => chunks[index].Guid).ToHashSet(),
            Those(ChunkPresence.Unreachable).Count);
    }
}
