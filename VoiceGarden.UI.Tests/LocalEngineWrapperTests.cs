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
        string license = "Apache-2.0", bool gated = false) => new(
        id, $"Phonon 31m ({id})", "en", 24000, 65.05, license, experimental) { Installed = installed, Gated = gated };

    // What the runtime reports for a 40m checkpoint: blocked, gated and experimental.
    private static LocalModel Gated40m(string id = "phonon-40m-de", bool installed = false) =>
        Model(id, installed: installed, experimental: true, license: "CC-BY-NC-4.0", gated: true) with { Blocked = true };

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
        // The wrapper flags the models it does not stand behind as experimental.
        Assert.True(LocalEngineService.IsOffered(Model()));
        Assert.False(LocalEngineService.IsOffered(Model("phonon-unvalidated", experimental: true)));
        Assert.False(LocalEngineService.IsOffered(Model("")));
    }

    [Fact]
    public void GatedModelsAreOfferedOnlyWithATokenOrOnceInstalled()
    {
        // Gated AND experimental (the 40m checkpoints): held back without a token.
        Assert.False(LocalEngineService.IsOffered(Gated40m()));
        Assert.True(LocalEngineService.IsOffered(Gated40m(), includeGated: true));

        // A token does not unlock an experimental model that is not gated.
        Assert.False(LocalEngineService.IsOffered(Model("phonon-unvalidated", experimental: true), includeGated: true));

        // One the user already has stays listed, token or not.
        Assert.True(LocalEngineService.IsOffered(Gated40m(installed: true)));
    }

    [Fact]
    public void AModelTheRuntimeBlocksForAnotherReasonIsNotOffered()
    {
        // Not experimental, not gated — but the runtime will not download it
        // ("blocked:bundle-not-validated"). A Download button could only fail.
        var blocked = Model("sherpa-unvalidated") with { Blocked = true };
        Assert.False(LocalEngineService.IsOffered(blocked));
        Assert.False(LocalEngineService.IsOffered(blocked, includeGated: true));
        Assert.True(LocalEngineService.IsOffered(blocked with { Installed = true }));
    }

    [Fact]
    public void AGatedModelWhoseFilesTheRuntimeHasNotPinnedIsNotOfferedEvenWithAToken()
    {
        // The runtime lists such a model like any other gated one, and says
        // only by stating no file size that it has no digests for it: with
        // an approved token the download fails on a maintainer-facing error.
        var unpinned = Gated40m("phonon-40m-xx") with { FileSizeMb = 0 };
        Assert.False(unpinned.FilesKnown);
        Assert.False(LocalEngineService.IsOffered(unpinned, includeGated: true));
        Assert.True(LocalEngineService.IsOffered(unpinned with { Installed = true }, includeGated: true)); // had it already: listed
        Assert.True(Gated40m().FilesKnown);
    }

    [Theory]
    [InlineData("blocked", "gated:no-token", true)]
    [InlineData("blocked", "gated", true)]
    [InlineData("blocked", "bundle-not-validated", false)]   // blocked for another reason
    [InlineData("needs_download", "gated", false)]
    [InlineData("ready", "", false)]
    [InlineData(null, null, false)]
    public void GatedMeansBlockedForAToken(string? availability, string? reason, bool expected)
    {
        Assert.Equal(expected, LocalEngineService.IsGated(availability, reason));
    }

    [Theory]
    [InlineData("CC-BY-NC-4.0", true)]
    [InlineData("CC-BY-NC-SA-4.0", true)]
    [InlineData("cc-by-nc-4.0", true)]
    [InlineData("Apache-2.0", false)]
    [InlineData("CC-BY-4.0", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void NonCommercialIsReadFromTheLicenceIdentifier(string? license, bool expected)
    {
        Assert.Equal(expected, LocalEngineService.IsNonCommercialLicense(license));
    }

    [Fact]
    public void AnEngineWithGatedModelsHasAnOptionalCredential()
    {
        var engine = Engine(Model()) with { GatedModelCount = 15 };
        Assert.True(engine.HasGatedModels);
        Assert.False(Engine(Model()).HasGatedModels);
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
    public void AModelsFirstVoiceKeepsTheKeyThePlaceholderRowWasInstalledUnder()
    {
        // Installed from the placeholder row, a voice gets the model's key
        // ("Local-phonon-phonon-31m-en", no voice id yet). When the runtime
        // then reports several voices, the first still answers to that key —
        // so the tab still sees it as installed and can uninstall it.
        var placeholder = new EngineVoice("", "en", "Phonon 31m") { ModelId = "phonon-31m-en" };
        var installed = Engine(Model(installed: true));
        var before = installed with { Voices = new[] { placeholder } };
        var alice = new EngineVoice("alice", "en", "Alice") { ModelId = "phonon-31m-en" };
        var bob = new EngineVoice("bob", "en", "Bob") { ModelId = "phonon-31m-en" };
        var after = installed with { Voices = new[] { alice, bob } };

        var key = LocalEngineService.TokenName(before, placeholder);
        Assert.Equal("Local-phonon-phonon-31m-en", key);
        Assert.Equal(key, LocalEngineService.TokenName(after, alice));
        Assert.Equal("Local-phonon-phonon-31m-en-bob", LocalEngineService.TokenName(after, bob));
    }

    [Fact]
    public void AnEngineWhoseOnlyModelsAreGatedIsStillACatalogueEngine()
    {
        // No token, so nothing is listed — but the engine exists, has the
        // optional credential, and says how many voices are held back.
        var engine = Engine() with { GatedModelCount = 15, GatedLicenses = new[] { "CC-BY-NC-4.0" } };

        Assert.Empty(engine.Models);
        Assert.True(engine.IsWrapperManaged);
        Assert.True(engine.HasGatedModels);
        Assert.Equal(15, LocalEngineService.GatedModelsMissingToken(engine, token: null));
        Assert.Equal(15, LocalEngineService.GatedModelsMissingToken(engine, token: "  "));
        Assert.Equal(0, LocalEngineService.GatedModelsMissingToken(engine, token: "hf_x"));
        Assert.False(LocalEngineService.HasGatedModelsAccess(engine, token: ""));
        Assert.True(LocalEngineService.HasGatedModelsAccess(engine, token: "hf_x"));
    }

    [Fact]
    public void NothingIsHeldBackOnceEveryGatedModelIsInstalled()
    {
        // GatedModelCount counts what a token would still unlock.
        var engine = Engine(Gated40m(installed: true)) with { GatedModelCount = 0 };
        Assert.False(engine.HasGatedModels);
        Assert.Equal(0, LocalEngineService.GatedModelsMissingToken(engine, token: null));
    }

    [Fact]
    public void RegFileFilesAnUnknownLocaleAsUsEnglishLikeTheDirectWriteDoes()
    {
        var config = new Dictionary<string, string> { ["EngineType"] = "phonon", ["ModelId"] = "m" };
        var attributes = new Dictionary<string, string> { ["Locale"] = "xx-QQ" };

        var lines = LocalEngineService.RegFileLines("Local-phonon-m", "x", config, attributes);

        Assert.Equal(2, lines.Count(line => line == "\"Language\"=\"409\""));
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
        Assert.Equal("24000", config[SherpaTokenValues.SampleRateName]);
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
        Assert.Empty(engine.ApproxSizeText); // one size per model, shown on each row
        Assert.Empty(engine.FileDownloads());
    }

    [Fact]
    public void RegFileInstallsBothRootsWithATypedSampleRateAndEscapedText()
    {
        var config = new Dictionary<string, string>
        {
            ["EngineType"] = "phonon",
            ["ModelId"] = "phonon-40m-test",
            ["SampleRate"] = "24000",
            ["Note"] = @"C:\a ""b""",
        };
        var attributes = new Dictionary<string, string> { ["Name"] = "x", ["Locale"] = "ar" };

        var lines = LocalEngineService.RegFileLines("Local-phonon-phonon-40m-test", "Phonon 40m (\"Arabic\")", config, attributes);

        Assert.Equal("Windows Registry Editor Version 5.00", lines[0]);
        const string tokenKey = @"[HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Speech\Voices\Tokens\Local-phonon-phonon-40m-test]";
        Assert.Single(lines, line => line == tokenKey);
        Assert.Contains(lines, line => line == @"[HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Speech_OneCore\Voices\Tokens\Local-phonon-phonon-40m-test]");
        Assert.Contains(lines, line => line == @"[HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Speech\Voices\Tokens\Local-phonon-phonon-40m-test\VoiceGardenConfig]");
        Assert.Contains(lines, line => line == @"[HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Speech_OneCore\Voices\Tokens\Local-phonon-phonon-40m-test\Attributes]");
        // The sample rate is the one DWORD; 24000 = 0x5DC0.
        Assert.Equal(2, lines.Count(line => line == "\"SampleRate\"=dword:00005DC0"));
        Assert.Equal(2, lines.Count(line => line == "\"ModelId\"=\"phonon-40m-test\""));
        // Quotes and backslashes are doubled, as .reg files need.
        Assert.Equal(2, lines.Count(line => line == "@=\"Phonon 40m (\\\"Arabic\\\")\""));
        Assert.Equal(2, lines.Count(line => line == "\"Note\"=\"C:\\\\a \\\"b\\\"\""));
        // Arabic, from the shared language table — not the English fallback.
        Assert.Equal(2, lines.Count(line => line == "\"Language\"=\"1401\""));
    }

    [Theory]
    [InlineData("SampleRate", "24000", true, 24000)]
    [InlineData("SampleRate", "22050", true, 22050)]
    [InlineData("SampleRate", "not a number", false, 0)]
    [InlineData("Voice", "24000", false, 0)]
    [InlineData("ModelId", "24000", false, 0)]
    public void OnlyASampleRateIsWrittenAsADword(string key, string value, bool expected, int dword)
    {
        Assert.Equal(expected, LocalEngineService.TryAsDword(key, value, out var parsed));
        if (expected) Assert.Equal(dword, parsed);
    }

    [Theory]
    [InlineData("ar", "ar-SA", "1401")]
    [InlineData("hi", "hi-IN", "439")]
    [InlineData("sv", "sv-SE", "41D")]
    [InlineData("no", "nb-NO", "414")]
    [InlineData("fi", "fi-FI", "40B")]
    [InlineData("ja", "ja-JP", "411")]
    [InlineData("en", "en-US", "409")]
    public void ATokenSaysTheVoicesOwnLanguageNotEnglish(string code, string locale, string langId)
    {
        // SAPI apps list a voice under Attributes\Language; a wrong one hides
        // it from an app set to that language.
        var model = new LocalModel($"phonon-40m-{code}", $"Phonon 40m ({code})", code, 24000, 75, "CC-BY-NC-4.0", true)
        { Installed = true, Gated = true };
        var engine = Engine(model);
        var voice = engine.Voices[0];

        var (_, config, attributes) = LocalEngineService.BuildTokenValues(engine, voice, engine.InstallDir);

        Assert.Equal(locale, attributes["Locale"]);
        Assert.Contains(LocalEngineService.RegFileLines(LocalEngineService.TokenName(engine, voice), voice.Display, config, attributes),
            line => line == $"\"Language\"=\"{langId}\"");
    }

    [Fact]
    public void AGatedModelIsNotDownloadedWithoutATokenAndNothingNativeIsReached()
    {
        // The guard comes first, before the gate, the environment and the
        // runtime: nothing is lent, nothing is asked of the wrapper.
        var model = Gated40m(installed: false);
        var engine = Engine(model);

        var ex = Assert.ThrowsAsync<InvalidOperationException>(() =>
            LocalEngineService.DownloadModelAsync(engine, model, gatedToken: null)).GetAwaiter().GetResult();

        Assert.Contains("gated", ex.Message);
        Assert.False(model.Installed);
        Assert.Equal(1, LocalEngineService.DownloadGate(engine.EngineId).CurrentCount); // not left held
    }

    [Fact]
    public void PromoteAllSkipsVoicesWhoseModelIsNotDownloaded()
    {
        // Nothing installed, so nothing is promoted and nothing fails: no
        // registry is touched on behalf of a voice that has no model.
        var engine = Engine(Model("phonon-31m-en"), Gated40m(installed: false));

        var (promoted, failed) = LocalEngineService.PromoteAll(new[] { engine });

        Assert.Equal(0, promoted);
        Assert.Equal(0, failed);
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
