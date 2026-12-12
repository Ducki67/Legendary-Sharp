using System.Diagnostics;
using System.Runtime.InteropServices;

namespace Legendary_Sharp.Application;

internal static unsafe partial class SystemPower
{
    private const int SystemRequired = 1;
    private const int ProcessPowerThrottling = 4;
    private const uint ExecutionSpeed = 1;

    private static readonly Lock Gate = new();
    private static nint _request;
    private static bool _awake;

    public static void KeepAwake(bool awake)
    {
        if (!OperatingSystem.IsWindows()) return;

        lock (Gate)
        {
            if (_awake == awake) return;

            try
            {
                if (_request == 0)
                {
                    fixed (char* reason = "Downloading a Fortnite build")
                    {
                        var context = new ReasonContext { Version = 0, Flags = 1, Reason = reason };
                        _request = PowerCreateRequest(&context);
                    }
                }

                if (_request == 0 || _request == -1) return;

                if (awake) PowerSetRequest(_request, SystemRequired);
                else PowerClearRequest(_request, SystemRequired);
                _awake = awake;
            }
            catch (Exception error) when (error is DllNotFoundException or EntryPointNotFoundException)
            {
            }
        }
    }

    public static void Lighten()
    {
        try
        {
            using var self = Process.GetCurrentProcess();
            self.PriorityClass = ProcessPriorityClass.BelowNormal;
        }
        catch (Exception error) when (error is InvalidOperationException or System.ComponentModel.Win32Exception)
        {
        }

        if (!OperatingSystem.IsWindows()) return;

        try
        {
            var state = new ThrottlingState { Version = 1, ControlMask = ExecutionSpeed, StateMask = ExecutionSpeed };
            SetProcessInformation(GetCurrentProcess(), ProcessPowerThrottling, &state, (uint)sizeof(ThrottlingState));
        }
        catch (Exception error) when (error is DllNotFoundException or EntryPointNotFoundException)
        {
        }
    }

    public static void Sleep()
    {
        if (!OperatingSystem.IsWindows()) return;

        try
        {
            SetSuspendState(0, 0, 0);
        }
        catch (Exception error) when (error is DllNotFoundException or EntryPointNotFoundException)
        {
        }
    }

    public static void ShutDown()
    {
        if (!OperatingSystem.IsWindows()) return;

        try
        {
            Process.Start(new ProcessStartInfo("shutdown.exe", "/s /t 0") { UseShellExecute = false, CreateNoWindow = true })
                ?.Dispose();
        }
        catch (Exception error) when (error is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ReasonContext
    {
        public uint Version;
        public uint Flags;
        public char* Reason;
        public nint Spare1;
        public nint Spare2;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ThrottlingState
    {
        public uint Version;
        public uint ControlMask;
        public uint StateMask;
    }

    [LibraryImport("kernel32.dll")]
    private static partial nint PowerCreateRequest(ReasonContext* context);

    [LibraryImport("kernel32.dll")]
    private static partial int PowerSetRequest(nint request, int type);

    [LibraryImport("kernel32.dll")]
    private static partial int PowerClearRequest(nint request, int type);

    [LibraryImport("kernel32.dll")]
    private static partial nint GetCurrentProcess();

    [LibraryImport("kernel32.dll")]
    private static partial int SetProcessInformation(nint process, int type, void* information, uint size);

    [LibraryImport("powrprof.dll")]
    private static partial byte SetSuspendState(byte hibernate, byte force, byte disableWake);
}
