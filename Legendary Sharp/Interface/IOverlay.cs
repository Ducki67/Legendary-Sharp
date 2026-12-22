namespace Legendary_Sharp.Interface;

internal interface IOverlay
{
    bool IsOpen { get; }

    IReadOnlyList<string> Frame();

    void Handle(ConsoleKeyInfo key);
}
