using System.Text.Json;
using Legendary_Sharp.Application;
using Legendary_Sharp.Downloader;
using Legendary_Sharp.Fortnite;

namespace Legendary_Sharp.Tests;

public sealed class VersionSwitchTests : IDisposable
{
    private const int Half = FakeEpic.Window / 2;
    private const int Cut = 600_000;

    private static readonly FakeFile Same = new("Game/same.pak", [FakeEpic.Whole(1), new Slice(2, 0, Half)]);

    private static readonly FakeFile[] Old =
    [
        Same,
        new("Game/changed.pak", [FakeEpic.Whole(3), FakeEpic.Whole(4), new Slice(5, 0, Cut)]),
        new("Game/sub/lib.dll", [new Slice(5, Cut, FakeEpic.Window - Cut), new Slice(2, Half, Half)], ReadOnly: true),
        new("Game/Removed/deep/gone.txt", [new Slice(6, 0, 1000)], ReadOnly: true),
        new("Game/Case.ini", [new Slice(6, 1000, 2000)])
    ];

    private static readonly FakeFile[] New =
    [
        Same,
        new("Game/changed.pak", [FakeEpic.Whole(4), FakeEpic.Whole(7), FakeEpic.Whole(3)]),
        new("Game/sub/lib.dll", [new Slice(5, Cut, FakeEpic.Window - Cut), new Slice(8, 0, 500)], ReadOnly: true),
        new("Game/fresh/new.bin", [FakeEpic.Whole(9)], ReadOnly: true),
        new("Game/case.ini", [new Slice(6, 1000, 1999)]),
        new("Game/empty.txt", [])
    ];

    private readonly FakeEpic _epic = new();

    private string Root => _epic.Root;

    private string Native(string name) => Path.Combine(Root, name.Replace('/', Path.DirectorySeparatorChar));

    private async Task<ResolvedManifest> StartAsync(bool withSha = true)
    {
        await _epic.InstallAsync(_epic.Manifest("1.0-CL-1", Old, withSha));
        AssertIsOld();
        File.WriteAllText(Native("Game/my mod.txt"), "mine");
        return _epic.Manifest("2.0-CL-2", New, withSha);
    }

    private void AssertIsOld()
    {
        var tree = FakeEpic.Tree(Root);
        tree.Remove("Game/my mod.txt");
        Assert.Equal(_epic.Expected(Old), tree);
        Assert.Equal("id-1.0-CL-1", InstallRecord.TryLoad(Root)!.ManifestId);
        Assert.True(InstallRecord.TryLoad(Root)!.IsComplete);
    }

