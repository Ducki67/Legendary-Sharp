using System.Runtime.InteropServices;

namespace Legendary_Sharp.Interface;

internal sealed record TrayItem(string Text, Action? Run, bool Enabled = true)
{
    public static readonly TrayItem Separator = new(string.Empty, null, false);
}

internal static unsafe partial class Tray
{
    private const string ClassName = "LegendarySharpTray";

    private const uint CallbackMessage = 0x8001;
    private const uint WmContextMenu = 0x007B;
    private const uint WmNull = 0x0000;
    private const uint SelectEvent = 0x0400;
    private const uint KeySelectEvent = 0x0401;
    private const uint BalloonClickEvent = 0x0405;

    private const uint AddIcon = 0;
    private const uint ModifyIcon = 1;
    private const uint DeleteIcon = 2;
    private const uint SetVersion = 4;
    private const uint VersionFour = 4;

    private const uint MessageFlag = 0x01;
    private const uint IconFlag = 0x02;
    private const uint TipFlag = 0x04;
    private const uint InfoFlag = 0x10;
    private const uint ShowTipFlag = 0x80;

    private const uint UserIcon = 0x04;
    private const uint NoSound = 0x10;
    private const uint LargeIcon = 0x20;
    private const uint RespectQuietTime = 0x80;

    private const uint StringItem = 0x0000;
    private const uint GrayedItem = 0x0001;
    private const uint SeparatorItem = 0x0800;
    private const uint ReturnCommand = 0x0100;
    private const uint NoNotify = 0x0080;
    private const uint RightButton = 0x0002;

    private static readonly Lock Gate = new();
    private static readonly ManualResetEventSlim Ready = new();

    private static Thread? _thread;
    private static nint _window;
    private static nint _small;
    private static nint _large;
    private static uint _taskbarCreated;
    private static bool _shown;
    private static string _tip = string.Empty;

    public static event Action? Clicked;

    public static event Action? NotificationClicked;

    public static Func<IReadOnlyList<TrayItem>>? Menu { get; set; }

    public static bool Supported => OperatingSystem.IsWindows();

    public static bool IsShown
    {
        get
        {
            lock (Gate) return _shown;
        }
    }

    public static void Show(string tip)
    {
        if (!Start()) return;

        tip = Clip(tip, 127);

        lock (Gate)
        {
            if (_shown && tip == _tip) return;

            _tip = tip;
            var data = Data(MessageFlag | IconFlag | TipFlag | ShowTipFlag);
            Put(data.Tip, 128, tip);

            if (_shown)
            {
                ShellNotifyIcon(ModifyIcon, &data);
                return;
            }

            if (ShellNotifyIcon(AddIcon, &data) == 0) return;

            data.Version = VersionFour;
            ShellNotifyIcon(SetVersion, &data);
            _shown = true;
        }
    }

    public static void Hide()
    {
        lock (Gate)
        {
            if (!_shown) return;

            var data = Data(0);
            ShellNotifyIcon(DeleteIcon, &data);
            _shown = false;
            _tip = string.Empty;
        }
    }

    public static void Notify(string title, string text, bool sound)
    {
        if (!Start()) return;

        if (!IsShown) Show(_tip.Length > 0 ? _tip : "Legendary Sharp");

        lock (Gate)
        {
            if (!_shown) return;

            var data = Data(InfoFlag);
            Put(data.InfoTitle, 64, Clip(title, 63));
            Put(data.Info, 256, Clip(text, 255));
            data.InfoFlags = UserIcon | LargeIcon | RespectQuietTime | (sound ? 0u : NoSound);
            data.BalloonIcon = _large;
            ShellNotifyIcon(ModifyIcon, &data);
        }
    }

    public static bool UserIsBusy()
    {
        if (!OperatingSystem.IsWindows()) return false;

        try
        {
            return QueryUserNotificationState(out var state) == 0 && state is 2 or 3 or 4;
        }
        catch (Exception error) when (error is DllNotFoundException or EntryPointNotFoundException)
        {
            return false;
        }
    }

