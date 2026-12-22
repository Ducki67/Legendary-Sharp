using Legendary_Sharp.Interface;

namespace Legendary_Sharp.Tests;

public sealed class SizeNoticeTests
{
    private static readonly (int Width, int Height) Fine = (SizeNotice.NeededWidth, SizeNotice.NeededHeight);

    private (int Width, int Height) _size = Fine;
    private bool _interrupted;
    private bool _roomy;

    private SizeNotice Notice() => new(() => _size, () => _interrupted, () =>
    {
        if (_roomy) _size = Fine;
        return _roomy;
    });

    [Fact]
    public void ItOpensOnlyBelowTheNormalSize()
    {
        var notice = Notice();
        Assert.False(notice.IsOpen);

        _size = (Fine.Width - 1, Fine.Height);
        Assert.True(notice.IsOpen);

        _size = (Fine.Width, Fine.Height - 1);
        Assert.True(notice.IsOpen);

        _interrupted = true;
        Assert.False(notice.IsOpen);
    }

    [Fact]
    public void EnterBringsBackTheNormalSize()
    {
        var notice = Notice();
        _roomy = true;
        _size = (30, 8);
        Assert.True(notice.IsOpen);

        notice.Handle(new ConsoleKeyInfo('\r', ConsoleKey.Enter, false, false, false));
        Assert.Equal(Fine, _size);
        Assert.False(notice.IsOpen);
    }

    [Theory]
    [InlineData(1000, 100, 0, 0, 10d)]
    [InlineData(1240, 120, 1040, 100, 10d)]
    [InlineData(1000, 100, 1000, 90, 10d)]
    [InlineData(500, 0, 0, 0, 500d)]
    public void CellsAreMeasuredFromTwoSizesWhenPossible(int pixels, int cells, int pixelsBefore, int cellsBefore, double size) =>
        Assert.Equal(size, WindowSize.CellSize(pixels, cells, pixelsBefore, cellsBefore), 3);

    [Fact]
    public void WhenItCannotGrowEnterUsesItAnyway()
    {
        var enter = new ConsoleKeyInfo('\r', ConsoleKey.Enter, false, false, false);
        var notice = Notice();

        _size = (Fine.Width - 1, Fine.Height);
        notice.Handle(enter);
        Assert.True(notice.IsOpen);
        notice.Handle(enter);
        Assert.False(notice.IsOpen);

        _size = (30, 8);
        Assert.True(notice.IsOpen);

        _size = Fine;
        Assert.False(notice.IsOpen);
        _size = (Fine.Width - 1, Fine.Height);
        Assert.True(notice.IsOpen);
    }

    [Theory]
    [InlineData(10, 3)]
    [InlineData(1, 1)]
    [InlineData(119, 29)]
    public void TheNoticeFitsAnyWindow(int width, int height)
    {
        _size = (width, height);
        Assert.InRange(Notice().Frame().Count, 1, Math.Max(1, height - 1));
    }
}
