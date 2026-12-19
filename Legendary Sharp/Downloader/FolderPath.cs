namespace Legendary_Sharp.Downloader;

internal static class FolderPath
{
    public static string Normalize(string path) => Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));

    public static bool Same(string left, string right) =>
        string.Equals(Normalize(left), Normalize(right), StringComparison.OrdinalIgnoreCase);

    public static bool IsInside(string path, string parent)
    {
        var full = Normalize(path);
        var root = Normalize(parent);

        return string.Equals(full, root, StringComparison.OrdinalIgnoreCase)
               || full.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
    }

    public static DriveInfo? Drive(string path)
    {
        var full = Normalize(path) + Path.DirectorySeparatorChar;
        var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        DriveInfo? best = null;

        foreach (var drive in DriveInfo.GetDrives())
        {
            var name = Path.EndsInDirectorySeparator(drive.Name) ? drive.Name : drive.Name + Path.DirectorySeparatorChar;
            if (!full.StartsWith(name, comparison)) continue;
            if (best is null || drive.Name.Length > best.Name.Length) best = drive;
        }

        return best;
    }
}
