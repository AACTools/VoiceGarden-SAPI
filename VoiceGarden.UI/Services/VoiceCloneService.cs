using System.Text;
using System.Text.Json;

namespace VoiceGarden.UI.Services;

/// <summary>
/// One saved cloned voice. Stored in clones.json; the reference audio is
/// copied (and normalised to 24 kHz mono PCM16) into the clone's own
/// folder so the original file can move or vanish.
/// </summary>
public sealed record SavedClone
{
    /// <summary>Lowercase slug (`alice`) — also the SAPI token suffix.</summary>
    public string Id { get; init; } = "";
    /// <summary>Display name as the user typed it.</summary>
    public string Name { get; init; } = "";
    /// <summary>`qwen3-local` (in-context cloning) or `sherpaonnx` (pocket / zipvoice zero-shot).</summary>
    public string Engine { get; init; } = "";
    /// <summary>Sherpa registry id of the zero-shot model (`kyutai-en-pocket-tts`, `zipvoice-…`); empty for qwen3.</summary>
    public string ModelId { get; init; } = "";
    /// <summary>Normalised reference WAV inside the clone folder.</summary>
    public string ReferenceAudio { get; init; } = "";
    /// <summary>Exact transcript of the reference. Required for qwen3 ICL and zipvoice.</summary>
    public string ReferenceText { get; init; } = "";
    /// <summary>BCP-47 language the clone speaks.</summary>
    public string Language { get; init; } = "en";
}

/// <summary>
/// Voice cloning for SAPI (rust-tts-wrapper 1.17+):
/// <list type="bullet">
/// <item><c>qwen3-local</c> — in-context cloning: the voice selector
/// <c>icl:&lt;wav&gt;|&lt;transcript&gt;</c> clones accent and prosody, not
/// just timbre. Reached through the ordinary <c>Voice</c> token value, so
/// no adapter changes were needed.</item>
/// <item><c>sherpaonnx</c> pocket-tts / zipvoice — zero-shot cloning via the
/// <c>referenceAudio</c> (+ <c>referenceText</c>) credentials, the same route
/// VoiceGarden-SPD uses.</item>
/// </list>
/// Mirrors the VoiceGarden-AVSynth / SPD clone stores: clones live in a
/// JSON file and become SAPI voices when promoted.
/// OmniVoice cloning is NOT reachable through the wrapper's C ABI yet
/// (its reference is a Rust-only setter).
/// </summary>
public static partial class VoiceCloneService
{
    public const string Qwen3Engine = "qwen3-local";
    public const string SherpaEngine = "sherpaonnx";

