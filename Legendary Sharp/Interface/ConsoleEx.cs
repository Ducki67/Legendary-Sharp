using System.Runtime.InteropServices;
using System.Text;

namespace Legendary_Sharp.Interface;

internal static partial class ConsoleEx
{
    private const int StdOutputHandle = -11;
    private const uint EnableVirtualTerminalProcessing = 0x0004;

    private static readonly Lock Gate = new();

    private static readonly ScreenMemory Memory = new();
    private static readonly TimeSpan InputPoll = TimeSpan.FromMilliseconds(40);
    private static readonly TimeSpan ResizingPoll = TimeSpan.FromMilliseconds(10);

    private static bool _appScreen;
    private const int SizeCheckMilliseconds = 160;
    private const int ResizingMilliseconds = 15;

    private static readonly TimeSpan SettleTime = TimeSpan.FromMilliseconds(200);

    private static readonly SizeNotice Notice = new(Measure, () => Overlay?.Invoke() is { IsOpen: true },
        () => WindowSize.Grow(SizeNotice.NeededWidth, SizeNotice.NeededHeight, Measure, Emit));

    private static bool _cursorHidden;
    private static bool _frameLost;
    private static (int Width, int Height) _size;
    private static long _nextSizeCheck;
    private static DateTime _settles = DateTime.MaxValue;
    private static Func<IReadOnlyList<string>>? _header;

    public static Func<IOverlay?>? Overlay { get; set; }

    public static bool SupportsColor { get; private set; }

    public static bool IsInteractive { get; private set; }

    public static int Width => IsInteractive ? Math.Clamp(SafeWidth(), 60, 200) : 100;

    public static int Height => IsInteractive ? Math.Clamp(SafeHeight(), 12, 80) : 30;

    public static void Initialise()
    {
        IsInteractive = !Console.IsOutputRedirected && !Console.IsInputRedirected;

        try
        {
            Console.OutputEncoding = Encoding.UTF8;
        }
        catch (IOException)
        {
        }

        SupportsColor = Environment.GetEnvironmentVariable("NO_COLOR") is null
                        && !Console.IsOutputRedirected
                        && EnableVirtualTerminal();
    }

    public static void Write(string text)
    {
        lock (Gate)
        {
            if (_appScreen) Memory.Write(text);
            Console.Out.Write(text);
        }
    }

    public static void WriteLine(string text = "") => Write(text + Environment.NewLine);

    private static void Emit(string text)
    {
        lock (Gate) Console.Out.Write(text);
    }

    public static int Repaint(int previous, IReadOnlyList<string> lines)
    {
        SyncSize();
        previous = TakePrevious(previous);

        var builder = new StringBuilder(SupportsColor ? Ansi.WrapOff : string.Empty);
        if (previous > 0) builder.Append(Ansi.Up(previous));

        foreach (var line in lines)
        {
            builder.Append(line);
            builder.Append(Ansi.EraseToLineEnd);
            builder.Append('\n');
        }

        var extra = previous - lines.Count;
        for (var i = 0; i < extra; i++)
        {
            builder.Append(Ansi.EraseToLineEnd);
            builder.Append('\n');
        }

        if (extra > 0) builder.Append(Ansi.Up(extra));
        if (SupportsColor) builder.Append(Ansi.WrapOn + Ansi.ShowScreen);

        lock (Gate)
        {
            if (_appScreen) Memory.Paint(previous, lines);
            Console.Out.Write(builder.ToString());
        }

        return lines.Count;
    }

    public static void Erase(int lines)
    {
        lines = TakePrevious(lines);
        if (lines <= 0) return;

        lock (Gate)
        {
            if (_appScreen) Memory.Erase(lines);
            Console.Out.Write(Ansi.Up(lines) + Ansi.ClearBelow);
        }
    }

    public static void WriteBlock(IReadOnlyList<string> lines)
    {
        var builder = new StringBuilder();
        foreach (var line in lines) builder.Append(line).Append(Environment.NewLine);
        Write(builder.ToString());
    }

    public static void Screen(Func<IReadOnlyList<string>> build)
    {
        Screen(build());
        _header = build;
    }

    public static void Screen(IReadOnlyList<string> lines)
    {
        _header = null;
        _frameLost = false;

        if (!SupportsColor)
        {
            Clear();
            WriteBlock(lines);
            return;
        }

        var text = FullScreen(lines);

        lock (Gate)
        {
            if (_appScreen) Memory.Reset(text);
            Console.Out.Write(text);
        }
    }

    private static string FullScreen(IReadOnlyList<string> lines)
    {
        var builder = new StringBuilder(Ansi.Home + Ansi.WrapOff);

        foreach (var line in lines)
        {
            builder.Append(line);
            builder.Append(Ansi.EraseToLineEnd);
            builder.Append('\n');
        }

        builder.Append(Ansi.WrapOn);
        builder.Append(Ansi.ClearBelow);
        return builder.ToString();
    }

    public static void HideCursor()
    {
        if (!SupportsColor) return;
        _cursorHidden = true;
        Emit(Ansi.HideCursor);
    }

    public static void ShowCursor()
    {
        if (!SupportsColor) return;
        _cursorHidden = false;
        Emit(Ansi.ShowCursor);
    }

    public static void EnterAppScreen()
    {
        if (!SupportsColor || !IsInteractive || _appScreen) return;
        _appScreen = true;
        _size = Measure();
        Emit(Ansi.EnterAppScreen);
    }

    public static void LeaveAppScreen()
    {
        if (!_appScreen) return;
        _appScreen = false;
        Emit(Ansi.Reset + Ansi.LeaveAppScreen);
    }

