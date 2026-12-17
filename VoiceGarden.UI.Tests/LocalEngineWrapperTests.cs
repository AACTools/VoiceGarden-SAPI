// Unit tests for the wrapper-catalogued local engines (Phonon): which
// catalogue models are offered, how their voice rows are derived, and the
// token name + values the HKLM promotion writes. Everything here is the
// pure half — no call reaches the native wrapper.

using VoiceGarden.UI.Services;
using Xunit;
using LocalEngine = VoiceGarden.UI.Services.LocalEngineService.LocalEngine;
using LocalModel = VoiceGarden.UI.Services.LocalEngineService.LocalModel;
using EngineVoice = VoiceGarden.UI.Services.LocalEngineService.EngineVoice;
using WrapperVoice = VoiceGarden.UI.Services.LocalEngineService.WrapperVoice;

namespace VoiceGarden.UI.Tests;

public sealed class LocalEngineWrapperTests
{
    private static LocalModel Model(string id = "phonon-31m-en", bool installed = false, bool experimental = false,
        string license = "Apache-2.0") => new(
        id, $"Phonon 31m ({id})", "en", 24000, 65.05, license, experimental) { Installed = installed };

    private static LocalEngine Engine(params LocalModel[] models) => new(
        "phonon", "Phonon TTS", "Phonon TTS", Array.Empty<string>(), "", null,
        models.SelectMany(m => LocalEngineService.VoicesFor(m, Array.Empty<WrapperVoice>())).ToArray())
    {
        Models = models,
        ModelsDir = @"C:\users\me\.rust-tts-wrapper\phonon",
    };

    [Fact]
    public void OnlyNonExperimentalModelsAreOffered()
    {
        // The 40m checkpoints are CC-BY-NC and flagged experimental by the wrapper.
        Assert.True(LocalEngineService.IsOffered(Model()));
        Assert.False(LocalEngineService.IsOffered(Model("phonon-40m-ja", experimental: true, license: "CC-BY-NC-4.0")));
        Assert.False(LocalEngineService.IsOffered(Model("")));
    }

    [Theory]
    [InlineData("Phonon TTS (tiny, streaming-first, on-device)", "Phonon TTS")]
    [InlineData("Windows SAPI", "Windows SAPI")]
    [InlineData("Edge (Read Aloud)", "Edge")]
    [InlineData("", "")]
    [InlineData(null, "")]
    public void EngineNameDropsTheWrappersTagline(string? wrapperName, string expected)
    {
        Assert.Equal(expected, LocalEngineService.ShortEngineName(wrapperName));
    }

    [Fact]
    public void UninstalledModelShowsOneDefaultVoiceRow()
    {
        var voice = Assert.Single(LocalEngineService.VoicesFor(Model(), Array.Empty<WrapperVoice>()));
        Assert.Equal("", voice.Id); // empty = the model's default voice
        Assert.Equal("phonon-31m-en", voice.ModelId);
        Assert.Equal("en", voice.Bcp47);
    }

    [Fact]
    public void InstalledSingleVoiceKeepsTheModelRow()
    {
        // What the wrapper reports for phonon-31m-en once installed.
        var reported = new[] { new WrapperVoice("default", "Phonon 31m (English)", "en") };
        var voice = Assert.Single(LocalEngineService.VoicesFor(Model(installed: true), reported));
        Assert.Equal("default", voice.Id);
        Assert.Equal("phonon-31m-en", voice.ModelId);
    }

    [Fact]
    public void InstalledVoiceWithoutALanguageFallsBackToTheModels()
    {
        var voices = LocalEngineService.VoicesFor(Model(installed: true), new[] { new WrapperVoice("default", "x", "") });
        Assert.Equal("en", Assert.Single(voices).Bcp47);
    }

    [Fact]
    public void SeveralInstalledVoicesGetDistinctNamesAndIds()
    {
        var reported = new[]
        {
            new WrapperVoice("alice", "Alice", "en"),
            new WrapperVoice("bob", "Bob", "en"),
        };
        var voices = LocalEngineService.VoicesFor(Model(installed: true), reported);
        Assert.Equal(new[] { "alice", "bob" }, voices.Select(v => v.Id));
        Assert.Equal(2, voices.Select(v => v.Display).Distinct().Count());
    }

    [Fact]
    public void TokenNameIsTheModelsAndSurvivesTheVoicesRealIdAppearing()
    {
        var engine = Engine(Model());
        // Before the install the row is the model's default voice; afterwards
        // the wrapper reports its id. Both must map to one stable token key,
        // or the Voices tab would offer to install an installed voice again.
        var before = LocalEngineService.TokenName(engine, engine.Voices[0]);
        var after = LocalEngineService.TokenName(engine,
            new EngineVoice("default", "en", "Phonon 31m (English)") { ModelId = "phonon-31m-en" });

        Assert.Equal("Local-phonon-phonon-31m-en", before);
        Assert.Equal(before, after);
    }

