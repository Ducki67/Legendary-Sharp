using Legendary_Sharp.Interface;

namespace Legendary_Sharp.Application;

internal static class WhatsNew
{
    private static readonly string[] Notes =
    [
        "Switch a build to another version, only what changed is downloaded",
        "Speed limit, press l in Downloads. The background can have its own",
        "Start a download later, at a time you pick",
        "Check this build asks Epic about every single piece of it",
        "Copy an error report when something goes wrong",
        "Resizing the window is smooth and the screen stays clean",
        "A real countdown before the PC sleeps or shuts down, with a way out",
        "Old builds (13.40 and older) open in a second instead of a minute"
    ];

    public static void ShowOnce(Session session)
    {
        var settings = session.Settings;
        if (settings.SeenVersion == AppInfo.Version) return;

        var upgraded = settings.SeenVersion.Length > 0 || File.Exists(session.Paths.SettingsFile);
        settings.SeenVersion = AppInfo.Version;
        settings.Save(session.Paths);

        if (!upgraded || !ConsoleEx.IsInteractive) return;

        InteractiveShell.Header();

        var card = new Card($"What's new in v{AppInfo.Label}", Theme.Cyan);
        foreach (var note in Notes)
            card.Line(new StyledLine().Add("• ", Theme.Accent, bold: true).Add(note, Theme.Text));

        card.Line(string.Empty, Theme.Text)
            .Line(new StyledLine().Add("Switch version is in My builds, pick a build to see it.", Theme.Muted));

        ConsoleEx.WriteBlock(card.Box(Math.Min(ConsoleEx.Width - Output.Indent.Length - 1, 86)));
        Output.Blank();
        ConsoleEx.PauseForKey("Press any key to continue.");
    }
}
