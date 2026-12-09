namespace VoiceGarden.UI.Services;

/// <summary>
/// Environment-bound half of <see cref="VoiceCloneService"/>: discovers the
/// cloning targets installed on this machine and resolves the model
/// location a clone's SAPI token needs. Kept apart from the core so the
/// store / validation / token / WAV logic stays free of the sherpa catalog
/// and linkable from the test project.
/// </summary>
public static partial class VoiceCloneService
{
    /// <summary>
    /// Cloning targets currently usable on this machine: qwen3-local when its
    /// GGUFs are installed, plus every installed sherpa zero-shot model
    /// (pocket-tts / zipvoice).
    /// </summary>
    public static async Task<List<CloneTarget>> AvailableTargetsAsync()
    {
        var targets = new List<CloneTarget>();

        // Qwen3 is an experimental local engine: only offered in builds that
        // enable them (the same gate the Engines tab and the CLI use).
#if VOICEGARDEN_EXPERIMENTAL_LOCAL_ENGINES
        var qwen = LocalEngineService.Find(Qwen3Engine);
        if (qwen != null && LocalEngineService.IsInstalled(qwen))
        {
            targets.Add(new CloneTarget(Qwen3Engine, "", "Qwen3-TTS local (clones accent and prosody)", RequiresTranscript: true));
        }
#endif

        try
        {
            var catalog = await SherpaModelService.LoadCatalogAsync();
            var zeroShot = catalog
                .Where(c => SherpaZeroShotFamilies.Contains(c.ModelType, StringComparer.OrdinalIgnoreCase))
                .ToDictionary(c => c.Id, StringComparer.OrdinalIgnoreCase);
            foreach (var installed in await Task.Run(SherpaModelService.ScanInstalledModels))
            {
                if (installed.ModelPath == null || !zeroShot.TryGetValue(installed.Id, out var cat)) continue;
                var family = cat.ModelType.Equals("zipvoice", StringComparison.OrdinalIgnoreCase) ? "ZipVoice" : "PocketTTS";
                targets.Add(new CloneTarget(SherpaEngine, installed.Id, $"{family} — {installed.Id}",
                    RequiresTranscript: RequiresTranscript(SherpaEngine, installed.Id)));
            }
        }
        catch
        {
            // Catalog unavailable — the qwen3 target (if any) still stands.
        }
        return targets;
    }

    /// <summary>
    /// The engine model location a clone token needs: qwen3's models
    /// directory, or the zero-shot sherpa model's model.onnx. Null when the
    /// underlying model (or the reference clip) is gone.
    /// </summary>
    public static string? ResolveEngineModelPath(SavedClone clone)
    {
        if (!File.Exists(clone.ReferenceAudio)) return null;
        if (IsQwen3(clone))
        {
            var qwen = LocalEngineService.Find(Qwen3Engine);
            return qwen != null && LocalEngineService.IsInstalled(qwen) ? qwen.InstallDir : null;
        }
        return SherpaModelService.GetInstalledModel(clone.ModelId)?.ModelPath;
    }

    /// <summary>Promote, resolving the engine's model location first (-3 when it is gone).</summary>
    public static int PromoteElevated(SavedClone clone) =>
        PromoteElevated(clone, ResolveEngineModelPath(clone));

    /// <summary>
    /// Wrapper credentials for previewing a clone through TtsClient — the
    /// same shape the SAPI adapter builds from the token. The qwen3 clone
    /// additionally needs its voice set to the <c>icl:</c> selector.
    /// </summary>
    public static Dictionary<string, string>? PreviewCredentials(SavedClone clone)
    {
        var modelPath = ResolveEngineModelPath(clone);
        if (modelPath == null) return null;

        if (IsQwen3(clone))
            return new Dictionary<string, string> { ["modelsDir"] = modelPath.Replace('\\', '/') };

        // sherpa voices resolve as <modelPath>/<modelId>: walk up to "models".
        var dir = Path.GetDirectoryName(modelPath);
        while (dir != null && !Path.GetFileName(dir).Equals("models", StringComparison.OrdinalIgnoreCase))
            dir = Path.GetDirectoryName(dir);
        if (dir == null) return null;

        var creds = new Dictionary<string, string>
        {
            ["modelId"] = clone.ModelId,
            ["modelPath"] = dir.Replace('\\', '/'),
            ["referenceAudio"] = clone.ReferenceAudio.Replace('\\', '/'),
        };
        if (!string.IsNullOrWhiteSpace(clone.ReferenceText))
            creds["referenceText"] = clone.ReferenceText;
        return creds;
    }

    /// <summary>The voice selector a qwen3 clone speaks with (null for sherpa clones).</summary>
    public static string? PreviewVoice(SavedClone clone) =>
        IsQwen3(clone) ? $"icl:{clone.ReferenceAudio.Replace('\\', '/')}|{clone.ReferenceText}" : null;

    /// <summary>Remove the clone's SAPI token (generic by name; UAC fallback inside).</summary>
    public static int Unpromote(SavedClone clone) =>
        VoicePromotionService.UnpromoteElevated(TokenNameFor(clone));
}
