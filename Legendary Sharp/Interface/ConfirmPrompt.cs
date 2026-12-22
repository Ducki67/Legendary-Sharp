using System.Text;

namespace Legendary_Sharp.Interface;

internal sealed class ConfirmPrompt
{
    private static readonly string[] YesNo = ["Yes", "No"];

    private readonly string _question;
    private readonly IReadOnlyList<string> _options;
    private int _index;
    private int _renderedLines;

    private ConfirmPrompt(string question, IReadOnlyList<string> options, int initial)
    {
        _question = question;
        _options = options;
        _index = initial;
    }

    public static bool? Ask(string question, bool defaultValue = true)
    {
        if (!ConsoleEx.SupportsColor || !ConsoleEx.IsInteractive) return Fallback(question, defaultValue);
        ConsoleEx.DiscardInput();
        return new ConfirmPrompt(question, YesNo, defaultValue ? 0 : 1).Run() is { } picked ? picked == 0 : null;
    }

    public static int? Pick(string question, IReadOnlyList<string> options)
    {
        if (!ConsoleEx.SupportsColor || !ConsoleEx.IsInteractive) return Fallback(question, true) ? 0 : null;
        ConsoleEx.DiscardInput();
        return new ConfirmPrompt(question, options, 0).Run();
    }

    private int? Run()
    {
        ConsoleEx.HideCursor();
        try
        {
            while (true)
            {
                Render();
                var key = ConsoleEx.ReadKey();

                switch (key.Key)
                {
                    case ConsoleKey.LeftArrow:
                        _index = (_index + _options.Count - 1) % _options.Count;
                        continue;
                    case ConsoleKey.RightArrow or ConsoleKey.Tab:
                        _index = (_index + 1) % _options.Count;
                        continue;
                    case ConsoleKey.Enter:
                        Clear();
                        return _index;
                    case ConsoleKey.Escape:
                        Clear();
                        return null;
                }

                for (var index = 0; index < _options.Count; index++)
                {
                    if (Letter(_options[index]) != char.ToLowerInvariant(key.KeyChar)) continue;
                    Clear();
                    return index;
                }
            }
        }
        finally
        {
            ConsoleEx.ShowCursor();
        }
    }

    private static char Letter(string option) => char.ToLowerInvariant(option[0]);

    private void Render()
    {
        var line = new StyledLine()
            .Add("? ", Theme.Accent, bold: true)
            .Add(_question, Theme.Text, bold: true)
            .Add("   ", Theme.Text);

        var letters = string.Join('/', _options.Select(Letter));
        var lines = new List<string>
        {
            Output.Indent + line.Build() + string.Join("  ", _options.Select((option, index) => Option(option, index == _index))),
            Output.Indent + "  " + Output.KeyHint($"←→ switch   {letters} pick   ⏎ confirm   esc cancel", ConsoleEx.Width - 6)
        };

        _renderedLines = ConsoleEx.Repaint(_renderedLines, lines);
    }

    private static string Option(string label, bool active) =>
        active
            ? new StyledLine().Add("  " + label + "  ", Theme.Text, bold: true).Build(Theme.AccentSoft)
            : new StyledLine().Add("  " + label + "  ", Theme.Muted).Build(Theme.Highlight);

    private void Clear()
    {
        ConsoleEx.Erase(_renderedLines);
        _renderedLines = 0;
    }

    private static bool Fallback(string question, bool defaultValue)
    {
        var hint = defaultValue ? "Y/n" : "y/N";

        while (true)
        {
            ConsoleEx.Write(Output.Indent + "? " + question + $" [{hint}] > ");
            var input = Console.ReadLine()?.Trim() ?? string.Empty;
            if (input.Length == 0) return defaultValue;
            if (input.StartsWith('y') || input.StartsWith('Y')) return true;
            if (input.StartsWith('n') || input.StartsWith('N')) return false;
        }
    }
}
