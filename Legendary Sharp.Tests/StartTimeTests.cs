using Legendary_Sharp.Application;

namespace Legendary_Sharp.Tests;

public sealed class StartTimeTests
{
    private static readonly DateTime Now = new(2026, 12, 21, 22, 30, 0);

    [Theory]
    [InlineData("01:00", 22, 1, 0)]
    [InlineData("1", 22, 1, 0)]
    [InlineData("1.15", 22, 1, 15)]
    [InlineData("23:45", 21, 23, 45)]
    [InlineData("22:30", 22, 22, 30)]
    [InlineData("11pm", 21, 23, 0)]
    [InlineData("7 PM", 22, 19, 0)]
    [InlineData("12am", 22, 0, 0)]
    [InlineData("12:05 pm", 22, 12, 5)]
    [InlineData("in 2h", 22, 0, 30)]
    [InlineData("90m", 22, 0, 0)]
    [InlineData("1h 10min", 21, 23, 40)]
    public void Understood(string text, int day, int hour, int minute)
    {
        Assert.True(StartTime.TryParse(text, Now, out var start));
        Assert.Equal(new DateTime(2026, 12, day, hour, minute, 0), start);
    }

    [Theory]
    [InlineData("")]
    [InlineData("in")]
    [InlineData("soon")]
    [InlineData("24:00")]
    [InlineData("12:60")]
    [InlineData("13pm")]
    [InlineData("0am")]
    [InlineData("0m")]
    [InlineData("in 30")]
    [InlineData("100h")]
    [InlineData("-1h")]
    public void Refused(string text) => Assert.False(StartTime.TryParse(text, Now, out _));

    [Fact]
    public void DaysAreNamed()
    {
        Assert.Equal("today at 23:45", StartTime.Describe(Now.Date.AddHours(23.75), Now));
        Assert.Equal("tomorrow at 01:00", StartTime.Describe(Now.Date.AddHours(25), Now));
        Assert.Equal("Wednesday at 01:00", StartTime.Describe(Now.Date.AddHours(49), Now));
    }

    [Theory]
    [InlineData(20, "in a minute")]
    [InlineData(600, "in 10 min")]
    [InlineData(7200, "in 2 h")]
    [InlineData(9000, "in 2 h 30 min")]
    public void TheWaitIsReadable(int seconds, string text) => Assert.Equal(text, StartTime.Left(TimeSpan.FromSeconds(seconds)));
}
