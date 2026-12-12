using Legendary_Sharp.Interface;

namespace Legendary_Sharp.Application;

internal static class WhatsNew
{
    private static readonly string[] Notes =
    [
        "Downloads can keep going in the background, press ctrl+b",
        "Notifications when a build is ready, at the percent you pick or on problems",
        "A tray icon next to the clock shows what is downloading",
        "Sleep or shut down the PC when everything is done",
        "Pauses when the drive is almost full, waits out internet drops",
        "A completely new look, with your builds, downloads and disk at a glance",
        "Settings sorted into groups, with an explanation for every option",
        "Every chapter has its own colour in the season and build lists"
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
            .Line(new StyledLine()
                .Add("Background and notifications are off until you turn them on in Settings.", Theme.Muted));

        ConsoleEx.WriteBlock(card.Box(Math.Min(ConsoleEx.Width - Output.Indent.Length - 1, 86)));
        Output.Blank();
        ConsoleEx.PauseForKey("Press any key to continue.");
    }
}
