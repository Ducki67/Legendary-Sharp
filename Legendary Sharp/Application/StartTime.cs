using System.Globalization;
using System.Text.RegularExpressions;

namespace Legendary_Sharp.Application;

internal static partial class StartTime
{
    private static readonly TimeSpan Longest = TimeSpan.FromDays(3);

    public static bool TryParse(string text, DateTime now, out DateTime start)
    {
        start = default;
        var value = text.Trim().ToLowerInvariant();

        if (Clock().Match(value) is { Success: true } clock)
        {
            var hour = Number(clock.Groups["hour"]);
            var minute = Number(clock.Groups["minute"]);
            var half = clock.Groups["half"].Value;

            if (minute > 59 || (half.Length == 0 ? hour > 23 : hour is < 1 or > 12)) return false;
            if (half.Length > 0) hour = hour % 12 + (half == "pm" ? 12 : 0);

            start = now.Date.AddHours(hour).AddMinutes(minute);
            if (start <= now) start = start.AddDays(1);
            return true;
        }

        if (Wait().Match(value) is not { Success: true } wait) return false;

        var length = TimeSpan.FromHours(Number(wait.Groups["hours"])) + TimeSpan.FromMinutes(Number(wait.Groups["minutes"]));
        if (length <= TimeSpan.Zero || length > Longest) return false;

        start = now + length;
        return true;
    }

    public static string Describe(DateTime utc) => Describe(utc.ToLocalTime(), DateTime.Now);

    public static string Describe(DateTime start, DateTime now)
    {
        var day = (start.Date - now.Date).Days switch
        {
            0 => "today",
            1 => "tomorrow",
            _ => start.ToString("dddd", CultureInfo.InvariantCulture)
        };

        return $"{day} at {start.ToString("HH:mm", CultureInfo.InvariantCulture)}";
    }

    public static string Left(TimeSpan left)
    {
        var minutes = (long)Math.Ceiling(left.TotalMinutes);
        if (minutes <= 1) return "in a minute";
        return minutes < 60 ? $"in {minutes} min"
            : minutes % 60 == 0 ? $"in {minutes / 60} h"
            : $"in {minutes / 60} h {minutes % 60} min";
    }

    private static int Number(Group group) => group.Success ? int.Parse(group.ValueSpan, CultureInfo.InvariantCulture) : 0;

    [GeneratedRegex(@"^(?<hour>[0-9]{1,2})(?:[:.](?<minute>[0-9]{2}))?\s*(?<half>am|pm)?$", RegexOptions.CultureInvariant)]
    private static partial Regex Clock();

    [GeneratedRegex(@"^(?:in\s+)?(?=[0-9])(?:(?<hours>[0-9]{1,3})\s*h(?:ours?)?)?\s*(?:(?<minutes>[0-9]{1,4})\s*m(?:in(?:utes?)?)?)?$",
        RegexOptions.CultureInvariant)]
    private static partial Regex Wait();
}