    public static readonly string ClonesRoot = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "VoiceGardenSAPIAdapter", "clones");

    public static string StorePath => Path.Combine(ClonesRoot, "clones.json");

    /// <summary>Reference clips are normalised to this (qwen3, pocket and zipvoice native rate).</summary>
    public const int ReferenceSampleRate = 24000;

    // ----- engines -------------------------------------------------------------

    /// <summary>Zero-shot model families of the sherpa-onnx engine (by catalog model_type).</summary>
    public static readonly string[] SherpaZeroShotFamilies = { "pocket", "zipvoice" };

    public static bool IsQwen3(SavedClone clone) => clone.Engine == Qwen3Engine;

    /// <summary>Qwen3 in-context cloning and ZipVoice need the exact transcript; pocket-tts does not.</summary>
    public static bool RequiresTranscript(string engine, string modelId = "") =>
        engine == Qwen3Engine
        || modelId.Contains("zipvoice", StringComparison.OrdinalIgnoreCase);

    /// <summary>A cloning-capable engine/model the user can pick.</summary>
    public sealed record CloneTarget(string Engine, string ModelId, string DisplayName, bool RequiresTranscript)
    {
        public string SetupHint { get; init; } = "";
        public Func<IProgress<(int, string)>, Task>? Download { get; init; }
        public bool IsReady => SetupHint.Length == 0;
    }

    // AvailableTargetsAsync / ResolveEngineModelPath / Unpromote live in
    // VoiceCloneService.Catalog.cs (they touch the sherpa catalog and the
    // promotion service; this file stays linkable from the test project).

    // ----- store ---------------------------------------------------------------

    private sealed record Store
    {
        public List<SavedClone> Clones { get; init; } = new();
    }

    private static readonly JsonSerializerOptions s_json = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true,
    };

    /// <summary>Load the store. Missing or corrupt file → empty (the UI must always start).</summary>
    public static List<SavedClone> Load(string? storePath = null)
    {
        var path = storePath ?? StorePath;
        try
        {
            if (!File.Exists(path)) return new List<SavedClone>();
            var store = JsonSerializer.Deserialize<Store>(File.ReadAllText(path), s_json);
            return store?.Clones ?? new List<SavedClone>();
        }
        catch (JsonException)
        {
            return new List<SavedClone>();
        }
    }

    /// <summary>Persist the store (pretty-printed; parent directories created).</summary>
    public static void Save(IEnumerable<SavedClone> clones, string? storePath = null)
    {
        var path = storePath ?? StorePath;
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var json = JsonSerializer.Serialize(new Store { Clones = clones.ToList() }, s_json);
        File.WriteAllText(path, json + Environment.NewLine);
    }

    public static string TokenNameFor(SavedClone clone) => $"Clone-{Slugify(clone.Id)}";

    /// <summary>Token id: lowercase letters, digits and dashes (the SPD rule).</summary>
    public static string Slugify(string name)
    {
        var sb = new StringBuilder(name.Length);
        foreach (var ch in name.Trim().ToLowerInvariant())
        {
            if (char.IsAsciiLetterOrDigit(ch)) sb.Append(ch);
            else if (ch is '-' or '_' or ' ') sb.Append('-');
        }
        return sb.ToString().Trim('-');
    }

    /// <summary>Human-readable problems with a prospective clone (empty = valid).</summary>
    public static List<string> Validate(string name, CloneTarget target, string referenceWavPath,
        string transcript, IEnumerable<SavedClone> existing)
    {
        var problems = new List<string>();
        var slug = Slugify(name);
        if (slug.Length == 0)
            problems.Add("Give the voice a name (letters, digits and dashes).");
        else if (existing.Any(c => Slugify(c.Id) == slug))
            problems.Add($"A cloned voice called '{slug}' already exists.");

        if (string.IsNullOrWhiteSpace(referenceWavPath) || !File.Exists(referenceWavPath))
            problems.Add("Choose a reference recording (a .wav file).");
        if (target.RequiresTranscript && string.IsNullOrWhiteSpace(transcript))
            problems.Add(target.Engine == Qwen3Engine
                ? "Qwen3 in-context cloning needs the transcript (the exact words in the recording) - it is what preserves accent and prosody."
                : "ZipVoice needs the transcript (the exact words in the recording).");
        return problems;
    }

    /// <summary>
    /// Create a clone: normalise + copy the reference clip into the clone's
    /// folder and add it to the store. Throws <see cref="InvalidDataException"/>
    /// when the WAV cannot be read as PCM.
    /// </summary>
    public static SavedClone Create(string name, CloneTarget target, string referenceWavPath,
        string transcript, string language = "en", string? storePath = null, string? clonesRoot = null)
    {
        var id = Slugify(name);
        var dir = Path.Combine(clonesRoot ?? ClonesRoot, id);
        Directory.CreateDirectory(dir);
        var reference = Path.Combine(dir, "reference.wav");
        NormaliseWav(referenceWavPath, reference);

        var clone = new SavedClone
        {
            Id = id,
            Name = name.Trim(),
            Engine = target.Engine,
            ModelId = target.ModelId,
            ReferenceAudio = reference,
            ReferenceText = transcript.Trim(),
            Language = string.IsNullOrWhiteSpace(language) ? "en" : language.Trim(),
        };
        var clones = Load(storePath);
        clones.RemoveAll(c => string.Equals(c.Id, clone.Id, StringComparison.OrdinalIgnoreCase));
        clones.Add(clone);
        Save(clones, storePath);
        return clone;
    }

    /// <summary>Remove a clone from the store and delete its folder.</summary>
    public static void Delete(SavedClone clone, string? storePath = null)
    {
        Save(Load(storePath).Where(c => !string.Equals(c.Id, clone.Id, StringComparison.OrdinalIgnoreCase)), storePath);
        var dir = Path.GetDirectoryName(clone.ReferenceAudio);
        if (!string.IsNullOrEmpty(dir)
            && dir.StartsWith(Path.Combine(ClonesRoot), StringComparison.OrdinalIgnoreCase)
            && Directory.Exists(dir))
        {
            try { Directory.Delete(dir, recursive: true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
    }

    // ----- token ---------------------------------------------------------------

    /// <summary>
    /// Pure mapping used when writing the token — unit-testable.
    /// <paramref name="engineModelPath"/> is the engine's model location the
    /// clone builds on: the qwen3 models directory, or the zero-shot model's
    /// <c>model.onnx</c> for sherpa voices.
    /// </summary>
    public static (string friendlyName, Dictionary<string, string> config, Dictionary<string, string> attributes)
        BuildTokenValues(SavedClone clone, string engineModelPath)
    {
        if (string.IsNullOrWhiteSpace(engineModelPath))
            throw new ArgumentException("The engine's model location is required.", nameof(engineModelPath));

        var config = new Dictionary<string, string>();
        string vendor;
        string engineLabel;

        if (IsQwen3(clone))
        {
            // The wrapper's ICL voice selector: split on the first '|', so the
            // transcript may itself contain pipes. Forward slashes keep the
            // JSON valid on the way to the Rust side.
            config["EngineType"] = Qwen3Engine;
            config["Voice"] = $"icl:{ForwardSlash(clone.ReferenceAudio)}|{clone.ReferenceText}";
            config["Qwen3ModelsDir"] = ForwardSlash(engineModelPath);
            vendor = "Qwen";
            engineLabel = "Qwen3-TTS local";
        }
        else
        {
            // Sherpa voices are detected by SherpaOnnxModelPath (no EngineType);
            // the adapter adds referenceAudio / referenceText to the engine
            // credentials from these values.
            config["SherpaOnnxModelPath"] = engineModelPath;
            config["ReferenceAudio"] = ForwardSlash(clone.ReferenceAudio);
            if (!string.IsNullOrWhiteSpace(clone.ReferenceText))
                config["ReferenceText"] = clone.ReferenceText;
            vendor = "K2FSA";
            engineLabel = "Sherpa zero-shot";
        }

        // Bare subtags become a sensible default locale (en → en-US); a
        // language without a known default gets <lang>-<LANG>.
        var locale = clone.Language.Contains('-')
            ? clone.Language
            : DefaultLocaleFor(clone.Language);
        var attributes = new Dictionary<string, string>
        {
            ["Name"] = clone.Name,
            ["Gender"] = "Neutral",
            ["Age"] = "Adult",
            ["Locale"] = locale,
            ["Vendor"] = vendor,
            ["VoiceGardenType"] = "Local;Offline;Cloned",
        };
        var friendly = $"{clone.Name} (cloned, {engineLabel})";
        return (friendly, config, attributes);
    }

    /// <summary>Test seam for the default-locale table.</summary>
    internal static string DefaultLocaleFor(string bcp47)
    {
        var lang = bcp47.Trim();
        if (lang.Length == 0) return "en-US";
        return lang.ToLowerInvariant() switch
        {
            "en" => "en-US",
            "zh" => "zh-CN",
            "ja" => "ja-JP",
            "ko" => "ko-KR",
            "de" => "de-DE",
            "fr" => "fr-FR",
            "ru" => "ru-RU",
            "es" => "es-ES",
            "it" => "it-IT",
            "pt" => "pt-BR",
            "ar" => "ar-SA",
            "hi" => "hi-IN",
            "nl" => "nl-NL",
            "pl" => "pl-PL",
            "tr" => "tr-TR",
            _ => $"{lang}-{lang.ToUpperInvariant()}",
        };
    }

    private static string ForwardSlash(string path) => path.Replace('\\', '/');

    /// <summary>Language id for the SAPI Language attribute (en-US → 409); 409 when unresolvable.</summary>
    public static string LanguageIdFor(string locale) =>
        SapiLanguage.TryResolve(locale, out _, out var langId) ? langId : "409";

    // ----- promotion ----------------------------------------------------------

    private const string TtsEngineClsid = "{013AB33B-AD1A-401C-8BEE-F6E2B046A94E}";
    private static readonly string s_tokensRoot = @"SOFTWARE\Microsoft\Speech\Voices\Tokens";
    private static readonly string s_oneCoreRoot = @"SOFTWARE\Microsoft\Speech_OneCore\Voices\Tokens";

    /// <summary>True when the clone's SAPI token exists (reads HKLM; no elevation needed).</summary>
    public static bool IsPromoted(SavedClone clone)
    {
        using var key = Microsoft.Win32.Registry.LocalMachine.OpenSubKey($@"{s_tokensRoot}\{TokenNameFor(clone)}");
        return key != null;
    }

    /// <summary>Direct HKLM write (works when elevated); false otherwise.</summary>
    public static bool Promote(SavedClone clone, string engineModelPath)
    {
        try
        {
            var tokenName = TokenNameFor(clone);
            var (friendly, config, attributes) = BuildTokenValues(clone, engineModelPath);
            WriteToken(s_tokensRoot, tokenName, friendly, config, attributes);
            WriteToken(s_oneCoreRoot, tokenName, friendly, config, attributes);
            return true;
        }
        catch (UnauthorizedAccessException) { return false; }
        catch (System.Security.SecurityException) { return false; }
    }

    /// <summary>
    /// Promote with UAC fallback: direct write when elevated, else a generated
    /// .reg imported via reg.exe. 0 = ok, -3 = model missing, -2 = UAC
    /// cancelled, other = failure. (The model-resolving overload lives in
    /// VoiceCloneService.Catalog.cs.)
    /// </summary>
    public static int PromoteElevated(SavedClone clone, string? engineModelPath)
    {
        if (string.IsNullOrEmpty(engineModelPath)) return -3;
        if (Promote(clone, engineModelPath)) return 0;

        var tokenName = TokenNameFor(clone);
        var (friendly, config, attributes) = BuildTokenValues(clone, engineModelPath);
        var lines = RegenerateSections(tokenName, friendly, config, attributes, LanguageIdFor(attributes["Locale"]));

        var regDir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
            "VoiceGardenSAPIAdapter");
        Directory.CreateDirectory(regDir);
        var regPath = Path.Combine(regDir, "promote_clone.reg");
        File.WriteAllLines(regPath, lines, System.Text.Encoding.Unicode); // regedit's own encoding: reg.exe reads BOM-less UTF-8 as ANSI

        try
        {
            var psi = new System.Diagnostics.ProcessStartInfo("reg.exe", $"import \"{regPath}\"")
            {
                Verb = "runas",
                UseShellExecute = true,
                WindowStyle = System.Diagnostics.ProcessWindowStyle.Hidden,
                CreateNoWindow = true,
            };
            var p = System.Diagnostics.Process.Start(psi);
            p?.WaitForExit(60000);
            return p?.ExitCode ?? -1;
        }
        catch (System.ComponentModel.Win32Exception ex) when (ex.NativeErrorCode == 1223)
        {
            return -2; // UAC cancelled
        }
        finally
        {
            try { File.Delete(regPath); } catch { }
        }
    }

    /// <summary>Build the .reg body for a clone token (both roots). Unit-testable.</summary>
    public static List<string> RegenerateSections(string tokenName, string friendly,
        Dictionary<string, string> config, Dictionary<string, string> attributes, string langId)
    {
        var lines = new List<string> { "Windows Registry Editor Version 5.00", "" };
        foreach (var root in new[] { s_tokensRoot, s_oneCoreRoot })
        {
            lines.Add($"[HKEY_LOCAL_MACHINE\\{root}\\{tokenName}]");
            lines.Add($"@=\"{RegEscape(friendly)}\"");
            lines.Add($"\"CLSID\"=\"{TtsEngineClsid}\"");
            lines.Add("");
            lines.Add($"[HKEY_LOCAL_MACHINE\\{root}\\{tokenName}\\VoiceGardenConfig]");
            foreach (var (key, value) in config)
                lines.Add($"\"{key}\"=\"{RegEscape(value)}\"");
            lines.Add("");
            lines.Add($"[HKEY_LOCAL_MACHINE\\{root}\\{tokenName}\\Attributes]");
            foreach (var (key, value) in attributes)
                lines.Add($"\"{key}\"=\"{RegEscape(value)}\"");
            lines.Add($"\"Language\"=\"{langId}\"");
            lines.Add("");
        }
        return lines;
    }

    private static void WriteToken(string root, string tokenName, string friendlyName,
        Dictionary<string, string> config, Dictionary<string, string> attributes)
    {
        using var token = Microsoft.Win32.Registry.LocalMachine.CreateSubKey($@"{root}\{tokenName}", writable: true)
            ?? throw new InvalidOperationException("Cannot create HKLM token");
        token.SetValue("", friendlyName, Microsoft.Win32.RegistryValueKind.String);
        token.SetValue("CLSID", TtsEngineClsid, Microsoft.Win32.RegistryValueKind.String);

        using var cfg = token.CreateSubKey("VoiceGardenConfig");
        foreach (var (key, value) in config) cfg.SetValue(key, value, Microsoft.Win32.RegistryValueKind.String);

        using var attrs = token.CreateSubKey("Attributes");
        foreach (var (key, value) in attributes) attrs.SetValue(key, value, Microsoft.Win32.RegistryValueKind.String);
        attrs.SetValue("Language", LanguageIdFor(attributes["Locale"]), Microsoft.Win32.RegistryValueKind.String);
    }

    private static string RegEscape(string value) =>
        value.Replace("\\", "\\\\").Replace("\"", "\\\"");

    // ----- WAV normalisation ---------------------------------------------------

    /// <summary>
    /// Decode a RIFF/WAVE file and write it back as 24 kHz mono 16-bit PCM
    /// (linear resampling; channels averaged). Every cloning engine takes this.
    /// </summary>
    public static void NormaliseWav(string source, string destination)
    {
        var (samples, rate) = ReadWavMono(source);
        if (samples.Length == 0) throw new InvalidDataException("The reference recording is empty.");
        var resampled = rate == ReferenceSampleRate ? samples : ResampleLinear(samples, rate, ReferenceSampleRate);
        WriteWav16(destination, resampled, ReferenceSampleRate);
    }

    /// <summary>Read a PCM / IEEE-float WAV (8/16/24/32-bit int, 32/64-bit float; plain or EXTENSIBLE) as mono f32.</summary>
    public static (float[] samples, int sampleRate) ReadWavMono(string path)
    {
        using var reader = new BinaryReader(File.OpenRead(path));
        Span<byte> riff = stackalloc byte[4];
        if (reader.Read(riff) != 4 || !riff.SequenceEqual("RIFF"u8))
            throw new InvalidDataException("Not a WAV file (RIFF header missing).");
        reader.ReadUInt32(); // chunk size
        Span<byte> wave = stackalloc byte[4];
        if (reader.Read(wave) != 4 || !wave.SequenceEqual("WAVE"u8))
            throw new InvalidDataException("Not a WAV file (WAVE signature missing).");

        int channels = 1, sampleRate = ReferenceSampleRate, bits = 16;
        byte[]? data = null;
        bool floatFormat = false;
        Span<byte> id = stackalloc byte[4];
        while (reader.BaseStream.Position + 8 <= reader.BaseStream.Length)
        {
            if (reader.Read(id) != 4) break;
            var size = reader.ReadUInt32();
            var chunkEnd = reader.BaseStream.Position + size;
            if (id.SequenceEqual("fmt "u8))
            {
                var format = reader.ReadUInt16();
                channels = reader.ReadUInt16();
                sampleRate = (int)reader.ReadUInt32();
                reader.ReadUInt32(); // byte rate
                reader.ReadUInt16(); // block align
                bits = reader.ReadUInt16();
                if (format == 0xFFFE)
                {
                    // WAVE_FORMAT_EXTENSIBLE: cbSize, validBits, channelMask,
                    // then the SubFormat GUID whose first ushort is the real
                    // format code (1 = PCM, 3 = IEEE float).
                    reader.ReadUInt16(); // cbSize
                    reader.ReadUInt16(); // valid bits per sample
                    reader.ReadUInt32(); // channel mask
                    format = reader.ReadUInt16();
                    reader.BaseStream.Seek(14, SeekOrigin.Current); // rest of the GUID
                }
                if (format != 1 && format != 3)
                    throw new InvalidDataException($"Unsupported WAV format tag {format} — export the recording as PCM.");
                floatFormat = format == 3;
            }
            else if (id.SequenceEqual("data"u8))
            {
                var remaining = reader.BaseStream.Length - reader.BaseStream.Position;
                var len = (int)Math.Min(size, remaining);
                data = reader.ReadBytes(len);
            }
            reader.BaseStream.Position = chunkEnd + (size & 1); // chunks are word-aligned
        }
        if (data == null) throw new InvalidDataException("The WAV file has no audio data chunk.");
        if (channels < 1) throw new InvalidDataException("The WAV file has no channels.");

        int bytesPerSample = bits / 8;
        int frames = data.Length / (bytesPerSample * channels);
        var mono = new float[frames];
        for (int f = 0; f < frames; f++)
        {
            double acc = 0;
            int offset = f * bytesPerSample * channels;
            for (int c = 0; c < channels; c++)
                acc += ReadSample(data, offset + c * bytesPerSample, bits, floatFormat);
            mono[f] = (float)(acc / channels);
        }
        return (mono, sampleRate);
    }

    private static float ReadSample(byte[] data, int offset, int bits, bool floatFormat) => (bits, floatFormat) switch
    {
        (8, false) => (data[offset] - 128) / 128f,
        (16, false) => BitConverter.ToInt16(data, offset) / 32768f,
        (24, false) => ReadInt24(data, offset) / 8388608f,
        (32, false) => BitConverter.ToInt32(data, offset) / 2147483648f,
        (32, true) => BitConverter.ToSingle(data, offset),
        (64, true) => (float)BitConverter.ToDouble(data, offset),
        _ => throw new InvalidDataException($"Unsupported WAV sample size ({bits}-bit)."),
    };

    private static int ReadInt24(byte[] data, int offset)
    {
        var value = data[offset] | (data[offset + 1] << 8) | (data[offset + 2] << 16);
        return (value & 0x800000) != 0 ? value - 0x1000000 : value;
    }

    /// <summary>Linear-interpolation resample (adequate for a voice reference).</summary>
    public static float[] ResampleLinear(float[] samples, int fromRate, int toRate)
    {
        if (samples.Length == 0 || fromRate == toRate || fromRate <= 0 || toRate <= 0) return samples;
        var outLen = (int)(samples.Length * (long)toRate / fromRate);
        var result = new float[Math.Max(1, outLen)];
        var step = (double)fromRate / toRate;
        for (int i = 0; i < result.Length; i++)
        {
            var pos = i * step;
            int i0 = Math.Min((int)pos, samples.Length - 1);
            int i1 = Math.Min(i0 + 1, samples.Length - 1);
            double t = pos - Math.Floor(pos);
            result[i] = (float)(samples[i0] * (1 - t) + samples[i1] * t);
        }
        return result;
    }

    public static void WriteWav16(string path, float[] samples, int sampleRate)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        using var writer = new BinaryWriter(File.Create(path));
        int dataLen = samples.Length * 2;
        writer.Write("RIFF"u8); writer.Write(36 + dataLen); writer.Write("WAVE"u8);
        writer.Write("fmt "u8); writer.Write(16); writer.Write((ushort)1); writer.Write((ushort)1);
        writer.Write(sampleRate); writer.Write(sampleRate * 2); writer.Write((ushort)2); writer.Write((ushort)16);
        writer.Write("data"u8); writer.Write(dataLen);
        foreach (var s in samples)
            writer.Write((short)(int)Math.Round(Math.Clamp(s, -1f, 1f) * 32767));
    }
}
