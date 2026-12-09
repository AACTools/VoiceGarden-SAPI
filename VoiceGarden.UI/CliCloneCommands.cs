using VoiceGarden.UI.Services;

namespace VoiceGarden.UI;

/// <summary>
/// <c>clones</c> commands — headless voice cloning (the GUI equivalent is
/// VoiceCloningWindow):
///
///   clones list                                  saved cloned voices
///   clones targets                               cloning-capable models on this machine
///   clones create &lt;name&gt; &lt;target&gt; &lt;recording.wav&gt; [--transcript "…"] [--language en] [--install]
///   clones install &lt;name&gt; | uninstall &lt;name&gt;  add / remove the SAPI voice
///   clones remove &lt;name&gt;                        delete the clone and its recording
///
/// <c>target</c> is <c>qwen3-local</c> (experimental builds) or a sherpa
/// zero-shot model id such as <c>kyutai-en-pocket-tts-int8</c>.
/// </summary>
public static class CliCloneCommands
{
    public static async Task<int> RunAsync(string[] args)
    {
        if (args.Length < 2)
        {
            Console.WriteLine("Usage: clones <list|targets|create|install|uninstall|remove> [...]");
            return 1;
        }

        return args[1].ToLowerInvariant() switch
        {
            "list" => List(),
            "targets" => await TargetsAsync(),
            "create" => await CreateAsync(args),
            "install" or "promote" => ChangeInstalled(args, install: true),
            "uninstall" or "unpromote" => ChangeInstalled(args, install: false),
            "remove" => Remove(args),
            _ => Unknown($"clones {args[1]}"),
        };
    }

    private static int List()
    {
        var clones = VoiceCloneService.Load();
        if (clones.Count == 0)
        {
            Console.WriteLine("No cloned voices.");
            return 0;
        }
        foreach (var c in clones)
        {
            var state = VoiceCloneService.IsPromoted(c) ? "installed" : "not installed";
            var clip = File.Exists(c.ReferenceAudio) ? "clip OK" : "CLIP MISSING";
            var model = VoiceCloneService.ResolveEngineModelPath(c) != null ? "model OK" : "MODEL MISSING";
            Console.WriteLine($"  {c.Id,-20} {c.Engine,-12} {c.ModelId,-34} {state,-14} {clip}  {model}");
        }
        return 0;
    }

    private static async Task<int> TargetsAsync()
    {
        var targets = await VoiceCloneService.AvailableTargetsAsync();
        if (targets.Count == 0)
        {
            Console.WriteLine("No cloning-capable model is installed. Download PocketTTS, ZipVoice or (experimental) Qwen3-TTS local first.");
            return 1;
        }
        foreach (var t in targets)
        {
            var key = t.Engine == VoiceCloneService.Qwen3Engine ? t.Engine : t.ModelId;
            Console.WriteLine($"  {key,-36} {t.DisplayName}{(t.RequiresTranscript ? "  [transcript required]" : "")}");
        }
        return 0;
    }

    private static async Task<int> CreateAsync(string[] args)
    {
        // clones create <name> <target> <recording.wav> [--transcript "…"] [--language en] [--install]
        var positional = new List<string>();
        string? transcript = null, language = "en";
        bool install = false;
        for (var i = 2; i < args.Length; i++)
        {
            switch (args[i].ToLowerInvariant())
            {
                case "--transcript" when i + 1 < args.Length:
                    transcript = args[++i];
                    break;
                case "--language" when i + 1 < args.Length:
                    language = args[++i];
                    break;
                case "--install":
                    install = true;
                    break;
                default:
                    positional.Add(args[i]);
                    break;
            }
        }
        if (positional.Count < 3)
        {
            Console.Error.WriteLine("Usage: clones create <name> <target> <recording.wav> [--transcript \"…\"] [--language en] [--install]");
            return 1;
        }

        var (name, targetKey, wav) = (positional[0], positional[1], positional[2]);
        var targets = await VoiceCloneService.AvailableTargetsAsync();
        var target = targets.FirstOrDefault(t =>
            t.Engine.Equals(targetKey, StringComparison.OrdinalIgnoreCase)
            || t.ModelId.Equals(targetKey, StringComparison.OrdinalIgnoreCase));
        if (target is null)
        {
            Console.Error.WriteLine($"'{targetKey}' is not a cloning-capable model on this machine. Run: clones targets");
            return 1;
        }

        var problems = VoiceCloneService.Validate(name, target, wav, transcript ?? "", VoiceCloneService.Load());
        if (problems.Count > 0)
        {
            foreach (var p in problems) Console.Error.WriteLine($"  {p}");
            return 1;
        }

        try
        {
            var clone = await Task.Run(() => VoiceCloneService.Create(name, target, wav, transcript ?? "", language));
            Console.WriteLine($"Saved cloned voice '{clone.Id}' ({clone.Engine}{(clone.ModelId.Length > 0 ? "/" + clone.ModelId : "")})");
            if (install)
                return Promote(clone);
            return 0;
        }
        catch (InvalidDataException ex)
        {
            Console.Error.WriteLine($"The recording could not be read: {ex.Message}");
            return 1;
        }
    }

    private static SavedClone? Find(string[] args)
    {
        if (args.Length < 3)
        {
            Console.Error.WriteLine("Usage: clones <install|uninstall|remove> <name>");
            return null;
        }
        var clone = VoiceCloneService.Load().FirstOrDefault(
            c => c.Id.Equals(VoiceCloneService.Slugify(args[2]), StringComparison.OrdinalIgnoreCase));
        if (clone is null)
            Console.Error.WriteLine($"No cloned voice called '{args[2]}'. Run: clones list");
        return clone;
    }

    private static int ChangeInstalled(string[] args, bool install)
    {
        var clone = Find(args);
        if (clone is null) return 1;
        return install ? Promote(clone) : Unpromote(clone);
    }

    private static int Promote(SavedClone clone)
    {
        var rc = VoiceCloneService.PromoteElevated(clone);
        switch (rc)
        {
            case 0:
                Console.WriteLine($"Installed '{clone.Name}' to SAPI as {VoiceCloneService.TokenNameFor(clone)}");
                return 0;
            case -2:
                Console.Error.WriteLine("Install cancelled (admin permission denied)");
                return 1;
            case -3:
                Console.Error.WriteLine("The voice model or recording for this clone is missing.");
                return 1;
            default:
                Console.Error.WriteLine("Could not install the cloned voice (administrator approval may be required)");
                return 1;
        }
    }

    private static int Unpromote(SavedClone clone)
    {
        var rc = VoiceCloneService.Unpromote(clone);
        if (rc == 0)
        {
            Console.WriteLine($"Removed {VoiceCloneService.TokenNameFor(clone)} from SAPI");
            return 0;
        }
        Console.Error.WriteLine(rc == -2
            ? "Removal cancelled (admin permission denied)"
            : "Could not remove the cloned voice from SAPI");
        return 1;
    }

    private static int Remove(string[] args)
    {
        var clone = Find(args);
        if (clone is null) return 1;
        if (VoiceCloneService.IsPromoted(clone))
        {
            var rc = Unpromote(clone);
            if (rc != 0) return rc; // keep the clone if its SAPI voice could not go
        }
        VoiceCloneService.Delete(clone);
        Console.WriteLine($"Removed cloned voice '{clone.Id}'");
        return 0;
    }

    private static int Unknown(string command)
    {
        Console.Error.WriteLine($"Unknown command: {command}");
        Console.Error.WriteLine("Usage: clones <list|targets|create|install|uninstall|remove> [...]");
        return 1;
    }
}
