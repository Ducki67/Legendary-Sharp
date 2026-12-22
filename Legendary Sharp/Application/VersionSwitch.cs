using System.Text.Json;
using System.Text.Json.Serialization;
using Legendary_Sharp.Downloader;
using Legendary_Sharp.Downloader.Manifest;
using Legendary_Sharp.Fortnite;

namespace Legendary_Sharp.Application;

internal sealed class KeptFile
{
    [JsonPropertyName("name")] public string Name { get; set; } = string.Empty;

    [JsonPropertyName("ticks")] public long Ticks { get; set; }
}

internal sealed class SwitchState
{
    [JsonPropertyName("from")] public string From { get; set; } = string.Empty;

    [JsonPropertyName("fromVersion")] public string FromVersion { get; set; } = string.Empty;

    [JsonPropertyName("to")] public string To { get; set; } = string.Empty;

    [JsonPropertyName("toVersion")] public string ToVersion { get; set; } = string.Empty;

    [JsonPropertyName("tags")] public List<string>? Tags { get; set; }

    [JsonPropertyName("kept")] public List<KeptFile> Kept { get; set; } = [];

    [JsonPropertyName("old")] public List<string> Old { get; set; } = [];

    [JsonPropertyName("missing")] public List<string> Missing { get; set; } = [];

    [JsonPropertyName("ready")] public bool Ready { get; set; }

    public bool Matches(string from, string to, IReadOnlyList<string>? tags) =>
        From == from && To == to && (Tags is null) == (tags is null) &&
        (Tags is null || tags is null || Tags.ToHashSet(StringComparer.Ordinal).SetEquals(tags));
}

internal static class VersionSwitch
{
    private const string FolderName = "switch";
    private const int Attempts = 4;

    public static string Folder(string root) => Path.Combine(InstallRecord.StateDirectory(root), FolderName);

    public static string NewFiles(string root) => Path.Combine(Folder(root), "files");

    public static string OldFiles(string root) => Path.Combine(Folder(root), "old");

    public static string TargetManifest(string root) => Path.Combine(Folder(root), InstallRecord.ManifestName);

    public static string SourceManifest(string root) => Path.Combine(Folder(root), "from.bin");

    private static string StatePath(string root) => Path.Combine(Folder(root), "switch.json");

    public static bool Exists(string root) => Directory.Exists(Folder(root));

    public static SwitchState? Load(string root)
    {
        try
        {
            var path = StatePath(root);
            if (!File.Exists(path)) return null;

            var state = JsonSerializer.Deserialize(File.ReadAllText(path), AppJson.Default.SwitchState);
            return state is not null && state.Old.Concat(state.Kept.Select(file => file.Name)).All(Naming.IsSafePath)
                ? state
                : null;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException)
        {
            return null;
        }
    }

    public static void Save(string root, SwitchState state)
    {
        Directory.CreateDirectory(Folder(root));
        AtomicFile.WriteAllText(StatePath(root), JsonSerializer.Serialize(state, AppJson.Default.SwitchState));
    }

    public static List<FileEntry> Unchanged(IEnumerable<FileEntry> old, IEnumerable<FileEntry> wanted)
    {
        var known = new Dictionary<string, FileEntry>(StringComparer.Ordinal);
        foreach (var file in old) known[file.FileName] = file;

        return
        [
            .. wanted.Where(file => file.ShaHash.Length == 20 &&
                                    known.TryGetValue(file.FileName, out var before) &&
                                    before.Size == file.Size &&
                                    before.ShaHash.AsSpan().SequenceEqual(file.ShaHash))
        ];
    }

    public static long Stamp(string root, FileEntry file) =>
        new FileInfo(Path.Combine(root, file.ToNativePath())).LastWriteTimeUtc.Ticks;

    public static HashSet<string> StillKept(SwitchState state, BuildManifest manifest, string root)
    {
        var byName = manifest.Files.ToDictionary(file => file.FileName, StringComparer.Ordinal);
        var kept = new List<KeptFile>();
        var changed = false;

        foreach (var entry in state.Kept)
        {
            if (byName.TryGetValue(entry.Name, out var file) && Holds(root, file, entry, ref changed)) kept.Add(entry);
            else changed = true;
        }

        if (changed)
        {
            state.Kept = kept;
            Save(root, state);
        }

        return kept.Select(file => file.Name).ToHashSet(StringComparer.Ordinal);
    }

