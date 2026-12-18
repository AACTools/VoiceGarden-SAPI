namespace VoiceGarden.UI.Services;

/// <summary>
/// Which languages a cloud service that needs a key is known to list voices
/// in: what the speech runtime says without a key, and what the TTS Voice
/// Catalog dataset found when it collected the service's catalog with one.
/// </summary>
public static class KeyedLanguages
{
    /// <summary>
    /// The languages a service is known to list, from both sources: those the
    /// runtime gives first, then the dataset's, each once.
    /// </summary>
    /// <param name="engineId">The speech runtime's id for the service.</param>
    /// <param name="listedByRuntime">
    /// What the runtime gives for the service's languages without a key —
    /// codes, tags or names, as it spells them. Nothing, for most services.
    /// </param>
    public static IReadOnlyList<string> For(string engineId, IEnumerable<string?> listedByRuntime)
    {
        var keys = new List<string>();
        foreach (var text in listedByRuntime.Concat(Dataset(engineId)))
        {
            // A code of the service's own, or else its name for the language.
            var key = LanguageKey.Of(text) ?? LanguageKey.FromCodeOrName(text);
            if (key != null && !keys.Contains(key, StringComparer.OrdinalIgnoreCase)) keys.Add(key);
        }
        return keys;
    }

    private static IEnumerable<string?> Dataset(string engineId) =>
        KeyedLanguagesTable.Languages.TryGetValue(engineId, out var keys) ? keys : Array.Empty<string?>();
}
