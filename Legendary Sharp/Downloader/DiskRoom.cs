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
            return Drive(folder) is { } drive ? new DriveInfo(drive).AvailableFreeSpace : null;
        }
        catch (Exception error) when (error is IOException or ArgumentException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    public static bool SameDrive(string left, string right) =>
        string.Equals(Drive(left), Drive(right), StringComparison.OrdinalIgnoreCase);

    private static string? Drive(string folder)
    {
        var root = Path.GetPathRoot(Path.GetFullPath(folder));
        return string.IsNullOrEmpty(root) ? null : root;
    }
}
