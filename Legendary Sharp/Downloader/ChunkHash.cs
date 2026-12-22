using System.Security.Cryptography;
using Legendary_Sharp.Downloader.Manifest;

namespace Legendary_Sharp.Downloader;

internal static class ChunkHash
{
    private const ulong Polynomial = 0xC96C5795D7870F42;

    private static readonly ulong[] Table = BuildTable();

    public static bool Matches(ReadOnlySpan<byte> data, ChunkInfo chunk)
    {
        if (data.Length != chunk.WindowSize) return false;

        return chunk.ShaHash.Length == 20 && chunk.ShaHash.AsSpan().ContainsAnyExcept((byte)0)
            ? SHA1.HashData(data).AsSpan().SequenceEqual(chunk.ShaHash)
            : Rolling(data) == chunk.Hash;
    }

    public static ulong Rolling(ReadOnlySpan<byte> data)
    {
        ulong hash = 0;
        foreach (var value in data) hash = ulong.RotateLeft(hash, 1) ^ Table[value];
        return hash;
    }

    private static ulong[] BuildTable()
    {
        var table = new ulong[256];

        for (var index = 0; index < table.Length; index++)
        {
            var value = (ulong)index;
            for (var bit = 0; bit < 8; bit++) value = (value & 1) != 0 ? (value >> 1) ^ Polynomial : value >> 1;
            table[index] = value;
        }

        return table;
    }
}
