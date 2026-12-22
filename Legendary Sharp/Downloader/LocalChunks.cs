using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using Legendary_Sharp.Downloader.Manifest;
using Microsoft.Win32.SafeHandles;

namespace Legendary_Sharp.Downloader;

internal sealed class LocalChunks : IDisposable
{
    private readonly record struct Piece(string Path, long FileOffset, int ChunkOffset, int Size);

    private readonly Dictionary<ChunkGuid, List<Piece>> _pieces;
    private readonly ConcurrentDictionary<string, Lazy<SafeFileHandle>> _handles = new(StringComparer.Ordinal);

    private long _reused;

    private LocalChunks(Dictionary<ChunkGuid, List<Piece>> pieces)
    {
        _pieces = pieces;
        Available = pieces.Keys.ToHashSet();
    }

    public IReadOnlySet<ChunkGuid> Available { get; }

    public long Reused => Interlocked.Read(ref _reused);

    public static LocalChunks Index(BuildManifest from, IEnumerable<FileEntry> files, string root, BuildManifest to)
    {
        var pieces = new Dictionary<ChunkGuid, List<Piece>>();

        foreach (var file in files)
        {
            var path = Path.Combine(root, file.ToNativePath());
            var info = new FileInfo(path);
            if (!info.Exists || info.Length != file.Size) continue;

            long offset = 0;

            foreach (var part in file.Parts)
            {
                if (to.Find(part.Guid) is { } wanted && from.Find(part.Guid)?.WindowSize == wanted.WindowSize)
                {
                    ref var list = ref CollectionsMarshal.GetValueRefOrAddDefault(pieces, part.Guid, out _);
                    (list ??= []).Add(new Piece(path, offset, (int)part.Offset, (int)part.Size));
                }

                offset += part.Size;
            }
        }

        var whole = new Dictionary<ChunkGuid, List<Piece>>();

        foreach (var (guid, found) in pieces)
            if (Cover(found, (int)to.Chunk(guid).WindowSize) is { } cover)
                whole[guid] = cover;

        return new LocalChunks(whole);
    }

    public async Task<byte[]?> ReadAsync(ChunkInfo chunk, CancellationToken cancellation)
    {
        if (!_pieces.TryGetValue(chunk.Guid, out var pieces)) return null;

        var data = new byte[chunk.WindowSize];

        try
        {
            foreach (var piece in pieces)
            {
                var handle = _handles.GetOrAdd(piece.Path, path => new Lazy<SafeFileHandle>(() => File.OpenHandle(
                    path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, FileOptions.Asynchronous))).Value;
                var target = data.AsMemory(piece.ChunkOffset, piece.Size);
                var offset = piece.FileOffset;

                while (target.Length > 0)
                {
                    var read = await RandomAccess.ReadAsync(handle, target, offset, cancellation).ConfigureAwait(false);
                    if (read == 0) return null;
                    target = target[read..];
                    offset += read;
                }
            }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            return null;
        }

        if (!ChunkHash.Matches(data, chunk)) return null;

        Interlocked.Add(ref _reused, chunk.CompressedSize);
        return data;
    }

    private static List<Piece>? Cover(List<Piece> pieces, int size)
    {
        pieces.Sort(static (left, right) => left.ChunkOffset != right.ChunkOffset
            ? left.ChunkOffset.CompareTo(right.ChunkOffset)
            : right.Size.CompareTo(left.Size));

        var cover = new List<Piece>();
        var covered = 0;
        var index = 0;

        while (covered < size)
        {
            Piece? best = null;

            for (; index < pieces.Count && pieces[index].ChunkOffset <= covered; index++)
                if (best is not { } current || pieces[index].ChunkOffset + pieces[index].Size > current.ChunkOffset + current.Size)
                    best = pieces[index];

            if (best is not { } piece || piece.ChunkOffset + piece.Size <= covered) return null;

            cover.Add(piece);
            covered = piece.ChunkOffset + piece.Size;
        }

        return covered == size ? cover : null;
    }

    public void Dispose()
    {
        foreach (var handle in _handles.Values)
        {
            try
            {
                handle.Value.Dispose();
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
            }
        }

        _handles.Clear();
    }
}
