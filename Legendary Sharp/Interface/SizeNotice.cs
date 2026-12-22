namespace Legendary_Sharp.Interface;

internal sealed class SizeNotice(Func<(int Width, int Height)> measure, Func<bool> interrupted, Func<bool> grow) : IOverlay
{
    private const int SmallestWidth = 64;
    private const int SmallestHeight = 18;

    public static int NeededWidth => OperatingSystem.IsWindows() ? 120 : 80;

    public static int NeededHeight => OperatingSystem.IsWindows() ? 30 : 24;

    private bool _dismissed;
    private bool _stuck;

    public bool IsOpen
    {
        get
        {
            if (!TooSmall(measure()))
            {
                _dismissed = false;
                _stuck = false;
                return false;
            }

            return !(_dismissed && CanDismiss(measure())) && !interrupted();
        }
    }

    public static bool TooSmall((int Width, int Height) size) => size.Width < NeededWidth || size.Height < NeededHeight;

    private static bool CanDismiss((int Width, int Height) size) =>
        size.Width >= SmallestWidth && size.Height >= SmallestHeight;

    public void Handle(ConsoleKeyInfo key)
    {
        if (key.Key != ConsoleKey.Enter) return;

        if (!_stuck) _stuck = !grow();
        else if (CanDismiss(measure())) _dismissed = true;
    }

    public IReadOnlyList<string> Frame()
    {
        var size = measure();
        var width = Math.Max(1, size.Width - 1);

        var lines = new List<StyledLine>
        {
            new StyledLine().Add("This window is too small", Theme.Warning, bold: true),
            new(),
            new StyledLine().Add(_stuck
                ? "It can't get big enough here. Unmaximize it, or make the text smaller with ctrl and -"
                : "At this size the lists and boxes get cut off and are hard to read.", Theme.Text),
            new StyledLine().Add("Your downloads keep going.", Theme.Dim),
            new(),
            new StyledLine()
                .Add("now ", Theme.Muted)
                .Add(size.Width.ToString(), size.Width < NeededWidth ? Theme.Warning : Theme.Success, bold: true)
                .Add(" × ", Theme.Muted)
                .Add(size.Height.ToString(), size.Height < NeededHeight ? Theme.Warning : Theme.Success, bold: true)
                .Add($"   needs {NeededWidth} × {NeededHeight}", Theme.Muted)
        };

        if (!_stuck || CanDismiss(size))
        {
            lines.Add(new StyledLine());
            lines.Add(new StyledLine().Add("⏎", Theme.Cyan, bold: true)
                .Add(_stuck ? " use it like this anyway" : " back to the normal size", Theme.Text));
        }

        var room = Math.Max(1, size.Height - 1);
        var top = Math.Max(0, (room - lines.Count) / 2);
        var frame = Enumerable.Repeat(string.Empty, top).ToList();

        foreach (var line in lines.Take(room))
        {
            var left = Math.Max(0, (width - line.Length) / 2);
            frame.Add(line.Length > width ? line.Fit(width).Build() : new string(' ', left) + line.Build());
        }

        return frame;
    }
}
