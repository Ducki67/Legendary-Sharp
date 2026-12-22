using System.Runtime.InteropServices;

namespace Legendary_Sharp.Interface;

internal static partial class WindowSize
{
    private const uint RootOwner = 3;
    private const uint NearestMonitor = 2;
    private const uint NoZOrder = 0x0004;
    private const uint NoActivate = 0x0010;
    private const int Attempts = 6;
    private const int Patience = 400;

    public static bool Grow(int columns, int rows, Func<(int Width, int Height)> measure, Action<string> emit)
    {
        var before = measure();
        var wanted = (Width: Math.Max(columns, before.Width), Height: Math.Max(rows, before.Height));

        if (OperatingSystem.IsWindows() && Window() is var window and not 0)
        {
            if (IsZoomed(window) == 0) Fit(window, wanted, measure);
        }
        else
        {
            emit(Ansi.Resize(wanted.Width, wanted.Height));
            Settle(before, measure);
        }

        var after = measure();
        return after.Width >= columns && after.Height >= rows;
    }

    public static double CellSize(int pixels, int cells, int pixelsBefore, int cellsBefore) =>
        cells != cellsBefore && pixels != pixelsBefore && (pixels - pixelsBefore) / (double)(cells - cellsBefore) is > 1d and var exact
            ? exact
            : pixels / (double)Math.Max(1, cells);

    private static void Fit(nint window, (int Width, int Height) wanted, Func<(int Width, int Height)> measure)
    {
        var monitor = new MonitorInfo { Size = Marshal.SizeOf<MonitorInfo>() };
        if (GetMonitorInfo(MonitorFromWindow(window, NearestMonitor), ref monitor) == 0) return;

        var area = monitor.Work;
        (int Width, int Height, int Columns, int Rows) last = default;

        for (var attempt = 0; attempt < Attempts; attempt++)
        {
            var size = measure();
            if (size == wanted || GetWindowRect(window, out var bounds) == 0) return;

            var width = bounds.Right - bounds.Left;
            var height = bounds.Bottom - bounds.Top;
            var cellWidth = CellSize(width, size.Width, last.Width, last.Columns);
            var cellHeight = CellSize(height, size.Height, last.Height, last.Rows);
            last = (width, height, size.Width, size.Height);

            var newWidth = Math.Min(area.Right - area.Left, width + (int)Math.Ceiling((wanted.Width - size.Width) * cellWidth));
            var newHeight = Math.Min(area.Bottom - area.Top, height + (int)Math.Ceiling((wanted.Height - size.Height) * cellHeight));
            if (newWidth == width && newHeight == height) return;

            var left = Math.Max(area.Left, Math.Min(bounds.Left, area.Right - newWidth));
            var top = Math.Max(area.Top, Math.Min(bounds.Top, area.Bottom - newHeight));

            if (SetWindowPos(window, 0, left, top, newWidth, newHeight, NoZOrder | NoActivate) == 0) return;
            Settle(size, measure);
        }
    }

    private static void Settle((int Width, int Height) before, Func<(int Width, int Height)> measure)
    {
        var deadline = Environment.TickCount64 + Patience;
        while (measure() == before && Environment.TickCount64 < deadline) Thread.Sleep(10);

        var seen = measure();
        while (Environment.TickCount64 < deadline)
        {
            Thread.Sleep(40);
            var now = measure();
            if (now == seen) return;
            seen = now;
        }
    }

    private static nint Window()
    {
        var console = GetConsoleWindow();
        if (console == 0) return 0;

        var window = GetAncestor(console, RootOwner);
        if (window == 0) window = console;
        return IsWindowVisible(window) != 0 ? window : 0;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Bounds
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MonitorInfo
    {
        public int Size;
        public Bounds Monitor;
        public Bounds Work;
        public uint Flags;
    }

    [LibraryImport("kernel32.dll")]
    private static partial nint GetConsoleWindow();

    [LibraryImport("user32.dll")]
    private static partial nint GetAncestor(nint window, uint flags);

    [LibraryImport("user32.dll")]
    private static partial int IsWindowVisible(nint window);

    [LibraryImport("user32.dll")]
    private static partial int IsZoomed(nint window);

    [LibraryImport("user32.dll")]
    private static partial int GetWindowRect(nint window, out Bounds bounds);

    [LibraryImport("user32.dll")]
    private static partial nint MonitorFromWindow(nint window, uint flags);

    [LibraryImport("user32.dll", EntryPoint = "GetMonitorInfoW")]
    private static partial int GetMonitorInfo(nint monitor, ref MonitorInfo info);

    [LibraryImport("user32.dll")]
    private static partial int SetWindowPos(nint window, nint after, int left, int top, int width, int height, uint flags);
}
