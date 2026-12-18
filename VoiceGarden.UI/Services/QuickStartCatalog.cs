namespace VoiceGarden.UI.Services;

/// <summary>Where a voice the quick start offers comes from.</summary>
public enum QuickStartSource
{
    /// <summary>A Sherpa-ONNX model, downloaded by the app to its models folder.</summary>
    OfflineModel,
    /// <summary>A model the speech runtime downloads and keeps itself (Phonon).</summary>
    LocalCatalogue,
    /// <summary>Microsoft's Edge Read-Aloud voices: online, free, no key.</summary>
    OnlineFree,
}

/// <summary>What is worth saying about a suggested voice, beyond what it is.</summary>
public enum QuickStartNote
{
    None,
    Recommended,
    /// <summary>Better sounding than the rest, and larger and slower with it.</summary>
    HigherQuality,
    /// <summary>Small, and quick to start.</summary>
    SmallAndFast,
}

/// <summary>
/// An offline voice as the quick start sees it: plain data, so the rules can
/// be tried without the catalogues' own classes.
/// </summary>
public sealed record OfflineVoice(
    string Id,
    string EngineId,
    string Family,
    string DisplayName,
    string LanguageKey,
    string Gender,
    string Quality,
    double SizeMb,
    int Speakers,
    bool IsLocalCatalogue,
    bool IsInstalled,
    string InstalledName = "",
    string Locale = "",
    bool IsDownloaded = false,
    bool IsUnverified = false,
    string LanguageName = "",
    string PreviewUrl = "");

/// <summary>An online voice that needs no key, as the quick start sees it.</summary>
public sealed record OnlineVoice(string Id, string DisplayName, string Locale, string Gender, bool IsInstalled, string InstalledName = "");

/// <summary>A voice the quick start offers, and what to say about it.</summary>
public sealed record QuickStartVoice(
    string Id,
    string EngineId,
    string DisplayName,
    string Family,
    string Gender,
    QuickStartSource Source,
    double SizeMb,
    QuickStartNote Note,
    bool IsInstalled,
    string Locale,
    string InstalledName = "",
    bool IsDownloaded = true,
    bool IsUnverified = false,
    string PreviewUrl = "")
{
    public bool IsOffline => Source != QuickStartSource.OnlineFree;

    /// <summary>
    /// Whether this computer can make the voice now: an online voice, or an
    /// offline one whose model is here.
    /// </summary>
    public bool CanSynthesizeHere => !IsOffline || IsDownloaded || IsInstalled;

    /// <summary>
    /// Whether it can be heard now: made here, or — of an offline voice whose
    /// model is not here — played from a clip of it.
    /// </summary>
    public bool CanHear => CanSynthesizeHere || PreviewUrl.Length > 0;
}

/// <summary>
/// A language in the quick start's list, and what is known to exist for it.
/// <paramref name="OfflineVoices"/> counts the ones the speech runtime has
/// checked; those it has not are counted apart, in
/// <paramref name="UnverifiedOfflineVoices"/>.
/// </summary>
public sealed record QuickStartLanguage(
    string Key,
    string NativeName,
    string EnglishName,
    int OfflineVoices,
    bool HasFreeOnline,
    IReadOnlyList<string> KeyedEngines,
    int UnverifiedOfflineVoices = 0);

/// <summary>
/// What the quick start shows: which languages, and a shortlist of voices for
/// one of them. A first-run user should not meet 1,787 models; three offline
/// voices and three online ones are enough to choose from, and the main app
/// has the rest — or, at a word, the voice page has: asked for everything, it
/// lists the language's whole offline voices. The voices the runtime has not
/// checked are offered too — they are the only offline voice some thousand
/// languages have — but last, and never as the one to recommend.
/// </summary>
public static class QuickStartCatalog
{
    // Voices that are a character or a mood rather than someone to read aloud.
    private static readonly string[] NotForAFirstVoice = { "glados", "turret", "emotional" };

    // Families that sound better than Piper's, at the cost of size and speed.
    private static readonly string[] HigherQualityFamilies = { "kokoro", "kyutai" };

