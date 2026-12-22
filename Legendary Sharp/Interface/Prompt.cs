using System.Globalization;

namespace Legendary_Sharp.Interface;

internal static class Prompt
{
    public static string? Text(string question, string? initial = null, Func<string, string?>? validate = null) =>
        TextInput.Ask(question, initial, validate);

    public static string? Path(string question, string? initial = null, bool mustExist = false)
    {
        var answer = TextInput.Ask(question, initial, value =>
        {
            var cleaned = Clean(value);
            if (cleaned.Length == 0) return "Enter a folder path.";
            if (mustExist && !Directory.Exists(cleaned)) return "That folder does not exist.";
            return null;
        }, completePaths: true);

        return answer is null ? null : Clean(answer);
    }

    public static int? Number(string question, int current, int minimum, int maximum)
    {
        var answer = TextInput.Ask(question, current.ToString(), value =>
            !int.TryParse(value.Trim(), out var parsed)
                ? "Enter a whole number."
                : parsed < minimum || parsed > maximum
                    ? $"Choose a value between {minimum} and {maximum}."
                    : null);

        return answer is null ? null : int.Parse(answer.Trim());
    }

    public static double? Speed(string question, double current)
    {
        var answer = TextInput.Ask($"{question} in MiB/s, 0 for no limit",
            current.ToString("0.##", CultureInfo.InvariantCulture),
            value => TrySpeed(value, out _) ? null : "Enter 0, or a number from 0.25 to 10000.");

        return answer is not null && TrySpeed(answer, out var speed) ? speed : null;
    }

    public static bool TrySpeed(string text, out double speed) =>
        double.TryParse(text.Trim().Replace(',', '.'), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out speed) &&
        speed is 0d or >= 0.25d and <= 10000d;

    public static int? Pick(string question, IReadOnlyList<string> options) => ConfirmPrompt.Pick(question, options);

    public static bool? Ask(string question, bool defaultValue = true) =>
        ConfirmPrompt.Ask(question, defaultValue);

    public static string Clean(string value)
    {
        var trimmed = value.Trim();
        if (trimmed.Length >= 2 && trimmed[0] == '"' && trimmed[^1] == '"') trimmed = trimmed[1..^1];
        return trimmed.Trim().TrimEnd(System.IO.Path.DirectorySeparatorChar, System.IO.Path.AltDirectorySeparatorChar);
    }
}
