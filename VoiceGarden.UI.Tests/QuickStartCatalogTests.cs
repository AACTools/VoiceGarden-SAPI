using VoiceGarden.UI.Services;
using Xunit;

namespace VoiceGarden.UI.Tests;

public class QuickStartCatalogTests
{
    private static OfflineVoice Piper(string id, string lang, string gender, string quality = "medium", double mb = 20,
        int speakers = 1, string family = "piper", bool local = false, bool installed = false) =>
        new(id, local ? "phonon" : "sherpaonnx", family, id, lang, gender, quality, mb, speakers, local, installed);

    private static OnlineVoice Edge(string id, string locale, string gender = "Female") =>
        new(id, id, locale, gender, false);

    private static readonly IReadOnlyDictionary<string, IReadOnlyList<string>> NoKeyed =
        new Dictionary<string, IReadOnlyList<string>>();

    [Fact]
    public void Languages_are_what_has_a_voice_with_what_is_known_to_exist()
    {
        var offline = new[]
        {
            Piper("piper-en_US-amy-medium-int8", "en", "Female"),
            Piper("piper-en_US-ryan-medium-int8", "en", "Male"),
            Piper("piper-de_DE-thorsten-medium-int8", "de", "Male"),
        };
        var online = new[] { Edge("en-US-AvaNeural", "en-US"), Edge("de-DE-KatjaNeural", "de-DE"), Edge("ja-JP-NanamiNeural", "ja-JP") };
        var keyed = new Dictionary<string, IReadOnlyList<string>> { ["Azure"] = new[] { "en-US", "de-DE", "fr-FR" } };

        var languages = QuickStartCatalog.Languages(offline, online, keyed, offlineOnly: false);

        Assert.Equal(new[] { "de", "en", "fr", "ja" }, languages.Select(language => language.Key).OrderBy(key => key));
        var english = languages.Single(language => language.Key == "en");
        Assert.Equal(2, english.OfflineVoices);
        Assert.True(english.HasFreeOnline);
        Assert.Equal(new[] { "Azure" }, english.KeyedEngines);

        // A language only a keyed service is known to have still appears, so
        // that the user can be told where to go for it.
        var french = languages.Single(language => language.Key == "fr");
        Assert.Equal(0, french.OfflineVoices);
        Assert.False(french.HasFreeOnline);
        Assert.Equal(new[] { "Azure" }, french.KeyedEngines);

        var german = languages.Single(language => language.Key == "de");
        Assert.Equal("Deutsch", german.NativeName);
        Assert.Equal("German", german.EnglishName);
    }

    [Fact]
    public void The_list_is_in_order_of_each_languages_own_name()
    {
        var offline = new[]
        {
            Piper("piper-en_US-amy-medium-int8", "en", "Female"),
            Piper("piper-de_DE-thorsten-medium-int8", "de", "Male"),
            Piper("piper-es_ES-carlfm-low", "es", "Male"),
        };

        var names = QuickStartCatalog.Languages(offline, Array.Empty<OnlineVoice>(), NoKeyed, offlineOnly: false)
            .Select(language => language.NativeName).ToList();

        Assert.Equal(names.OrderBy(name => name, StringComparer.CurrentCulture), names);
    }

    [Fact]
    public void Offline_only_leaves_out_languages_that_only_have_online_voices()
    {
        var offline = new[] { Piper("piper-en_US-amy-medium-int8", "en", "Female") };
        var online = new[] { Edge("en-US-AvaNeural", "en-US"), Edge("ja-JP-NanamiNeural", "ja-JP") };

        var all = QuickStartCatalog.Languages(offline, online, NoKeyed, offlineOnly: false);
        var offlineOnly = QuickStartCatalog.Languages(offline, online, NoKeyed, offlineOnly: true);

        Assert.Equal(new[] { "en", "ja" }, all.Select(language => language.Key));
        Assert.Equal(new[] { "en" }, offlineOnly.Select(language => language.Key));
    }