    private async Task AssertIsNewAsync(params string[] missing)
    {
        var expected = _epic.Expected(New.Where(file => !missing.Contains(file.Name)), ("Game/my mod.txt", "mine"));
        Assert.Equal(expected, FakeEpic.Tree(Root));
        Assert.False(Directory.Exists(VersionSwitch.Folder(Root)));
        Assert.False(Directory.Exists(Native("Game/Removed")));

        var build = await InstalledBuildLoader.OpenAsync(_epic.Session, Root, CancellationToken.None);
        Assert.Equal("2.0-CL-2", build.Manifest.ShortVersion);
        Assert.Equal("id-2.0-CL-2", build.Record.ManifestId);
        Assert.Equal(missing, build.Record.Unavailable);
        Assert.True(build.Record.IsComplete);

        var report = await InstallVerifier.VerifyAsync(InstalledBuildLoader.SelectedFiles(build), Root, _ => { }, CancellationToken.None);
        Assert.True(report.IsHealthy);
        Assert.Equal(New.Length - missing.Length, report.Healthy);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task OnlyWhatChangedIsDownloadedAndTheResultIsExact(bool withSha)
    {
        var target = await StartAsync(withSha);
        var view = await _epic.SwitchAsync(target);

        Assert.Equal(JobState.Done, view.State);
        await AssertIsNewAsync();
        Assert.Equal([6u, 7u, 8u, 9u], _epic.Requests.Order());
        Assert.True(new FileInfo(Native("Game/fresh/new.bin")).IsReadOnly);
        Assert.Contains("case.ini", Directory.GetFiles(Native("Game")).Select(Path.GetFileName));
    }

    [Fact]
    public async Task ThePromisedDownloadSizeIsTheRealOne()
    {
        var job = await _epic.PrepareAsync(await StartAsync());

        Assert.Equal(4L * FakeEpic.Window, job!.Plan.DownloadSize);
        Assert.Equal(new uint[] { 6, 7, 8, 9 }.Select(Samples.Guid).ToHashSet(), job.Plan.RemoteChunks.ToHashSet());
        Assert.Equal(3L * FakeEpic.Window, job.Plan.ReusedSize);
    }

    [Fact]
    public async Task TheNextResumeDoesNotDownloadAnythingAgain()
    {
        await _epic.SwitchAsync(await StartAsync());
        _epic.Requests.Clear();

        var build = await InstalledBuildLoader.OpenAsync(_epic.Session, Root, CancellationToken.None);
        var job = DownloadWorkflow.CreateQuietly(_epic.Session, new DownloadRequest { Source = build.Source, InstallRoot = Root, Tags = null });
        Assert.True(job.Plan.IsEmpty);
    }

    [Fact]
    public async Task TheOldBuildIsUntouchedUntilEverythingIsReady()
    {
        var target = await StartAsync();
        var job = await _epic.PrepareAsync(target);
        AssertIsOld();

        var hold = _epic.Held[9] = new TaskCompletionSource();
        _epic.Session.Downloads.Enqueue(job!);
        await _epic.WaitAsync(job!.Id, view => view.Progress?.FilesDone >= 3);
        AssertIsOld();

        hold.SetResult();
        await _epic.WaitAsync(job.Id, view => view.State == JobState.Done);
        await AssertIsNewAsync();
    }

    [Fact]
    public async Task CancellingLeavesTheBuildExactlyAsItWas()
    {
        var target = await StartAsync();
        var before = FakeEpic.Tree(Root, withState: true);
        var job = await _epic.PrepareAsync(target);

        _epic.Held[9] = new TaskCompletionSource();
        _epic.Session.Downloads.Enqueue(job!);
        await _epic.WaitAsync(job!.Id, view => view.Progress?.FilesDone >= 2);
        await _epic.Session.Downloads.CancelAsync(job.Id, discard: true);
        await _epic.WaitAsync(job.Id, view => view.State == JobState.Cancelled);

        var after = FakeEpic.Tree(Root, withState: true);
        Assert.Equal(before, after);
        Assert.False(Directory.Exists(VersionSwitch.Folder(Root)));
    }

    [Theory]
    [InlineData("Game/changed.pak")]
    [InlineData("Game/Removed/deep/gone.txt")]
    [InlineData("Game/sub/lib.dll")]
    public async Task AFileInUsePutsEverythingBackAndTryingAgainFinishesIt(string locked)
    {
        var target = await StartAsync();
        var job = await _epic.PrepareAsync(target);

        using (new FileStream(Native(locked), FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            _epic.Session.Downloads.Enqueue(job!);
            var failed = await _epic.WaitAsync(job!.Id, view => view.IsFinished);
            Assert.Equal(JobState.Failed, failed.State);
            Assert.Contains("in use", failed.Message);
            Assert.Contains(Path.GetFileName(locked), failed.Message);
            AssertIsOld();
        }

        _epic.Requests.Clear();
        _epic.Session.Downloads.Resume(job.Id);
        Assert.Equal(JobState.Done, (await _epic.WaitAsync(job.Id, view => view.IsFinished)).State);
        await AssertIsNewAsync();
        Assert.Empty(_epic.Requests);
    }

    private async Task<List<(string From, string To)>> ReadyToSwapAsync()
    {
        var target = await StartAsync();
        var job = await _epic.PrepareAsync(target);

        using (new FileStream(Native("Game/Removed/deep/gone.txt"), FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            _epic.Session.Downloads.Enqueue(job!);
            await _epic.WaitAsync(job!.Id, view => view.State == JobState.Failed);
        }

        _epic.Session.Downloads.Remove(job.Id);
        var state = VersionSwitch.Load(Root)!;
        state.Ready = true;
        VersionSwitch.Save(Root, state);

        var aside = VersionSwitch.OldFiles(Root);
        var fresh = VersionSwitch.NewFiles(Root);
        List<(string, string)> moves =
            [(Native("Game/Removed/deep/gone.txt"), Path.Combine(aside, "Game", "Removed", "deep", "gone.txt"))];

        foreach (var name in new[] { "Game/case.ini", "Game/changed.pak", "Game/empty.txt", "Game/fresh/new.bin", "Game/sub/lib.dll" })
        {
            var path = name.Replace('/', Path.DirectorySeparatorChar);
            if (File.Exists(Path.Combine(Root, path))) moves.Add((Path.Combine(Root, path), Path.Combine(aside, path)));
            moves.Add((Path.Combine(fresh, path), Path.Combine(Root, path)));
        }

        return moves;
    }

    private static void Do(IEnumerable<(string From, string To)> moves)
    {
        foreach (var (from, to) in moves)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(to)!);
            File.Move(from, to);
        }
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    [InlineData(5)]
    [InlineData(6)]
    [InlineData(7)]
    [InlineData(8)]
    [InlineData(9)]
    public async Task ACrashInTheMiddleOfTheSwapIsFinishedNextTime(int done)
    {
        var moves = await ReadyToSwapAsync();
        Assert.Equal(9, moves.Count);
        Do(moves.Take(done));

        _epic.Restart();
        Assert.True(VersionSwitch.Recover(Root));
        await AssertIsNewAsync();
        Assert.False(VersionSwitch.Recover(Root));
    }

    [Fact]
    public async Task ACrashedSwapThatIsBlockedLosesNothingAndFinishesLater()
    {
        var moves = await ReadyToSwapAsync();
        Do(moves.Take(3));
        var everything = FakeEpic.Tree(Root, withState: true).Values.Order().ToList();

        using (new FileStream(Native("Game/sub/lib.dll"), FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            Assert.ThrowsAny<IOException>(() => VersionSwitch.Recover(Root));
            Assert.True(VersionSwitch.Load(Root)!.Ready);
            Assert.Equal(everything, FakeEpic.Tree(Root, withState: true).Values.Order());
        }

        Assert.True(VersionSwitch.Recover(Root));
        await AssertIsNewAsync();
    }

    [Fact]
    public async Task OpeningTheBuildFinishesACrashedSwap()
    {
        Do((await ReadyToSwapAsync()).Take(4));
        _epic.Restart();
        await AssertIsNewAfterOpeningAsync();
    }

    private async Task AssertIsNewAfterOpeningAsync()
    {
        var build = await InstalledBuildLoader.OpenAsync(_epic.Session, Root, CancellationToken.None);
        Assert.Equal("2.0-CL-2", build.Manifest.ShortVersion);
        await AssertIsNewAsync();
    }

    [Fact]
    public async Task ClosingTheAppHalfwayCarriesOnWithoutDownloadingItTwice()
    {
        var target = await StartAsync();
        var job = await _epic.PrepareAsync(target);
        _epic.Held[9] = new TaskCompletionSource();
        _epic.Session.Downloads.Enqueue(job!);
        await _epic.WaitAsync(job!.Id, view => view.Progress?.FilesDone >= 4);

        var pending = Directory.GetFiles(_epic.Session.Paths.Pending, "*.json").Single();
        var saved = JsonSerializer.Deserialize(File.ReadAllText(pending), AppJson.Default.SavedQueue)!.Jobs.Single();
        Assert.True(saved.IsSwitch);

        _epic.Restart();
        _epic.Held.TryRemove(9, out _);
        _epic.Requests.Clear();
        AssertIsOld();

        await new QueueRestore(_epic.Session).AdoptAsync([saved], CancellationToken.None);
        var restored = _epic.Session.Downloads.Snapshot().Single();
        Assert.True(restored.IsSwitch);
        Assert.Equal(JobState.Done, (await _epic.WaitAsync(restored.Id, view => view.IsFinished)).State);
        await AssertIsNewAsync();
        Assert.Equal([9u], _epic.Requests);
    }

    [Fact]
    public async Task ADamagedSharedFileIsNoticedAndReplaced()
    {
        var target = await StartAsync();
        Damage(Native(Same.Name), 5000);

        Assert.Equal(JobState.Done, (await _epic.SwitchAsync(target)).State);
        await AssertIsNewAsync();
        Assert.Contains(1u, _epic.Requests);
    }

    [Fact]
    public async Task AFileThatChangesWhileItDownloadsIsStillRightAtTheEnd()
    {
        var target = await StartAsync();
        var job = await _epic.PrepareAsync(target);
        var hold = _epic.Held[9] = new TaskCompletionSource();
        _epic.Session.Downloads.Enqueue(job!);
        await _epic.WaitAsync(job!.Id, view => view.Progress?.FilesDone >= 2);

        Damage(Native(Same.Name), 77);
        hold.SetResult();

        Assert.Equal(JobState.Done, (await _epic.WaitAsync(job.Id, view => view.IsFinished)).State);
        await AssertIsNewAsync();
    }

    [Fact]
    public async Task DamagedPiecesOfTheOldBuildAreDownloadedInstead()
    {
        var target = await StartAsync();
        Damage(Native("Game/changed.pak"), 10);

        Assert.Equal(JobState.Done, (await _epic.SwitchAsync(target)).State);
        await AssertIsNewAsync();
        Assert.Equal([3u, 6u, 7u, 8u, 9u], _epic.Requests.Order());
    }

    [Fact]
    public async Task ANewFileThatGoesBadOnDiskIsFixedBeforeItReplacesAnything()
    {
        var target = await StartAsync();
        var job = await _epic.PrepareAsync(target);
        _epic.Held[9] = new TaskCompletionSource();
        _epic.Session.Downloads.Enqueue(job!);
        await _epic.WaitAsync(job!.Id, view => view.Progress?.FilesDone >= 4);
        _epic.Session.Downloads.Pause(job.Id);
        await _epic.WaitAsync(job.Id, view => view.State == JobState.Paused);

        Damage(Path.Combine(VersionSwitch.NewFiles(Root), "Game", "changed.pak"), 2_000_000);
        _epic.Held.TryRemove(9, out _);
        _epic.Session.Downloads.Resume(job.Id);

        Assert.Equal(JobState.Done, (await _epic.WaitAsync(job.Id, view => view.IsFinished)).State);
        await AssertIsNewAsync();
    }

    [Fact]
    public void TheCheckIsNotCountedAsSomethingLeftToDownload()
    {
        var downloading = Samples.Job(Guid.NewGuid(), JobState.Queued) with
        {
            Progress = new DownloadProgress(30, 100, 30, 200, 0, 1, 0, 1, 0, 0, 0d, 0d, TimeSpan.Zero, TimeSpan.Zero, "file")
        };
        var checking = downloading with { Progress = downloading.Progress!.Value with { Step = "checking the new files" } };

        Assert.Equal(70, downloading.Remaining);
        Assert.Equal(0, checking.Remaining);
        Assert.Equal("checking the new files", checking.Progress!.Value.Activity);
        Assert.False((checking.Progress!.Value with { DownloadedBytes = 100 }).IsWriting);
        Assert.True((downloading.Progress!.Value with { DownloadedBytes = 100 }).IsWriting);
    }

    [Fact]
    public async Task PiecesEpicRemovedAreNotNeededWhenTheOldBuildHasThem()
    {
        var target = await StartAsync();
        foreach (var chunk in new uint[] { 1, 2, 3, 4, 5 }) _epic.Gone[chunk] = true;

        Assert.Equal(JobState.Done, (await _epic.SwitchAsync(target)).State);
        await AssertIsNewAsync();
    }

    [Fact]
    public async Task AWorkingBuildIsNotReplacedByAnIncompleteOneWithoutAsking()
    {
        var target = await StartAsync();
        _epic.Gone[7] = true;

        Assert.Null(await _epic.PrepareAsync(target));
        AssertIsOld();
        Assert.False(Directory.Exists(VersionSwitch.Folder(Root)));
    }

    [Fact]
    public async Task MissingFilesAreListedAndNoOldFileIsLeftInTheirPlace()
    {
        var target = await StartAsync();
        _epic.Gone[7] = true;

        var view = await _epic.SwitchAsync(target, skipMissing: true);
        Assert.Equal(JobState.Done, view.State);
        Assert.Contains("1 file", view.Message);
        await AssertIsNewAsync("Game/changed.pak");
    }

    [Fact]
    public async Task NothingElseCanBeAddedWhileASwitchIsPaused()
    {
        var target = await StartAsync();
        var job = await _epic.PrepareAsync(target);
        job!.Move(JobState.Paused);
        _epic.Session.Downloads.Enqueue(job);

        var addon = _epic.Manifest("1.0-CL-1", [new("Game/uefn.exe", [new Slice(20, 0, 4000)])], app: "Fortnite_Studio");
        Assert.Null(await DownloadWorkflow.PrepareAsync(_epic.Session, new DownloadRequest
        {
            Source = addon, InstallRoot = Root, Tags = null, IsAddon = true, AssumeYes = true
        }, CancellationToken.None));
        AssertIsOld();
    }

    [Fact]
    public async Task UefnIsRemovedWithTheOldVersion()
    {
        var target = await StartAsync();
        FakeFile[] editor = [new("Game/Editor/uefn.exe", [new Slice(20, 0, 4000)]), Same];
        var addon = _epic.Manifest("1.0-CL-1", editor, app: "Fortnite_Studio") with { ManifestId = "uefn" };
        var job = DownloadWorkflow.CreateQuietly(_epic.Session, new DownloadRequest
        {
            Source = addon, InstallRoot = Root, Tags = null, IsAddon = true
        });
        _epic.Session.Downloads.Enqueue(job);
        await _epic.WaitAsync(job.Id, view => view.State == JobState.Done);
        Assert.True(File.Exists(Native("Game/Editor/uefn.exe")));
        Assert.True(InstallRecord.TryLoad(Root)!.HasUefn);

        Assert.Equal(JobState.Done, (await _epic.SwitchAsync(target)).State);
        await AssertIsNewAsync();
        Assert.False(InstallRecord.TryLoad(Root)!.HasUefn);
        Assert.False(File.Exists(InstallRecord.UefnManifestPath(Root)));
    }

    [Fact]
    public async Task SwitchingThereAndBackGivesTheFirstBuildAgain()
    {
        var target = await StartAsync();
        Assert.Equal(JobState.Done, (await _epic.SwitchAsync(target)).State);
        Assert.Equal(JobState.Done, (await _epic.SwitchAsync(_epic.Manifest("1.0-CL-1", Old))).State);
        AssertIsOld();
    }

    [Fact]
    public async Task ADifferentTargetStartsFresh()
    {
        var target = await StartAsync();
        Assert.NotNull(await _epic.PrepareAsync(target));
        File.WriteAllText(Path.Combine(VersionSwitch.Folder(Root), "leftover"), "x");

        FakeFile[] third = [Same, new("Game/third.bin", [FakeEpic.Whole(30)])];
        Assert.Equal(JobState.Done, (await _epic.SwitchAsync(_epic.Manifest("3.0-CL-3", third))).State);
        Assert.Equal(_epic.Expected(third, ("Game/my mod.txt", "mine")), FakeEpic.Tree(Root));
    }

    [Fact]
    public async Task AnotherBuildDownloadedOverItGetsItsOwnManifest()
    {
        var target = await StartAsync();
        await _epic.InstallAsync(target);
        var build = await InstalledBuildLoader.OpenAsync(_epic.Session, Root, CancellationToken.None);
        Assert.Equal("2.0-CL-2", build.Manifest.ShortVersion);
    }

    [Fact]
    public void PartsAreCarriedOverByPreset()
    {
        FakeFile Tagged(string name, uint chunk, params string[] tags) => new(name, [new Slice(chunk, 0, 10)], Tags: tags);
        var from = _epic.Manifest("1.0-CL-1", [Tagged("core", 1), Tagged("de.pak", 2, "language.de"), Tagged("fr.pak", 3, "language.fr")]).Manifest;
        var to = _epic.Manifest("2.0-CL-2", [Tagged("core", 1), Tagged("de.pak", 2, "language.de"), Tagged("es.pak", 3, "language.es")]).Manifest;
        var everything = TagPresets.Intersect(TagPresets.Full.Resolve(InstallTagCatalog.Summarise(from)), from);

        Assert.Equal(new TagMatch(null, true), SwitchWorkflow.MatchTags(from, null, to));

        var full = SwitchWorkflow.MatchTags(from, everything, to);
        Assert.True(full.IsCertain);
        Assert.Equal(["", "language.de", "language.es"], full.Tags!.Order(StringComparer.Ordinal));

        var custom = SwitchWorkflow.MatchTags(from, ["", "language.fr"], to);
        Assert.False(custom.IsCertain);
        Assert.Equal([""], custom.Tags);
    }

    [Theory]
    [InlineData("18.30", "19.00-CL-3")]
    [InlineData("18.20", "18.20-CL-2")]
    [InlineData("99.0", "20.00-CL-4")]
    [InlineData("9.41", "18.20-CL-2")]
    [InlineData("odd", null)]
    public void TheListStartsAtTheNextVersion(string current, string? expected)
    {
        List<ReleaseEntry> entries =
        [
            .. new[] { "2.5-CL-1", "18.20-CL-2", "19.00-CL-3", "20.00-CL-4" }
                .Select(version => new ReleaseEntry { Season = "Season", Version = version })
        ];

        Assert.Equal(expected, SwitchWorkflow.Nearest(entries, current)?.Version);
    }

    [Fact]
    public void TheRollingHashMatchesEpicsTool()
    {
        Assert.Equal(0ul, ChunkHash.Rolling([]));
        Assert.Equal(0xe1105e17db2be538ul, ChunkHash.Rolling("Legendary Sharp"u8));
    }

    private static void Damage(string path, long offset)
    {
        var info = new FileInfo(path);
        var readOnly = info.IsReadOnly;
        info.IsReadOnly = false;

        using (var stream = new FileStream(path, FileMode.Open, FileAccess.ReadWrite))
        {
            stream.Position = offset;
            var value = stream.ReadByte();
            stream.Position = offset;
            stream.WriteByte((byte)(value ^ 0xFF));
        }

        info.IsReadOnly = readOnly;
    }

    public void Dispose() => _epic.Dispose();
}
