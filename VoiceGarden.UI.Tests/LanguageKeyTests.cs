using VoiceGarden.UI.Services;
using Xunit;

namespace VoiceGarden.UI.Tests;

public class LanguageKeyTests
{
    [Theory]
    [InlineData("en", "en")]
    [InlineData("EN", "en")]
    [InlineData("eng", "en")]
    [InlineData("deu", "de")]
    [InlineData("en-US", "en")]
    [InlineData("en-GB", "en")]
    [InlineData("de-DE", "de")]
    [InlineData("pt-BR", "pt")]
    [InlineData("zh-Hans", "zh")]
    [InlineData("zh-CN", "zh")]
    [InlineData("zh-Hans-CN", "zh")]
    [InlineData("sr-Latn-RS", "sr")]
    [InlineData("  fr  ", "fr")]
    // How the speech runtime describes a cloud voice's language.
    [InlineData("Afrikaans (South Africa) [af-ZA]", "af")]
    [InlineData("English (United Kingdom) [en-GB]", "en")]
    [InlineData("Chinese (Cantonese, Traditional) [zh-HK]", "zh")]
    public void TwoLetter_normalises_every_spelling_to_one_key(string input, string expected)
    {
        Assert.Equal(expected, LanguageKey.TwoLetter(input));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("not-a-language")]
    [InlineData("123")]
    [InlineData("e1")]
    public void TwoLetter_gives_nothing_for_what_is_not_a_language(string? input)
    {
        Assert.Null(LanguageKey.TwoLetter(input));
    }

    [Theory]
    [InlineData("English", "en")]
    [InlineData("GERMAN", "de")]
    [InlineData("en-US", "en")]
    [InlineData("eng", "en")]
    public void FromCodeOrName_accepts_a_code_a_tag_or_an_English_name(string input, string expected)
    {
        Assert.Equal(expected, LanguageKey.FromCodeOrName(input));
    }

    [Theory]
    [InlineData("de", "Deutsch")]
    [InlineData("en", "English")]
    [InlineData("es", "Español")]
    [InlineData("fr", "Français")]
    public void NativeName_gives_the_language_in_its_own_words_capitalised(string key, string expected)
    {
        Assert.Equal(expected, LanguageKey.NativeName(key));
    }

    [Fact]
    public void EnglishName_gives_the_language_in_English()
    {
        Assert.Equal("German", LanguageKey.EnglishName("de"));
        Assert.Equal("Chinese", LanguageKey.EnglishName("zh"));
    }

    [Fact]
    public void An_unknown_key_is_its_own_name_rather_than_a_crash()
    {
        Assert.Equal("QQ", LanguageKey.NativeName("qq"));
        Assert.Equal("QQ", LanguageKey.EnglishName("qq"));
    }

    [Fact]
    public void Keys_compare_without_regard_to_case_or_space()
    {
        Assert.True(LanguageKey.EqualsKey(" EN ", "en"));
        Assert.False(LanguageKey.EqualsKey("en", "de"));
        Assert.True(LanguageKey.EqualsKey(null, ""));
    }

    [Theory]
    [InlineData("German (Germany) [de-DE]", "de-DE")]
    [InlineData("German (Germany) [de_DE]", "de-DE")]
    [InlineData("de-DE", "de-DE")]
    [InlineData("de_DE", "de-DE")]
    [InlineData("German", "German")]
    [InlineData("  en  ", "en")]
    [InlineData("", "")]
    [InlineData(null, "")]
    public void Tag_gives_the_tag_however_the_language_is_spelled(string? language, string expected)
    {
        Assert.Equal(expected, LanguageKey.Tag(language));
    }
}
