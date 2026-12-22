using System.Diagnostics;
using Legendary_Sharp.Downloader;
using Legendary_Sharp.Interface;

namespace Legendary_Sharp.Tests;

public sealed class SpeedLimiterTests
{
    [Fact]
    public async Task ManyReadersShareTheLimit()
    {
        var limiter = new SpeedLimiter { MiBPerSecond = 10 };
        var watch = Stopwatch.StartNew();

        await Task.WhenAll(Enumerable.Range(0, 8).Select(async _ =>
        {
            for (var read = 0; read < 32; read++) await limiter.TakeAsync(64 * 1024, CancellationToken.None);
        }));

        Assert.InRange(watch.Elapsed.TotalSeconds, 1.4d, 2.5d);
    }

    [Fact]
    public async Task NoLimitNeverWaits()
    {
        var limiter = new SpeedLimiter();
        var watch = Stopwatch.StartNew();
        for (var read = 0; read < 1000; read++) await limiter.TakeAsync(1 << 20, CancellationToken.None);

        Assert.True(watch.ElapsedMilliseconds < 200);
        Assert.Equal(int.MaxValue, limiter.WorkerCap);
    }

    [Theory]
    [InlineData(0.25d, 1)]
    [InlineData(1d, 2)]
    [InlineData(20d, 30)]
    public void ASlowLimitUsesFewerWorkers(double limit, int workers) =>
        Assert.Equal(workers, new SpeedLimiter { MiBPerSecond = limit }.WorkerCap);

    [Fact]
    public async Task TheWorkerCapFollowsTheLimitWhileRunning()
    {
        var cap = 1;
        var throttle = new Throttle(4, () => cap);

        await throttle.WaitAsync(CancellationToken.None);
        var second = throttle.WaitAsync(CancellationToken.None);
        var third = throttle.WaitAsync(CancellationToken.None);
        Assert.False(second.IsCompleted);

        cap = 4;
        throttle.Release();
        await Task.WhenAll(second, third).WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(4, throttle.Allowed);
    }

    [Theory]
    [InlineData("0", true, 0d)]
    [InlineData("2,5", true, 2.5d)]
    [InlineData("0.25", true, 0.25d)]
    [InlineData("0.1", false, 0d)]
    [InlineData("-5", false, 0d)]
    [InlineData("fast", false, 0d)]
    public void TypedLimits(string text, bool valid, double speed)
    {
        Assert.Equal(valid, Prompt.TrySpeed(text, out var parsed));
        if (valid) Assert.Equal(speed, parsed);
    }
}
