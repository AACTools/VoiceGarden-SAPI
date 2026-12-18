using System;
using System.Collections.Generic;

namespace VoiceGarden.UI;

/// <summary>
/// CLI dispatcher for headless operation.
/// </summary>
public static partial class CliDispatcher
{
    public static int Run(string[] args)
    {
        if (args.Length == 0) return 0;

        var command = args[0].ToLowerInvariant();

        try
        {
            return command switch
            {
                "install" => RunInstall(args),
                "uninstall" => RunUninstall(args),
                "status" => RunStatus(),
                "voices" => RunVoices(args),
                "validate" => RunValidate(args),
                "promote" => RunPromote(args),
                "promoted" => RunListPromoted(),
                "unpromote" => RunUnpromote(args),
                "models" => RunModels(args),
                "localengines" => RunLocalEngines(args),
                "clones" => CliCloneCommands.RunAsync(args).GetAwaiter().GetResult(),
                "quickstart" => CliQuickStartCommands.RunAsync(args).GetAwaiter().GetResult(),
                "-h" or "--help" or "/?" => ShowHelp(),
                _ => UnknownCommand(command)
            };
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"Error: {ex.Message}");
            return 1;
        }
    }

    private static bool ParsePlatform(string[] args, out bool x64, out bool x86)
    {
        x64 = false; x86 = false;
        for (int i = 1; i < args.Length; i++)
        {
            if (args[i].Equals("--platform", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length)
            {
                var p = args[++i].ToLowerInvariant();
                if (p == "x64") x64 = true;
                else if (p == "x86") x86 = true;
                else if (p == "all") { x64 = true; x86 = true; }
            }
        }
        if (!x64 && !x86) { x64 = true; x86 = true; } // default: all
        return true;
    }

    private static int RunInstall(string[] args)
    {
        ParsePlatform(args, out var x64, out var x86);
        int rc = 0;
        if (x64) { var r = Services.ComRegistrationService.Register(true); Console.WriteLine($"64-bit register: {(r == 0 ? "OK" : "FAILED")}"); if (r != 0) rc = r; }
        if (x86) { var r = Services.ComRegistrationService.Register(false); Console.WriteLine($"32-bit register: {(r == 0 ? "OK" : "FAILED")}"); if (r != 0) rc = r; }
        return rc;
    }

    private static int RunUninstall(string[] args)
    {
        ParsePlatform(args, out var x64, out var x86);
        int rc = 0;
        if (x64) { var r = Services.ComRegistrationService.Unregister(true); Console.WriteLine($"64-bit unregister: {(r == 0 ? "OK" : "FAILED")}"); if (r != 0) rc = r; }
        if (x86) { var r = Services.ComRegistrationService.Unregister(false); Console.WriteLine($"32-bit unregister: {(r == 0 ? "OK" : "FAILED")}"); if (r != 0) rc = r; }
        return rc;
    }

    private static int RunStatus()
    {
        var r64 = Services.ComRegistrationService.IsRegistered(true);
        var r32 = Services.ComRegistrationService.IsRegistered(false);
        Console.WriteLine($"64-bit adapter: {(r64 ? "Registered" : "Not registered")}");
        Console.WriteLine($"32-bit adapter: {(r32 ? "Registered" : "Not registered")}");
        return 0;
    }

    private static int ShowHelp()
    {
        Console.WriteLine();
        Console.WriteLine("VoiceGarden — SAPI Voice Adapter Configuration");
        Console.WriteLine("==============================================");
        Console.WriteLine();
        Console.WriteLine("Usage: VoiceGarden.UI.exe [command] [options]");
        Console.WriteLine();
        Console.WriteLine("Commands:");
        Console.WriteLine("  (none)            Launch GUI");
        Console.WriteLine("  install           Register COM adapter");
        Console.WriteLine("    --platform X    x64, x86, or all (default: all)");
        Console.WriteLine("  uninstall         Unregister COM adapter");
        Console.WriteLine("    --platform X    x64, x86, or all");
        Console.WriteLine("  status            Show registration status");
        Console.WriteLine();
        Console.WriteLine("  voices            List voices for an engine");
        Console.WriteLine("    --engine <id>   azure, openai, elevenlabs, google, polly, cartesia, deepgram");
        Console.WriteLine("    --key <key>     API key");
        Console.WriteLine("    [--region <r>]  Region (Azure/Polly)");
        Console.WriteLine("    [--json]        Output as JSON");
        Console.WriteLine();
        Console.WriteLine("  validate          Validate credentials");
        Console.WriteLine("    --engine <id> --key <key> [--region <r>]");
        Console.WriteLine();
        Console.WriteLine("  promote           Install a voice as HKLM SAPI token");
        Console.WriteLine("    --engine <id> --voice <voice-id> --key <key> [--region <r>] [--language <tag>]");
        Console.WriteLine("    (without --language, a voice named for its locale, like de-DE-KatjaNeural, has that locale)");
        Console.WriteLine();
        Console.WriteLine("  promoted          List all promoted voices");
        Console.WriteLine("  unpromote         Remove a promoted voice");
        Console.WriteLine("    --voice <token-name>");
        Console.WriteLine();
        Console.WriteLine("  models            SherpaOnnx model management");
        Console.WriteLine("    list            Show installed models");
        Console.WriteLine("    download <id>   Download a model from the catalog");
        Console.WriteLine("    promote-all     Install all models to HKLM");
        Console.WriteLine("    rescan          Refresh installed model status");
        Console.WriteLine();
        Console.WriteLine("  localengines      Offline engines the speech runtime catalogues (Phonon)");
        Console.WriteLine("    list            Show them and their models");
        Console.WriteLine("    download <engine> [model]   Download the models, or one");
        Console.WriteLine("    promote <engine> [model|voice]   Install one to SAPI; promote-all for every one");
        Console.WriteLine();
        Console.WriteLine("  clones            Voices cloned from a recording");
        Console.WriteLine("    targets | list | create <name> <target> <recording.wav> [--transcript \"...\"] [--language en] [--install]");
        Console.WriteLine("    install | uninstall | promote | unpromote | remove <name>");
        Console.WriteLine();
        Console.WriteLine("  quickstart        What the first-run setup offers, from the real catalogues; installs nothing");
        Console.WriteLine("    [language]      a code or name (en, de, English): the voices offered for it");
        Console.WriteLine("    [--offline]     as with \"only offline\" ticked");
        Console.WriteLine();
        Console.WriteLine("Run without arguments to launch the GUI.");
        Console.WriteLine();
        Console.WriteLine("From a console, prefer `voicegarden` (voicegarden.cmd beside this program):");
        Console.WriteLine("it runs the same command, waits for it, and returns its exit code.");
        Console.WriteLine();
        return 0;
    }

    private static int UnknownCommand(string command)
    {
        Console.Error.WriteLine($"Unknown command: '{command}'");
        ShowHelp();
        return 1;
    }

    private static Dictionary<string, string> ParseArgs(string[] args, int startIndex = 1)
    {
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        for (int i = startIndex; i < args.Length; i++)
        {
            if (args[i].StartsWith("--") && i + 1 < args.Length)
            {
                result[args[i].Substring(2)] = args[++i];
            }
        }
        return result;
    }

    private static int RunVoices(string[] args)
    {
        var opts = ParseArgs(args);
        if (!opts.TryGetValue("engine", out var engine) || !opts.TryGetValue("key", out var key))
        {
            Console.Error.WriteLine("Error: --engine and --key are required");
            return 1;
        }
        opts.TryGetValue("region", out var region);
        var asJson = args.Contains("--json");

        var creds = BuildRustCredentials(engine, key, region ?? "");
        if (creds == null) { Console.Error.WriteLine($"Unknown engine: {engine}"); return 1; }

        using var client = new RustTtsWrapper.TtsClient(engine, creds);

        Console.Error.WriteLine($"Fetching voices for {engine}...");
        var voices = client.GetVoices();
        Console.Error.WriteLine($"Found {voices.Count} voices");

        if (asJson)
        {
            var json = System.Text.Json.JsonSerializer.Serialize(voices.Select(v => new
            {
                id = v.Id, name = v.Name,
                language = string.IsNullOrEmpty(v.Language) ? "en-US" : v.Language,
                gender = v.Gender ?? "Unknown",
                provider = v.Engine ?? engine
            }));
            Console.WriteLine(json);
        }
        else
        {
            foreach (var v in voices)
            {
                var lang = string.IsNullOrEmpty(v.Language) ? "en-US" : v.Language;
                Console.WriteLine($"  {v.Id,-40} {v.Name,-30} {lang}");
            }
        }
        return 0;
    }

    private static int RunValidate(string[] args)
    {
        var opts = ParseArgs(args);
        if (!opts.TryGetValue("engine", out var engine) || !opts.TryGetValue("key", out var key))
        {
            Console.Error.WriteLine("Error: --engine and --key are required");
            return 1;
        }
        opts.TryGetValue("region", out var region);

        var creds = BuildRustCredentials(engine, key, region ?? "");
        if (creds == null) { Console.Error.WriteLine($"Unknown engine: {engine}"); return 1; }

        Console.Write($"Validating {engine} credentials... ");
        try
        {
            using var client = new RustTtsWrapper.TtsClient(engine, creds);
            var voices = client.GetVoices();
            Console.WriteLine($"OK ({voices.Count} voices)");
            return 0;
        }
        catch (Exception ex)
        {
            Console.WriteLine($"ERROR: {ex.Message}");
            return 2;
        }
    }

    private static int RunPromote(string[] args)
    {
        var opts = ParseArgs(args);
        if (!opts.TryGetValue("engine", out var engine) || !opts.TryGetValue("voice", out var voice))
        {
            Console.Error.WriteLine("Error: --engine and --voice are required");
            return 1;
        }
        opts.TryGetValue("key", out var key);
        opts.TryGetValue("region", out var region);
        // Which language to register the voice under. Without --language, a
        // voice named for its locale has that one ("de-DE-KatjaNeural" is
        // German); before, every voice installed from the command line was
        // registered as en-US.
        var language = opts.TryGetValue("language", out var stated) ? stated
            : Services.VoicePromotionService.LocaleOfVoiceName(voice);
        if (string.IsNullOrWhiteSpace(language)) language = null;

        if (Services.VoicePromotionService.Promote(engine, voice, key ?? "", region, language))
        {
            var locale = Services.SapiLanguage.TryResolve(language, out var name, out _) ? name : Services.SapiLanguage.EnUsLocale;
            Console.WriteLine($"Promoted {engine}/{voice} to HKLM as a {locale} voice");
            return 0;
        }
        Console.Error.WriteLine("Failed (admin required for HKLM)");
        return 1;
    }

    private static int RunListPromoted()
    {
        var promoted = Services.VoicePromotionService.ListPromoted();
        if (promoted.Count == 0)
        {
            Console.WriteLine("No promoted voices found.");
            return 0;
        }
        Console.WriteLine("Promoted Voices (HKLM):");
        foreach (var p in promoted)
        {
            Console.WriteLine($"  {p.TokenName,-50} {p.Engine,-15} {p.VoiceId}");
        }
        return 0;
    }

    private static int RunUnpromote(string[] args)
    {
        var opts = ParseArgs(args);
        if (!opts.TryGetValue("voice", out var voice))
        {
            Console.Error.WriteLine("Error: --voice (token name) is required");
            return 1;
        }
        if (Services.VoicePromotionService.Unpromote(voice))
        {
            Console.WriteLine($"Removed: {voice}");
            return 0;
        }
        Console.Error.WriteLine($"Failed (admin required for HKLM)");
        return 1;
    }

    /// <summary>
    /// Build wrapper credentials via the shared TtsCredentialBuilder so the
    /// CLI and the UI cannot drift apart on engine credential shapes.
    /// </summary>
    private static Dictionary<string, string>? BuildRustCredentials(string engine, string key, string region)
        => Services.TtsCredentialBuilder.Build(engine, key, region);

    private static int RunModels(string[] args)
    {
        if (args.Length < 2)
        {
            Console.WriteLine("Usage: models <list|download|promote-all|rescan>");
            return 1;
        }

        var sub = args[1].ToLowerInvariant();
        return sub switch
        {
            "list" => RunModelsList(),
            "download" => RunModelsDownload(args),
            "promote-all" => RunModelsPromoteAll(),
            "rescan" => RunModelsRescan(),
            _ => UnknownCommand($"models {sub}")
        };
    }

    /// <summary>
    /// The local engines this command line works with, read once per
    /// command: the wrapper-catalogued ones (Phonon) always, the
    /// hand-downloaded GGUF engines only in experimental builds (the adapter
    /// of a standard build rejects their tokens). Gated models are listed,
    /// and so downloadable, when a token is at hand: the one entered in the
    /// app, or HF_TOKEN in this process's environment. Whatever could not be
    /// read comes back as text — the commands print it and fail, rather than
    /// list an engine that quietly went missing.
    /// </summary>
    private static (IReadOnlyList<Services.LocalEngineService.LocalEngine> engines, IReadOnlyList<string> problems) ReadLocalEngines()
    {
        var catalog = Models.EngineDefinition.AvailableLocalEngines();
        var engines = new List<Services.LocalEngineService.LocalEngine>();
        foreach (var engine in catalog.Engines)
        {
#if !VOICEGARDEN_EXPERIMENTAL_LOCAL_ENGINES
            if (!engine.IsWrapperManaged) continue;
#endif
            if (!engine.IsWrapperManaged || Services.LocalEngineService.GatedModelsToken(engine.EngineId) is not { Length: > 0 })
            {
                engines.Add(engine);
                continue;
            }
            // A token is at hand: read the engine again, gated models included.
            var withGated = Services.LocalEngineService.FromWrapper(engine.EngineId, includeGated: true);
            if (withGated == null)
                Console.Error.WriteLine($"Warning: {engine.DisplayName} could not be read a second time, for its gated models; listing it without them.");
            engines.Add(withGated ?? engine);
        }
        return (engines, catalog.Problems);
    }

    private static int RunLocalEngines(string[] args)
    {
        if (args.Length < 2)
        {
            Console.WriteLine("Usage: localengines <list|download <engine> [model-id]|promote-all|promote <engine> [model-id|voice-id]>");
            return 1;
        }

        var sub = args[1].ToLowerInvariant();
        return sub switch
        {
            "list" => RunLocalEnginesList(),
            "download" => RunLocalEnginesDownload(args),
            "promote-all" => RunLocalEnginesPromoteAll(),
            "promote" => RunLocalEnginesPromote(args),
            _ => UnknownCommand($"localengines {sub}")
        };
    }

    private static int RunLocalEnginesList()
    {
        var (engines, problems) = ReadLocalEngines();
        foreach (var problem in problems) Console.Error.WriteLine($"Error: {problem}");

        foreach (var engine in engines)
        {
            if (engine.IsWrapperManaged)
            {
                // The wrapper owns the files: report its catalogue, not ours.
                var anyInstalled = Services.LocalEngineService.IsInstalled(engine);
                Console.WriteLine($"{engine.EngineId,-16} {engine.DisplayName}: {(anyInstalled ? "INSTALLED" : "not installed")} ({engine.Models.Count(m => m.Installed)}/{engine.Models.Count} models)");
                if (!string.IsNullOrEmpty(engine.ModelsDir)) Console.WriteLine($"    models in: {engine.ModelsDir}");
                foreach (var m in engine.Models)
                {
                    var size = m.FileSizeMb > 0 ? $"{m.FileSizeMb:F0} MB" : "size ?";
                    Console.WriteLine($"    {(m.Installed ? "[ok] " : "[  ] ")}{m.Id,-20} {size,8}  {m.License,-14} {(m.Gated ? "gated" : ""),-5} {m.Name}");
                }
                var heldBack = Services.LocalEngineService.GatedModelsMissingToken(engine);
                if (heldBack > 0)
                    Console.WriteLine($"    {heldBack} gated model(s) not listed: they need a Hugging Face token (Credentials tab in the app, or HF_TOKEN)");
                Console.WriteLine($"    voices: {string.Join(", ", engine.Voices.Select(v => string.IsNullOrEmpty(v.Id) ? $"{v.ModelId} (not installed)" : $"{v.ModelId}:{v.Id}"))}");
                continue;
            }

            var installed = Services.LocalEngineService.IsInstalled(engine);
            Console.WriteLine($"{engine.EngineId,-16} {(installed ? "INSTALLED" : (engine.Downloadable ? "not installed" : "no download source"))}");
            foreach (var f in engine.FileNames)
            {
                var ok = File.Exists(Path.Combine(engine.InstallDir, f));
                Console.WriteLine($"    {(ok ? "[ok] " : "[  ] ")}{f}");
            }
            Console.WriteLine($"    voices: {string.Join(", ", engine.Voices.Select(v => v.Id))}");
        }
        if (engines.Count == 0)
        {
            Console.Error.WriteLine(problems.Count > 0
                ? "No local engine could be listed."
                : "This speech runtime has no local engine this build offers.");
            return 1;
        }
        // The list is shown, but an engine that could not be read is a failure.
        return problems.Count > 0 ? 1 : 0;
    }

    private static int RunLocalEnginesDownload(string[] args)
    {
        if (args.Length < 3)
        {
            Console.Error.WriteLine("Error: engine ID required. Usage: localengines download <engine-id> [model-id]  (see: localengines list)");
            return 1;
        }
        var (engines, problems) = ReadLocalEngines();
        foreach (var problem in problems) Console.Error.WriteLine($"Error: {problem}");
        var engine = engines.FirstOrDefault(engine => engine.EngineId.Equals(args[2], StringComparison.OrdinalIgnoreCase));
        if (engine == null)
        {
            Console.Error.WriteLine($"Unknown local engine '{args[2]}'. Available: {string.Join(", ", engines.Select(e => e.EngineId))}");
            return 1;
        }
        var progress = new Progress<(int percent, string status)>(p => Console.WriteLine($"  {p.percent,3}%  {p.status}"));

        if (!engine.IsWrapperManaged)
        {
            Console.WriteLine($"Downloading {engine.EngineId} ({engine.FileNames.Length} GGUFs)...");
            Services.LocalEngineService.DownloadAsync(engine, progress).GetAwaiter().GetResult();
            Console.WriteLine("Done");
            return problems.Count > 0 ? 1 : 0;
        }

        // Catalogued models: the one named, or every model that needs no
        // token. The gated ones — each a model the Hugging Face account must
        // be approved for, under a licence that forbids commercial use — are
        // downloaded only when they are named.
        List<Services.LocalEngineService.LocalModel> wanted;
        if (args.Length >= 4)
        {
            var named = engine.Models.FirstOrDefault(m => m.Id.Equals(args[3], StringComparison.OrdinalIgnoreCase));
            if (named == null)
            {
                Console.Error.WriteLine("Error: " + UnknownModelMessage(engine, args[3], "Unknown model"));
                return 1;
            }
            wanted = new List<Services.LocalEngineService.LocalModel> { named };
        }
        else
        {
            wanted = engine.Models.Where(m => !m.Gated).ToList();
            var gated = engine.Models.Where(m => m.Gated && !m.Installed).ToList();
            if (gated.Count > 0)
                Console.Error.WriteLine($"{gated.Count} gated model(s) not downloaded — name one to download it: {string.Join(", ", gated.Select(m => m.Id))}. Each needs a Hugging Face token and is not for commercial use.");
        }
        foreach (var model in wanted)
        {
            if (model.Installed)
            {
                Console.WriteLine($"Already installed: {model.Id}");
                continue;
            }
            Console.WriteLine($"Downloading {model.Id} ({model.Name}, {model.License}) through the speech engine's catalogue...");
            Services.LocalEngineService.DownloadModelAsync(engine, model, progress,
                gatedToken: Services.LocalEngineService.GatedModelsToken(engine.EngineId)).GetAwaiter().GetResult();
        }
        Console.WriteLine("Done");
        return problems.Count > 0 ? 1 : 0;
    }

    /// <summary>
    /// Why a model id is not known — and, when the engine has gated models
    /// that are not listed, that a missing token is the likely reason.
    /// </summary>
    private static string UnknownModelMessage(Services.LocalEngineService.LocalEngine engine, string id, string what)
    {
        var available = string.Join(", ", engine.Models.Select(m => m.Id));
        var message = $"{what} '{id}' for {engine.DisplayName}. Available: {(available.Length > 0 ? available : "(none listed)")}";
        var heldBack = Services.LocalEngineService.GatedModelsMissingToken(engine);
        return heldBack > 0
            ? $"{message}. Its {heldBack} gated model(s) are not listed: they need a Hugging Face token (the Credentials tab in the app, or HF_TOKEN)."
            : message;
    }

    private static int RunLocalEnginesPromoteAll()
    {
        var (engines, problems) = ReadLocalEngines();
        foreach (var problem in problems) Console.Error.WriteLine($"Error: {problem}");
        var (promoted, failed) = Services.LocalEngineService.PromoteAll(engines);
        Console.WriteLine($"Promoted {promoted} local-engine voice(s), failed {failed}");
        return failed > 0 || problems.Count > 0 ? 1 : 0;
    }

    private static int RunLocalEnginesPromote(string[] args)
    {
        if (args.Length < 3)
        {
            Console.Error.WriteLine("Usage: localengines promote <engine> [model-id|voice-id]");
            return 1;
        }
        var (engines, problems) = ReadLocalEngines();
        foreach (var problem in problems) Console.Error.WriteLine($"Error: {problem}");
        var engine = engines.FirstOrDefault(engine => engine.EngineId.Equals(args[2], StringComparison.OrdinalIgnoreCase));
        if (engine == null)
        {
            Console.Error.WriteLine($"Unknown local engine '{args[2]}'. Available: {string.Join(", ", engines.Select(e => e.EngineId))}");
            return 1;
        }
        // A catalogued engine lists a voice per model, including models not
        // downloaded yet. Without a name, the one to promote is the engine's
        // only downloaded voice; with several downloaded, it is named.
        var voice = args.Length >= 4
            ? engine.Voices.FirstOrDefault(v => v.Id.Equals(args[3], StringComparison.OrdinalIgnoreCase)
                                          || string.Equals(v.ModelId, args[3], StringComparison.OrdinalIgnoreCase))
            : PickDownloaded(engine);
        if (voice == null)
        {
            var available = string.Join(", ", engine.Voices.Select(v => string.IsNullOrEmpty(v.Id) ? $"{v.ModelId} (model id)" : v.Id));
            Console.Error.WriteLine(args.Length >= 4
                ? UnknownModelMessage(engine, args[3], "Unknown voice or model")
                : $"{engine.DisplayName} has {engine.Voices.Count(v => Services.LocalEngineService.IsInstalled(engine, v))} voice(s) downloaded; name the one to promote. Available: {available}");
            return 1;
        }
        if (!Services.LocalEngineService.IsInstalled(engine, voice))
        {
            // A gated model is downloaded only when it is named.
            var model = engine.Models.FirstOrDefault(m => m.Id.Equals(voice.ModelId, StringComparison.OrdinalIgnoreCase));
            Console.Error.WriteLine(model?.Gated == true
                ? $"'{voice.ModelId ?? voice.Id}' is not downloaded. Run: localengines download {engine.EngineId} {voice.ModelId}"
                : $"'{voice.ModelId ?? voice.Id}' is not downloaded. Run: localengines download {engine.EngineId}");
            return 1;
        }
        if (!Services.LocalEngineService.Promote(engine, voice))
        {
            Console.Error.WriteLine("Promotion failed (admin rights are needed to write HKLM)");
            return 1;
        }
        Console.WriteLine($"Promoted {Services.LocalEngineService.TokenName(engine, voice)}");
        return problems.Count > 0 ? 1 : 0;
    }

    /// <summary>
    /// The voice to promote when none is named: the engine's only downloaded
    /// voice. (The hand-downloaded engines share one download, so any voice
    /// of them will do, as before.)
    /// </summary>
    private static Services.LocalEngineService.EngineVoice? PickDownloaded(Services.LocalEngineService.LocalEngine engine)
    {
        if (!engine.IsWrapperManaged) return engine.Voices.FirstOrDefault();
        var downloaded = engine.Voices.Where(v => Services.LocalEngineService.IsInstalled(engine, v)).ToList();
        return downloaded.Count == 1 ? downloaded[0] : null;
    }

    private static int RunModelsList()
    {
        var installed = Services.SherpaModelService.ScanInstalledModels();
        Console.WriteLine($"Installed models: {installed.Count(model => model.ModelPath != null)}");
        foreach (var m in installed)
        {
            Console.WriteLine($"  {m.Id,-30} Model: {(m.ModelPath != null ? "OK" : "MISSING")}  Promoted: {m.IsPromoted}");
        }
        return 0;
    }

    private static int RunModelsDownload(string[] args)
    {
        if (args.Length < 3)
        {
            Console.Error.WriteLine("Error: model ID required. Usage: models download <id>");
            return 1;
        }
        var modelId = args[2];
        var catalog = Services.SherpaModelService.LoadCatalogAsync().GetAwaiter().GetResult();
        var model = catalog.Find(c => c.Id == modelId);
        if (model == null)
        {
            Console.Error.WriteLine($"Model '{modelId}' not found in catalog");
            return 1;
        }
        Console.WriteLine($"Downloading {modelId}...");
        Services.SherpaModelService.DownloadModelAsync(model).GetAwaiter().GetResult();
        Console.WriteLine("Done");
        return 0;
    }

    private static int RunModelsPromoteAll()
    {
        try
        {
            File.WriteAllText(Path.Combine(Path.GetTempPath(), "VoiceGarden_elevated_test.log"),
                $"Running elevated at {DateTime.Now}\nUser: {Environment.UserName}\n");
        }
        catch { }

        var (promoted, failed) = Services.SherpaModelService.PromoteAll();
        Console.WriteLine($"Promoted {promoted} model(s), failed {failed}");
        return failed > 0 ? 1 : 0;
    }

    private static int RunModelsRescan()
    {
        var installed = Services.SherpaModelService.ScanInstalledModels().Where(model => model.ModelPath != null).ToList();
        Console.WriteLine($"Found {installed.Count} installed models:");
        foreach (var m in installed)
        {
            Console.WriteLine($"  {m.Id,-30} Promoted: {m.IsPromoted}");
        }
        return 0;
    }
}