    [Fact]
    public void TokenNameOfSeveralVoicesOfAModelAppendsTheVoiceId()
    {
        var alice = new EngineVoice("alice", "en", "Alice") { ModelId = "phonon-31m-en" };
        var bob = new EngineVoice("bob", "en", "Bob") { ModelId = "phonon-31m-en" };
        var engine = Engine(Model()) with { Voices = new[] { alice, bob } };

        Assert.Equal("Local-phonon-phonon-31m-en-alice", LocalEngineService.TokenName(engine, alice));
        Assert.Equal("Local-phonon-phonon-31m-en-bob", LocalEngineService.TokenName(engine, bob));
    }

    [Fact]
    public void HandDownloadedEnginesKeepTheirVoiceKeyedTokenName()
    {
        var engine = LocalEngineService.Find("omnivoice-local")!;
        Assert.Equal("Local-omnivoice-local-en",
            LocalEngineService.TokenName(engine, engine.Voices.First(v => v.Id == "en")));
    }

    [Fact]
    public void TokenValuesCarryEngineTypeAndModelIdAndNothingFromOurDisk()
    {
        // The adapter opens the token with tts_create_for_model, so no path
        // of ours belongs in it.
        var engine = Engine(Model(installed: true));
        var (friendly, config, attributes) = LocalEngineService.BuildTokenValues(engine, engine.Voices[0], engine.InstallDir);

        Assert.Equal("phonon", config["EngineType"]);
        Assert.Equal("phonon-31m-en", config[LocalEngineService.ModelIdName]);
        Assert.Equal("24000", config[LocalEngineService.SampleRateName]);
        Assert.False(config.ContainsKey("Voice")); // the model's default voice
        Assert.DoesNotContain(config.Keys, key => key.EndsWith("Path") || key.EndsWith("Dir"));
        Assert.Equal("en-US", attributes["Locale"]);
        Assert.Equal("Local;Offline", attributes["VoiceGardenType"]);
        Assert.Equal(engine.Voices[0].Display, friendly);
    }

    [Fact]
    public void TokenValuesRecordANamedVoice()
    {
        var engine = Engine(Model(installed: true));
        var voice = new EngineVoice("default", "en", "Phonon 31m (English)") { ModelId = "phonon-31m-en" };

        var (_, config, _) = LocalEngineService.BuildTokenValues(engine, voice, engine.InstallDir);

        Assert.Equal("default", config["Voice"]);
    }

    [Fact]
    public void TokenValuesRejectAVoiceWithoutAModel()
    {
        var engine = Engine(Model());
        Assert.Throws<InvalidOperationException>(() =>
            LocalEngineService.BuildTokenValues(engine, new EngineVoice("default", "en", "x"), engine.InstallDir));
    }

    [Fact]
    public void InstallStateIsPerModel()
    {
        var a = Model("phonon-31m-en", installed: true);
        var b = Model("phonon-31m-de");
        var engine = Engine(a, b);
        var voiceA = engine.Voices.Single(v => v.ModelId == a.Id);
        var voiceB = engine.Voices.Single(v => v.ModelId == b.Id);

        Assert.True(LocalEngineService.IsInstalled(engine, voiceA));
        Assert.False(LocalEngineService.IsInstalled(engine, voiceB));
        Assert.True(LocalEngineService.IsInstalled(engine)); // any model
    }

    [Fact]
    public void InstallingAModelInThisSessionMakesItsVoicePromotable()
    {
        // The rows were built from a snapshot taken before the download; the
        // install state they consult must follow the download, or "Install"
        // would answer "download the model first" until a restart.
        var model = Model();
        var engine = Engine(model);
        var voice = engine.Voices[0];
        Assert.False(LocalEngineService.IsInstalled(engine, voice));

        model.Installed = true; // what DownloadModelAsync does once the wrapper is done

        Assert.True(LocalEngineService.IsInstalled(engine, voice));
    }

    [Fact]
    public void WrapperEnginePropertiesComeFromTheSnapshotNotTheDisk()
    {
        // Nothing of a catalogued engine lives in VoiceGarden's folders.
        var engine = Engine(Model("phonon-31m-en", installed: true), Model("phonon-31m-de"));

        Assert.True(engine.IsWrapperManaged);
        Assert.True(engine.Downloadable);
        Assert.Equal(@"C:\users\me\.rust-tts-wrapper\phonon", engine.InstallDir);
        Assert.Equal("130 MB", engine.ApproxSizeText);
        Assert.Empty(engine.FileDownloads());
    }

    [Fact]
    public void HandDownloadedEnginesAreNotWrapperManaged()
    {
        Assert.All(LocalEngineService.Catalog, engine =>
        {
            Assert.False(engine.IsWrapperManaged);
            Assert.Equal(Path.Combine(LocalEngineService.EnginesRoot, engine.EngineId), engine.InstallDir);
        });
    }

    [Fact]
    public void FirstLanguagePicksTheFirstNonEmptyCode()
    {
        Assert.Equal("en", LocalEngineService.FirstLanguage(new[] { ("en", "English"), ("fr", "French") }, "xx"));
        Assert.Equal("fr", LocalEngineService.FirstLanguage(new[] { ("", ""), ("fr", "French") }, "xx"));
        Assert.Equal("de", LocalEngineService.FirstLanguage(null, "de"));
    }
}
