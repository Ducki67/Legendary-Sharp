namespace Legendary_Sharp.Interface;

internal sealed class Panel
{
    private readonly List<Entry> _entries = [];

    public Panel Row(string key, string value, Color? color = null)
    {
        _entries.Add(new Entry(key, value, color, false));
        return this;
    }

    public Panel Gap()
    {
        _entries.Add(new Entry(string.Empty, string.Empty, null, true));
        return this;
    }

    public void Render()
    {
        if (_entries.Count == 0) return;

        var keyWidth = _entries.Where(entry => !entry.IsGap).Select(entry => entry.Key.Length).DefaultIfEmpty(0).Max();
        var card = new Card(string.Empty, Theme.Accent);

        foreach (var entry in _entries)
        {
            if (entry.IsGap)
            {
                card.Line(string.Empty, Theme.Text);
                continue;
            }

            card.Line(new StyledLine()
                .Add(entry.Key.PadRight(keyWidth + 3), Theme.Muted)
                .Add(entry.Value, entry.Color ?? Theme.Text));
        }

        ConsoleEx.WriteBlock(card.Box(Math.Min(ConsoleEx.Width - Output.Indent.Length - 1, 100)));
    }

    private readonly record struct Entry(string Key, string Value, Color? Color, bool IsGap);
}
