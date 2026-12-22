namespace Legendary_Sharp.Downloader;

internal static class DiskRoom
{
    public static long Needed(DownloadPlan plan, string root) => plan.Files.Sum(file =>
    {
        var info = new FileInfo(Path.Combine(root, file.ToNativePath()));
        return info.Exists ? Math.Max(0, file.Size - info.Length) : file.Size;
    });

    public static long? Free(string folder)
    {
        try
        {
            return FolderPath.Drive(folder)?.AvailableFreeSpace;
        }
        catch (Exception error) when (error is IOException or ArgumentException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    public static bool SameDrive(string left, string right) =>
        string.Equals(FolderPath.Drive(left)?.Name, FolderPath.Drive(right)?.Name, StringComparison.Ordinal);
}
