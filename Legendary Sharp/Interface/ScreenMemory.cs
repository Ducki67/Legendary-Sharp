using System.Text;

namespace Legendary_Sharp.Interface;

internal sealed class ScreenMemory
{
    private const int Limit = 2000;

    private readonly List<Entry> _entries = [];

    public string Header { get; set; } = string.Empty;

    public void Reset(string header)
    {
        _entries.Clear();
        Header = header;
    }

    public bool DropFrame()
    {
        if (_entries.Count == 0 || _entries[^1].Lines == 0) return false;
        _entries.RemoveAt(_entries.Count - 1);
        return true;
    }

    public void Write(string text)
    {
        if (text.Length == 0) return;

        if (text.StartsWith(Ansi.LineStart, StringComparison.Ordinal) && _entries.Count > 0 && _entries[^1].Volatile)
            _entries.RemoveAt(_entries.Count - 1);

        Add(new Entry(text, 0,
            text.StartsWith(Ansi.LineStart, StringComparison.Ordinal) && !text.Contains('\n')));
    }

    public void Paint(int previous, IReadOnlyList<string> lines)
    {
        Erase(previous);

        var builder = new StringBuilder();
        foreach (var line in lines) builder.Append(line).Append('\n');
        Add(new Entry(builder.ToString(), lines.Count, false));
    }

    public void Erase(int lines)
    {
        if (lines <= 0) return;

        if (_entries.Count > 0 && _entries[^1].Lines == lines) _entries.RemoveAt(_entries.Count - 1);
        else Add(new Entry(Ansi.Up(lines) + Ansi.ClearBelow, 0, false));
    }

    public string Replay() => Header + string.Concat(_entries.Select(entry => entry.Text));

    private void Add(Entry entry)
    {
        if (_entries.Count >= Limit) _entries.RemoveAt(0);
        _entries.Add(entry);
    }

    private readonly record struct Entry(string Text, int Lines, bool Volatile);
}
