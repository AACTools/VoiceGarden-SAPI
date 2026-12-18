using VoiceGarden.UI.Services;

namespace VoiceGarden.UI;

/// <summary>
/// <c>voicegarden quickstart [language] [--offline] [--all]</c>: what the
/// first-run setup would show, read from the real catalogues — its languages,
/// or the voices it would offer for one of them; with <c>--all</c>, all of
/// the language's offline voices, as the voice page lists them when asked.
/// It installs nothing.
/// </summary>
public static class CliQuickStartCommands
{
    public static async Task<int> RunAsync(string[] args)
    {
        string? language = null;
        var offlineOnly = false;
        var everything = false;
        for (var i = 1; i < args.Length; i++)
        {
            if (args[i].Equals("--offline", StringComparison.OrdinalIgnoreCase))
                offlineOnly = true;
            else if (args[i].Equals("--all", StringComparison.OrdinalIgnoreCase))
                everything = true;
            else if (language == null)
                language = args[i];
        }

        using var main = new ViewModels.MainViewModel();
        var sources = await new QuickStartActions(main.Engines).LoadAsync(CancellationToken.None);
        var languages = QuickStartCatalog.Languages(sources.Offline, sources.Online, sources.KeyedEngineLanguages, offlineOnly);

        if (language == null)
        {
            if (sources.OnlineProblem.Length > 0)
                Console.Error.WriteLine($"Online voices could not be listed: {sources.OnlineProblem}");
            Console.WriteLine($"{languages.Count} languages{(offlineOnly ? " with voices that work offline" : "")}:");
            foreach (var entry in languages)
            {
                var parts = new List<string>();
                if (entry.OfflineVoices > 0) parts.Add($"{entry.OfflineVoices} offline");
                if (entry.UnverifiedOfflineVoices > 0) parts.Add($"{entry.UnverifiedOfflineVoices} offline, unverified");
                if (entry.HasFreeOnline) parts.Add("free online");
                if (entry.KeyedEngines.Count > 0) parts.Add("with a key: " + string.Join(", ", entry.KeyedEngines));
                Console.WriteLine($"  {entry.Key,-4} {entry.NativeName,-24} {entry.EnglishName,-30} {string.Join("; ", parts)}");
            }
            return 0;
        }

        var wanted = languages.FirstOrDefault(entry =>
            LanguageKey.EqualsKey(entry.Key, language)
            || string.Equals(entry.NativeName, language.Trim(), StringComparison.OrdinalIgnoreCase)
            || string.Equals(entry.EnglishName, language.Trim(), StringComparison.OrdinalIgnoreCase));
        if (wanted == null)
        {
            Console.Error.WriteLine($"There is no language '{language}' in the quick start's list.");
            return 2;
        }

        Console.WriteLine($"Voices the quick start offers for {wanted.NativeName} ({wanted.Key}){(offlineOnly ? ", offline only" : "")}{(everything ? ", all of them" : "")}:");
        if (sources.OnlineProblem.Length > 0)
            Console.Error.WriteLine($"Online voices could not be listed: {sources.OnlineProblem}");
        var voices = QuickStartCatalog.Suggest(wanted.Key, !offlineOnly, sources.Offline, sources.Online, sources.PreferredLocale, everything);
        Console.WriteLine($"  {voices.Count(voice => voice.IsOffline)} of the {wanted.OfflineVoices + wanted.UnverifiedOfflineVoices} offline voices listed");
        if (voices.Count == 0)
            Console.WriteLine("  none");
        foreach (var voice in voices)
        {
            var why = voice.Note switch
            {
                QuickStartNote.HigherQuality => "  higher quality",
                QuickStartNote.SmallAndFast => "  small and fast",
                _ => "",
            };
            var marks = why + (voice.PreviewUrl.Length > 0 ? "  clip" : "")
                + (voice.IsOffline && (voice.IsDownloaded || voice.IsInstalled) ? "  model here" : "");
            Console.WriteLine($"  {(voice.Note == QuickStartNote.Recommended ? "*" : voice.IsUnverified ? "~" : " ")} {voice.Source,-13} {voice.EngineId,-10} {voice.Id,-46} {voice.DisplayName,-28} {voice.Gender,-7}{(voice.SizeMb > 0 ? $" {voice.SizeMb,4:N0} MB" : "        ")}{marks}");
        }
        Console.WriteLine("  (* recommended   ~ unverified: the runtime has not checked it   clip: a clip of it is played without its model   model here: its model is on this computer)");
        return 0;
    }
}
