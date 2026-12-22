using Legendary_Sharp.Downloader;

namespace Legendary_Sharp.Tests;

public sealed class DownloadPlanTests
{
    [Fact]
    public void AFreshDownloadStartsAtZero()
    {
        var plan = DownloadPlanner.Create(Samples.Manifest(Samples.File("a", 1, 2), Samples.File("b", 3, 4)), null);

        Assert.Equal(0d, plan.StartFraction);
        Assert.Equal(2000, plan.DownloadSize);
        Assert.Equal(plan.DownloadSize, plan.TotalDownload);
    }

    [Fact]
    public void AResumedDownloadStartsWhereItStopped()
    {
        var files = Enumerable.Range(1, 10).Select(id => Samples.File($"file{id}", (uint)id)).ToArray();
        var done = files.Take(8).Select(file => file.FileName).ToHashSet();
        var plan = DownloadPlanner.Create(Samples.Manifest(files), null, done);

        Assert.Equal(0.8d, plan.StartFraction, 3);
        Assert.Equal(1000, plan.DownloadSize);
        Assert.Equal(5000, plan.TotalDownload);
        Assert.Equal(10000, plan.TotalWrite);
        Assert.Equal(10, plan.TotalFiles);
    }

    [Fact]
    public void AHalfWrittenFileCounts()
    {
        var plan = DownloadPlanner.Create(Samples.Manifest(Samples.File("pak", 1, 2, 3, 4)), null, null,
            new PartialFile("pak", 3, 3000));

        Assert.Equal(500, plan.DownloadSize);
        Assert.Equal(1500, plan.EarlierDownload);
        Assert.Equal(3000, plan.EarlierWritten);
        Assert.True(plan.StartFraction > 0d);
    }

    [Fact]
    public void ChunksSharedWithFinishedFilesAreNotCountedTwice()
    {
        var plan = DownloadPlanner.Create(Samples.Manifest(Samples.File("a", 1, 2), Samples.File("b", 2, 3)), null,
            new HashSet<string> { "a" });

        Assert.Equal(1000, plan.DownloadSize);
        Assert.Equal(1500, plan.TotalDownload);
    }

    [Fact]
    public void ARepairStartsAtZero()
    {
        var file = Samples.File("a", 1);
        var plan = DownloadPlanner.CreateForFiles(Samples.Manifest(file, Samples.File("b", 2)), [file], []);

        Assert.Equal(0d, plan.StartFraction);
        Assert.Equal(500, plan.TotalDownload);
    }
}