    public static void FocusConsole()
    {
        if (!OperatingSystem.IsWindows()) return;

        var console = GetConsoleWindow();
        if (console == 0) return;

        var window = GetAncestor(console, 3);
        if (window == 0) window = console;

        if (IsIconic(window) != 0) ShowWindow(window, 9);
        SetForegroundWindow(window);
    }

    private static bool Start()
    {
        if (!OperatingSystem.IsWindows()) return false;

        lock (Gate)
        {
            if (_thread is null)
            {
                _thread = new Thread(Pump) { IsBackground = true, Name = "Tray" };
                _thread.Start();
                AppDomain.CurrentDomain.ProcessExit += (_, _) => Hide();
            }
        }

        Ready.Wait(TimeSpan.FromSeconds(5));
        return _window != 0;
    }

    private static void Pump()
    {
        try
        {
            var instance = GetModuleHandleW(null);

            fixed (char* name = ClassName)
            {
                var type = new WindowClass
                {
                    Size = (uint)sizeof(WindowClass),
                    Procedure = &Procedure,
                    Instance = instance,
                    Name = name
                };

                RegisterClassExW(&type);
                _window = CreateWindowExW(0, name, name, 0, 0, 0, 0, 0, 0, 0, instance, 0);
            }

            _taskbarCreated = RegisterWindowMessageW("TaskbarCreated");
            LoadIcons();
        }
        finally
        {
            Ready.Set();
        }

        if (_window == 0) return;

        Message message;
        while (GetMessageW(&message, 0, 0, 0) > 0)
        {
            TranslateMessage(&message);
            DispatchMessageW(&message);
        }
    }

    private static void LoadIcons()
    {
        var path = Environment.ProcessPath;
        if (string.IsNullOrEmpty(path)) return;

        nint large = 0, small = 0;
        if (ExtractIconExW(path, 0, &large, &small, 1) == 0) return;

        _large = large;
        _small = small != 0 ? small : large;
    }

    [UnmanagedCallersOnly]
    private static nint Procedure(nint window, uint message, nint wide, nint data)
    {
        if (message == CallbackMessage)
        {
            switch ((uint)(data & 0xFFFF))
            {
                case SelectEvent or KeySelectEvent:
                    Raise(Clicked);
                    break;
                case BalloonClickEvent:
                    Raise(NotificationClicked);
                    break;
                case WmContextMenu:
                    ShowMenu(window);
                    break;
            }

            return 0;
        }

        if (message == _taskbarCreated && _taskbarCreated != 0)
        {
            string tip;

            lock (Gate)
            {
                if (!_shown) return 0;
                _shown = false;
                tip = _tip;
                _tip = string.Empty;
            }

            Task.Run(() => Show(tip));
            return 0;
        }

        return DefWindowProcW(window, message, wide, data);
    }

    private static void Raise(Action? handler)
    {
        if (handler is null) return;
        Task.Run(handler);
    }

    private static void ShowMenu(nint window)
    {
        var items = Menu?.Invoke();
        if (items is null || items.Count == 0) return;

        var menu = CreatePopupMenu();
        if (menu == 0) return;

        try
        {
            for (var index = 0; index < items.Count; index++)
            {
                var item = items[index];
                if (ReferenceEquals(item, TrayItem.Separator))
                    AppendMenuW(menu, SeparatorItem, 0, null);
                else
                    AppendMenuW(menu, StringItem | (item.Enabled && item.Run is not null ? 0 : GrayedItem),
                        (nuint)(index + 1), item.Text);
            }

            Point cursor;
            GetCursorPos(&cursor);
            SetForegroundWindow(window);

            var picked = TrackPopupMenuEx(menu, ReturnCommand | NoNotify | RightButton, cursor.X, cursor.Y, window, 0);
            PostMessageW(window, WmNull, 0, 0);

            if (picked > 0 && picked <= items.Count && items[picked - 1].Run is { } run) Task.Run(run);
        }
        finally
        {
            DestroyMenu(menu);
        }
    }

    private static NotifyIconData Data(uint flags) => new()
    {
        Size = (uint)sizeof(NotifyIconData),
        Window = _window,
        Id = 1,
        Flags = flags,
        CallbackMessage = CallbackMessage,
        Icon = _small
    };