    /// <summary>
    /// What a voice is called in the list. A catalogue names some voices for
    /// the data they were trained on, and one of those names can be a
    /// service's: Piper and Mimic 3 voices trained on Google's text-to-speech
    /// are called "google", which reads as Google's cloud service, that needs
    /// a key, in a list that names that service too. Such a voice is called
    /// by its family, with the name after it.
    /// </summary>
    /// <param name="name">The voice's name as the catalogue has it, made readable.</param>
    /// <param name="family">The family it belongs to, as the catalogue's id has it: "piper".</param>
    /// <param name="serviceNames">How the app names its services: "Google", "Azure", "Microsoft Edge".</param>
    public static string VoiceTitle(string name, string family, IEnumerable<string> serviceNames)
    {
        var called = name.Trim();
        if (called.Length == 0) return "";
        var by = family.Trim();
        if (by.Length == 0) return called;

        // A service's name, or the first words of one: "Google" is how such a
        // voice is called, and the service is "Google Cloud…". ("Open" is not
        // the first word of "OpenAI": a word ends at a space.)
        static bool IsServiceName(string service, string called)
        {
            var s = service.Trim();
            return s.Equals(called, StringComparison.OrdinalIgnoreCase)
                || s.StartsWith(called + " ", StringComparison.OrdinalIgnoreCase);
        }

        return serviceNames.Any(service => IsServiceName(service, called))
            ? $"{char.ToUpperInvariant(by[0])}{by[1..]} ({called})"
            : called;
    }

    /// <summary>
    /// Every language that has a voice the quick start can install, and every
    /// language a cloud service that needs a key is known to list — those are
    /// listed with the service named, so the user knows where to go for them.
    /// <paramref name="keyedEngineLanguages"/> maps the display name of such a
    /// service to the languages it is known to list.
    /// </summary>
    public static IReadOnlyList<QuickStartLanguage> Languages(
        IEnumerable<OfflineVoice> offline,
        IEnumerable<OnlineVoice> online,
        IReadOnlyDictionary<string, IReadOnlyList<string>> keyedEngineLanguages,
        bool offlineOnly)
    {
        var checkedCounts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var unverifiedCounts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        // What a catalogue calls a language the platform does not know.
        var names = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var voice in WithKeys(offline))
        {
            var counts = voice.IsUnverified ? unverifiedCounts : checkedCounts;
            counts[voice.LanguageKey] = counts.GetValueOrDefault(voice.LanguageKey) + 1;
            if (voice.LanguageName.Length > 0) names.TryAdd(voice.LanguageKey, voice.LanguageName);
        }

        var onlineKeys = online.Select(v => LanguageKey.TwoLetter(v.Locale))
            .Where(k => k != null).Select(k => k!).ToHashSet(StringComparer.OrdinalIgnoreCase);

        var keyed = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
        foreach (var (engine, keys) in keyedEngineLanguages)
        {
            // However the service spells its languages, they are one language here.
            foreach (var key in keys.Select(LanguageKey.Of).Where(key => key != null).Select(key => key!))
            {
                if (!keyed.TryGetValue(key, out var list))
                    keyed[key] = list = new List<string>();
                if (!list.Contains(engine)) list.Add(engine);
            }
        }