    private static bool Holds(string root, FileEntry file, KeptFile entry, ref bool changed)
    {
        var info = new FileInfo(Path.Combine(root, file.ToNativePath()));
        if (!info.Exists || info.Length != file.Size) return false;
        if (info.LastWriteTimeUtc.Ticks == entry.Ticks) return true;

        changed = true;

        try
        {
            using var stream = new FileStream(info.FullName, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            if (!System.Security.Cryptography.SHA1.HashData(stream).AsSpan().SequenceEqual(file.ShaHash)) return false;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            return false;
        }

        entry.Ticks = info.LastWriteTimeUtc.Ticks;
        return true;
    }

    public static LocalChunks OpenLocal(DownloadRequest request, string root)
    {
        var from = request.SwitchFrom ?? throw new InvalidOperationException("This is not a version switch.");
        var old = Load(root)?.Old.ToHashSet(StringComparer.Ordinal) ?? [];
        return LocalChunks.Index(from, from.Files.Where(file => old.Contains(file.FileName)), root, request.Source.Manifest);
    }

    public static DownloadPlan BuildPlan(DownloadRequest request, string root, ResumeLog resume, LocalChunks local)
    {
        var manifest = request.Source.Manifest;
        var state = Load(root);

        if (state is null || !state.Matches(state.From, request.Source.ManifestId, request.Tags))
            throw new InvalidOperationException("What this switch had prepared is gone. Start it again from My builds.");

        if (InstallRecord.TryLoad(root)?.ManifestId != state.From)
            throw new InvalidOperationException("The build in this folder changed since the switch started. Start it again from My builds.");

        var files = NewFiles(root);
        return DownloadPlanner.Create(manifest, request.Tags, resume.Scan(manifest, files).Completed,
            resume.LoadPartial(manifest, files), StillKept(state, manifest, root), local.Available);
    }

    public static async Task<bool> CheckAsync(
        DownloadRequest request,
        string root,
        ResumeLog resume,
        IReadOnlySet<string> missing,
        Action<VerifyProgress> onProgress,
        CancellationToken cancellation)
    {
        var state = Load(root) ?? throw new InvalidOperationException("What this switch had prepared is gone.");
        var before = state.Kept.Count;
        var kept = StillKept(state, request.Source.Manifest, root);
        var files = NewFiles(root);

        var staged = DownloadPlanner.SelectFiles(request.Source.Manifest, request.Tags)
            .Where(file => !kept.Contains(file.FileName) && !missing.Contains(file.FileName))
            .ToList();

        var report = await InstallVerifier.VerifyAsync(staged, files, onProgress, cancellation).ConfigureAwait(false);

        if (!report.IsHealthy)
        {
            resume.Forget(report.NeedsRepair.Select(file => file.FileName).ToHashSet(StringComparer.Ordinal));
            InstallDiscard.DeleteAll(files, report.Damaged, cancellation);
        }

        return report.IsHealthy && kept.Count == before;
    }

    public static bool Finish(string root)
    {
        var state = Load(root) ?? throw new InvalidOperationException("What this switch had prepared is gone.");
        var manifest = ManifestLoader.Parse(File.ReadAllBytes(TargetManifest(root)));
        var missing = state.Missing.ToHashSet(StringComparer.Ordinal);
        var final = DownloadPlanner.SelectFiles(manifest, state.Tags)
            .Where(file => !missing.Contains(file.FileName))
            .ToList();

        Swap(root, state, final);

        using (var resume = ResumeLog.Open(InstallRecord.StateDirectory(root)))
        {
            resume.Clear();
            resume.MarkComplete(final);
        }

        using (var addon = ResumeLog.Open(InstallRecord.StateDirectory(root), ResumeLog.AddonLog)) addon.Clear();

        AtomicFile.WriteAllBytes(InstallRecord.ManifestPath(root), File.ReadAllBytes(TargetManifest(root)));
        File.Delete(InstallRecord.UefnManifestPath(root));

        var record = InstallRecord.TryLoad(root) ?? new InstallRecord();
        record.BuildVersion = manifest.BuildVersion;
        record.ManifestId = state.To;
        record.AppName = manifest.AppName;
        record.LaunchExe = manifest.LaunchExe;
        record.InstallTags = [.. state.Tags ?? []];
        record.InstallSize = DownloadPlanner.SelectFiles(manifest, state.Tags).Sum(file => file.Size);
        record.Unavailable = [.. state.Missing];
        record.UefnManifestId = string.Empty;
        record.UefnInstalledUtc = null;
        record.CompletedUtc = DateTime.UtcNow;
        record.Save(root);

        File.Delete(StatePath(root));
        InstallDiscard.Tidy(root, state.Old.Select(name => new FileEntry { FileName = name }));
        return Delete(Folder(root));
    }

    private static void Swap(string root, SwitchState state, IReadOnlyList<FileEntry> final)
    {
        var fresh = NewFiles(root);
        var aside = OldFiles(root);
        var wanted = final.Select(file => file.FileName).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var kept = state.Kept.Select(file => file.Name).ToHashSet(StringComparer.Ordinal);
        var before = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var name in state.Old) before[name] = name;

        var moved = new Stack<(string From, string To)>();

        var interrupted = Directory.Exists(aside) && Directory.EnumerateFiles(aside, "*", SearchOption.AllDirectories).Any()
                          || final.Any(file => !kept.Contains(file.FileName) && !File.Exists(Native(fresh, file.FileName)));

        void Move(string from, string to, string name)
        {
            MoveFile(from, to, name);
            moved.Push((from, to));
        }

        try
        {
            foreach (var name in state.Old.Where(name => !wanted.Contains(name)))
            {
                var target = Native(root, name);
                if (File.Exists(target)) Move(target, Native(aside, name), name);
            }

            foreach (var file in final)
            {
                var source = Native(fresh, file.FileName);
                if (!File.Exists(source)) continue;

                var replaced = before.GetValueOrDefault(file.FileName, file.FileName);
                if (File.Exists(Native(root, replaced))) Move(Native(root, replaced), Native(aside, replaced), replaced);
                Move(source, Native(root, file.FileName), file.FileName);
            }

            foreach (var file in final)
            {
                var info = new FileInfo(Native(root, file.FileName));
                if (!info.Exists || info.Length != file.Size)
                    throw new IOException($"{file.FileName} is missing after the switch.");
            }
        }
        catch when (!interrupted)
        {
            while (moved.TryPop(out var step)) MoveFile(step.To, step.From, Path.GetFileName(step.From));

            state.Ready = false;
            Save(root, state);
            throw;
        }
    }