    [Fact]
    public void The_best_small_piper_a_second_from_another_region_one_more_offline_voice_and_up_to_three_online()
    {
        var offline = new[]
        {
            // As the catalogue has them: no gender for a Piper voice.
            Piper("piper-en_US-amy-medium-int8", "en", "Neutral", "medium", 18) with { DisplayName = "Amy", Locale = "en-US" },
            Piper("piper-en_US-ryan-medium-int8", "en", "Neutral", "medium", 20) with { DisplayName = "Ryan", Locale = "en-US" },
            Piper("piper-en_US-lessac-high", "en", "Neutral", "high", 110) with { DisplayName = "Lessac", Locale = "en-US" },
            Piper("piper-en_US-kathleen-low", "en", "Neutral", "low", 63) with { DisplayName = "Kathleen", Locale = "en-US" },
            Piper("piper-en_GB-alba-medium-int8", "en", "Neutral", "medium", 20) with { DisplayName = "Alba", Locale = "en-GB" },
            Piper("piper-de_DE-thorsten-medium-int8", "de", "Neutral"),
            Piper("kokoro-en-int8-v0_19", "en", "Neutral", "", 98, family: "kokoro"),
            new OfflineVoice("phonon-31m-en", "phonon", "phonon", "Phonon TTS", "en", "Neutral", "", 65, 1, true, false),
        };
        var online = new[]
        {
            Edge("en-US-AvaNeural", "en-US"), Edge("en-US-AndrewNeural", "en-US", "Male"),
            Edge("en-US-EmmaNeural", "en-US"), Edge("en-US-BrianNeural", "en-US", "Male"),
            Edge("en-GB-SoniaNeural", "en-GB"), Edge("de-DE-KatjaNeural", "de-DE"),
        };

        var voices = QuickStartCatalog.Suggest("en", includeOnline: true, offline, online, preferredLocale: "en-US");

        Assert.Equal(
            new[] { "piper-en_US-amy-medium-int8", "piper-en_GB-alba-medium-int8", "phonon-31m-en", "en-US-AvaNeural", "en-US-AndrewNeural", "en-US-EmmaNeural" },
            voices.Select(voice => voice.Id));
        Assert.Equal(QuickStartNote.Recommended, voices[0].Note);
        Assert.Equal(QuickStartNote.None, voices[1].Note);
        Assert.Equal(QuickStartNote.SmallAndFast, voices[2].Note);
        Assert.All(voices.Take(3), voice => Assert.True(voice.IsOffline));
        Assert.All(voices.Skip(3), voice => Assert.False(voice.IsOffline));
        Assert.Equal(QuickStartSource.OfflineModel, voices[0].Source);
        Assert.Equal(QuickStartSource.LocalCatalogue, voices[2].Source);
        Assert.Equal(QuickStartSource.OnlineFree, voices[3].Source);
        Assert.Equal("en-US", voices[3].Locale);
        Assert.Equal("en-GB", voices[1].Locale);
    }

    [Fact]
    public void The_users_own_variety_of_the_language_comes_first()
    {
        var offline = new[]
        {
            Piper("piper-en_US-amy-medium-int8", "en", "Neutral", "medium", 20) with { DisplayName = "Amy", Locale = "en-US" },
            Piper("piper-en_GB-alan-medium-int8", "en", "Neutral", "medium", 20) with { DisplayName = "Alan", Locale = "en-GB" },
        };

        Assert.Equal("piper-en_US-amy-medium-int8", QuickStartCatalog.Suggest("en", false, offline, Array.Empty<OnlineVoice>(), "en-US")[0].Id);
        Assert.Equal("piper-en_GB-alan-medium-int8", QuickStartCatalog.Suggest("en", false, offline, Array.Empty<OnlineVoice>(), "en-GB")[0].Id);
    }

    [Fact]
    public void Where_a_voices_gender_is_known_the_second_voice_is_of_the_other_gender()
    {
        var offline = new[]
        {
            Piper("piper-x_XX-ann-medium-int8", "xx", "Female", "medium", 20) with { DisplayName = "Ann" },
            Piper("piper-x_XX-ben-medium-int8", "xx", "Male", "medium", 20) with { DisplayName = "Ben" },
            Piper("piper-x_XX-cara-medium-int8", "xx", "Female", "medium", 20) with { DisplayName = "Cara" },
        };

        var voices = QuickStartCatalog.Suggest("xx", includeOnline: false, offline, Array.Empty<OnlineVoice>());

        Assert.Equal(new[] { "piper-x_XX-ann-medium-int8", "piper-x_XX-ben-medium-int8" }, voices.Select(voice => voice.Id));
    }

    [Fact]
    public void Online_voices_are_a_woman_a_man_and_then_the_next_one()
    {
        var online = new[]
        {
            Edge("de-AT-IngridNeural", "de-AT"), Edge("de-CH-LeniNeural", "de-CH"),
            Edge("de-DE-TanjaNeural", "de-DE"), Edge("de-DE-JonasNeural", "de-DE", "Male"),
            Edge("de-DE-KillaNeural", "de-DE", "Male"), Edge("de-DE-SeraphinaNeural", "de-DE"),
        };

        var voices = QuickStartCatalog.Suggest("de", includeOnline: true, Array.Empty<OfflineVoice>(), online);

        // In order: the variety with the most voices, women first; then the
        // first man; then the next woman.
        Assert.Equal(new[] { "de-DE-SeraphinaNeural", "de-DE-JonasNeural", "de-DE-TanjaNeural" }, voices.Select(voice => voice.Id));
    }