        return checkedCounts.Keys
            .Concat(unverifiedCounts.Keys)
            .Union(onlineKeys, StringComparer.OrdinalIgnoreCase)
            // A language only a keyed service is known to have is listed too,
            // with the service named, so that the user knows where to go.
            .Union(keyed.Keys, StringComparer.OrdinalIgnoreCase)
            .Where(key => !offlineOnly || checkedCounts.ContainsKey(key) || unverifiedCounts.ContainsKey(key))
            .Select(key =>
            {
                var (native, english) = Names(key, names.GetValueOrDefault(key));
                return new QuickStartLanguage(
                    key,
                    native,
                    english,
                    checkedCounts.GetValueOrDefault(key),
                    onlineKeys.Contains(key),
                    (IReadOnlyList<string>)(keyed.GetValueOrDefault(key) ?? new List<string>()),
                    unverifiedCounts.GetValueOrDefault(key));
            })
            .OrderBy(language => language.NativeName, StringComparer.CurrentCulture)
            .ToList();
    }

    // A language the platform knows by a two-letter code is named in its own
    // words. One only a catalogue knows, as the catalogue names it. One that
    // leaves no more than a three-letter code — Cantonese, to a service that
    // writes it "yue-CN" — is named by the platform where it can.
    private static (string Native, string English) Names(string key, string? catalogName)
    {
        if (key.Length == 2 && LanguageKey.IsKnown(key)) return (LanguageKey.NativeName(key), LanguageKey.EnglishName(key));
        var named = catalogName is { Length: > 0 } && !string.Equals(catalogName.Trim(), "Unknown", StringComparison.OrdinalIgnoreCase)
            ? catalogName.Trim()
            : "";
        if (named.Length > 0) return (named, named);
        if (LanguageKey.IsKnown(key)) return (LanguageKey.NativeName(key), LanguageKey.EnglishName(key));
        return (key.ToUpperInvariant(), key.ToUpperInvariant());
    }

    /// <summary>
    /// The voices to offer for one language: offline first — the best small
    /// voice of each gender, and one more worth knowing about — then the ones
    /// the runtime has not checked, then online ones. At most three of each.
    /// The first voice the runtime has checked carries
    /// <see cref="QuickStartNote.Recommended"/> unless one already does.
    /// Asked for <paramref name="everything"/>, it lists the language's other
    /// checked offline voices too, after the shortlist, in the catalogue's
    /// order.
    /// </summary>
    public static IReadOnlyList<QuickStartVoice> Suggest(
        string languageKey,
        bool includeOnline,
        IEnumerable<OfflineVoice> offline,
        IEnumerable<OnlineVoice> online,
        string? preferredLocale = null,
        bool everything = false)
    {
        var result = new List<QuickStartVoice>();

        // The voices the runtime has checked are chosen from; the others are
        // only added, at the end of the offline ones.
        var mine = WithKeys(offline).Where(v => LanguageKey.EqualsKey(v.LanguageKey, languageKey)).ToList();
        var checkedVoices = mine.Where(v => !v.IsUnverified).ToList();
        var unverified = mine.Where(v => v.IsUnverified).ToList();

        // Piper: the best small voice, and a second one that is really another
        // voice. The catalogue does not say whether a Piper voice is a woman
        // or a man, and what can be told from a name is little ("hfc_female"
        // yes, "Amy" no): so a second voice of the other gender is taken only
        // where that is known, and otherwise one from another region.
        var piper = checkedVoices
            .Where(v => !v.IsLocalCatalogue && IsFamily(v, "piper") && IsSomeoneToRead(v))
            .ToList();
        var firstPiper = piper
            .OrderBy(QualityRank)
            .ThenBy(v => HasPlainName(v) ? 0 : 1)
            // The user's own variety first, then the language's own region:
            // Castilian Spanish before Mexican.
            .ThenBy(v => LocaleRank(v.Locale, preferredLocale, LanguageKey.MainLocale(languageKey)))
            .ThenBy(v => Math.Round(v.SizeMb / 5.0) * 5.0)
            .ThenBy(v => v.DisplayName, StringComparer.OrdinalIgnoreCase)
            .FirstOrDefault();
        if (firstPiper != null)
        {
            result.Add(FromOffline(firstPiper, QuickStartNote.Recommended));

            // A second voice: another speaker, and of the other gender where
            // that is known, otherwise of another region — or, failing both,
            // simply the next one. (The same speaker in a larger file is no
            // second choice.)
            var secondPiper = piper
                .Where(v => !ReferenceEquals(v, firstPiper)
                    && !string.Equals(v.DisplayName, firstPiper.DisplayName, StringComparison.OrdinalIgnoreCase))
                .OrderBy(v => IsOtherGender(v, firstPiper) ? 0 : IsOtherLocale(v, firstPiper) ? 1 : 2)
                .ThenBy(QualityRank)
                .ThenBy(v => HasPlainName(v) ? 0 : 1)
                .ThenBy(v => Math.Round(v.SizeMb / 5.0) * 5.0)
                .ThenBy(v => v.DisplayName, StringComparer.OrdinalIgnoreCase)
                .FirstOrDefault();
            if (secondPiper != null)
                result.Add(FromOffline(secondPiper, QuickStartNote.None));
        }

        // One more: the runtime's own small model where the language has one,
        // otherwise the best-sounding model, if that is not a huge one.
        var own = checkedVoices.Where(v => v.IsLocalCatalogue).OrderBy(v => v.SizeMb).FirstOrDefault();
        if (own != null)
        {
            result.Add(FromOffline(own, QuickStartNote.SmallAndFast));
        }
        else
        {
            var better = checkedVoices
                .Where(v => !v.IsLocalCatalogue && !IsFamily(v, "piper") && IsSomeoneToRead(v)
                    && HigherQualityFamilies.Any(f => IsFamily(v, f)) && v.SizeMb <= 200)
                .OrderBy(v => Array.FindIndex(HigherQualityFamilies, f => IsFamily(v, f)))
                .ThenBy(v => v.SizeMb)
                .FirstOrDefault();
            if (better != null) result.Add(FromOffline(better, QuickStartNote.HigherQuality));
        }

        // Where the language has none of those: any checked voice that is one
        // person and not a huge one. (The runtime's distilled "student" models
        // are the only checked offline voice some languages have.)
        if (result.Count == 0)
        {
            var other = checkedVoices
                .Where(v => !v.IsLocalCatalogue && !IsFamily(v, "piper") && IsSomeoneToRead(v) && v.SizeMb <= 200)
                .OrderBy(v => v.SizeMb)
                .ThenBy(v => v.DisplayName, StringComparer.OrdinalIgnoreCase)
                .FirstOrDefault();
            if (other != null) result.Add(FromOffline(other, QuickStartNote.None));
        }

        // Asked for everything: the rest of the language's checked offline
        // voices follow, in the catalogue's order, so that the "35 offline" of
        // the language's row can be seen as well as read. Only those that are
        // someone to read: a model with many voices in it is chosen in the
        // main app, where its voices can be told apart.
        if (everything)
        {
            var listed = result.Select(v => v.Id).ToHashSet(StringComparer.OrdinalIgnoreCase);
            result.AddRange(checkedVoices
                .Where(v => !listed.Contains(v.Id) && IsSomeoneToRead(v))
                .Select(v => FromOffline(v, QuickStartNote.None)));
        }

        // Last among the offline voices, and said to be what they are: those
        // the runtime has not checked. One for each voice, in the smallest
        // file it comes in, as it is only to be tried; and at most three,
        // where a language is written in several scripts.
        result.AddRange(unverified
            .OrderBy(v => v.SizeMb)
            .ThenBy(v => v.DisplayName, StringComparer.OrdinalIgnoreCase)
            .DistinctBy(v => v.DisplayName, StringComparer.OrdinalIgnoreCase)
            .Take(3)
            .Select(v => FromOffline(v, QuickStartNote.None)));

        if (includeOnline)
        {
            // Online voices do say whether they are women or men: a woman, a
            // man, and then the next one.
            var candidates = online
                .Where(v => LanguageKey.TwoLetter(v.Locale) is { } key && LanguageKey.EqualsKey(key, languageKey))
                .ToList();
            var mainLocale = LanguageKey.MainLocale(languageKey);
            var ordered = candidates
                .OrderBy(v => LocaleRank(v.Locale, preferredLocale, mainLocale))
                .ThenBy(v => GenderRank(v.Gender))
                .ThenBy(v => v.DisplayName, StringComparer.OrdinalIgnoreCase)
                .ToList();
            var picks = new List<OnlineVoice>();
            var firstOnline = ordered.FirstOrDefault();
            if (firstOnline != null)
            {
                picks.Add(firstOnline);
                var other = ordered.FirstOrDefault(v => !ReferenceEquals(v, firstOnline) && IsOtherGender(v.Gender, firstOnline.Gender));
                if (other != null) picks.Add(other);
                foreach (var v in ordered)
                {
                    if (picks.Count >= 3) break;
                    if (!picks.Contains(v)) picks.Add(v);
                }
            }

            result.AddRange(picks.Select(v => new QuickStartVoice(v.Id, "edge", v.DisplayName, "edge", v.Gender,
                QuickStartSource.OnlineFree, 0, QuickStartNote.None, v.IsInstalled, v.Locale, v.InstalledName)));
        }

        // The first voice the runtime has checked is the one to recommend,
        // unless one already is. An unverified voice is offered, not recommended.
        var firstChecked = result.FirstOrDefault(v => !v.IsUnverified);
        if (firstChecked != null && result.All(v => v.Note != QuickStartNote.Recommended))
            result[result.IndexOf(firstChecked)] = firstChecked with { Note = QuickStartNote.Recommended };
        return result;
    }

    // However a source spells a language — "eng" where the key is "en" — the
    // rules see its key, so that a voice is never lost to its spelling.
    private static IEnumerable<OfflineVoice> WithKeys(IEnumerable<OfflineVoice> offline) =>
        offline.Select(v => LanguageKey.Of(v.LanguageKey) is { } key && key != v.LanguageKey ? v with { LanguageKey = key } : v);

    private static QuickStartVoice FromOffline(OfflineVoice v, QuickStartNote note) => new(
        v.Id, v.EngineId, v.DisplayName, v.Family, v.Gender,
        v.IsLocalCatalogue ? QuickStartSource.LocalCatalogue : QuickStartSource.OfflineModel,
        v.SizeMb, note, v.IsInstalled, v.Locale, v.InstalledName, v.IsDownloaded, v.IsUnverified, v.PreviewUrl);

    private static bool IsFamily(OfflineVoice v, string family) =>
        string.Equals(v.Family, family, StringComparison.OrdinalIgnoreCase);

    private static bool IsOtherGender(string a, string b) =>
        (string.Equals(a, "Female", StringComparison.OrdinalIgnoreCase) && string.Equals(b, "Male", StringComparison.OrdinalIgnoreCase))
        || (string.Equals(a, "Male", StringComparison.OrdinalIgnoreCase) && string.Equals(b, "Female", StringComparison.OrdinalIgnoreCase));

    private static bool IsOtherGender(OfflineVoice v, OfflineVoice other) => IsOtherGender(v.Gender, other.Gender);

    private static int GenderRank(string gender) =>
        string.Equals(gender, "Female", StringComparison.OrdinalIgnoreCase) ? 0
        : string.Equals(gender, "Male", StringComparison.OrdinalIgnoreCase) ? 1 : 2;

    // The user's own variety of the language first — British voices on a
    // British-English computer — then the language's own region, then the rest.
    private static int LocaleRank(string locale, string? preferredLocale, string? mainLocale)
    {
        if (!string.IsNullOrEmpty(preferredLocale) && string.Equals(locale, preferredLocale, StringComparison.OrdinalIgnoreCase)) return 0;
        if (!string.IsNullOrEmpty(mainLocale) && string.Equals(locale, mainLocale, StringComparison.OrdinalIgnoreCase)) return 1;
        return 2;
    }

    private static int LocaleRank(OfflineVoice v, string? preferredLocale, string? mainLocale) => LocaleRank(v.Locale, preferredLocale, mainLocale);

    private static bool IsOtherLocale(OfflineVoice v, OfflineVoice other) =>
        v.Locale.Length > 0 && other.Locale.Length > 0 && !string.Equals(v.Locale, other.Locale, StringComparison.OrdinalIgnoreCase);

    // One speaker, and not a character: a model with many voices in it needs
    // the main app to pick one.
    private static bool IsSomeoneToRead(OfflineVoice v) =>
        v.Speakers <= 1 && !NotForAFirstVoice.Any(skip => v.Id.Contains(skip, StringComparison.OrdinalIgnoreCase));

    // "Amy", "Ryan", "Thorsten": a voice with a name of its own, rather than
    // one named for the dataset it came from ("upc_ona", "hfc_female").
    private static bool HasPlainName(OfflineVoice v) =>
        v.DisplayName.Length > 0 && v.DisplayName.All(char.IsAsciiLetter);

    // Medium first: a small voice that keeps up on modest hardware. Then
    // high, then low.
    private static int QualityRank(OfflineVoice v) => (v.Quality ?? "").ToLowerInvariant() switch
    {
        "medium" => 0,
        "high" => 1,
        "low" => 2,
        _ => 3,
    };
}
