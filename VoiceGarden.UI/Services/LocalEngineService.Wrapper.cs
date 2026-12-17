using System.Diagnostics;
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
/// </summary>
public static partial class LocalEngineService
{
    private static readonly Lazy<Dictionary<string, TtsEngineSetup>> WrapperSetups = new(() =>
    {
        try
        {
            return TtsClient.GetEngineSetups()
                .Where(setup => !string.IsNullOrEmpty(setup.Id))
                .GroupBy(setup => setup.Id, StringComparer.OrdinalIgnoreCase)
                .ToDictionary(group => group.Key, group => group.First(), StringComparer.OrdinalIgnoreCase);
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"Engine setup discovery failed: {ex.Message}");
            return new Dictionary<string, TtsEngineSetup>(StringComparer.OrdinalIgnoreCase);
        }
    });

    /// <summary>False when the wrapper could not be asked about its engines.</summary>
    public static bool HasWrapperSetups => WrapperSetups.Value.Count > 0;

    /// <summary>
    /// The wrapper reports the engine as working without internet, i.e. as a
    /// local engine (engine setup capabilities.requiresInternet). This is
    /// what keeps engines whose "credentials" are really model paths out of
    /// the cloud-engine lists.
    /// </summary>
    public static bool IsOfflineEngine(string engineId) =>
        WrapperSetups.Value.TryGetValue(engineId, out var setup) && !setup.Capabilities.RequiresInternet;

    /// <summary>Engine name without the wrapper's parenthetical tagline: "Phonon TTS (tiny, streaming-first, on-device)" → "Phonon TTS".</summary>
    public static string ShortEngineName(string? wrapperName)
    {
        var name = wrapperName ?? "";
        var tagline = name.IndexOf(" (", StringComparison.Ordinal);
        return (tagline > 0 ? name[..tagline] : name).Trim();
    }

    /// <summary>
    /// Whether a catalogue model is offered. The wrapper flags the models it
    /// does not stand behind as experimental — for Phonon these are the 40m
    /// checkpoints, which are also CC-BY-NC (no commercial use).
    /// </summary>
    public static bool IsOffered(LocalModel model) =>
        !model.Experimental && !string.IsNullOrEmpty(model.Id);

    /// <summary>First language code the wrapper lists for a model or voice (e.g. "en"), or <paramref name="fallback"/>.</summary>
    public static string FirstLanguage(IEnumerable<(string, string)>? languages, string fallback) =>
        languages?.Select(language => language.Item1).FirstOrDefault(code => !string.IsNullOrEmpty(code)) ?? fallback;

    /// <summary>
    /// Voice rows for one offered model: the voices the wrapper reports once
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
    /// Read a wrapper-catalogued engine from the wrapper: its offered models
    /// and the voices of the installed ones. Null when the engine is not
    /// managed this way — online; needing no setup (sherpaonnx has its own
    /// catalogue in VoiceGarden); hand-downloaded here (Qwen3-TTS,
    /// OmniVoice); or offering no model.
    /// </summary>
    public static LocalEngine? FromWrapper(string engineId)
    {
        if (Find(engineId) != null) return null;
        if (!WrapperSetups.Value.TryGetValue(engineId, out var setup)) return null;
        if (setup.Capabilities.RequiresInternet || !setup.NeedsCredentials) return null;

        List<TtsLocalModel> models;
        List<TtsInstalledVoice> installedVoices;
        string modelsDir;
        try
        {
            models = TtsClient.GetLocalModels(engineId) ?? new();
            installedVoices = TtsClient.GetInstalledVoices() ?? new();
            modelsDir = TtsClient.GetModelsDir(engineId) ?? "";
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"Model catalogue for '{engineId}' failed: {ex.Message}");
            return null;
        }

        var offered = models.Select(ToLocalModel).Where(IsOffered).ToList();
        if (offered.Count == 0) return null;

        var name = ShortEngineName(setup.Name);
        var voices = new List<EngineVoice>();
        foreach (var model in offered)
        {
            var reported = installedVoices
                .Where(v => (v.Engine ?? "").Equals(engineId, StringComparison.OrdinalIgnoreCase)
                         && (v.Model ?? "").Equals(model.Id, StringComparison.OrdinalIgnoreCase))
                .Select(v => new WrapperVoice(v.Voice ?? "", v.Name ?? "", FirstLanguage(v.Languages, model.Language)))
                .ToList();
            voices.AddRange(VoicesFor(model, reported));
        }

        return new LocalEngine(engineId, name, name, Array.Empty<string>(), "", null, voices.ToArray())
        {
            Models = offered,
            ModelsDir = modelsDir,
        };
    }

    private static LocalModel ToLocalModel(TtsLocalModel model) => new(
        model.Id ?? "",
        model.Name ?? "",
        FirstLanguage(model.Languages, ""),
        model.SampleRate,
        model.FileSizeMb,
        model.License ?? "",
        model.Experimental) { Installed = model.Installed };

    /// <summary>
    /// Install one model through the wrapper's catalogue (download + verify).
    /// One install per engine at a time, as for the hand-downloaded engines.
    /// </summary>
    public static async Task DownloadModelAsync(LocalEngine engine, LocalModel model,
        IProgress<(int percent, string status)>? progress = null,
        CancellationToken cancellationToken = default)
    {
        // Created before the first await, so reports marshal back to the caller's context.
        var wrapperProgress = new Progress<(double fraction, string stage)>(p =>
            progress?.Report(((int)Math.Clamp(Math.Round(p.fraction * 100), 0, 100), p.stage)));

        var gate = DownloadGate(engine.EngineId);
        if (!await gate.WaitAsync(0, cancellationToken))
            throw new InvalidOperationException($"{engine.EngineId}: download already in progress");
        try
        {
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
