using Legendary_Sharp.Downloader;
using Legendary_Sharp.Downloader.Manifest;
using Xunit;

namespace Legendary_Sharp.Tests;

public sealed class BuildCheckTests
{
    private static readonly BuildManifest Build = Samples.Manifest(
        Samples.File("a", 1, 2), Samples.File("b", 2, 3), Samples.File("c", 4));

    private static Task<CheckResult> Run(Func<ChunkGuid, ChunkPresence> answer) =>
        BuildCheck.RunAsync(Build, (chunk, _) => Task.FromResult(answer(chunk.Guid)), 4, 2, _ => { },
            CancellationToken.None);

    [Fact]
    public async Task EverythingThereIsComplete()
    {
        var result = await Run(_ => ChunkPresence.Present);
        Assert.Equal(CheckAnswer.Complete, result.Answer);
        Assert.Empty(result.MissingFiles());
    }

    [Fact]
    public async Task OneMissingPieceBreaksEveryFileThatUsesIt()
    {
        var result = await Run(guid => guid.Equals(Samples.Guid(2)) ? ChunkPresence.Gone : ChunkPresence.Present);
        Assert.Equal(CheckAnswer.Partial, result.Answer);
        Assert.Equal(["a", "b"], result.MissingFiles().Select(file => file.FileName));
        Assert.Equal(1, result.GoneChunks);
    }

    [Fact]
    public async Task NothingThereIsGone()
    {
        var result = await Run(_ => ChunkPresence.Gone);
        Assert.Equal(CheckAnswer.Gone, result.Answer);
        Assert.Equal(3, result.MissingFiles().Count);
        Assert.Equal(4, result.GoneChunks);
    }

    [Fact]
    public async Task NoAnswerIsOfflineAndNotGone() =>
        Assert.Equal(CheckAnswer.Offline, (await Run(_ => ChunkPresence.Unreachable)).Answer);

    [Fact]
    public async Task SomeWithoutAnAnswerIsNotCalledComplete()
    {
        var result = await Run(guid => guid.Equals(Samples.Guid(4)) ? ChunkPresence.Unreachable : ChunkPresence.Present);
        Assert.Equal(CheckAnswer.Unsure, result.Answer);
        Assert.Equal(1, result.Unreachable);
    }

    [Fact]
    public async Task PiecesWithoutAnAnswerAreTriedAgain()
    {
        var asked = 0;
        var result = await Run(guid => guid.Equals(Samples.Guid(4)) && Interlocked.Increment(ref asked) == 1
            ? ChunkPresence.Unreachable
            : ChunkPresence.Present);
        Assert.Equal(CheckAnswer.Complete, result.Answer);
        Assert.Equal(2, asked);
    }
}
