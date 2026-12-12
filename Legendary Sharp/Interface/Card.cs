namespace Legendary_Sharp.Interface;

internal sealed class Card(string title, Color accent)
{
    private readonly List<StyledLine> _lines = [];

    public Card Line(StyledLine line)
    {
        _lines.Add(line);
        return this;
    }

    public Card Line(string text, Color color) => Line(new StyledLine().Add(text, color));

    public static List<string> Row(IReadOnlyList<Card> cards, int width, int gap = 2)
    {
        if (cards.Count == 0) return [];

        var each = Width(cards.Count, width, gap);
        var height = cards.Max(card => card._lines.Count);
        var space = new string(' ', gap);
        var rows = new List<string> { Output.Indent + string.Join(space, cards.Select(card => card.Top(each))) };

        for (var index = 0; index < height; index++)
        {
            var row = index;
            rows.Add(Output.Indent + string.Join(space, cards.Select(card => card.Middle(row, each))));
        }

        rows.Add(Output.Indent + string.Join(space, cards.Select(_ => Bottom(each))));
        return rows;
    }

    public static int Inner(int count, int width, int gap = 2) => Width(count, width, gap) - 4;

    private static int Width(int count, int width, int gap) => Math.Max(12, (width - gap * (count - 1)) / count);

    public List<string> Box(int width) => Row([this], width);

    private static bool Rounded => ConsoleEx.SupportsColor;

    private string Top(int width)
    {
        if (title.Length == 0)
            return Theme.Paint((Rounded ? "╭" : "┌") + new string('─', Math.Max(0, width - 2)) + (Rounded ? "╮" : "┐"), Theme.Line);

        var name = Format.Truncate(title, Math.Max(1, width - 6));
        var rest = Math.Max(0, width - name.Length - 5);
        return Theme.Paint(Rounded ? "╭─" : "┌─", Theme.Line) + " " + Theme.Emphasis(name, accent) + " " +
               Theme.Paint(new string('─', rest) + (Rounded ? "╮" : "┐"), Theme.Line);
    }

    private string Middle(int index, int width)
    {
        var inner = width - 4;
        var line = index < _lines.Count ? _lines[index].Fit(inner) : new StyledLine().Pad(inner);
        return Theme.Paint("│", Theme.Line) + " " + line.Build() + " " + Theme.Paint("│", Theme.Line);
    }

    private static string Bottom(int width) =>
        Theme.Paint((Rounded ? "╰" : "└") + new string('─', Math.Max(0, width - 2)) + (Rounded ? "╯" : "┘"), Theme.Line);
}
