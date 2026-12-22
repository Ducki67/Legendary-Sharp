using System.Runtime.CompilerServices;
using Legendary_Sharp.Application;

namespace Legendary_Sharp.Tests;

internal static class Isolation
{
    public static readonly string Folder = Path.Combine(Path.GetTempPath(), "lsharp-tests", "app");

    [ModuleInitializer]
    public static void KeepRealDataOut() => AppPaths.Override = Folder;
}

public sealed class IsolationTests
{
    [Fact]
    public void TestsNeverTouchTheRealAppData()
    {
        Assert.Equal(Isolation.Folder, AppPaths.Create().Root);
        Assert.Equal(Path.Combine(Isolation.Folder, "log.txt"), ErrorLog.Write(new IOException("test"), "test"));
    }
}