    private static void Put(char* target, int capacity, string text)
    {
        var length = Math.Min(text.Length, capacity - 1);
        text.AsSpan(0, length).CopyTo(new Span<char>(target, capacity));
        target[length] = '\0';
    }

    private static string Clip(string text, int length) =>
        text.Length <= length ? text : text[..(length - 1)] + "…";

    [StructLayout(LayoutKind.Sequential)]
    private struct WindowClass
    {
        public uint Size;
        public uint Style;
        public delegate* unmanaged<nint, uint, nint, nint, nint> Procedure;
        public int ClassExtra;
        public int WindowExtra;
        public nint Instance;
        public nint Icon;
        public nint Cursor;
        public nint Background;
        public char* MenuName;
        public char* Name;
        public nint SmallIcon;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Point
    {
        public int X;
        public int Y;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Message
    {
        public nint Window;
        public uint Id;
        public nint Wide;
        public nint Data;
        public uint Time;
        public Point Cursor;
        public uint Private;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NotifyIconData
    {
        public uint Size;
        public nint Window;
        public uint Id;
        public uint Flags;
        public uint CallbackMessage;
        public nint Icon;
        public fixed char Tip[128];
        public uint State;
        public uint StateMask;
        public fixed char Info[256];
        public uint Version;
        public fixed char InfoTitle[64];
        public uint InfoFlags;
        public Guid Item;
        public nint BalloonIcon;
    }

    [LibraryImport("shell32.dll", EntryPoint = "Shell_NotifyIconW")]
    private static partial int ShellNotifyIcon(uint message, NotifyIconData* data);

    [LibraryImport("shell32.dll", EntryPoint = "ExtractIconExW", StringMarshalling = StringMarshalling.Utf16)]
    private static partial uint ExtractIconExW(string file, int index, nint* large, nint* small, uint count);

    [LibraryImport("shell32.dll", EntryPoint = "SHQueryUserNotificationState")]
    private static partial int QueryUserNotificationState(out int state);

    [LibraryImport("kernel32.dll", StringMarshalling = StringMarshalling.Utf16)]
    private static partial nint GetModuleHandleW(string? name);

    [LibraryImport("kernel32.dll")]
    private static partial nint GetConsoleWindow();

    [LibraryImport("user32.dll")]
    private static partial ushort RegisterClassExW(WindowClass* type);

    [LibraryImport("user32.dll")]
    private static partial nint CreateWindowExW(uint extended, char* type, char* name, uint style, int x, int y,
        int width, int height, nint parent, nint menu, nint instance, nint parameter);

    [LibraryImport("user32.dll", StringMarshalling = StringMarshalling.Utf16)]
    private static partial uint RegisterWindowMessageW(string name);

    [LibraryImport("user32.dll")]
    private static partial int GetMessageW(Message* message, nint window, uint first, uint last);

    [LibraryImport("user32.dll")]
    private static partial int TranslateMessage(Message* message);

    [LibraryImport("user32.dll")]
    private static partial nint DispatchMessageW(Message* message);

    [LibraryImport("user32.dll")]
    private static partial nint DefWindowProcW(nint window, uint message, nint wide, nint data);

    [LibraryImport("user32.dll")]
    private static partial nint CreatePopupMenu();

    [LibraryImport("user32.dll", StringMarshalling = StringMarshalling.Utf16)]
    private static partial int AppendMenuW(nint menu, uint flags, nuint id, string? text);

    [LibraryImport("user32.dll")]
    private static partial int TrackPopupMenuEx(nint menu, uint flags, int x, int y, nint window, nint parameters);

    [LibraryImport("user32.dll")]
    private static partial int DestroyMenu(nint menu);

    [LibraryImport("user32.dll")]
    private static partial int GetCursorPos(Point* point);

    [LibraryImport("user32.dll")]
    private static partial int SetForegroundWindow(nint window);

    [LibraryImport("user32.dll")]
    private static partial int PostMessageW(nint window, uint message, nint wide, nint data);

    [LibraryImport("user32.dll")]
    private static partial nint GetAncestor(nint window, uint flags);

    [LibraryImport("user32.dll")]
    private static partial int IsIconic(nint window);

    [LibraryImport("user32.dll")]
    private static partial int ShowWindow(nint window, int command);
}
