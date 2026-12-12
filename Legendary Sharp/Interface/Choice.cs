namespace Legendary_Sharp.Interface;

internal sealed record Choice<T>(T Value, string Label, string? Description = null, bool Enabled = true)
{
    public string SearchKey { get; } = (Label + " " + (Description ?? string.Empty)).ToLowerInvariant();

    public bool IsGroup { get; private init; }

    public Color? Tint { get; init; }

    public static Choice<T> Group(string title) => new(default!, title, null, false) { IsGroup = true };
}
