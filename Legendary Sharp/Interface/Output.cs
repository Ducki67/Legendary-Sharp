using System.Text;

namespace Legendary_Sharp.Interface;

internal static class Output
{
    public const string Indent = "  ";

    public static void Banner(string title, string subtitle)
    {
        ConsoleEx.WriteLine();
        ConsoleEx.WriteLine(Heading(title, subtitle));
        ConsoleEx.WriteLine();
    }

    public static void Section(string title)
    {
        ConsoleEx.WriteLine();
        ConsoleEx.WriteLine(Heading(title));
        ConsoleEx.WriteLine();
    }

    public static string Heading(string title, string note = "")
    {
        var head = Indent + Theme.Emphasis("▌", Theme.BrandEnd) + " " + Theme.Emphasis(title, Theme.Text);
        var used = Indent.Length + 2 + title.Length;

        if (note.Length > 0)
        {
            head += "   " + Theme.Paint(note, Theme.Muted);
            used += 3 + note.Length;
        }

        var rule = Math.Min(ConsoleEx.Width - 1, 110) - used - 2;
        return rule >= 4 ? head + "  " + GradientRule(rule, 0.3d) : head;
    }

    public static string KeyHint(string hint, int width)
    {
        var plain = Format.Truncate(hint, width);
        if (!ConsoleEx.SupportsColor) return plain;

        var builder = new StringBuilder();
        var segments = plain.Split("   ");

        for (var index = 0; index < segments.Length; index++)
        {
            if (index > 0) builder.Append("   ");

            var segment = segments[index];
            var split = segment.IndexOf(' ');
            var key = split < 0 ? segment : segment[..split];
            var rest = split < 0 ? string.Empty : segment[split..];

            builder.Append(Theme.Paint(key, Theme.Dim));
            if (rest.Length > 0) builder.Append(Theme.Paint(rest, Theme.Muted));
        }

        return builder.ToString();
    }

    public static void Blank() => ConsoleEx.WriteLine();

    public static void Line(string text = "") => ConsoleEx.WriteLine(text.Length == 0 ? text : Indent + text);

    public static void Info(string text) => Status("\u2022", Theme.Cyan, text);

    public static void Success(string text) => Status("\u2713", Theme.Success, text);

    public static void Warn(string text) => Status("!", Theme.Warning, text);

    public static void Error(string text) => Status("\u2717", Theme.Danger, text);

    public static void Step(string text) => Status("\u2192", Theme.Accent, text);

    public static void Detail(string text) => ConsoleEx.WriteLine(Indent + "  " + Theme.Paint(text, Theme.Muted));

    public static void Pair(string key, string value, int keyWidth = 18)
    {
        var padded = key.PadRight(keyWidth);
        ConsoleEx.WriteLine(Indent + Theme.Paint(padded, Theme.Dim) + Theme.Paint(value, Theme.Text));
    }

    public static void Bullet(string text) =>
        ConsoleEx.WriteLine(Indent + Theme.Paint("  \u00b7 ", Theme.Muted) + Theme.Paint(text, Theme.Text));

    public static void Hint(string text) =>
        ConsoleEx.WriteLine(Indent + Theme.Paint(text, Theme.Muted));

    private static void Status(string glyph, Color color, string text) =>
        ConsoleEx.WriteLine(Indent + Theme.Emphasis(glyph, color) + " " + Theme.Paint(text, Theme.Text));

    private static readonly char[] PartialBlocks = ['\u258f', '\u258e', '\u258d', '\u258c', '\u258b', '\u258a', '\u2589'];

    public static string ProgressBar(double fraction, int width)
    {
        fraction = Math.Clamp(fraction, 0d, 1d);
        var exact = fraction * width;
        var filled = (int)exact;
        var remainder = exact - filled;

        if (!ConsoleEx.SupportsColor)
            return new string('#', filled) + new string('.', Math.Max(0, width - filled));

        var builder = new StringBuilder(width * 12);

        for (var column = 0; column < filled; column++)
        {
            builder.Append(Ansi.Foreground(Shade(column, width)));
            builder.Append('\u2588');
        }

        var used = filled;

        if (filled < width && remainder > 0.12d)
        {
            builder.Append(Ansi.Foreground(Shade(filled, width)));
            builder.Append(PartialBlocks[Math.Clamp((int)(remainder * PartialBlocks.Length), 0, PartialBlocks.Length - 1)]);
            used++;
        }

        builder.Append(Ansi.Reset);
        builder.Append(Ansi.Foreground(Theme.Line));
        builder.Append(new string('\u2501', Math.Max(0, width - used)));
        builder.Append(Ansi.Reset);
        return builder.ToString();
    }

    private static readonly char[] SparkBlocks = ['▁', '▂', '▃', '▄', '▅', '▆', '▇', '█'];

    public static string Sparkline(IReadOnlyList<double> values, int width)
    {
        if (width <= 0) return string.Empty;

        var recent = values.Skip(Math.Max(0, values.Count - width)).ToList();
        var peak = recent.DefaultIfEmpty(0d).Max();
        var builder = new StringBuilder(width * 12);
        for (var index = 0; index < recent.Count; index++)
        {
            var level = peak <= 0d ? 0 : (int)Math.Round(recent[index] / peak * (SparkBlocks.Length - 1));
            level = Math.Clamp(level, 0, SparkBlocks.Length - 1);
            if (ConsoleEx.SupportsColor) builder.Append(Ansi.Foreground(Theme.Brand((double)level / (SparkBlocks.Length - 1))));
            builder.Append(SparkBlocks[level]);
        }

        if (ConsoleEx.SupportsColor) builder.Append(Ansi.Reset);
        builder.Append(new string(' ', Math.Max(0, width - recent.Count)));
        return builder.ToString();
    }

    private static Color Shade(int column, int width) =>
        Theme.Brand(width <= 1 ? 0d : (double)column / (width - 1));

    public static string GradientRule(int width, double strength = 0.4d)
    {
        if (width <= 0) return string.Empty;
        if (!ConsoleEx.SupportsColor) return new string('─', width);

        var builder = new StringBuilder(width * 12);
        var ground = Color.FromHex(0x11131C);

        for (var column = 0; column < width; column++)
        {
            builder.Append(Ansi.Foreground(ground.Blend(Shade(column, width), strength)));
            builder.Append('─');
        }

        builder.Append(Ansi.Reset);
        return builder.ToString();
    }
}