    private static string Native(string folder, string name) =>
        Path.Combine(folder, name.Replace('/', Path.DirectorySeparatorChar));

    private static void MoveFile(string from, string to, string name)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(to)!);

        for (var attempt = 1; ; attempt++)
        {
            try
            {
                if (new FileInfo(to) is { Exists: true, IsReadOnly: true } blocked) blocked.IsReadOnly = false;
                File.Move(from, to, overwrite: true);
                return;
            }
            catch (Exception error) when (error is UnauthorizedAccessException || FileLocks.IsLockViolation(error))
            {
                if (attempt < Attempts)
                {
                    Thread.Sleep(200 * attempt);
                    continue;
                }

                throw FileLocks.InUse(from, name, error);
            }
        }
    }

    public static bool Recover(string root)
    {
        if (!Directory.Exists(Folder(root))) return false;

        if (!File.Exists(StatePath(root)))
        {
            Delete(Folder(root));
            return false;
        }

        if (Load(root) is not { Ready: true }) return false;

        Finish(root);
        return true;
    }

    public static DiscardOutcome Discard(string root)
    {
        if (Load(root) is { Ready: true }) return new DiscardOutcome(0, 1);

        var files = NewFiles(root);
        var count = Directory.Exists(files) ? Directory.EnumerateFiles(files, "*", SearchOption.AllDirectories).Count() : 0;
        return Delete(Folder(root)) ? new DiscardOutcome(count, 0) : new DiscardOutcome(0, Math.Max(1, count));
    }

    private static bool Delete(string folder)
    {
        for (var attempt = 1; Directory.Exists(folder); attempt++)
        {
            try
            {
                foreach (var path in Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories))
                    if (new FileInfo(path) is { IsReadOnly: true } file)
                        file.IsReadOnly = false;

                Directory.Delete(folder, true);
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                if (attempt >= Attempts) return false;
                Thread.Sleep(200 * attempt);
            }
        }

        return true;
    }
}
