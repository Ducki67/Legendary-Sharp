using System.Runtime.InteropServices;

namespace Legendary_Sharp.Interface;

internal static partial class Clipboard
{
    private const uint UnicodeText = 13;
    private const uint Moveable = 0x0002;
    private const int OpenAttempts = 5;

    public static string? ReadText()
    {
        if (!OperatingSystem.IsWindows() || !TryOpen()) return null;

        try
        {
            var handle = GetClipboardData(UnicodeText);
            if (handle == nint.Zero) return null;

            var pointer = GlobalLock(handle);
            if (pointer == nint.Zero) return null;

            try
            {
                return Marshal.PtrToStringUni(pointer);
            }
            finally
            {
                GlobalUnlock(handle);
            }
        }
        finally
        {
            CloseClipboard();
        }
    }

    public static bool WriteText(string text)
    {
        if (!OperatingSystem.IsWindows() || !TryOpen()) return false;

        try
        {
            var value = text.ReplaceLineEndings("\r\n");
            var memory = GlobalAlloc(Moveable, (nuint)(value.Length + 1) * sizeof(char));
            if (memory == nint.Zero) return false;

            var pointer = GlobalLock(memory);

            if (pointer != nint.Zero)
            {
                Marshal.Copy(value.ToCharArray(), 0, pointer, value.Length);
                Marshal.WriteInt16(pointer, value.Length * sizeof(char), 0);
                GlobalUnlock(memory);

                if (EmptyClipboard() && SetClipboardData(UnicodeText, memory) != nint.Zero) return true;
            }

            GlobalFree(memory);
            return false;
        }
        finally
        {
            CloseClipboard();
        }
    }

    private static bool TryOpen()
    {
        for (var attempt = 1; attempt <= OpenAttempts; attempt++)
        {
            if (OpenClipboard(nint.Zero)) return true;
            Thread.Sleep(20);
        }

        return false;
    }

    [LibraryImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool OpenClipboard(nint owner);

    [LibraryImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool CloseClipboard();

    [LibraryImport("user32.dll", SetLastError = true)]
    private static partial nint GetClipboardData(uint format);

    [LibraryImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool EmptyClipboard();

    [LibraryImport("user32.dll", SetLastError = true)]
    private static partial nint SetClipboardData(uint format, nint memory);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    private static partial nint GlobalAlloc(uint flags, nuint bytes);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    private static partial nint GlobalFree(nint memory);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    private static partial nint GlobalLock(nint memory);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GlobalUnlock(nint memory);
}
