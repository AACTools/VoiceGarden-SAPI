using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using CommunityToolkit.Mvvm.ComponentModel;

namespace VoiceGarden.UI.Models;

public enum EngineKind
{
    /// <summary>SherpaOnnx offline models (no credentials).</summary>
    OfflineModel,
    /// <summary>Cloud engine that requires credentials.</summary>
    CloudCreds,
    /// <summary>Cloud engine without credentials (Edge Read-Aloud).</summary>
    CloudFree,
    /// <summary>Local GGUF-based offline engine (Qwen3-TTS / OmniVoice).</summary>
    LocalGguf,
    /// <summary>Offline engine whose models rust-tts-wrapper catalogues and installs itself (Phonon).</summary>
    LocalCatalog,
}

/// <summary>
/// One selectable row in the "Voice Engines" tab: a credentialed cloud
/// engine, one of the no-credentials engines (SherpaOnnx offline, Edge), or
/// a local engine the runtime catalogues itself.
/// </summary>
public partial class EngineCatalogItem : ObservableObject
{
    public string Id { get; init; } = "";
    public string DisplayName { get; init; } = "";
    public string Description { get; init; } = "";
    public EngineKind Kind { get; init; }

    public bool IsOffline => Kind is EngineKind.OfflineModel or EngineKind.LocalGguf or EngineKind.LocalCatalog;
    public bool IsExperimental => Kind == EngineKind.LocalGguf;
    public bool NeedsCredentials => Kind == EngineKind.CloudCreds;

    /// <summary>Underlying persistent setting for credentialed engines; null for the others.</summary>
    public CloudEngineSetting? CloudSetting { get; init; }

    /// <summary>
    /// A credential the engine works without but that unlocks more of it
    /// (Phonon's Hugging Face token for its gated models). Null when the
    /// engine has none.
    /// </summary>
    public CloudEngineSetting? OptionalCredential { get; init; }

    /// <summary>
    /// Catalog entry for local engines — the hand-downloaded GGUF ones and
    /// those the runtime catalogues; null otherwise. For a catalogued engine
    /// it is replaced as the Voices tab re-reads the runtime.
    /// </summary>
    public Services.LocalEngineService.LocalEngine? LocalEngine { get; set; }

    /// <summary>True when an API key is stored for this engine.</summary>
    [ObservableProperty] private bool hasStoredKey;

