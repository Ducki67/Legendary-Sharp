using Legendary_Sharp.Downloader;
using Legendary_Sharp.Fortnite;
using Legendary_Sharp.Interface;

namespace Legendary_Sharp.Application;

internal sealed record PresetCheck(TagPreset Preset, long Size, int Missing);

internal static class CheckWorkflow
{
    private const int Workers = 128;
    private const int SampleSize = 64;
    private const int NamedFiles = 8;

    private static readonly TimeSpan LineInterval = TimeSpan.FromSeconds(10);

    public static async Task<CheckResult> RunAsync(
        Session session,
        ResolvedManifest resolved,
        bool lines,
        CancellationToken cancellation)
    {
        var message = $"Asking Epic's servers about {resolved.Manifest.DisplayName}";
        var last = DateTime.UtcNow;
        var gate = new Lock();

        using var source = new ChunkSource(session.Settings.EffectiveMirrors, Workers, TimeSpan.FromSeconds(15));
        using var spinner = Spinner.Start(message);

        return await BuildCheck.RunAsync(resolved.Manifest,
            (chunk, token) => source.ProbeAsync(chunk, resolved.Manifest, token), Workers, SampleSize, progress =>
            {
                var text = $"{Format.Percent((double)progress.Done / Math.Max(1, progress.Total))}, " +
                           $"{Format.Count(progress.Done)} of {Format.Count(progress.Total)} pieces" +
                           (progress.Gone > 0 ? $", {Format.Count(progress.Gone)} gone" : string.Empty);
                spinner.Update($"{message}   {text}");
                if (!lines) return;

                lock (gate)
                {
                    if (DateTime.UtcNow - last < LineInterval) return;
                    last = DateTime.UtcNow;
                    Output.Detail(text);
                }
            }, cancellation).ConfigureAwait(false);
    }

    public static List<PresetCheck> Presets(CheckResult result)
    {
        var manifest = result.Manifest;
        if (manifest.IsUefn) return [];

        var groups = InstallTagCatalog.Summarise(manifest);
        if (groups.Count <= 1) return [];

        return [.. TagPresets.All.Select(preset =>
        {
            var tags = TagPresets.Intersect(preset.Resolve(groups), manifest);
            return new PresetCheck(preset, InstallTagCatalog.SizeOf(manifest, tags), result.MissingFiles(tags).Count);
        })];
    }

    public static void Show(CheckResult result)
    {
        var name = result.Manifest.DisplayName;

        switch (result.Answer)
        {
            case CheckAnswer.Offline:
                Output.Error("Could not reach Epic's servers, so nothing was checked.");
                Output.Hint("Check your connection, a VPN or firewall can also block them.");
                return;

            case CheckAnswer.Gone:
                Output.Error($"{name} is gone.");
                Output.Detail("Epic removed it from their servers, so it can't be downloaded any more.");
                return;

            case CheckAnswer.Complete:
                Output.Success($"{name} still downloads in full.");
                Output.Detail($"All {Format.Count(result.Chunks)} pieces of it are on Epic's servers.");
                return;

            case CheckAnswer.Unsure:
                Output.Warn($"{name} looks complete, but not everything could be checked.");
                Unanswered(result);
                return;
        }

        var missing = result.MissingFiles();
        var presets = Presets(result);

        Output.Warn($"{name} is missing {Format.Count(missing.Count)} of its {Format.Files(result.Manifest.Files.Count)}.");
        Output.Detail(Advice(presets, missing.Count));
        if (result.Unreachable > 0) Unanswered(result);

        if (presets.Count > 0)
        {
            Output.Section(presets.Any(item => item.Missing == 0) ? "What still works" : "What you would get");

            var panel = new Panel();
            foreach (var (preset, size, count) in presets)
                panel.Row(preset.Name, $"{Format.Bytes(size),10}   " +
                                       (count == 0 ? "✓ complete" : $"! {Format.Files(count)} missing"),
                    count == 0 ? Theme.Success : Theme.Warning);
            panel.Render();
        }

        Output.Section("Missing files");
        foreach (var file in missing.Take(NamedFiles))
            Output.Bullet(Format.TruncateStart(file.FileName, ConsoleEx.Width - 10));
        if (missing.Count > NamedFiles) Output.Detail($"and {Format.Count(missing.Count - NamedFiles)} more");
    }

    private static void Unanswered(CheckResult result) => Output.Detail(
        $"{Format.Count(result.Unreachable)} of {Format.Count(result.Chunks)} pieces got no answer. Try again in a bit.");

    private static string Advice(IReadOnlyList<PresetCheck> presets, int missing)
    {
        if (presets.FirstOrDefault(item => item.Missing == 0) is { } complete)
            return $"Pick {complete.Preset.Name} and you get everything in it.";

        return missing <= 10
            ? "Everything else downloads, but the game may not start without them."
            : "Expect it to be broken, whichever parts you pick.";
    }
}
