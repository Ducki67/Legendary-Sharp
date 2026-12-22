using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using Legendary_Sharp.Application;
using Legendary_Sharp.Downloader;
using Legendary_Sharp.Downloader.Manifest;
using Legendary_Sharp.Fortnite;

namespace Legendary_Sharp.Tests;

internal readonly record struct Slice(uint Chunk, int Offset, int Size);

internal sealed record FakeFile(string Name, Slice[] Parts, bool ReadOnly = false, string[]? Tags = null);

internal sealed class FakeEpic : IDisposable
{
    public const int Window = 1024 * 1024;

    private readonly HttpListener _listener = new();
    private readonly ConcurrentDictionary<uint, byte[]> _chunks = new();

    public FakeEpic()
    {
        Folder = Path.Combine(Path.GetTempPath(), "lsharp-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Folder);

        using (var probe = new TcpListener(IPAddress.Loopback, 0))
        {
            probe.Start();
            Address = $"http://localhost:{((IPEndPoint)probe.LocalEndpoint).Port}";
        }

        _listener.Prefixes.Add(Address + "/");
        _listener.Start();
        _ = Task.Run(ServeAsync);
        Session = NewSession();
    }

    public string Folder { get; }

    public string Address { get; }

    public Session Session { get; private set; }

    public string Root => Path.Combine(Folder, "build");

    public ConcurrentBag<uint> Requests { get; } = [];

    public ConcurrentDictionary<uint, bool> Gone { get; } = new();

    public ConcurrentDictionary<uint, TaskCompletionSource> Held { get; } = new();

    public static Slice Whole(uint chunk) => new(chunk, 0, Window);

    public byte[] Chunk(uint id) => _chunks.GetOrAdd(id, static key =>
    {
        var data = new byte[Window];
        new Random((int)key).NextBytes(data);
        return data;
    });

    public byte[] Content(FakeFile file) =>
        [.. file.Parts.SelectMany(part => Chunk(part.Chunk).AsSpan(part.Offset, part.Size).ToArray())];

    public ResolvedManifest Manifest(string version, FakeFile[] files, bool withSha = true, string app = "Fortnite")
    {
        static string Blob(ReadOnlySpan<byte> bytes) => string.Concat(bytes.ToArray().Select(value => value.ToString("D3")));

        static string Number(ulong value)
        {
            var bytes = new byte[8];
            BinaryPrimitives.WriteUInt64LittleEndian(bytes, value);
            return Blob(bytes);
        }

        var ids = files.SelectMany(file => file.Parts).Select(part => part.Chunk).Distinct().ToList();
        string Map(Func<uint, string> value) =>
            "{" + string.Join(',', ids.Select(id => $"\"{Samples.Guid(id).ToHex()}\":\"{value(id)}\"")) + "}";

        var list = files.Select(file => $$"""
            { "Filename": "{{file.Name}}", "FileHash": "{{Blob(SHA1.HashData(Content(file)))}}",
              "bIsReadOnly": {{(file.ReadOnly ? "true" : "false")}},
              "InstallTags": [{{string.Join(',', (file.Tags ?? []).Select(tag => $"\"{tag}\""))}}],
              "FileChunkParts": [{{string.Join(',', file.Parts.Select(part =>
                  $$"""{ "Guid": "{{Samples.Guid(part.Chunk).ToHex()}}", "Offset": "{{Number((ulong)part.Offset)}}", "Size": "{{Number((ulong)part.Size)}}" }"""))}}] }
            """);

        var json = $$"""
            { "ManifestFileVersion": "013000000000", "AppNameString": "{{app}}",
              "BuildVersionString": "++Fortnite+Release-{{version}}-Windows",
              "FileManifestList": [{{string.Join(',', list)}}],
              "ChunkHashList": {{Map(id => Number(ChunkHash.Rolling(Chunk(id))))}},
              "ChunkShaList": {{Map(id => withSha ? Convert.ToHexString(SHA1.HashData(Chunk(id))) : new string('0', 40))}},
              "DataGroupList": {{Map(_ => "007")}},
              "ChunkFilesizeList": {{Map(_ => Number(Window))}} }
            """;

        var path = Path.Combine(Folder, $"{version}.manifest");
        File.WriteAllText(path, json);
        return new ResolvedManifest(ManifestLoader.Parse(Encoding.UTF8.GetBytes(json)), $"id-{version}", path, null);
    }

    public void Restart()
    {
        Session.Dispose();
        Session = NewSession();
    }

    private Session NewSession() => Session.Create(AppPaths.At(Path.Combine(Folder, "app")), new AppSettings
    {
        Mirrors = [Address],
        Workers = 4,
        CacheBudgetMiB = 64,
        OfferUefn = false,
        EaseOff = false,
        DiskGuardGiB = 0
    });

    public async Task<JobView> InstallAsync(ResolvedManifest build, List<string>? tags = null)
    {
        var job = DownloadWorkflow.CreateQuietly(Session, new DownloadRequest { Source = build, InstallRoot = Root, Tags = tags });
        Session.Downloads.Enqueue(job);
        var view = await WaitAsync(job.Id, state => state.IsFinished);
        Assert.Equal(JobState.Done, view.State);
        Requests.Clear();
        return view;
    }

    public async Task<DownloadJob?> PrepareAsync(ResolvedManifest target, List<string>? tags = null, bool skipMissing = false) =>
        await SwitchWorkflow.PrepareAsync(Session,
            await InstalledBuildLoader.OpenAsync(Session, Root, CancellationToken.None), target, tags, skipMissing, true,
            CancellationToken.None);

    public async Task<JobView> SwitchAsync(ResolvedManifest target, List<string>? tags = null, bool skipMissing = false)
    {
        var job = await PrepareAsync(target, tags, skipMissing);
        Assert.NotNull(job);
        Session.Downloads.Enqueue(job);
        return await WaitAsync(job.Id, view => view.IsFinished || view.State is JobState.Paused or JobState.NeedsAttention);
    }

    public async Task<JobView> WaitAsync(Guid id, Func<JobView, bool> until)
    {
        var deadline = DateTime.UtcNow.AddSeconds(40);

        while (true)
        {
            var view = Session.Downloads.Snapshot().First(job => job.Id == id);
            if (until(view)) return view;
            Assert.True(DateTime.UtcNow < deadline, $"Still {view.State}: {view.Message}");
            await Task.Delay(15);
        }
    }

    public static SortedDictionary<string, string> Tree(string root, bool withState = false)
    {
        var tree = new SortedDictionary<string, string>(StringComparer.Ordinal);

        foreach (var path in Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories))
        {
            var name = Path.GetRelativePath(root, path).Replace('\\', '/');
            if (!withState && name.StartsWith(InstallRecord.FolderName, StringComparison.Ordinal)) continue;
            tree[name] = Convert.ToHexString(SHA1.HashData(File.ReadAllBytes(path)));
        }

        return tree;
    }

