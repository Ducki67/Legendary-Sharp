using Legendary_Sharp.Interface;

namespace Legendary_Sharp.Application;

internal enum CountdownKind
{
    Close,
    Sleep,
    ShutDown
}

internal sealed class Countdown(CountdownKind kind, TimeSpan length, string summary) : IOverlay
{
    private readonly long _started = Environment.TickCount64;
    private readonly TaskCompletionSource<bool> _decision = new(TaskCreationOptions.RunContinuationsAsynchronously);

    private bool _act;

    public CountdownKind Kind => kind;

    public bool IsOpen => !_decision.Task.IsCompleted;

    public string Action => kind switch
    {
        CountdownKind.Close => "Closing",
        CountdownKind.Sleep => "Going to sleep",
        _ => "Shutting down"
    };

    public string KeepLabel => kind == CountdownKind.Close ? "Keep it open" : "Keep the PC on";

    private string ActLabel => kind switch
    {
        CountdownKind.Close => "Close now",
        CountdownKind.Sleep => "Sleep now",
        _ => "Shut down now"
    };

    private TimeSpan Remaining
    {
        get
        {
            var left = length - TimeSpan.FromMilliseconds(Environment.TickCount64 - _started);
            return left > TimeSpan.Zero ? left : TimeSpan.Zero;
        }
    }

    public bool Cancel() => _decision.TrySetResult(false);

    public async Task<bool> WaitAsync()
    {
        await Task.WhenAny(_decision.Task, Task.Delay(length)).ConfigureAwait(false);
        _decision.TrySetResult(true);
        return await _decision.Task.ConfigureAwait(false);
    }

    public IReadOnlyList<string> Frame()
    {
        var width = Math.Min(ConsoleEx.Width - Output.Indent.Length - 1, 76);
        var inner = Card.Inner(1, width);
        var seconds = (int)Math.Ceiling(Remaining.TotalSeconds);
        var time = $"{seconds} s".PadLeft(5);
        var bar = Math.Max(10, inner - time.Length - 1);
        var fraction = Remaining / length;

        var card = new Card($"{Action} in {seconds} {(seconds == 1 ? "second" : "seconds")}", Theme.Warning)
            .Line(string.Empty, Theme.Text)
            .Line(new StyledLine()
                .Raw(Output.ProgressBar(fraction, bar), new string(' ', bar))
                .Add(" " + time, Theme.Text, bold: true))
            .Line(string.Empty, Theme.Text)
            .Line(summary, Theme.Text)
            .Line("Adding a new download stops this too.", Theme.Muted)
            .Line(string.Empty, Theme.Text)
            .Line(Buttons())
            .Line(string.Empty, Theme.Text);

        var lines = new List<string>(InteractiveShell.Place("All done"));
        lines.AddRange(card.Box(width));
        lines.Add(string.Empty);
        lines.Add(Output.Indent + Output.KeyHint(
            $"←→ switch   ⏎ confirm   esc {KeepLabel.ToLowerInvariant().Replace("pc", "PC")}",
            ConsoleEx.Width - Output.Indent.Length - 1));
        return lines;
    }

    public void Handle(ConsoleKeyInfo key)
    {
        switch (key.Key)
        {
            case ConsoleKey.LeftArrow or ConsoleKey.RightArrow or ConsoleKey.Tab:
                _act = !_act;
                break;
            case ConsoleKey.Enter:
                _decision.TrySetResult(_act);
                break;
            case ConsoleKey.Escape:
                Cancel();
                break;
        }
    }

    private StyledLine Buttons()
    {
        var line = new StyledLine();
        Button(line, KeepLabel, !_act);
        line.Add("  ", Theme.Text);
        Button(line, ActLabel, _act);
        return line;
    }

    private static void Button(StyledLine line, string label, bool active)
    {
        var text = "  " + label + "  ";
        line.Raw(active
            ? new StyledLine().Add(text, Theme.Text, bold: true).Build(Theme.AccentSoft)
            : new StyledLine().Add(text, Theme.Muted).Build(Theme.Highlight), text);
    }
}
