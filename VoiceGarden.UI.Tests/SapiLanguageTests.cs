using VoiceGarden.UI.Services;
using Xunit;

namespace VoiceGarden.UI.Tests;

public class SapiLanguageTests
{
    [Fact]
    public void How_the_speech_runtime_describes_a_cloud_voice_is_read_as_its_language()
    {
        // Issue #20: German Edge voices were installed as en-US, because this
        // is what the runtime gives for their language and it was not understood.
        Assert.True(SapiLanguage.TryResolve("German (Germany) [de-DE]", out var locale, out var langId));

        Assert.Equal("de-DE", locale);
        Assert.Equal(SapiLanguage.TryResolve("de-DE", out _, out var plain) ? plain : "", langId);
        Assert.NotEqual(SapiLanguage.EnUsLangId, langId);
    }

    [Theory]
    [InlineData("de-DE", "de-DE")]
    [InlineData("de_de", "de-DE")]
    [InlineData("de", "de-DE")]
    [InlineData("zh-CN", "zh-CN")]
    [InlineData("ar-SA", "ar-SA")]
    [InlineData("ur-PK", "ur-PK")]
    public void A_tag_still_gives_its_locale(string input, string expected)
    {
        Assert.True(SapiLanguage.TryResolve(input, out var locale, out _));
        Assert.Equal(expected, locale);
    }

    [Theory]
    [InlineData("English (United Kingdom) [en-GB]", "en-GB")]
    [InlineData("Chinese (Cantonese, Traditional) [zh-HK]", "zh-HK")]
    // A regional variety SAPI has no locale for gives the language's own region.
    [InlineData("Chinese (Mandarin, Simplified) [zh-CN-liaoning]", "zh-CN")]
    public void Other_descriptions_resolve_by_their_tag(string input, string expected)
    {
        Assert.True(SapiLanguage.TryResolve(input, out var locale, out _));
        Assert.Equal(expected, locale);
    }

    [Theory]
    [InlineData("")]
    [InlineData(null)]
    [InlineData("   ")]
    [InlineData("not a language at all")]
    public void Nothing_is_resolved_as_nothing(string? input)
    {
        Assert.False(SapiLanguage.TryResolve(input, out var locale, out var langId));
        Assert.Equal(SapiLanguage.EnUsLocale, locale);
        Assert.Equal(SapiLanguage.EnUsLangId, langId);
    }
}