    /// <summary>Languages this engine is known to support (empty = not known yet).</summary>
    public HashSet<string> Languages { get; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Prefix-search tokens: engine name/id/description words plus language
    /// names (English + native), BCP-47 tags and ISO 639-1/639-3 codes.
    /// </summary>
    public HashSet<string> SearchTokens { get; } = new(StringComparer.OrdinalIgnoreCase);

    [ObservableProperty] private bool isSelected;

    /// <summary>Seed the static tokens (name/id/description). Call once after init.</summary>
    public void BuildSearchTokens()
    {
        AddTokens(SearchTokens, DisplayName);
        AddTokens(SearchTokens, Id);
        AddTokens(SearchTokens, Description);
    }

    /// <summary>Derive search tokens from one language string (name or tag).</summary>
    public static void AddLanguageTokens(HashSet<string> tokens, string lang)
    {
        if (string.IsNullOrWhiteSpace(lang)) return;
        AddTokens(tokens, lang);

        // "ar-SA"-style tags (and bare tags like "en") resolve to English +
        // native display names and both ISO codes via Windows culture data.
        var primary = lang.Split('-')[0];
        if (primary.Length is 2 or 3)
        {
            TryCulture(tokens, primary);
            if (lang.Contains('-')) TryCulture(tokens, lang);
        }
    }

    /// <summary>
    /// What to call a language the speech runtime gives as a code ("en" →
    /// "English", in the app's language), so it reads like the names the
    /// other engines bring. A code Windows does not know is shown as it is.
    /// </summary>
    public static string LanguageDisplayName(string? code)
    {
        if (string.IsNullOrWhiteSpace(code)) return "";
        try { return System.Globalization.CultureInfo.GetCultureInfo(code.Trim()).DisplayName; }
        catch (System.Globalization.CultureNotFoundException) { return code.Trim(); }
    }

    private static void TryCulture(HashSet<string> tokens, string name)
    {
        try
        {
            var c = CultureInfo.GetCultureInfo(name);
            tokens.Add(c.TwoLetterISOLanguageName);
            tokens.Add(c.ThreeLetterISOLanguageName);
            AddTokens(tokens, c.EnglishName);
            AddTokens(tokens, c.NativeName);
        }
        catch (CultureNotFoundException)
        {
            // Not a culture name (e.g. sherpa ISO 639-3 codes) — the raw
            // token added by the caller is all we get.
        }
    }

    private static void AddTokens(HashSet<string> tokens, string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return;
        tokens.Add(text.Trim());
        foreach (var word in text.Split(new[] { ' ', '(', ')', ',', '-', '/', ';' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            tokens.Add(word);
    }

    public string TypeBadge => IsOffline
        ? Localization.Loc.GetString("BadgeOffline")
        : Localization.Loc.GetString("BadgeCloud");

    public string CredsBadge => NeedsCredentials
        ? Localization.Loc.GetString("BadgeCredsNeeded")
        : Localization.Loc.GetString("BadgeNoCreds");

    public bool HasLanguages => Languages.Count > 0;

    /// <summary>
    /// "No key" is said only while no optional credential is stored. Once
    /// one is, the row says so — and does not also say no key is needed.
    /// </summary>
    public bool ShowsNoCredsBadge => !NeedsCredentials && !HasStoredKey;

    /// <summary>A licence for a tooltip: its name, and what it means where that is short to say ("Licence CC-BY-NC-4.0: not for commercial use").</summary>
    public static string LicenceText(string license) =>
        Localization.Loc.GetString(Services.LocalEngineService.IsNonCommercialLicense(license)
            ? "LicenseNonCommercialTip" : "LicenseTip", license);

    /// <summary>Licences as a list in a sentence, each with what it means where that is short to say ("CC-BY-NC-4.0 (not for commercial use)").</summary>
    public static string LicenceNames(IReadOnlyList<string> licenses) =>
        string.Join(", ", licenses.Select(license => Services.LocalEngineService.IsNonCommercialLicense(license)
            ? Localization.Loc.GetString("LicenseNonCommercialShort", license)
            : license));

    /// <summary>
    /// "Licence of those voices: …" — the sentence a note adds when the
    /// runtime names the licences of the voices the note is about; nothing
    /// when it does not.
    /// </summary>
    public static string LicenceNote(IReadOnlyList<string> licenses) =>
        licenses.Count == 0 ? "" : " " + Localization.Loc.GetString("GatedVoicesLicence", LicenceNames(licenses));

    partial void OnHasStoredKeyChanged(bool value)
    {
        OnPropertyChanged(nameof(ShowsNoCredsBadge));
    }

    partial void OnIsSelectedChanged(bool value)
    {
        SelectionChanged?.Invoke(this, value);
    }

    /// <summary>Raised after IsSelected changes; the engines view model persists the value.</summary>
    public event Action<EngineCatalogItem, bool>? SelectionChanged;

    /// <summary>Notify bindings that the known-language set changed.</summary>
    public void NotifyLanguagesChanged() => OnPropertyChanged(nameof(HasLanguages));

    /// <summary>
    /// Human label for a wrapper credential key ("apiKey" → "API key", …).
    /// </summary>
    public static string CredentialKeyLabel(string key) => key switch
    {
        "apiKey" => Localization.Loc.GetString("FieldAPIKey"),
        "subscriptionKey" => Localization.Loc.GetString("FieldSubscriptionKey"),
        "accessKeyId" => Localization.Loc.GetString("FieldAccessKeyId"),
        "secretAccessKey" => Localization.Loc.GetString("FieldSecretAccessKey"),
        "token" => Localization.Loc.GetString("FieldToken"),
        "region" => Localization.Loc.GetString("FieldRegion"),
        "userId" => Localization.Loc.GetString("FieldUserId"),
        "instanceId" => Localization.Loc.GetString("FieldInstanceId"),
        _ => key,
    };
}
