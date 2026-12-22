using Legendary_Sharp.Application;
using Xunit;

namespace Legendary_Sharp.Tests;

public sealed class ErrorReportTests
{
    [Theory]
    [InlineData(@"C:\Users\Bob Smith\Builds\23.50", @"%USERPROFILE%\Builds\23.50")]
    [InlineData(@"c:\users\bob smith\x", @"%USERPROFILE%\x")]
    [InlineData(@"D:\Users\Alice Jones\x.pak", @"D:\Users\<user>\x.pak")]
    [InlineData(@"D:\Builds\Bob Smith\x", @"D:\Builds\<user>\x")]
    [InlineData("on BOB-PC now", "on <pc> now")]
    [InlineData("https://epic.example/a.manifest?token=secret failed", "https://epic.example/a.manifest failed")]
    [InlineData(@"D:\FortniteBuilds\23.50\file.pak", @"D:\FortniteBuilds\23.50\file.pak")]
    public void PersonalDetailsAreLeftOut(string text, string expected) =>
        Assert.Equal(expected, ErrorReport.Clean(text, @"C:\Users\Bob Smith", "Bob Smith", "BOB-PC"));

    [Fact]
    public void LongReportsStillFitInOneDiscordMessage()
    {
        var report = ErrorReport.Compose(new AppSettings(), "Download 23.50", new string('x', 9000));
        Assert.InRange(report.Length, 1000, ErrorReport.MaximumLength);
        Assert.StartsWith("```\n", report);
        Assert.EndsWith("\n```", report);
    }

    [Fact]
    public void TheLastLoggedErrorIsFound()
    {
        const string log = "[2026-12-20 10:00:00] Legendary Sharp 1.0.7, tray\r\nSystem.Exception: old\r\n\r\n" +
                           "[2026-12-21 11:30:05] Legendary Sharp 1.0.7, Download 23.50, again\r\nSystem.IO.IOException: new\r\n   at X\r\n\r\n";
        var last = ErrorLog.Last(log);
        Assert.NotNull(last);
        Assert.Equal(new DateTime(2026, 12, 21, 11, 30, 5), last.When);
        Assert.Equal("Download 23.50, again", last.Context);
        Assert.Equal("System.IO.IOException: new\r\n   at X", last.Details);
    }

    [Fact]
    public void AnEmptyLogHasNoError() => Assert.Null(ErrorLog.Last(string.Empty));
}
