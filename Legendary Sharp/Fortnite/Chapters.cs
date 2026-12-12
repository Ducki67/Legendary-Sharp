using System.Globalization;

namespace Legendary_Sharp.Fortnite;

internal static class Chapters
{
    private static readonly int[] Starts = [1, 11, 19, 23, 28, 33];

    public static int? OfSeason(string season)
    {
        var digits = new string(season.Where(char.IsDigit).ToArray());
        return int.TryParse(digits, NumberStyles.None, CultureInfo.InvariantCulture, out var number) && number > 0
            ? Chapter(number)
            : null;
    }

    public static int? OfVersion(string version)
    {
        var start = version.IndexOfAny("0123456789".ToCharArray());
        if (start < 0) return null;

        var digits = new string(version[start..].TakeWhile(char.IsDigit).ToArray());
        return int.TryParse(digits, NumberStyles.None, CultureInfo.InvariantCulture, out var major) && major > 0
            ? Chapter(major)
            : null;
    }

    public static string? Label(string season)
    {
        var digits = new string(season.Where(char.IsDigit).ToArray());
        if (!int.TryParse(digits, NumberStyles.None, CultureInfo.InvariantCulture, out var number) || number <= 0)
            return null;

        var chapter = Chapter(number);
        return $"C{chapter} S{number - Starts[chapter - 1] + 1}";
    }

    private static int Chapter(int season)
    {
        var chapter = 1;
        for (var index = 0; index < Starts.Length; index++)
            if (season >= Starts[index]) chapter = index + 1;
        return chapter;
    }
}
