using Legendary_Sharp.Application;
using Legendary_Sharp.Downloader.Manifest;

namespace Legendary_Sharp.Tests;

internal static class Samples
{
    public const uint ChunkSize = 1000;

    public static ChunkGuid Guid(uint id) => new(0, 0, 0, id);

    public static FileEntry File(string name, params uint[] chunks) => new()
    {
        FileName = name,
        ShaHash = new byte[20],
        Parts = [.. chunks.Select(id => new ChunkPart { Guid = Guid(id), Offset = 0, Size = ChunkSize })],
        Size = chunks.Length * ChunkSize
    };

    public static BuildManifest Manifest(params FileEntry[] files) => new(
        22, "Fortnite", "++Fortnite+Release-1.0-CL-1-Windows", string.Empty, string.Empty, string.Empty,
        [.. files.SelectMany(file => file.Parts).Select(part => part.Guid).Distinct()
            .Select(guid => new ChunkInfo { Guid = guid, WindowSize = ChunkSize, CompressedSize = 500 })],
        files, new Dictionary<string, string>(), ManifestFormat.Binary);

    public static JobView Job(Guid id, JobState state, long size = 100) => new(
        id, "build", "Download", @"C:\Builds\" + id, state, size, null, null, string.Empty, null, null, null, false);
}
