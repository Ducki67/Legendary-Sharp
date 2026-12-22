using Legendary_Sharp.Interface;

namespace Legendary_Sharp.Tests;

public sealed class ScreenMemoryTests
{
    private readonly ScreenMemory _memory = new();

    [Fact]
    public void ARepaintReplacesTheLastFrame()
    {
        _memory.Reset("header\n");
        _memory.Paint(0, ["one", "two"]);
        _memory.Paint(2, ["three"]);
        Assert.Equal("header\nthree\n", _memory.Replay());

        _memory.Erase(1);
        Assert.Equal("header\n", _memory.Replay());
    }

    [Fact]
    public void ASpinnerKeepsOnlyItsLastFrame()
    {
        _memory.Reset("header\n");
        _memory.Write("\rframe 1");
        _memory.Write("\rframe 2");
        Assert.Equal("header\n\rframe 2", _memory.Replay());
    }

    [Fact]
    public void AResizeDropsOnlyTheLiveFrame()
    {
        _memory.Reset("header\n");
        _memory.Write("text\n");
        Assert.False(_memory.DropFrame());

        _memory.Paint(0, ["one", "two"]);
        Assert.True(_memory.DropFrame());

        _memory.Header = "wider\n";
        Assert.Equal("wider\ntext\n", _memory.Replay());
    }

    [Fact]
    public void ANewScreenForgetsTheOldOne()
    {
        _memory.Write("old\n");
        _memory.Reset("new\n");
        Assert.Equal("new\n", _memory.Replay());
    }
}
