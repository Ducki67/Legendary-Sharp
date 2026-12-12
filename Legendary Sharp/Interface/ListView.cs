using System.Text;

namespace Legendary_Sharp.Interface;

internal readonly record struct MarkerInfo(string Glyph, Color Color)
{
    public static readonly MarkerInfo None = new(string.Empty, Theme.Muted);
}

internal abstract class ListView<T>
{
    private static readonly TimeSpan LiveRefresh = TimeSpan.FromMilliseconds(500);
    private static readonly TimeSpan InputPoll = TimeSpan.FromMilliseconds(40);

    private int _renderedLines;
    private int _frameTop;
    private int _visibleCount;
    private int _bannerLines;
    private int _capacity = 16;
    private string _lastFrame = string.Empty;

    protected ListView(string title, IReadOnlyList<Choice<T>> choices, string hint)
    {
        Title = title;
        Choices = choices;
        Hint = hint;
        Filtered = [.. Enumerable.Range(0, choices.Count)];
        Move(0);
    }

    protected string Title { get; }

    protected IReadOnlyList<Choice<T>> Choices { get; }

    protected string Hint { get; }

    protected List<int> Filtered { get; }

    protected int Cursor { get; private set; }

    protected int Offset { get; private set; }

    protected string Query { get; private set; } = string.Empty;

    protected int? CurrentChoice => Filtered.Count == 0 ? null : Filtered[Cursor];

    protected virtual string? Status => null;

    protected virtual ConsoleKey ClickKey => ConsoleKey.Enter;

    protected virtual Func<IReadOnlyList<string>>? Banner => null;

    protected virtual IReadOnlyList<string> Footer(int choiceIndex) => [];

    protected abstract MarkerInfo Marker(int choiceIndex);

    protected abstract bool HandleKey(ConsoleKeyInfo key, out bool accepted);

    protected bool Run()
    {
        ConsoleEx.HideCursor();
        try
        {
            while (true)
            {
                Render();
                if (!NextInput(out var input)) continue;

                if (!input.IsKey)
                {
                    if (Pointer(input, out var pointerAccepted))
                    {
                        if (!pointerAccepted) continue;
                        Clear();
                        return true;
                    }

                    continue;
                }

                var key = input.Key;

                switch (key.Key)
                {
                    case ConsoleKey.UpArrow:
                        Move(-1);
                        continue;
                    case ConsoleKey.DownArrow:
                        Move(1);
                        continue;
                    case ConsoleKey.PageUp:
                        Move(-_capacity);
                        continue;
                    case ConsoleKey.PageDown:
                        Move(_capacity);
                        continue;
                    case ConsoleKey.Home:
                        Move(-Filtered.Count);
                        continue;
                    case ConsoleKey.End:
                        Move(Filtered.Count);
                        continue;
                    case ConsoleKey.Tab when key.Modifiers.HasFlag(ConsoleModifiers.Shift):
                        Jump(-1);
                        continue;
                    case ConsoleKey.Tab:
                        Jump(1);
                        continue;
                    case ConsoleKey.Escape:
                        Clear();
                        return false;
                    case ConsoleKey.Backspace when Query.Length > 0:
                        Query = Query[..^1];
                        ApplyFilter();
                        continue;
                }

                if (HandleKey(key, out var accepted))
                {
                    if (!accepted) continue;
                    Clear();
                    return true;
                }

                if (!char.IsControl(key.KeyChar))
                {
                    Query += key.KeyChar;
                    ApplyFilter();
                }
            }
        }
        finally
        {
            ConsoleEx.ShowCursor();
        }
    }

    private bool IsGroup(int row) => Choices[Filtered[row]].IsGroup;

    protected void Focus(Predicate<T> match)
    {
        var row = Filtered.FindIndex(index => !Choices[index].IsGroup && match(Choices[index].Value));
        if (row >= 0) Move(row - Cursor);
    }

    private void Move(int delta)
    {
        if (Filtered.Count == 0) return;

        var target = Math.Clamp(Cursor + delta, 0, Filtered.Count - 1);
        var step = delta >= 0 ? 1 : -1;
        var probe = target;

        while (probe >= 0 && probe < Filtered.Count && IsGroup(probe)) probe += step;

        if (probe < 0 || probe >= Filtered.Count)
        {
            probe = target;
            while (probe >= 0 && probe < Filtered.Count && IsGroup(probe)) probe -= step;
        }

        if (probe < 0 || probe >= Filtered.Count) return;

        Cursor = probe;
        var visible = Math.Min(_capacity, Filtered.Count);
        var top = Cursor > 0 && IsGroup(Cursor - 1) ? Cursor - 1 : Cursor;
        if (top < Offset) Offset = top;
        else if (Cursor >= Offset + visible) Offset = Cursor - visible + 1;
    }

    private void Jump(int direction)
    {
        if (Filtered.Count == 0) return;

        var last = Filtered.Count - 1;
        var target = direction > 0
            ? Cursor == last ? 0 : last
            : Cursor == 0 ? last : 0;

        Move(target - Cursor);
    }

    private void ApplyFilter()
    {
        Filtered.Clear();
        var needle = Query.ToLowerInvariant();

        for (var i = 0; i < Choices.Count; i++)
        {
            if (needle.Length > 0 && Choices[i].IsGroup) continue;
            if (needle.Length == 0 || Choices[i].SearchKey.Contains(needle, StringComparison.Ordinal))
                Filtered.Add(i);
        }

        Cursor = 0;
        Offset = 0;
        Move(0);
    }

