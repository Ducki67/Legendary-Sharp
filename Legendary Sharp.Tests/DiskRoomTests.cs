using Legendary_Sharp.Downloader;

namespace Legendary_Sharp.Tests;

public sealed class DiskRoomTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("lsharp").FullName;

    [Fact]
    public void OnlyWhatIsNotOnDiskYetIsNeeded()
    {
        File.WriteAllBytes(Path.Combine(_root, "whole"), new byte[2000]);
        File.WriteAllBytes(Path.Combine(_root, "short"), new byte[300]);

        var plan = DownloadPlanner.Create(Samples.Manifest(
            Samples.File("whole", 1, 2), Samples.File("short", 3), Samples.File("missing", 4)), null);

        Assert.Equal(1700, DiskRoom.Needed(plan, _root));
    }

    [Fact]
    public void FoldersOnTheSameDriveAreMatched()
    {
        Assert.True(DiskRoom.SameDrive(_root, Path.Combine(_root, "other")));
        Assert.True(DiskRoom.Free(_root) > 0);

        if (OperatingSystem.IsWindows())
        {
            Assert.True(DiskRoom.SameDrive(@"c:\a", @"C:\b"));
            Assert.False(DiskRoom.SameDrive(@"C:\a", @"D:\a"));
        }
    }

    public void Dispose() => Directory.Delete(_root, true);
}
