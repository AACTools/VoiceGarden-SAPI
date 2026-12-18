using RustTtsWrapper;

namespace VoiceGarden.UI.Services;

/// <summary>
/// Local engines that rust-tts-wrapper catalogues itself (wrapper 1.21+):
/// the wrapper lists their models, downloads and verifies them, keeps them
/// in its own model directory and reports the voices of the installed ones.
/// VoiceGarden adds no model files, URLs or engine names of its own here —
/// the wrapper's engine setups and model catalogue are the single source.
/// (LocalEngineService.cs has the engines whose GGUFs VoiceGarden downloads.)
///
/// An installed voice is promoted with just EngineType + ModelId; the adapter
/// opens it with tts_create_for_model, so the wrapper resolves every path.
///
/// Some catalogue models are "gated": the wrapper downloads them only when
/// the process carries a token the user supplies (it reads HF_TOKEN, or
/// HUGGING_FACE_HUB_TOKEN, from the environment). The app stores that token
/// as the engine's optional credential and lends it to the wrapper for the
/// one call that needs it; a promoted voice never contains it.
///
/// Nothing here hides a failure: when the wrapper cannot answer, the caller
/// gets the exception (EngineDefinition.AvailableLocalEngines turns it into
/// text the app shows) rather than an engine that quietly went missing.
/// </summary>
public static partial class LocalEngineService
{
    private static readonly Lazy<Dictionary<string, TtsEngineSetup>> WrapperSetups = new(() =>
        TtsClient.GetEngineSetups()
            .Where(setup => !string.IsNullOrEmpty(setup.Id))
            .GroupBy(setup => setup.Id, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(group => group.Key, group => group.First(), StringComparer.OrdinalIgnoreCase));

    /// <summary>
    /// Why the wrapper's engine setups could not be read, when they could not.
    /// Empty when they could.
    /// </summary>
    public static string WrapperSetupProblem { get; private set; } = "";

    /// <summary>
    /// True when the wrapper's engine setups were read. False, with
    /// <see cref="WrapperSetupProblem"/> saying why, when they were not —
    /// callers then fall back to what they know without the wrapper.
    /// </summary>
    public static bool HasWrapperSetups
    {
        get
        {
            if (WrapperSetupProblem.Length > 0) return false;
            try
            {
                WrapperSetupProblem = WrapperSetups.Value.Count == 0 ? "The speech runtime lists no engines." : "";
            }
            catch (Exception ex)
            {
                WrapperSetupProblem = ex.Message;
            }
            return WrapperSetupProblem.Length == 0;
        }
    }

    /// <summary>
    /// The wrapper reports the engine as working without internet, i.e. as a
    /// local engine (engine setup capabilities.requiresInternet). This is
    /// what keeps engines whose "credentials" are really model paths out of
    /// the cloud-engine lists.
    /// </summary>
    public static bool IsOfflineEngine(string engineId)
    {
        try
        {
            return WrapperSetups.Value.TryGetValue(engineId, out var setup) && !setup.Capabilities.RequiresInternet;
        }
        catch (Exception)
        {
            return false; // HasWrapperSetups reports the failure; without it nothing is "offline"
        }
    }

    /// <summary>
    /// Engines the runtime may list, that VoiceGarden does not offer at all —
    /// not here, not as cloud engines. floravox: not supported; the adapter
    /// refuses its tokens by name.
    /// </summary>
    public static readonly HashSet<string> UnsupportedEngines = new(StringComparer.OrdinalIgnoreCase)
    {
        "floravox",
    };

    /// <summary>
    /// An engine the runtime catalogues, that VoiceGarden manages another
    /// way and so does not list through the wrapper's catalogue:
    /// sherpaonnx has VoiceGarden's own model catalogue, download folder and
    /// Voices flow (SherpaModelService) — a second listing of it here would
    /// promote voices that do not point at VoiceGarden's model folder.
    /// </summary>
    private static readonly HashSet<string> ManagedElsewhere = new(StringComparer.OrdinalIgnoreCase)
    {
        "sherpaonnx",
    };

    /// <summary>True for an engine VoiceGarden does not offer (see <see cref="UnsupportedEngines"/>).</summary>
    public static bool IsUnsupported(string engineId) => UnsupportedEngines.Contains(engineId);

    /// <summary>Engine name without the wrapper's parenthetical tagline: "Phonon TTS (tiny, streaming-first, on-device)" → "Phonon TTS".</summary>
    public static string ShortEngineName(string? wrapperName)
    {
        var name = wrapperName ?? "";
        var tagline = name.IndexOf(" (", StringComparison.Ordinal);
        return (tagline > 0 ? name[..tagline] : name).Trim();
    }

    /// <summary>
    /// Whether the catalogue marks a model as gated: not installable unless
    /// the user supplies a token (its availability is "blocked" and the
    /// reason starts with "gated").
    /// </summary>
    public static bool IsGated(string? availability, string? reason) =>
        string.Equals(availability, "blocked", StringComparison.OrdinalIgnoreCase)
        && reason?.StartsWith("gated", StringComparison.OrdinalIgnoreCase) == true;

    /// <summary>Whether the catalogue blocks a model for any reason (it cannot be downloaded as things stand).</summary>
    public static bool IsBlocked(string? availability) =>
        string.Equals(availability, "blocked", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Whether a catalogue model is listed. The wrapper flags the models it
    /// does not stand behind as experimental, and blocks the ones it will
    /// not download. Such a model is listed only when the user already has
    /// it, or when it is one of the gated models and a token is available
    /// (<paramref name="includeGated"/>) — and the runtime has the model's
    /// files pinned, without which no token is enough.
    /// </summary>
    public static bool IsOffered(LocalModel model, bool includeGated = false) =>
        !string.IsNullOrEmpty(model.Id)
        && (model.Installed
            || (!model.Experimental && !model.Blocked)
            || (includeGated && model.Gated && model.FilesKnown));

    /// <summary>
    /// Whether a licence forbids commercial use, by its identifier: the
    /// Creative Commons "NC" variants (CC-BY-NC-4.0, CC-BY-NC-SA-4.0, …).
    /// </summary>
    public static bool IsNonCommercialLicense(string? license) =>
        license?.Contains("-NC", StringComparison.OrdinalIgnoreCase) == true;

    /// <summary>First language code the wrapper lists for a model or voice (e.g. "en"), or <paramref name="fallback"/>.</summary>
    public static string FirstLanguage(IEnumerable<(string, string)>? languages, string fallback) =>
        languages?.Select(language => language.Item1).FirstOrDefault(code => !string.IsNullOrEmpty(code)) ?? fallback;

    /// <summary>
    /// Voice rows for one listed model: the voices the wrapper reports once
    /// the model is installed, or a single row for the model's default voice
    /// (empty id) until then.
    /// </summary>
    public static IReadOnlyList<EngineVoice> VoicesFor(LocalModel model, IReadOnlyList<WrapperVoice> installed)
    {
        // A voice the wrapper lists without a language takes the model's.
        string LanguageOf(string voiceLanguage) => voiceLanguage.Length > 0 ? voiceLanguage : model.Language;

        if (installed.Count == 0)
            return new[] { new EngineVoice("", model.Language, model.Name) { ModelId = model.Id } };
        if (installed.Count == 1)
        {
            var only = installed[0];
            return new[] { new EngineVoice(only.Id, LanguageOf(only.Language), model.Name) { ModelId = model.Id } };
        }
        return installed
            .Select(v => new EngineVoice(v.Id, LanguageOf(v.Language),
                v.Name == model.Name ? $"{model.Name} ({v.Id})" : $"{model.Name} — {v.Name}") { ModelId = model.Id })
            .ToArray();
    }

    /// <summary>
    /// Read a wrapper-catalogued engine from the wrapper: its listed models
    /// and the voices of the installed ones. Null when the engine is not
    /// managed this way — online; needing no setup (sherpaonnx, Edge); in
    /// <see cref="NotCataloguedHere"/> or hand-downloaded here (Qwen3-TTS,
    /// OmniVoice); or offering no model. Throws when the wrapper cannot
    /// answer; callers show that rather than list the engine as missing.
    /// </summary>
    public static LocalEngine? FromWrapper(string engineId, bool includeGated = false)
    {
        if (Find(engineId) != null || ManagedElsewhere.Contains(engineId) || IsUnsupported(engineId)) return null;
        if (!WrapperSetups.Value.TryGetValue(engineId, out var setup)) return null;
        if (setup.Capabilities.RequiresInternet || !setup.NeedsCredentials) return null;

        var catalogue = TtsClient.GetLocalModels(engineId).Select(ToLocalModel).ToList();
        var offered = catalogue.Where(model => IsOffered(model, includeGated)).ToList();

        // What a token would unlock: the gated models the user does not have
        // yet whose files the runtime has pinned. (Of the others it says so
        // only by stating no file size; they are not offered, and not counted.)
        var locked = catalogue.Where(model => model.Gated && !model.Installed && model.FilesKnown).ToList();
        if (offered.Count == 0 && locked.Count == 0) return null;

        // The slower half of the read (the wrapper looks at every installed
        // model of every engine), so only once there is something to show.
        var installedVoices = TtsClient.GetInstalledVoices();
        var modelsDir = TtsClient.GetModelsDir(engineId) ?? "";

        var name = ShortEngineName(setup.Name);
        var voices = new List<EngineVoice>();
        foreach (var model in offered)
        {
            var reported = installedVoices
                .Where(v => string.Equals(v.Engine, engineId, StringComparison.OrdinalIgnoreCase)
                         && string.Equals(v.Model, model.Id, StringComparison.OrdinalIgnoreCase))
                .Select(v => new WrapperVoice(v.Voice ?? "", v.Name ?? "", FirstLanguage(v.Languages, model.Language)))
                .ToList();
            voices.AddRange(VoicesFor(model, reported));
        }

        return new LocalEngine(engineId, name, name, Array.Empty<string>(), "", null, voices.ToArray())
        {
            Models = offered,
            ModelsDir = modelsDir,
            GatedModelCount = locked.Count,
            GatedLicenses = locked.Select(model => model.License).Where(license => license.Length > 0)
                .Distinct(StringComparer.OrdinalIgnoreCase).ToList(),
            SupportsRate = setup.Capabilities.SupportsRate,
            SupportsPitch = setup.Capabilities.SupportsPitch,
        };
    }

    private static LocalModel ToLocalModel(TtsLocalModel model) => new(
        model.Id ?? "",
        model.Name ?? "",
        FirstLanguage(model.Languages, ""),
        model.SampleRate,
        model.FileSizeMb,
        model.License ?? "",
        model.Experimental)
    {
        Installed = model.Installed,
        Gated = IsGated(model.Availability, model.Reason),
        Blocked = IsBlocked(model.Availability),
    };

    /// <summary>
    /// The token for an engine's gated models, as the user entered it in the
    /// app — kept under "<Engine>VoiceKey" like the cloud engines' keys — or
    /// failing that, one already in this process's environment, under either
    /// of the two names the runtime reads.
    /// </summary>
    public static string? GatedModelsToken(string engineId)
    {
        var stored = RegistryService.GetString(RegistryService.VoiceKeyName(engineId));
        if (!string.IsNullOrWhiteSpace(stored)) return stored;
        foreach (var name in HuggingFaceToken.EnvironmentVariables)
        {
            var fromEnvironment = Environment.GetEnvironmentVariable(name);
            if (!string.IsNullOrWhiteSpace(fromEnvironment)) return fromEnvironment;
        }
        return null;
    }

    /// <summary>The engine has gated models and the user has supplied a token for them.</summary>
    public static bool HasGatedModelsAccess(LocalEngine engine) =>
        HasGatedModelsAccess(engine, GatedModelsToken(engine.EngineId));

    /// <summary>The same, with the token already looked up — so the rule can be tested without one.</summary>
    public static bool HasGatedModelsAccess(LocalEngine engine, string? token) =>
        engine.GatedModelCount > 0 && !string.IsNullOrWhiteSpace(token);

    /// <summary>
    /// How many of the engine's voices are held back for want of a token —
    /// 0 when the user has supplied one, or has every gated model already.
    /// </summary>
    public static int GatedModelsMissingToken(LocalEngine engine) =>
        GatedModelsMissingToken(engine, GatedModelsToken(engine.EngineId));

    /// <summary>The same, with the token already looked up.</summary>
    public static int GatedModelsMissingToken(LocalEngine engine, string? token) =>
        HasGatedModelsAccess(engine, token) ? 0 : engine.GatedModelCount;

    /// <summary>
    /// Install one model through the wrapper's catalogue (download + verify).
    /// One install per engine at a time, as for the hand-downloaded engines.
    /// A gated model takes the user's token for this call only.
    /// </summary>
    public static async Task DownloadModelAsync(LocalEngine engine, LocalModel model,
        IProgress<(int percent, string status)>? progress = null,
        CancellationToken cancellationToken = default,
        string? gatedToken = null)
    {
        if (model.Gated && string.IsNullOrWhiteSpace(gatedToken))
        {
            // Not retried and not worked around: the wrapper would refuse it.
            throw new InvalidOperationException(
                $"{engine.DisplayName}: '{model.Id}' is gated on Hugging Face. Enter a token on the Credentials tab.");
        }

        // Created before the first await, so reports marshal back to the caller's context.
        var wrapperProgress = new Progress<(double fraction, string stage)>(p =>
            progress?.Report(((int)Math.Clamp(Math.Round(p.fraction * 100), 0, 100), p.stage)));

        var gate = DownloadGate(engine.EngineId);
        if (!await gate.WaitAsync(0, cancellationToken))
            throw new InvalidOperationException($"{engine.EngineId}: download already in progress");
        try
        {
            using var _ = model.Gated ? HuggingFaceToken.LendToRuntime(gatedToken!) : null;
            await TtsClient.InstallModelAsync(engine.EngineId, model.Id, wrapperProgress, cancellationToken);
            // The voice rows were built from this snapshot: follow the
            // install, or "Install" would answer "download the model first".
            model.Installed = true;
        }
        finally
        {
            gate.Release();
        }
    }
}
