using System.Diagnostics;
using System.Text;
using Legendary_Sharp.Downloader.Manifest;

namespace Legendary_Sharp.Tests;

public sealed class JsonManifestTests
{
    private static string Map(int count, Func<int, string> value) =>
        "{" + string.Join(',', Enumerable.Range(1, count).Select(id => $"\"{Samples.Guid((uint)id).ToHex()}\":\"{value(id)}\"")) + "}";

    private static byte[] Manifest(int chunks) => Encoding.UTF8.GetBytes($$"""
        {
          "ManifestFileVersion": "013000000000",
          "AppNameString": "Fortnite",
          "BuildVersionString": "++Fortnite+Release-9.10-CL-1-Windows",
          "FileManifestList": [{
            "Filename": "a.pak",
            "FileHash": "{{string.Concat(Enumerable.Repeat("001", 20))}}",
            "FileChunkParts": [{ "Guid": "{{Samples.Guid(1).ToHex()}}", "Offset": "005000000000", "Size": "010000000000" }]
          }],
          "ChunkHashList": {{Map(chunks, _ => "007000000000000000000000")}},
          "ChunkShaList": {{Map(chunks, _ => new string('A', 40))}},
          "DataGroupList": {{Map(chunks, _ => "042")}},
          "ChunkFilesizeList": {{Map(chunks, _ => "000001000000000000000000")}}
        }
        """);

    [Fact]
    public void EveryFieldIsRead()
    {
        var manifest = ManifestLoader.Parse(Manifest(3));

        Assert.Equal(3, manifest.Chunks.Count);
        Assert.Equal(13, manifest.FeatureLevel);
        Assert.Equal(256, manifest.Chunks[0].CompressedSize);
        Assert.Equal(7ul, manifest.Chunks[0].Hash);
        Assert.Equal(42, manifest.Chunks[0].GroupNumber);
        Assert.Equal(10, manifest.Files[0].Size);
        Assert.Equal(5u, manifest.Files[0].Parts[0].Offset);
    }

    [Fact]
    public void ManyChunksStayFast()
    {
        var data = Manifest(60000);
        var watch = Stopwatch.StartNew();

        Assert.Equal(60000, ManifestLoader.Parse(data).Chunks.Count);
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(5), $"It took {watch.Elapsed.TotalSeconds:0.0} seconds.");
    }

    [Fact]
    public void AMissingEntryIsReported()
    {
        var broken = Encoding.UTF8.GetString(Manifest(1)).Replace("\"DataGroupList\": {", "\"DataGroupList\": {}, \"Other\": {");
        Assert.Throws<InvalidDataException>(() => ManifestLoader.Parse(Encoding.UTF8.GetBytes(broken)));
    }
}
