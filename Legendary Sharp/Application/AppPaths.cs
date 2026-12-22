namespace Legendary_Sharp.Application;

internal sealed class AppPaths
{
    private AppPaths(string root)
    {
        Root = root;
        Cache = Path.Combine(root, "cache");
        Manifests = Path.Combine(Cache, "manifests");
        Queue = Path.Combine(root, "queue");
        Pending = Path.Combine(root, "pending");
        SettingsFile = Path.Combine(root, "settings.json");
    }

    public string Root { get; }

    public string Cache { get; }

    public string Manifests { get; }

    public string Queue { get; }

    public string Pending { get; }

    public string SettingsFile { get; }

    internal static string? Override { get; set; }

    public static AppPaths Create()
    {
        if (Override is { } root) return At(root);

        var baseFolder = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData, Environment.SpecialFolderOption.Create);
        if (string.IsNullOrEmpty(baseFolder)) baseFolder = AppContext.BaseDirectory;

        return At(Path.Combine(baseFolder, "LegendarySharp"));
    }

    internal static AppPaths At(string root)
    {
        var paths = new AppPaths(root);
        Directory.CreateDirectory(paths.Root);
        Directory.CreateDirectory(paths.Manifests);
        return paths;
    }
}