    public static void Clear()
    {
        if (SupportsColor) Screen([]);
        else if (IsInteractive) Console.Clear();
    }

    public static ConsoleKeyInfo ReadKey()
    {
        while (true)
        {
            var input = ReadInput();
            if (input.IsKey) return input.Key;
            if (input.Pointer == PointerAction.Resize) return default;
        }
    }

    public static InputEvent ReadInput()
    {
        if (!_appScreen) return ConsoleInput.Read();

        while (true)
        {
            if (TryReadInput(out var input)) return input;
            Rest();
        }
    }

    public static bool TryReadInput(out InputEvent input)
    {
        if (_appScreen)
        {
            if (Overlay?.Invoke() is { IsOpen: true } overlay) Show(overlay);

            if (ConsoleInput.TakeResized()) _nextSizeCheck = 0;

            if (Environment.TickCount64 >= _nextSizeCheck)
            {
                _nextSizeCheck = Environment.TickCount64 + (IsResizing ? ResizingMilliseconds : SizeCheckMilliseconds);
                if (Notice.IsOpen) Show(Notice);
                if (SyncSize())
                {
                    _nextSizeCheck = Environment.TickCount64 + ResizingMilliseconds;
                    return Resized(out input);
                }
            }
        }

        return ConsoleInput.TryRead(out input);
    }

    public static void Rest() => ConsoleInput.Wait(IsResizing ? ResizingPoll : InputPoll);

    private static bool IsResizing => _settles != DateTime.MaxValue;

    private static bool Resized(out InputEvent input)
    {
        input = new InputEvent(default, PointerAction.Resize, 0);
        return true;
    }

    private static int TakePrevious(int lines)
    {
        if (!_frameLost) return lines;
        _frameLost = false;
        return 0;
    }

    private static bool SyncSize()
    {
        if (!_appScreen) return false;

        var size = Measure();
        var now = DateTime.UtcNow;

        if (size != _size) _settles = now + SettleTime;
        else if (now < _settles) return false;
        else _settles = DateTime.MaxValue;

        _size = size;

        lock (Gate)
        {
            if (Memory.DropFrame()) _frameLost = true;
            if (_header is { } build) Memory.Header = FullScreen(build());

            Console.Out.Write(Ansi.HoldScreen + Ansi.Home + Ansi.ClearBelow + Ansi.WrapOff + Memory.Replay() + Ansi.WrapOn +
                              (_cursorHidden ? Ansi.HideCursor : Ansi.ShowCursor) + (_frameLost ? string.Empty : Ansi.ShowScreen));
        }

        return true;
    }

    private static (int Width, int Height) Measure()
    {
        try
        {
            return (Console.WindowWidth, Console.WindowHeight);
        }
        catch (IOException)
        {
            return (int.MaxValue, int.MaxValue);
        }
    }

    private static void Show(IOverlay overlay)
    {
        var last = string.Empty;
        var size = Measure();

        Emit(Ansi.HideCursor);
        ConsoleInput.Discard();

        while (overlay.IsOpen)
        {
            var screen = FullScreen(overlay.Frame());
            if (screen != last || Measure() != size)
            {
                size = Measure();
                Emit(last = screen);
            }

            if (ConsoleInput.TryRead(out var input))
            {
                if (input.IsKey) overlay.Handle(input.Key);
            }
            else Rest();
        }

        _size = default;
        _nextSizeCheck = 0;
    }

    public static void DiscardInput()
    {
        if (IsInteractive) ConsoleInput.Discard();
    }

    public static void ApplyPointer(PointerMode mode)
    {
        if (IsInteractive) ConsoleInput.Apply(mode);
    }

    public static int CursorRow()
    {
        try
        {
            return Console.CursorTop;
        }
        catch (IOException)
        {
            return 0;
        }
    }

    public static bool FrameLost => _frameLost;

    public static int RoomFor(int rendered) => RowsBelowCursor() + (_frameLost ? 0 : rendered);

    public static int RowsBelowCursor()
    {
        if (!IsInteractive) return Height;

        try
        {
            return Math.Max(1, Console.WindowHeight - (Console.CursorTop - Console.WindowTop));
        }
        catch (IOException)
        {
            return Height;
        }
    }

    public static void PauseForKey(string message)
    {
        if (!IsInteractive) return;
        WriteLine();
        WriteLine(Output.Indent + Theme.Paint(message, Theme.Muted));
        ConsoleInput.Discard();
        while (ReadKey() is { Key: 0, KeyChar: '\0' })
        {
        }
    }

    private static int SafeWidth()
    {
        try
        {
            return Console.WindowWidth;
        }
        catch (IOException)
        {
            return 100;
        }
    }

    private static int SafeHeight()
    {
        try
        {
            return Console.WindowHeight;
        }
        catch (IOException)
        {
            return 30;
        }
    }

    private static bool EnableVirtualTerminal()
    {
        if (!OperatingSystem.IsWindows()) return true;

        var handle = GetStdHandle(StdOutputHandle);
        if (handle == nint.Zero || handle == -1) return false;
        if (!GetConsoleMode(handle, out var mode)) return false;
        if ((mode & EnableVirtualTerminalProcessing) != 0) return true;
        return SetConsoleMode(handle, mode | EnableVirtualTerminalProcessing);
    }

    [LibraryImport("kernel32.dll", SetLastError = true)]
    private static partial nint GetStdHandle(int handle);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetConsoleMode(nint handle, out uint mode);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetConsoleMode(nint handle, uint mode);
}
