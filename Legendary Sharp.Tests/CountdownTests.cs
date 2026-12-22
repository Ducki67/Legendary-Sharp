using Legendary_Sharp.Application;

namespace Legendary_Sharp.Tests;

public sealed class CountdownTests
{
    private static ConsoleKeyInfo Key(ConsoleKey key) => new('\0', key, false, false, false);

    [Fact]
    public async Task RunningOutActs()
    {
        var countdown = new Countdown(CountdownKind.Sleep, TimeSpan.FromMilliseconds(50), string.Empty);
        Assert.True(await countdown.WaitAsync());
        Assert.False(countdown.IsOpen);
    }

    [Theory]
    [InlineData(ConsoleKey.Escape)]
    [InlineData(ConsoleKey.Enter)]
    public async Task TheFirstAnswerIsToKeepThePcOn(ConsoleKey key)
    {
        var countdown = new Countdown(CountdownKind.ShutDown, TimeSpan.FromMinutes(1), string.Empty);
        countdown.Handle(Key(key));
        Assert.False(await countdown.WaitAsync());
    }

    [Fact]
    public async Task SwitchingAndConfirmingActsAtOnce()
    {
        var countdown = new Countdown(CountdownKind.ShutDown, TimeSpan.FromMinutes(1), string.Empty);
        countdown.Handle(Key(ConsoleKey.RightArrow));
        countdown.Handle(Key(ConsoleKey.Enter));
        Assert.True(await countdown.WaitAsync());
        Assert.False(countdown.Cancel());
    }
}