    private void Render()
    {
        var frame = BuildFrame(ConsoleEx.RowsBelowCursor() + _renderedLines);
        var signature = string.Join('\n', frame);
        if (_renderedLines > 0 && signature == _lastFrame) return;

        _lastFrame = signature;
        _renderedLines = ConsoleEx.Repaint(_renderedLines, frame);
        _frameTop = ConsoleEx.CursorRow() - _renderedLines;
    }

    private bool NextInput(out InputEvent input)
    {
        if (Banner is null)
        {
            input = ConsoleEx.ReadInput();
            return true;
        }

        var deadline = DateTime.UtcNow + LiveRefresh;

        while (DateTime.UtcNow < deadline)
        {
            if (ConsoleEx.TryReadInput(out input)) return true;
            Thread.Sleep(InputPoll);
        }

        input = default;
        return false;
    }

    private bool Pointer(InputEvent input, out bool accepted)
    {
        accepted = false;

        switch (input.Pointer)
        {
            case PointerAction.ScrollUp:
                Move(-input.Steps);
                return false;

            case PointerAction.ScrollDown:
                Move(input.Steps);
                return false;

            case PointerAction.Click:
                var row = input.Row - _frameTop - _bannerLines - 2;
                if (row < 0 || row >= _visibleCount || row >= Filtered.Count - Offset) return false;
                if (IsGroup(Offset + row)) return false;

                Cursor = Offset + row;
                return HandleKey(new ConsoleKeyInfo('\0', ClickKey, false, false, false), out accepted);

            default:
                return false;
        }
    }

    private void Clear()
    {
        ConsoleEx.Erase(_renderedLines);
        _renderedLines = 0;
        _lastFrame = string.Empty;
    }

    private List<string> BuildFrame(int room)
    {
        var content = Math.Max(24, ConsoleEx.Width - Output.Indent.Length - 3);
        var banner = Banner?.Invoke() ?? [];
        var status = Status;
        var footer = CurrentChoice is { } current ? Footer(current) : [];
        _bannerLines = banner.Count;
        _capacity = Math.Clamp(room - 1 - banner.Count - 4 - (status is null ? 0 : 1) - footer.Count, 3, 20);

        var lines = new List<string>(banner) { Heading(content), string.Empty };

        if (Filtered.Count == 0)
        {
            _visibleCount = 0;
            lines.Add(Output.Indent + Theme.Paint("  nothing matches \"" + Query + "\"", Theme.Muted));
        }
        else
        {
            var visible = Math.Min(_capacity, Filtered.Count);
            Offset = Math.Clamp(Offset, 0, Filtered.Count - visible);
            Cursor = Math.Clamp(Cursor, 0, Filtered.Count - 1);
            _visibleCount = visible;

            var labelWidth = Math.Min(
                Filtered.Where(index => !Choices[index].IsGroup).Select(index => Choices[index].Label.Length).DefaultIfEmpty(0).Max(),
                Math.Max(14, content / 2));

            for (var row = 0; row < visible; row++)
                lines.Add(Entry(Offset + row, labelWidth, content, visible));
        }

        lines.Add(string.Empty);

        if (footer.Count > 0)
        {
            lines.AddRange(footer);
            lines.Add(string.Empty);
        }

        if (status is not null)
            lines.Add(Output.Indent + Theme.Paint(Format.Truncate(status, content), Theme.Cyan));

        lines.Add(Output.Indent + Output.KeyHint(Hint, content));
        return lines;
    }

    private string Heading(int content)
    {
        var notes = new List<string>();
        if (Query.Length > 0) notes.Add("filter: " + Format.Truncate(Query, 30));

        var total = Choices.Count(choice => !choice.IsGroup);
        var shown = Filtered.Count(index => !Choices[index].IsGroup);
        if (shown > 0 && shown != total) notes.Add($"{shown} of {total}");

        return Output.Heading(Format.Truncate(Title, Math.Max(10, content - 20)), string.Join("   ", notes));
    }

    private string Entry(int index, int labelWidth, int content, int visible)
    {
        var choiceIndex = Filtered[index];
        var choice = Choices[choiceIndex];
        var active = index == Cursor;

        if (choice.IsGroup)
        {
            var name = choice.Label.ToUpperInvariant();
            var rule = Math.Max(0, Math.Min(ConsoleEx.Width - 1, 110) - Output.Indent.Length - name.Length - 4);
            return Output.Indent + " " + Theme.Emphasis(name, Theme.Accent) + " " + Output.GradientRule(rule, 0.22d);
        }

        var marker = Marker(choiceIndex);

        var line = new StyledLine().Add(active ? " ❯ " : "   ", Theme.Accent, bold: true);
        if (marker.Glyph.Length > 0) line.Add(marker.Glyph + " ", marker.Color);

        var label = Format.Truncate(choice.Label, labelWidth);
        var pad = choice.Description is null ? label : label.PadRight(labelWidth + 3);
        line.Add(pad, active ? Theme.Text : choice.Enabled ? Theme.Dim : Theme.Muted, active);

        if (choice.Description is { } description)
            line.Add(Format.Truncate(description, Math.Max(0, content - line.Length - 1)),
                choice.Tint ?? (active ? Theme.Dim : Theme.Muted));

        line.Pad(content);
        return Output.Indent + line.Build(active ? Theme.Highlight : null) + Scrollbar(index, visible);
    }

    private string Scrollbar(int index, int visible)
    {
        if (Filtered.Count <= visible) return string.Empty;

        var row = index - Offset;
        var thumbSize = Math.Max(1, visible * visible / Filtered.Count);
        var thumbTop = Offset * (visible - thumbSize) / Math.Max(1, Filtered.Count - visible);
        var onThumb = row >= thumbTop && row < thumbTop + thumbSize;

        return Theme.Paint(onThumb ? "┃" : "│", onThumb ? Theme.Accent : Theme.Line);
    }
}
