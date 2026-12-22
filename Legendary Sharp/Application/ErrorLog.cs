using System.Globalization;
using System.Text.RegularExpressions;

namespace Legendary_Sharp.Application;

internal sealed record LoggedError(DateTime When, string Context, string Details);

internal static partial class ErrorLog
{
    [GeneratedRegex(@"^\[(\d{4}-\d\d-\d\d \d\d:\d\d:\d\d)\] [^\r\n,]*, ([^\r\n]*)\r?\n", RegexOptions.Multiline)]
    private static partial Regex EntryPattern();

    public static LoggedError? Last(AppPaths paths)
    {
        try
        {
            var path = Path.Combine(paths.Root, "log.txt");
            return File.Exists(path) ? Last(File.ReadAllText(path)) : null;
        }
        catch (Exception failure) when (failure is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    public static LoggedError? Last(string log)
    {
        if (EntryPattern().Matches(log) is not [.., var entry]) return null;
        if (!DateTime.TryParseExact(entry.Groups[1].Value, "yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture,
                DateTimeStyles.None, out var when)) return null;

        return new LoggedError(when, entry.Groups[2].Value, log[(entry.Index + entry.Length)..].Trim());
    }

    private const long MaximumBytes = 1024 * 1024;
    private static readonly Lock Gate = new();

    public static string? Write(Exception error, string context)
    {
        try
        {
            var path = Path.Combine(AppPaths.Create().Root, "log.txt");
            var stamp = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture);
            var entry = $"[{stamp}] {AppInfo.Name} {AppInfo.Version}, {context}{Environment.NewLine}" +
                        $"{error}{Environment.NewLine}{Environment.NewLine}";

            lock (Gate)
            {
                var info = new FileInfo(path);
                if (info.Exists && info.Length > MaximumBytes) File.Move(path, path + ".old", overwrite: true);
                File.AppendAllText(path, entry);
            }

            return path;
        }
        catch (Exception failure) when (failure is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }
}
