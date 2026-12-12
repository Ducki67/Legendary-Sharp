using System.Text;

namespace Legendary_Sharp.Interface;

internal sealed class StyledLine
{
    private readonly List<Run> _runs = [];

    public int Length { get; private set; }

    public StyledLine Add(string text, Color color, bool bold = false)
    {
        if (text.Length == 0) return this;
        _runs.Add(new Run(text, color, bold, null));
        Length += text.Length;
        return this;
    }

    public StyledLine Raw(string styled, string plain)
    {
        if (plain.Length == 0) return this;
        _runs.Add(new Run(plain, Theme.Text, false, styled));
        Length += plain.Length;
        return this;
    }

    public StyledLine Pad(int width)
    {
        var missing = width - Length;
        return missing > 0 ? Add(new string(' ', missing), Theme.Text) : this;
    }

    public StyledLine Fit(int width)
    {
        if (Length <= width) return Pad(width);

        var fitted = new StyledLine();
        var room = Math.Max(0, width - 1);
        var color = Theme.Muted;

        foreach (var run in _runs)
        {
            if (room <= 0) break;

            if (run.Text.Length <= room)
            {
                if (run.Styled is { } styled) fitted.Raw(styled, run.Text);
                else fitted.Add(run.Text, run.Color, run.Bold);
                room -= run.Text.Length;
                continue;
            }

            if (run.Styled is null)
            {
                fitted.Add(run.Text[..room], run.Color, run.Bold);
                color = run.Color;
            }

            break;
        }

        fitted.Add("…", color);
        return fitted.Pad(width);
    }

    public string Build(Color? background = null)
    {
        var builder = new StringBuilder();

        if (!ConsoleEx.SupportsColor)
        {
            foreach (var run in _runs) builder.Append(run.Styled ?? run.Text);
            return builder.ToString();
        }

        if (background is { } fill) builder.Append(Ansi.Background(fill));

        foreach (var run in _runs)
        {
            if (run.Styled is { } styled)
            {
                builder.Append(styled);
                if (background is { } again) builder.Append(Ansi.Background(again));
                continue;
            }

            if (run.Bold) builder.Append(Ansi.Bold);
            builder.Append(Ansi.Foreground(run.Color));
            builder.Append(run.Text);
            if (run.Bold) builder.Append(Ansi.BoldOff);
        }

        builder.Append(Ansi.Reset);
        return builder.ToString();
    }

    private readonly record struct Run(string Text, Color Color, bool Bold, string? Styled);
}