    [Fact]
    public void The_same_speaker_in_a_larger_file_is_no_second_choice()
    {
        var offline = new[]
        {
            Piper("piper-de_DE-thorsten-medium-int8", "de", "Neutral", "medium", 20) with { DisplayName = "Thorsten", Locale = "de-DE" },
            Piper("piper-de_DE-thorsten-medium", "de", "Neutral", "medium", 64) with { DisplayName = "Thorsten", Locale = "de-DE" },
            Piper("piper-de_DE-thorsten-low-int8", "de", "Neutral", "low", 20) with { DisplayName = "Thorsten", Locale = "de-DE" },
            Piper("piper-de_DE-kerstin-low-int8", "de", "Neutral", "low", 20) with { DisplayName = "Kerstin", Locale = "de-DE" },
        };

        var voices = QuickStartCatalog.Suggest("de", includeOnline: false, offline, Array.Empty<OnlineVoice>());

        Assert.Equal(new[] { "piper-de_DE-thorsten-medium-int8", "piper-de_DE-kerstin-low-int8" }, voices.Select(voice => voice.Id));
    }

    [Fact]
    public void The_languages_own_region_comes_first_even_where_another_region_has_more_voices()
    {
        // As this runtime's list has them: two voices from France, four from Canada.
        var online = new[]
        {
            Edge("fr-BE-CharlineNeural", "fr-BE"), Edge("fr-BE-GerardNeural", "fr-BE", "Male"),
            Edge("fr-CA-ThierryNeural", "fr-CA", "Male"), Edge("fr-CA-AntoineNeural", "fr-CA", "Male"),
            Edge("fr-CA-JeanNeural", "fr-CA", "Male"), Edge("fr-CA-SylvieNeural", "fr-CA"),
            Edge("fr-FR-YvetteNeural", "fr-FR"), Edge("fr-FR-YvesNeural", "fr-FR", "Male"),
            Edge("fr-CH-ArianeNeural", "fr-CH"), Edge("fr-CH-FabriceNeural", "fr-CH", "Male"),
        };

        var voices = QuickStartCatalog.Suggest("fr", includeOnline: true, Array.Empty<OfflineVoice>(), online);

        Assert.Equal(new[] { "fr-FR-YvetteNeural", "fr-FR-YvesNeural", "fr-BE-CharlineNeural" }, voices.Select(voice => voice.Id));
    }

    [Fact]
    public void A_languages_main_variety_is_offered_before_a_small_one()
    {
        var offline = new[]
        {
            Piper("piper-es_MX-ald-medium-int8", "es", "Neutral", "medium", 20) with { DisplayName = "Ald", Locale = "es-MX" },
            Piper("piper-es_MX-claude-high", "es", "Neutral", "high", 110) with { DisplayName = "Claude", Locale = "es-MX" },
            Piper("piper-es_ES-carlfm-low", "es", "Neutral", "low", 40) with { DisplayName = "Carlfm", Locale = "es-ES" },
            Piper("piper-es_ES-davefx-medium-int8", "es", "Neutral", "medium", 20) with { DisplayName = "Davefx", Locale = "es-ES" },
            Piper("piper-es_ES-sharvard-medium-int8", "es", "Neutral", "medium", 20) with { DisplayName = "Sharvard", Locale = "es-ES" },
        };

        var voices = QuickStartCatalog.Suggest("es", includeOnline: false, offline, Array.Empty<OnlineVoice>());

        Assert.Equal(new[] { "piper-es_ES-davefx-medium-int8", "piper-es_MX-ald-medium-int8" }, voices.Select(voice => voice.Id));
    }

    [Fact]
    public void A_voice_with_a_name_of_its_own_is_preferred_to_one_named_for_its_dataset()
    {
        // All the int8 "medium" models are within a megabyte or two of each
        // other: size must not decide between them.
        var offline = new[]
        {
            Piper("piper-en_US-hfc_female-medium-int8", "en", "Female", "medium", 19.8) with { DisplayName = "Hfc female" },
            Piper("piper-en_US-amy-medium-int8", "en", "Female", "medium", 20.4) with { DisplayName = "Amy" },
            Piper("piper-en_US-ryan-medium-int8", "en", "Male", "medium", 20.9) with { DisplayName = "Ryan" },
            Piper("piper-en_US-norman-medium-int8", "en", "Male", "medium", 20.1) with { DisplayName = "Norman" },
        };

        var voices = QuickStartCatalog.Suggest("en", includeOnline: false, offline, Array.Empty<OnlineVoice>());

        // Ryan and Norman are both plain names of one size, so the alphabet
        // decides, as something must.
        Assert.Equal(new[] { "piper-en_US-amy-medium-int8", "piper-en_US-norman-medium-int8" }, voices.Select(voice => voice.Id));
        Assert.Equal("Amy", voices[0].DisplayName);
        Assert.Equal(QuickStartNote.Recommended, voices[0].Note);
    }

