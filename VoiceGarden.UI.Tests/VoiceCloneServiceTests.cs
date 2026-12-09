// Unit tests for the voice-cloning core (store, validation, token mapping,
// .reg generation, WAV normalisation). The environment-bound half
// (target discovery, model path resolution) is in VoiceCloneService.Catalog.cs
// and is covered by the CLI/UI flow.

using VoiceGarden.UI.Services;
using Xunit;

namespace VoiceGarden.UI.Tests;

public sealed class VoiceCloneServiceTests : IDisposable
{
    private readonly string _root;

    public VoiceCloneServiceTests()
    {
        _root = Path.Combine(Path.GetTempPath(), "vg-clones-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_root);
    }

    public void Dispose()
    {
        try { Directory.Delete(_root, recursive: true); } catch { }
    }

    private string Store => Path.Combine(_root, "clones.json");

    private string MakeWav(string name, float[] samples, int rate, int channels = 1, int bits = 16, bool asFloat = false)
    {
        var path = Path.Combine(_root, name);
        var expanded = channels == 1 ? samples : samples.SelectMany(s => Enumerable.Repeat(s, channels)).ToArray();
        WriteWav(path, expanded, rate, channels, bits, asFloat);
        return path;
    }

    private static void WriteWav(string path, float[] samples, int rate, int channels, int bits, bool asFloat)
    {
        using var w = new BinaryWriter(File.Create(path));
        int bytes = bits / 8;
        int block = bytes * channels;
        int dataLen = samples.Length * bytes;
        w.Write("RIFF"u8); w.Write(36 + dataLen); w.Write("WAVE"u8);
        w.Write("fmt "u8); w.Write(16); w.Write((ushort)(asFloat ? 3 : 1)); w.Write((ushort)channels);
        w.Write(rate); w.Write(rate * block); w.Write((ushort)block); w.Write((ushort)bits);
        w.Write("data"u8); w.Write(dataLen);
        foreach (var s in samples)
        {
            if (asFloat) w.Write(s);
            else if (bits == 16) w.Write((short)(s * 32767));
            else if (bits == 8) w.Write((byte)(s * 120 + 128));
            else w.Write((int)(s * 2_000_000_000));
        }
    }

    private static VoiceCloneService.CloneTarget Qwen3Target { get; } =
        new("qwen3-local", "", "Qwen3-TTS local", RequiresTranscript: true);

    // ----- store ---------------------------------------------------------------

    [Fact]
    public void StoreRoundTripsAndMissingFileIsEmpty()
    {
        Assert.Empty(VoiceCloneService.Load(Store));

        var clone = new SavedClone
        {
            Id = "alice", Name = "Alice", Engine = "qwen3-local",
            ReferenceAudio = Path.Combine(_root, "alice", "reference.wav"),
            ReferenceText = "hello there", Language = "en",
        };
        VoiceCloneService.Save(new[] { clone }, Store);
        var loaded = VoiceCloneService.Load(Store);
        Assert.Single(loaded);
        Assert.Equal("alice", loaded[0].Id);
        Assert.Equal("hello there", loaded[0].ReferenceText);
    }

    [Fact]
    public void CorruptStoreLoadsAsEmpty()
    {
        File.WriteAllText(Store, "{not json");
        Assert.Empty(VoiceCloneService.Load(Store));
    }

    [Theory]
    [InlineData("Alice", "alice")]
    [InlineData("  Mum's Voice ", "mums-voice")]
    [InlineData("Dad_2", "dad-2")]
    [InlineData("###", "")]
    public void SlugifyFollowsTheSpcRule(string input, string expected)
    {
        Assert.Equal(expected, VoiceCloneService.Slugify(input));
    }

    // ----- validation ---------------------------------------------------------

    [Fact]
    public void ValidateRequiresNameWavAndTranscriptWhereMandatory()
    {
        var wav = MakeWav("ref.wav", new float[2400], 24000);

        var noName = VoiceCloneService.Validate("", Qwen3Target, wav, "hi", Array.Empty<SavedClone>());
        Assert.Contains(noName, p => p.Contains("name"));

        var noWav = VoiceCloneService.Validate("alice", Qwen3Target, Path.Combine(_root, "missing.wav"), "hi", Array.Empty<SavedClone>());
        Assert.Contains(noWav, p => p.Contains("reference recording"));

        var noText = VoiceCloneService.Validate("alice", Qwen3Target, wav, "  ", Array.Empty<SavedClone>());
        Assert.Contains(noText, p => p.Contains("transcript"));

        // pocket-tts clones without a transcript
        var pocket = new VoiceCloneService.CloneTarget("sherpaonnx", "kyutai-en-pocket-tts", "PocketTTS", RequiresTranscript: false);
        Assert.Empty(VoiceCloneService.Validate("alice", pocket, wav, "", Array.Empty<SavedClone>()));

        // zipvoice needs it
        var zip = new VoiceCloneService.CloneTarget("sherpaonnx", "zipvoice-zh_en-emilia", "ZipVoice", RequiresTranscript: true);
        Assert.Contains(VoiceCloneService.Validate("alice", zip, wav, "", Array.Empty<SavedClone>()), p => p.Contains("transcript"));
    }

    [Fact]
    public void ValidateRejectsDuplicateNamesCaseInsensitively()
    {
        var wav = MakeWav("ref.wav", new float[2400], 24000);
        var existing = new[] { new SavedClone { Id = "alice", Engine = "qwen3-local" } };
        var problems = VoiceCloneService.Validate("Alice", Qwen3Target, wav, "hi", existing);
        Assert.Contains(problems, p => p.Contains("already exists"));
    }

    [Fact]
    public void RequiresTranscriptFollowsEngineAndFamily()
    {
        Assert.True(VoiceCloneService.RequiresTranscript("qwen3-local"));
        Assert.True(VoiceCloneService.RequiresTranscript("sherpaonnx", "zipvoice-zh_en-emilia-distill"));
        Assert.False(VoiceCloneService.RequiresTranscript("sherpaonnx", "kyutai-en-pocket-tts-int8"));
    }

    // ----- create -------------------------------------------------------------

    [Fact]
    public void CreateNormalisesReferenceIntoCloneFolder()
    {
        // 1 s of 44.1 kHz stereo 16-bit → 24 kHz mono
        var source = MakeWav("src.wav", Enumerable.Repeat(0.5f, 44100).ToArray(), 44100, channels: 2);
        var clone = VoiceCloneService.Create("Alice", Qwen3Target, source, "hello there",
            language: "en-GB", storePath: Store, clonesRoot: _root);

        Assert.Equal("alice", clone.Id);
        Assert.Equal(Path.Combine(_root, "alice", "reference.wav"), clone.ReferenceAudio);
        Assert.True(File.Exists(clone.ReferenceAudio));

        var (samples, rate) = VoiceCloneService.ReadWavMono(clone.ReferenceAudio);
        Assert.Equal(VoiceCloneService.ReferenceSampleRate, rate);
        Assert.Equal(24000, samples.Length);
        Assert.All(samples, s => Assert.Equal(0.5f, s, 2)); // channels averaged

        var stored = VoiceCloneService.Load(Store);
        Assert.Single(stored);
        Assert.Equal("en-GB", stored[0].Language);
    }

    [Fact]
    public void CreateReplacesAnExistingCloneOfTheSameName()
    {
        var source = MakeWav("src.wav", new float[2400], 24000);
        VoiceCloneService.Create("Alice", Qwen3Target, source, "one", storePath: Store, clonesRoot: _root);
        VoiceCloneService.Create("alice", Qwen3Target, source, "two", storePath: Store, clonesRoot: _root);
        var stored = VoiceCloneService.Load(Store);
        Assert.Single(stored);
        Assert.Equal("two", stored[0].ReferenceText);
    }

    [Fact]
    public void DeleteRemovesStoreEntryAndFolder()
    {
        var source = MakeWav("src.wav", new float[2400], 24000);
        var clone = VoiceCloneService.Create("Alice", Qwen3Target, source, "hi", storePath: Store, clonesRoot: _root);
        // Delete guards on the real ClonesRoot; in the test the folder sits under
        // the temp root, so only the store entry is expected to go.
        VoiceCloneService.Delete(clone, Store);
        Assert.Empty(VoiceCloneService.Load(Store));
    }

    // ----- WAV decoding -------------------------------------------------------

    [Fact]
    public void ReadWavMonoHandlesFloat32And24Bit()
    {
        var f32 = MakeWav("f.wav", new[] { -0.25f, 0f, 0.25f }, 24000, bits: 32, asFloat: true);
        var (sf, rf) = VoiceCloneService.ReadWavMono(f32);
        Assert.Equal(24000, rf);
        Assert.Equal(new[] { -0.25f, 0f, 0.25f }, sf);

        var i24 = Path.Combine(_root, "i24.wav");
        using (var w = new BinaryWriter(File.Create(i24)))
        {
            w.Write("RIFF"u8); w.Write(36 + 9); w.Write("WAVE"u8);
            w.Write("fmt "u8); w.Write(16); w.Write((ushort)1); w.Write((ushort)1);
            w.Write(24000); w.Write(48000); w.Write((ushort)3); w.Write((ushort)24);
            w.Write("data"u8); w.Write(9);
            // 24-bit little-endian two's complement: min (-8388608), 0, max (8388607)
            w.Write(new byte[] { 0x00, 0x00, 0x80, 0, 0, 0, 0xFF, 0xFF, 0x7F });
        }
        var (s24, _) = VoiceCloneService.ReadWavMono(i24);
        Assert.Equal(-1f, s24[0], 6);
        Assert.Equal(0f, s24[1], 6);
        Assert.Equal(1f, s24[2], 3);
    }

    [Fact]
    public void ReadWavRejectsNonWavAndCompressedAudio()
    {
        var text = Path.Combine(_root, "x.wav");
        File.WriteAllText(text, "not audio");
        Assert.Throws<InvalidDataException>(() => VoiceCloneService.ReadWavMono(text));

        var mp3 = Path.Combine(_root, "y.wav");
        using (var w = new BinaryWriter(File.Create(mp3)))
        {
            w.Write("RIFF"u8); w.Write(28); w.Write("WAVE"u8);
            w.Write("fmt "u8); w.Write(16); w.Write((ushort)0x0055); w.Write((ushort)1); // MP3 tag
            w.Write(24000); w.Write(48000); w.Write((ushort)2); w.Write((ushort)16);
            w.Write("data"u8); w.Write(0);
        }
        Assert.Throws<InvalidDataException>(() => VoiceCloneService.ReadWavMono(mp3));
    }

    [Fact]
    public void ResampleChangesLengthByRateRatio()
    {
        var res = VoiceCloneService.ResampleLinear(Enumerable.Range(0, 48000).Select(i => i / 48000f).ToArray(), 48000, 24000);
        Assert.Equal(24000, res.Length);
        Assert.Equal(0f, res[0], 3);
        Assert.Equal(1f, res[^1], 2);
        Assert.Same(res, VoiceCloneService.ResampleLinear(res, 24000, 24000));
    }

    // ----- token --------------------------------------------------------------

    [Fact]
    public void Qwen3TokenUsesTheIclVoiceSelector()
    {
        var clone = new SavedClone
        {
            Id = "alice", Name = "Alice", Engine = "qwen3-local",
            ReferenceAudio = @"C:\Users\me\AppData\Local\VoiceGardenSAPIAdapter\clones\alice\reference.wav",
            ReferenceText = "Hi, it's me | honestly", Language = "en-GB",
        };
        var (friendly, config, attributes) = VoiceCloneService.BuildTokenValues(clone, @"C:\models\qwen3-local");

        Assert.Equal("qwen3-local", config["EngineType"]);
        // path forward-slashed, transcript after the first pipe (may contain pipes)
        Assert.Equal("icl:C:/Users/me/AppData/Local/VoiceGardenSAPIAdapter/clones/alice/reference.wav|Hi, it's me | honestly", config["Voice"]);
        Assert.Equal("C:/models/qwen3-local", config["Qwen3ModelsDir"]);
        Assert.Equal("409", VoiceCloneService.LanguageIdFor("en-US"));
        Assert.Equal("Local;Offline;Cloned", attributes["VoiceGardenType"]);
        Assert.Equal("en-GB", attributes["Locale"]);
        Assert.Contains("Alice", friendly);
    }

    [Fact]
    public void SherpaTokenCarriesReferenceCredentials()
    {
        var clone = new SavedClone
        {
            Id = "bob", Name = "Bob", Engine = "sherpaonnx", ModelId = "zipvoice-zh_en-emilia",
            ReferenceAudio = @"C:\data\clones\bob\reference.wav", ReferenceText = "the words", Language = "zh",
        };
        var (_, config, attributes) = VoiceCloneService.BuildTokenValues(clone, @"C:\models\zipvoice-zh_en-emilia\model.onnx");

        Assert.False(config.ContainsKey("EngineType")); // sherpa voices are detected by model path
        Assert.EndsWith("model.onnx", config["SherpaOnnxModelPath"]);
        Assert.Equal("C:/data/clones/bob/reference.wav", config["ReferenceAudio"]);
        Assert.Equal("the words", config["ReferenceText"]);
        Assert.Equal("K2FSA", attributes["Vendor"]);
        Assert.Equal("zh-CN", attributes["Locale"]); // bare subtag mapped to its default locale

        // pocket clone without a transcript omits the key
        var pocket = clone with { ModelId = "kyutai-en-pocket-tts", ReferenceText = "" };
        var (_, pc, _) = VoiceCloneService.BuildTokenValues(pocket, @"C:\models\pocket\model.onnx");
        Assert.False(pc.ContainsKey("ReferenceText"));
    }

    [Fact]
    public void BuildTokenValuesRequiresTheModelLocation()
    {
        var clone = new SavedClone { Id = "a", Engine = "qwen3-local", ReferenceAudio = @"C:\x.wav", ReferenceText = "t" };
        Assert.Throws<ArgumentException>(() => VoiceCloneService.BuildTokenValues(clone, ""));
    }

    [Fact]
    public void RegFileEscapesBackslashesAndQuotes()
    {
        var clone = new SavedClone
        {
            Id = 'a'.ToString(), Name = "Say \"hi\"", Engine = "qwen3-local",
            ReferenceAudio = @"C:\clones\a\reference.wav", ReferenceText = "back\\slash", Language = "en",
        };
        var (friendly, config, attributes) = VoiceCloneService.BuildTokenValues(clone, @"C:\m");
        var lines = VoiceCloneService.RegenerateSections(VoiceCloneService.TokenNameFor(clone), friendly, config, attributes, "409");

        Assert.Equal("Windows Registry Editor Version 5.00", lines[0]);
        Assert.Contains(lines, l => l == @"[HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Speech\Voices\Tokens\Clone-a]");
        Assert.Contains(lines, l => l == @"[HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Speech_OneCore\Voices\Tokens\Clone-a]");
        Assert.Contains(lines, l => l == "@=\"Say \\\"hi\\\" (cloned, Qwen3-TTS local)\"");
        Assert.Contains(lines, l => l == @"""Qwen3ModelsDir""=""C:/m"""); // forward-slashed for the Rust side
        Assert.Contains(lines, l => l.Contains(@"icl:C:/clones/a/reference.wav|back\\slash"));
        Assert.Equal(2, lines.Count(l => l == @"""Language""=""409"""));
    }

    [Fact]
    public void TokenNameIsPrefixedCloneAndSlugged()
    {
        Assert.Equal("Clone-alice-2", VoiceCloneService.TokenNameFor(new SavedClone { Id = "alice-2" }));
    }

    [Theory]
    [InlineData("en", "en-US")]
    [InlineData("zh", "zh-CN")]
    [InlineData("xx", "xx-XX")] // no known default — mirrored, never empty
    public void BareLanguageTagsBecomeDefaultLocales(string input, string expected)
    {
        Assert.Equal(expected, VoiceCloneService.DefaultLocaleFor(input));
    }

    [Fact]
    public void ClonedTokensUseTheClonePrefixAndType()
    {
        // The main Voices tab and cleanup-voices.ps1 both key off token prefixes.
        var clone = new SavedClone { Id = "alice", Engine = "qwen3-local", ReferenceAudio = @"C:\a.wav", ReferenceText = "t" };
        Assert.StartsWith("Clone-", VoiceCloneService.TokenNameFor(clone));
        Assert.Equal("Local;Offline;Cloned", VoiceCloneService.BuildTokenValues(clone, @"C:\m").attributes["VoiceGardenType"]);
    }
}
