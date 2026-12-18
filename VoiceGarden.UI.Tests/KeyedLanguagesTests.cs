using VoiceGarden.UI.Services;
using Xunit;

namespace VoiceGarden.UI.Tests;

public class KeyedLanguagesTests
{
    [Fact]
    public void The_runtimes_languages_come_first_and_the_datasets_are_added_once()
    {
        var keys = KeyedLanguages.For("azure", new[] { "de-DE", "gu", "English (United States) [en-US]" });

        Assert.Equal(new[] { "de", "gu", "en" }, keys.Take(3));
        // The dataset's Azure catalog lists voices in many more languages than that.
        Assert.True(keys.Count > 3);
        Assert.Equal(keys.Count, keys.Distinct(StringComparer.OrdinalIgnoreCase).Count());
    }

    [Fact]
    public void A_service_the_dataset_has_no_catalog_for_keeps_what_the_runtime_says()
    {
        Assert.Equal(new[] { "en", "fr" }, KeyedLanguages.For("no-such-service", new[] { "en-US", "fr-CA" }));
    }

    [Fact]
    public void A_language_is_known_by_a_code_or_by_its_name_and_keeps_a_three_letter_code()
    {
        Assert.Equal(
            new[] { "en", "yue", "abp" },
            KeyedLanguages.For("no-such-service", new string?[] { "eng", "English", "yue-CN", "abp" }));
        Assert.Empty(KeyedLanguages.For("no-such-service", new string?[] { "", "  ", "not a language", "unknown" }));
    }

    [Fact]
    public void The_clips_table_is_what_it_should_be()
    {
        Assert.Contains("TTS-Dataset@", PreviewClipsTable.Source);

        var clips = PreviewClipsTable.Clips;
        Assert.NotEmpty(clips);
        foreach (var (model, clip) in clips)
        {
            Assert.Matches("^[a-z0-9][a-z0-9_.-]*$", model);
            Assert.StartsWith("https://", clip);
            Assert.EndsWith(".wav", clip);
        }

        // The English Phonon voice's clip is found by the runtime's name for its model.
        Assert.True(clips.ContainsKey("phonon-31m-en"));
    }

    [Fact]
    public void The_table_is_what_it_should_be()
    {
        Assert.Contains("TTS-Dataset@", KeyedLanguagesTable.Source);

        var all = KeyedLanguagesTable.Languages;
        Assert.NotEmpty(all);
        foreach (var (engine, languages) in all)
        {
            Assert.Matches("^[a-z][a-z0-9]*$", engine);
            Assert.NotEmpty(languages);
            foreach (var language in languages)
                Assert.Matches("^[a-z]{2,3}$", language);
        }
    }
}
