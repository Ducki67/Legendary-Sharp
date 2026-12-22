using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using Legendary_Sharp.Interface;

namespace Legendary_Sharp.Application;

internal static partial class ErrorReport
{
    public const int MaximumLength = 1900;

    private const string Fence = "```";

    [GeneratedRegex(@"(https?://[^\s?""']+)\?[^\s""']*", RegexOptions.IgnoreCase)]
    private static partial Regex QueryPattern();

    [GeneratedRegex(@"([\\/](?:Users|home)[\\/]+)[^\\/\r\n""']+", RegexOptions.IgnoreCase)]
    private static partial Regex UserFolderPattern();

    public static string Compose(AppSettings settings, string context, string details, DateTime? when = null)
    {
        var limit = settings.SpeedLimitMiB > 0d
            ? $"{settings.SpeedLimitMiB.ToString("0.##", CultureInfo.InvariantCulture)} MiB/s limit"
            : "no speed limit";

        var builder = new StringBuilder()
            .Append(Fence).Append('\n')
            .Append(AppInfo.Name).Append(' ').Append(AppInfo.Version)
            .Append(Updater.IsInstalled ? " (installer)" : " (exe)").Append('\n')
            .Append(RuntimeInformation.OSDescription).Append(", ").Append(RuntimeInformation.OSArchitecture).Append('\n')
            .Append((when ?? DateTime.Now).ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture)).Append('\n')
            .Append(settings.Workers).Append(" workers, ").Append(settings.CacheBudgetMiB).Append(" MiB memory, ")
            .Append(limit).Append("\n\n");

        if (context.Length > 0) builder.Append("While: ").Append(Format.Truncate(Clean(context), 200)).Append('\n');

        var text = Clean(details).Replace("\r\n", "\n").Replace(Fence, "---").Trim();
        var room = MaximumLength - builder.Length - Fence.Length - 1;
        builder.Append(text.Length <= room ? text : text[..(room - 4)].TrimEnd() + " ...");

        return builder.Append('\n').Append(Fence).ToString();
    }

    public static string Clean(string text) => Clean(text,
        Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), Environment.UserName, Environment.MachineName);

    public static string Clean(string text, string profile, string user, string machine)
    {
        text = QueryPattern().Replace(text, "$1");

        if (profile.Length > 3) text = text.Replace(profile, "%USERPROFILE%", StringComparison.OrdinalIgnoreCase);
        text = UserFolderPattern().Replace(text, "$1<user>");
        text = Hide(text, user, "<user>");
        return Hide(text, machine, "<pc>");
    }

    public static void Copy(string report, AppPaths paths)
    {
        Output.Blank();

        if (Clipboard.WriteText(report))
        {
            Output.Success("Copied. Paste it into Discord or a GitHub issue.");
            Output.Hint("Your username and PC name are left out.");
            return;
        }

        try
        {
            var path = Path.Combine(paths.Root, "error-report.txt");
            File.WriteAllText(path, report);
            Output.Warn("The clipboard could not be used, so the report was saved instead.");
            Output.Hint(path);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            Output.Error("The report could not be copied or saved.");
        }
    }

    public static void Offer(Session session, string context, Exception error, string leave)
    {
        if (!ConsoleEx.IsInteractive) return;

        Output.Blank();
        Output.Line(Output.KeyHint($"c copy an error report   {leave}", ConsoleEx.Width - Output.Indent.Length - 1));
        ConsoleInput.Discard();

        while (true)
        {
            var key = ConsoleEx.ReadKey();
            if (key is { Key: 0, KeyChar: '\0' }) continue;
            if (key.Key != ConsoleKey.C || key.Modifiers.HasFlag(ConsoleModifiers.Control)) return;

            Copy(Compose(session.Settings, context, error.ToString()), session.Paths);
            ConsoleEx.PauseForKey("Press any key to go back.");
            return;
        }
    }

    private static string Hide(string text, string name, string replacement) => name.Length < 3
        ? text
        : Regex.Replace(text, $@"(?<![\p{{L}}\p{{N}}_]){Regex.Escape(name)}(?![\p{{L}}\p{{N}}_])", replacement,
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
}