    [Fact]
    public void A_clearly_smaller_voice_of_the_same_quality_wins_among_plain_names()
    {
        var offline = new[]
        {
            Piper("piper-en_GB-alba-medium-int8", "en", "Female", "medium", 26) with { DisplayName = "Alba" },
            Piper("piper-en_US-amy-medium-int8", "en", "Female", "medium", 18) with { DisplayName = "Amy" },
        };

        var voices = QuickStartCatalog.Suggest("en", includeOnline: false, offline, Array.Empty<OnlineVoice>());

        Assert.Equal("piper-en_US-amy-medium-int8", voices[0].Id);
    }

    [Fact]
    public void Without_the_runtimes_own_model_a_better_sounding_one_is_offered_if_it_is_not_a_huge_one()
    {
        var offline = new[]
        {
            Piper("piper-en_US-amy-medium-int8", "en", "Female"),
            Piper("kokoro-en-v0_19", "en", "Neutral", "", 305, family: "kokoro"),
            Piper("kokoro-en-int8-v0_19", "en", "Neutral", "", 98, family: "kokoro"),
            Piper("kyutai-en-pocket-tts-int8", "en", "Neutral", "", 94, family: "kyutai"),
            Piper("coqui-en-ljspeech", "en", "Neutral", "", 110, family: "coqui"),
        };

        var voices = QuickStartCatalog.Suggest("en", includeOnline: false, offline, Array.Empty<OnlineVoice>());

        Assert.Equal(new[] { "piper-en_US-amy-medium-int8", "kokoro-en-int8-v0_19" }, voices.Select(voice => voice.Id));
        Assert.Equal(QuickStartNote.HigherQuality, voices[1].Note);
    }

    [Fact]
    public void A_model_with_many_voices_in_it_or_a_character_is_left_for_the_main_app()
    {
        var offline = new[]
        {
            Piper("piper-en_US-glados-high", "en", "Neutral", "high", 34),
            Piper("piper-en_US-thorsten_emotional-medium", "en", "Male", "medium", 20),
            Piper("piper-en_GB-vctk-medium", "en", "Neutral", "medium", 22, speakers: 109),
            Piper("piper-en_US-amy-low-int8", "en", "Female", "low", 20),
        };

        var voices = QuickStartCatalog.Suggest("en", includeOnline: false, offline, Array.Empty<OnlineVoice>());

        Assert.Equal(new[] { "piper-en_US-amy-low-int8" }, voices.Select(voice => voice.Id));
        Assert.Equal(QuickStartNote.Recommended, voices[0].Note);
    }

    [Fact]
    public void A_language_with_only_online_voices_still_gets_a_recommendation_and_no_more_than_three()
    {
        var online = Enumerable.Range(0, 6)
            .Select(i => Edge($"ja-JP-Voice{i}", "ja-JP", i % 2 == 0 ? "Female" : "Male"))
            .ToArray();

        var voices = QuickStartCatalog.Suggest("ja", includeOnline: true, Array.Empty<OfflineVoice>(), online);

        Assert.Equal(3, voices.Count);
        Assert.Equal(QuickStartNote.Recommended, voices[0].Note);
        Assert.All(voices, voice => Assert.Equal("ja-JP", voice.Locale));
    }

    [Fact]
    public void Online_voices_are_left_out_when_not_wanted()
    {
        var online = new[] { Edge("en-US-AvaNeural", "en-US") };

        Assert.Empty(QuickStartCatalog.Suggest("en", includeOnline: false, Array.Empty<OfflineVoice>(), online));
    }

    [Fact]
    public void Nothing_for_a_language_with_nothing()
    {
        var offline = new[] { Piper("piper-en_US-amy-medium-int8", "en", "Female") };
        var online = new[] { Edge("en-US-AvaNeural", "en-US") };

        Assert.Empty(QuickStartCatalog.Suggest("xx", includeOnline: true, offline, online));
    }

    [Fact]
    public void An_installed_voice_is_said_to_be_so_with_its_name_in_sapi()
    {
        var installed = Piper("piper-en_US-amy-medium-int8", "en", "Female", installed: true) with { InstalledName = "VoiceGarden Piper amy" };

        var voice = QuickStartCatalog.Suggest("en", includeOnline: false, new[] { installed }, Array.Empty<OnlineVoice>()).Single();

        Assert.True(voice.IsInstalled);
        Assert.Equal("VoiceGarden Piper amy", voice.InstalledName);
    }

    [Fact]
    public void Spelling_the_language_another_way_still_finds_its_voices()
    {
        var offline = new[] { Piper("piper-de_DE-thorsten-medium-int8", "de", "Male") };
        var online = new[] { Edge("de-DE-KatjaNeural", "de-DE") };

        var voices = QuickStartCatalog.Suggest("DE", includeOnline: true, offline, online);

        Assert.Equal(2, voices.Count);
    }
}