    public SortedDictionary<string, string> Expected(IEnumerable<FakeFile> files, params (string Name, string Text)[] extra)
    {
        var tree = new SortedDictionary<string, string>(StringComparer.Ordinal);
        foreach (var file in files) tree[file.Name] = Convert.ToHexString(SHA1.HashData(Content(file)));
        foreach (var (name, text) in extra) tree[name] = Convert.ToHexString(SHA1.HashData(Encoding.UTF8.GetBytes(text)));
        return tree;
    }

    private async Task ServeAsync()
    {
        while (_listener.IsListening)
        {
            HttpListenerContext context;

            try
            {
                context = await _listener.GetContextAsync();
            }
            catch (Exception error) when (error is HttpListenerException or ObjectDisposedException or InvalidOperationException)
            {
                return;
            }

            _ = Task.Run(() => AnswerAsync(context));
        }
    }

    private async Task AnswerAsync(HttpListenerContext context)
    {
        try
        {
            var name = Path.GetFileNameWithoutExtension(context.Request.Url!.AbsolutePath);
            var isChunk = context.Request.Url.AbsolutePath.EndsWith(".chunk", StringComparison.Ordinal);
            var id = isChunk ? Convert.ToUInt32(name[^8..], 16) : 0;

            if (!isChunk || Gone.ContainsKey(id)) context.Response.StatusCode = 404;
            else if (context.Request.HttpMethod == "GET")
            {
                Requests.Add(id);
                if (Held.TryGetValue(id, out var held)) await held.Task;

                var data = Chunk(id);
                var packed = new byte[66 + data.Length];
                BinaryPrimitives.WriteUInt32LittleEndian(packed, 0xB1FE3AA2);
                BinaryPrimitives.WriteUInt32LittleEndian(packed.AsSpan(4), 3);
                BinaryPrimitives.WriteUInt32LittleEndian(packed.AsSpan(8), 66);
                BinaryPrimitives.WriteUInt32LittleEndian(packed.AsSpan(12), (uint)data.Length);
                SHA1.HashData(data).CopyTo(packed.AsSpan(41));
                packed[61] = 2;
                BinaryPrimitives.WriteUInt32LittleEndian(packed.AsSpan(62), (uint)data.Length);
                data.CopyTo(packed.AsSpan(66));
                context.Response.ContentLength64 = packed.Length;
                await context.Response.OutputStream.WriteAsync(packed);
            }

            context.Response.Close();
        }
        catch (Exception error) when (error is HttpListenerException or ObjectDisposedException or InvalidOperationException)
        {
        }
    }

    public static void Unlock(string folder)
    {
        foreach (var path in Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories))
            File.SetAttributes(path, FileAttributes.Normal);
    }

    public void Dispose()
    {
        foreach (var held in Held.Values) held.TrySetResult();
        Session.Dispose();
        _listener.Close();

        try
        {
            Unlock(Folder);
            Directory.Delete(Folder, true);
        }
        catch (IOException)
        {
        }
    }
}
