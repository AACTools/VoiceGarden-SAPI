using System.Globalization;

namespace VoiceGarden.UI.Services;

/// <summary>
/// One key for a language, however a voice catalogue spells it. The Sherpa
/// catalogue gives "en" or "eng", the runtime's own engines "de", cloud voices
/// "en-US" or "zh-CN". The key is the two-letter ISO 639-1 code.
/// </summary>
public static class LanguageKey
{
    private static readonly Dictionary<string, string> ThreeToTwo = BuildThreeToTwo();
    private static readonly Dictionary<string, string> NameToTwo = BuildNameToTwo();

    private static Dictionary<string, string> BuildThreeToTwo()
    {
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var culture in NeutralCultures())
        {
            var three = culture.ThreeLetterISOLanguageName;
            var two = culture.TwoLetterISOLanguageName;
            if (IsLetters(three, 3) && IsLetters(two, 2))
                map.TryAdd(three.ToLowerInvariant(), two.ToLowerInvariant());
        }
        return map;
    }

    private static Dictionary<string, string> BuildNameToTwo()
    {
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var culture in NeutralCultures())
        {
            var two = culture.TwoLetterISOLanguageName;
            if (IsLetters(two, 2))
                map.TryAdd(culture.EnglishName, two.ToLowerInvariant());
        }
        return map;
    }

    private static IEnumerable<CultureInfo> NeutralCultures() =>
        CultureInfo.GetCultures(CultureTypes.NeutralCultures).Where(c => c.Name.Length > 0);

    private static bool IsLetters(string s, int length) =>
        s.Length == length && s.All(char.IsAsciiLetter);

    /// <summary>
    /// The language tag from however a catalogue spells a language: the tag
    /// in brackets where there is one — "German (Germany) [de-DE]", as the
    /// speech runtime describes a cloud voice's language, gives "de-DE" — and
    /// otherwise the text itself, with hyphens for underscores. Empty for
    /// nothing.
    /// </summary>
    public static string Tag(string? language)
    {
        if (string.IsNullOrWhiteSpace(language)) return "";
        var s = language.Trim().Replace('_', '-');
        var brackets = System.Text.RegularExpressions.Regex.Match(s, @"\[([A-Za-z]{2,3}(?:-[A-Za-z0-9]+)+)\]\s*$");
        return brackets.Success ? brackets.Groups[1].Value : s;
    }

    /// <summary>
    /// "en", "eng", "en-US", "de-DE", "zh-Hans-CN" each give their two-letter
    /// code; so does what the speech runtime writes for a cloud voice,
    /// "Afrikaans (South Africa) [af-ZA]". Null for what is no language at all.
    /// </summary>
    public static string? TwoLetter(string? codeOrTag)
    {
        if (string.IsNullOrWhiteSpace(codeOrTag)) return null;
        var s = Tag(codeOrTag);
        if (IsLetters(s, 2)) return s.ToLowerInvariant();
        if (s.Length == 3) return IsLetters(s, 3) ? ThreeToTwo.GetValueOrDefault(s) : null;

        // A tag: "en-GB", "zh-Hans", "sr-Latn-RS". The longest form that names
        // a culture decides; "zh-Hans-CN" may only be known as "zh-Hans".
        while (s.Length > 2)
        {
            try
            {
                var two = CultureInfo.GetCultureInfo(s).TwoLetterISOLanguageName;
                if (IsLetters(two, 2)) return two.ToLowerInvariant();
            }
            catch (CultureNotFoundException) { }
            var cut = s.LastIndexOf('-');
            if (cut < 2) break;
            s = s[..cut];
        }
        return null;
    }

    /// <summary>A code, a tag, or an English language name: "en", "en-US", "English".</summary>
    public static string? FromCodeOrName(string? text)
    {
        var key = TwoLetter(text);
        if (key != null || string.IsNullOrWhiteSpace(text)) return key;
        return NameToTwo.GetValueOrDefault(text.Trim());
    }

    /// <summary>
    /// The key for a language as a catalogue codes it: its two-letter code
    /// where it has one, and otherwise its three-letter code — the only code
    /// most of the MMS models' thousand languages have. Null for what is no
    /// code at all.
    /// </summary>
    public static string? Of(string? code)
    {
        var two = TwoLetter(code);
        if (two != null) return two;
        // A code as it stands, or the primary subtag of a tag the platform
        // does not know: "yue-CN" is Cantonese, yue.
        var s = Tag(code).Split('-')[0].ToLowerInvariant();
        return IsLetters(s, 3) ? s : null;
    }

    /// <summary>
    /// Whether the platform can name a language: true for a two-letter code
    /// it has a culture for; for a three-letter code only where that gives a
    /// name, and not the code back again.
    /// </summary>
    public static bool IsKnown(string? key)
    {
        if (key == null || !(IsLetters(key, 2) || IsLetters(key, 3))) return false;
        try
        {
            return !string.Equals(CultureInfo.GetCultureInfo(key).EnglishName.Trim(), key, StringComparison.OrdinalIgnoreCase);
        }
        catch (CultureNotFoundException)
        {
            return false;
        }
    }

    /// <summary>Whether two keys name the same language, whatever their case; no key equals an empty one.</summary>
    public static bool EqualsKey(string? a, string? b) =>
        string.Equals(Normalise(a), Normalise(b), StringComparison.Ordinal);

    private static string Normalise(string? key) => key?.Trim().ToLowerInvariant() ?? "";

    /// <summary>The language in its own words: "Deutsch", "Español", "日本語".</summary>
    public static string NativeName(string twoLetterKey)
    {
        try
        {
            var name = CultureInfo.GetCultureInfo(twoLetterKey).NativeName;
            // A code that is no language comes back as itself: show it as a code, then.
            if (string.IsNullOrWhiteSpace(name) || string.Equals(name.Trim(), twoLetterKey, StringComparison.OrdinalIgnoreCase))
                return twoLetterKey.ToUpperInvariant();
            // .NET gives "français" and "español" in lower case; a list reads better capitalised.
            return char.ToUpperInvariant(name[0]) + name[1..];
        }
        catch (CultureNotFoundException)
        {
            return twoLetterKey.ToUpperInvariant();
        }
    }

    /// <summary>The language in English: "German", "Spanish".</summary>
    public static string EnglishName(string twoLetterKey)
    {
        try
        {
            var name = CultureInfo.GetCultureInfo(twoLetterKey).EnglishName;
            if (string.IsNullOrWhiteSpace(name) || string.Equals(name.Trim(), twoLetterKey, StringComparison.OrdinalIgnoreCase))
                return twoLetterKey.ToUpperInvariant();
            return name;
        }
        catch (CultureNotFoundException)
        {
            return twoLetterKey.ToUpperInvariant();
        }
    }

    /// <summary>
    /// The language's own region, as the platform's locale data has it:
    /// "fr-FR", "zh-CN", "pt-BR", "en-US". Empty when it has none.
    /// </summary>
    public static string MainLocale(string twoLetterKey)
    {
        try
        {
            var specific = CultureInfo.CreateSpecificCulture(twoLetterKey.ToLowerInvariant());
            // A culture made from a neutral name is specific only in name
            // when the platform knows no region for it.
            return specific.Name.Length > twoLetterKey.Length ? specific.Name : "";
        }
        catch (CultureNotFoundException)
        {
            return "";
        }
        catch (ArgumentException)
        {
            return "";
        }
    }
}
