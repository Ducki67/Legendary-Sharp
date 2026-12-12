namespace Legendary_Sharp.Interface;

internal sealed class SelectionList<T> : ListView<T>
{
    private readonly string? _status;
    private readonly Func<IReadOnlyList<string>>? _banner;
    private readonly Func<ConsoleKeyInfo, Choice<T>?>? _shortcut;
    private readonly Func<T, MarkerInfo>? _icon;
    private readonly Func<T, string?>? _details;

    private Choice<T>? _result;

    private SelectionList(string title, IReadOnlyList<Choice<T>> choices, string hint, string? status,
        Func<IReadOnlyList<string>>? banner, Func<ConsoleKeyInfo, Choice<T>?>? shortcut, Func<T, MarkerInfo>? icon,
        Func<T, string?>? details)
        : base(title, choices, hint)
    {
        _details = details;
        _icon = icon;
        _status = status;
        _banner = banner;
        _shortcut = shortcut;
    }

    protected override string? Status => _status;

    protected override Func<IReadOnlyList<string>>? Banner => _banner;

    public static bool TryPick(
        string title,
        IReadOnlyList<Choice<T>> choices,
        out T value,
        string? hint = null,
        string? status = null,
        Func<IReadOnlyList<string>>? banner = null,
        Func<ConsoleKeyInfo, Choice<T>?>? shortcut = null,
        Func<T, MarkerInfo>? icon = null,
        Func<T, string?>? details = null,
        Predicate<T>? start = null)
    {
        value = default!;
        if (choices.Count == 0) return false;

        var view = new SelectionList<T>(title, choices,
            hint ?? $"{Hints.Move}   {Hints.Jump}   {Hints.Choose}   type to filter   esc back", status, banner, shortcut, icon, details);
        if (start is not null) view.Focus(start);

        if (!view.Run() || view._result is null) return false;
        value = view._result.Value;
        return true;
    }

    protected override IReadOnlyList<string> Footer(int choiceIndex)
    {
        var choice = Choices[choiceIndex];
        if (_details?.Invoke(choice.Value) is not { Length: > 0 } text) return [];

        var width = Math.Min(ConsoleEx.Width - Output.Indent.Length - 1, 100);
        var card = new Card(choice.Label, Theme.Accent);
        foreach (var line in Wrap(text, width - 4).Take(3)) card.Line(line, Theme.Dim);
        return card.Box(width);
    }

    private static IEnumerable<string> Wrap(string text, int width)
    {
        foreach (var paragraph in text.Split('\n'))
        {
            var line = string.Empty;

            foreach (var word in paragraph.Split(' '))
            {
                if (line.Length > 0 && line.Length + 1 + word.Length > width)
                {
                    yield return line;
                    line = word;
                }
                else line = line.Length == 0 ? word : line + " " + word;
            }

            yield return line;
        }
    }

    protected override MarkerInfo Marker(int choiceIndex) =>
        Choices[choiceIndex].IsGroup ? MarkerInfo.None : _icon?.Invoke(Choices[choiceIndex].Value) ?? MarkerInfo.None;

    protected override bool HandleKey(ConsoleKeyInfo key, out bool accepted)
    {
        accepted = false;

        if (_shortcut?.Invoke(key) is { } picked)
        {
            _result = picked;
            accepted = true;
            return true;
        }

        if (key.Key != ConsoleKey.Enter) return false;

        var index = CurrentChoice;
        if (index is null || !Choices[index.Value].Enabled) return true;

        _result = Choices[index.Value];
        accepted = true;
        return true;
    }
}
