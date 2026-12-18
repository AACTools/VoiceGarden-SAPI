using System.Globalization;
using VoiceGarden.UI.Localization;
using VoiceGarden.UI.Models;
using VoiceGarden.UI.ViewModels;

namespace VoiceGarden.UI.Services;

/// <summary>
/// The quick start's work, done for real: reads the catalogues the app already
/// has, and installs a voice by the same steps the Voices tab takes.
/// </summary>
public sealed class QuickStartActions : IQuickStartActions
{
    private readonly EnginesViewModel _engines;

    /// <param name="engines">The Engines tab, for what is known of which languages the cloud services list.</param>
    public QuickStartActions(EnginesViewModel engines)
    {
        _engines = engines;
    }

    // ----- reading -----

    public async Task<QuickStartSources> LoadAsync(CancellationToken cancellationToken)
    {
        var promoted = await Task.Run(PromotedNames, cancellationToken);

        var offline = new List<OfflineVoice>();

        var catalog = (await SherpaModelService.LoadCatalogAsync()).Where(model => model.CanDownload);
        // Which Sherpa models are on this computer already: those can be
        // heard before they are installed.
        var downloaded = (await Task.Run(() => SherpaModelService.ScanInstalledModels(), cancellationToken))
            .Where(model => model.ModelPath != null)
            .Select(model => model.Id)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var model in catalog)
            offline.AddRange(FromSherpa(model, promoted, downloaded));

        // The engines the speech runtime catalogues itself (Phonon): the models
        // it offers without a token.
        var localEngines = await Task.Run(() => EngineDefinition.AvailableLocalEngines().Engines, cancellationToken);
        foreach (var engine in localEngines.Where(engine => engine.IsWrapperManaged))
            offline.AddRange(FromLocalEngine(engine, promoted));

        // Edge's voices need the internet. Without it they cannot be offered —
        // which is said, rather than passed over in silence.
        var online = new List<OnlineVoice>();
        var onlineProblem = "";
        try
        {
            var voices = await Task.Run(() =>
            {
                using var client = new RustTtsWrapper.TtsClient("edge", new Dictionary<string, string>());
                return client.GetVoices();
            }, cancellationToken);

            foreach (var voice in voices)
            {
                var id = voice.Id ?? "";
                if (id.Length == 0) continue;
                online.Add(new OnlineVoice(
                    id,
                    EdgeName(id, voice.Name ?? id),
                    EdgeLocale(voice),
                    voice.Gender is "Male" or "Female" ? voice.Gender : "",
                    promoted.ContainsKey("Cloud-edge-" + id),
                    Name(promoted, "Cloud-edge-" + id)));
            }
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            onlineProblem = ex.InnerException?.Message ?? ex.Message;
        }

        // Cloud services that need a key. Which languages they list is known
        // where no key is needed to know it: a list the runtime keeps, and —
        // for Azure, ElevenLabs and the others — a catalog the TTS Voice
        // Catalog dataset collected with a key, baked into the app.
        var keyed = new Dictionary<string, IReadOnlyList<string>>(StringComparer.OrdinalIgnoreCase);
        foreach (var engine in _engines.AllEngines.Where(engine => engine.Kind == EngineKind.CloudCreds))
        {
            var keys = KeyedLanguages.For(engine.Id, engine.Languages);
            if (keys.Count > 0)
                keyed[engine.DisplayName] = keys;
        }

        return new QuickStartSources(offline, online, keyed, CultureInfo.CurrentUICulture.Name, onlineProblem);
    }

    /// <summary>Each VoiceGarden voice in SAPI, by token name, with the name a speech app shows for it.</summary>
    private static Dictionary<string, string> PromotedNames() =>
        VoicePromotionService.ListPromoted()
            .GroupBy(voice => voice.TokenName, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(group => group.Key, group => group.First().DisplayName ?? "", StringComparer.OrdinalIgnoreCase);

    private static string Name(Dictionary<string, string> promoted, string tokenName) =>
        promoted.GetValueOrDefault(tokenName) ?? "";

    private IEnumerable<OfflineVoice> FromSherpa(SherpaModelService.CatalogModel model, Dictionary<string, string> promoted, HashSet<string> downloaded)
    {
        // A model that speaks many languages is chosen in the main app, where
        // its languages can be told apart.
        // A language Windows has no name for keeps the code the catalogue
        // gives it, and the catalogue's own name for it: most of the MMS
        // models' languages are known no other way here.
        var languages = (model.Language ?? new List<SherpaModelService.CatalogLanguage>())
            .Select(language => (Key: LanguageKey.Of(language.LangCode), Name: language.LanguageName ?? ""))
            .Where(entry => entry.Key != null)
            .Select(entry => (Key: entry.Key!, entry.Name))
            .DistinctBy(entry => entry.Key, StringComparer.OrdinalIgnoreCase)
            .ToList();
        // Some models are catalogued without a language code — among the MMS
        // models, those for a second script or a dialect of a language — and
        // carry it in their id instead: "mms_urd-script_arabic" is Urdu.
        if (languages.Count == 0)
        {
            var inId = System.Text.RegularExpressions.Regex.Match(model.Id, @"^mms_(?<code>[a-z]{3})(?:-|$)");
            if (inId.Success && LanguageKey.Of(inId.Groups["code"].Value) is { } fromId)
                languages.Add((fromId, model.Name ?? ""));
        }
        if (languages.Count == 0 || languages.Count > 3)
            return Array.Empty<OfflineVoice>();

        var family = model.Id.StartsWith("mms_", StringComparison.OrdinalIgnoreCase) ? "MMS" : model.Id.Split('-', '_')[0];
        var gender = SherpaModelService.DeriveSherpaGender(model.Id, model.Name, model.NumSpeakers ?? 0);
        var locale = LocaleOf(model.Id);
        var token = "Sherpa-" + model.Id;
        return languages.Select(language => new OfflineVoice(
            model.Id, "sherpaonnx", family, VoiceName(model, family),
            language.Key, gender, model.Quality ?? "", model.FileSizeMb ?? 0, model.NumSpeakers ?? 0,
            IsLocalCatalogue: false,
            IsInstalled: promoted.ContainsKey(token),
            InstalledName: Name(promoted, token),
            Locale: locale,
            IsDownloaded: downloaded.Contains(model.Id),
            IsUnverified: model.IsUnverified,
            LanguageName: language.Name,
            PreviewUrl: PreviewClipsTable.Clips.TryGetValue(model.Id, out var clip) ? clip : ""));
    }

    // What tells two MMS models of one language apart is the script or the
    // dialect in the id ("mms_urd-script_arabic"); the model's own name is
    // the language's, which the list has said already. Any other voice is
    // called what the catalogue calls it, unless that is a service's name.
    private string VoiceName(SherpaModelService.CatalogModel model, string family)
    {
        if (model.Id.StartsWith("mms_", StringComparison.OrdinalIgnoreCase))
        {
            var match = System.Text.RegularExpressions.Regex.Match(model.Id, @"^mms_[a-z]{3}-(script|dialect)_(.+)$");
            return match.Success ? $"MMS ({ReadableName(match.Groups[2].Value)} {match.Groups[1].Value})" : "MMS";
        }
        // The services' names as the app has them: what the Engines tab calls
        // them, and what the credential settings call them should the runtime
        // not say.
        var services = _engines.AllEngines.Select(engine => engine.DisplayName)
            .Concat(EngineDefinition.DiscoverAll().Select(engine => engine.DisplayName));
        return QuickStartCatalog.VoiceTitle(ReadableName(model.Name), family, services);
    }

    private static IEnumerable<OfflineVoice> FromLocalEngine(LocalEngineService.LocalEngine engine, Dictionary<string, string> promoted)
    {
        // Only what the runtime offers plainly: not a model behind a token,
        // nor one it does not stand behind.
        foreach (var model in engine.Models.Where(model =>
                     !model.Experimental && !model.Gated && !model.Blocked && model.FilesKnown && LocalEngineService.IsOffered(model)))
        {
            var key = LanguageKey.TwoLetter(model.Language);
            var voice = LocalEngineService.VoicesFor(model, Array.Empty<LocalEngineService.WrapperVoice>()).FirstOrDefault();
            if (key == null || voice == null) continue;

            var token = LocalEngineService.TokenName(engine, voice);
            yield return new OfflineVoice(
                model.Id, engine.EngineId, engine.DisplayName,
                ReadableName(model.Name) is { Length: > 0 } own ? own : engine.DisplayName,
                key, "Neutral", "", model.FileSizeMb, 1,
                IsLocalCatalogue: true,
                IsInstalled: promoted.ContainsKey(token),
                InstalledName: Name(promoted, token),
                IsDownloaded: LocalEngineService.IsInstalled(engine, voice),
                PreviewUrl: PreviewClipsTable.Clips.TryGetValue(model.Id, out var clip) ? clip : "");
        }
    }

    /// <summary>
    /// A voice is in SAPI. Its name there is read back rather than rebuilt:
    /// each kind of voice is named by its own rule, and this is the name the
    /// speech app will show.
    /// </summary>
    private static async Task<QuickStartOutcome> Installed(string tokenName)
    {
        var name = (await Task.Run(PromotedNames)).GetValueOrDefault(tokenName);
        return new QuickStartOutcome(true, "", false, name);
    }

    private static string ReadableName(string name)
    {
        var words = (name ?? "").Replace('_', ' ').Replace('-', ' ').Trim();
        return words.Length == 0 ? "" : char.ToUpperInvariant(words[0]) + words[1..];
    }

    // "piper-en_GB-alan-medium-int8" is a British English voice: "en-GB".
    private static string LocaleOf(string id)
    {
        var match = System.Text.RegularExpressions.Regex.Match(id, @"^[a-z]+-(?<lang>[a-z]{2,3})_(?<region>[A-Za-z]{2})-");
        return match.Success
            ? match.Groups["lang"].Value.ToLowerInvariant() + "-" + match.Groups["region"].Value.ToUpperInvariant()
            : "";
    }

    // The runtime describes a cloud voice's language in words, with the tag in
    // brackets — "English (United Kingdom) [en-GB]" — and sometimes gives the
    // tag on its own as well. The tag is what is wanted.
    private static string EdgeLocale(RustTtsWrapper.TtsVoice voice)
    {
        var code = LanguageKey.Tag(voice.Languages?.FirstOrDefault()?.Bcp47);
        if (code.Length == 0) code = LanguageKey.Tag(voice.DefaultLanguage);
        if (code.Length == 0) code = LanguageKey.Tag(voice.Language);
        return code.Length > 0 ? code : "en-US";
    }

    // "en-GB-SoniaNeural" is the voice "Sonia".
    private static string EdgeName(string id, string fallback)
    {
        var match = System.Text.RegularExpressions.Regex.Match(id, @"^[a-z]{2,3}(?:-[A-Za-z0-9]+)*-([A-Za-z0-9]+)Neural$");
        return match.Success ? match.Groups[1].Value : fallback;
    }

    // ----- installing -----

    public async Task<QuickStartOutcome> InstallAsync(QuickStartVoice voice, IProgress<(int percent, string status)>? progress, CancellationToken cancellationToken) =>
        voice.Source switch
        {
            QuickStartSource.OfflineModel => await InstallSherpaAsync(voice, progress),
            QuickStartSource.LocalCatalogue => await InstallLocalAsync(voice, progress, cancellationToken),
            _ => await InstallOnlineAsync(voice),
        };

    /// <inheritdoc />
    public async Task<QuickStartOutcome> DownloadAsync(QuickStartVoice voice, IProgress<(int percent, string status)>? progress, CancellationToken cancellationToken)
    {
        // An online voice has nothing to fetch.
        if (voice.Source == QuickStartSource.OnlineFree) return QuickStartOutcome.Success;
        if (voice.Source == QuickStartSource.OfflineModel)
            return await FetchSherpaAsync(voice, progress) ?? QuickStartOutcome.Success;
        return await FetchLocalAsync(voice, progress, cancellationToken) ?? QuickStartOutcome.Success;
    }

    // ----- the model a voice is made with -----

    // Each fetches the model if it is not on this computer, and returns what
    // went wrong if something did: the first half of installing a voice, and
    // all that "Hear it" needs of it.

    private static string DownloadProblem(Exception ex) =>
        Loc.GetString("DownloadFailedTitle", Loc.GetString("QuickStartTheVoice"))
        + " (" + (ex.InnerException?.Message ?? ex.Message) + ")";

    private static async Task<QuickStartOutcome?> FetchSherpaAsync(QuickStartVoice voice, IProgress<(int percent, string status)>? progress)
    {
        var model = (await SherpaModelService.LoadCatalogAsync()).FirstOrDefault(model => model.Id == voice.Id);
        if (model == null)
            return new QuickStartOutcome(false, Loc.GetString("QuickStartVoiceGone"));

        if (SherpaModelService.GetInstalledModel(model.Id)?.ModelPath == null)
        {
            try
            {
                await SherpaModelService.DownloadModelAsync(model, progress);
            }
            catch (Exception ex)
            {
                return new QuickStartOutcome(false, DownloadProblem(ex));
            }
        }
        return null;
    }

    private static async Task<QuickStartOutcome?> FetchLocalAsync(QuickStartVoice voice, IProgress<(int percent, string status)>? progress, CancellationToken cancellationToken)
    {
        var engine = EngineDefinition.AvailableLocalEngines().Engines
            .FirstOrDefault(engine => string.Equals(engine.EngineId, voice.EngineId, StringComparison.OrdinalIgnoreCase));
        var model = engine?.Models.FirstOrDefault(model => model.Id == voice.Id);
        var engineVoice = model == null
            ? null
            : LocalEngineService.VoicesFor(model, Array.Empty<LocalEngineService.WrapperVoice>()).FirstOrDefault();
        if (engine == null || model == null || engineVoice == null)
            return new QuickStartOutcome(false, Loc.GetString("QuickStartVoiceGone"));

        if (!LocalEngineService.IsInstalled(engine, engineVoice))
        {
            try
            {
                await LocalEngineService.DownloadModelAsync(engine, model, progress, cancellationToken);
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex)
            {
                return new QuickStartOutcome(false, DownloadProblem(ex));
            }
        }
        return null;
    }

    private static async Task<QuickStartOutcome> InstallSherpaAsync(QuickStartVoice voice, IProgress<(int percent, string status)>? progress)
    {
        var fetched = await FetchSherpaAsync(voice, progress);
        if (fetched != null) return fetched;

        var model = (await SherpaModelService.LoadCatalogAsync()).First(model => model.Id == voice.Id);
        var token = "Sherpa-" + model.Id;
        var ok = await Task.Run(() =>
        {
            var installed = SherpaModelService.GetInstalledModel(model.Id);
            if (installed?.ModelPath == null)
                return (false, Loc.GetString("ModelFilesNotFound"), false);

            // The app usually runs elevated, and writes straight to the registry.
            if (VoicePromotionService.IsRunningAsAdmin())
            {
                try
                {
                    SherpaModelService.PromoteSherpaModel(installed);
                    return (true, "", false);
                }
                catch
                {
                    // Not this way, then: one prompt, below.
                }
            }

            var (promoted, _, error) = SherpaModelService.PromoteModelsElevated(new[] { model.Id });
            if (promoted > 0) return (true, "", false);
            return (false, Loc.GetString(error == "UAC cancelled" ? "InstallCancelled" : "InstallFailed", error), error == "UAC cancelled");
        });
        if (!ok.Item1)
            return new QuickStartOutcome(false, ok.Item2, ok.Item3);

        RegistryService.SetFlag("NoSherpaVoices", false);
        return await Installed(token);
    }

    private static async Task<QuickStartOutcome> InstallLocalAsync(QuickStartVoice voice, IProgress<(int percent, string status)>? progress, CancellationToken cancellationToken)
    {
        var fetched = await FetchLocalAsync(voice, progress, cancellationToken);
        if (fetched != null) return fetched;

        var engine = EngineDefinition.AvailableLocalEngines().Engines
            .FirstOrDefault(engine => string.Equals(engine.EngineId, voice.EngineId, StringComparison.OrdinalIgnoreCase));
        var model = engine?.Models.FirstOrDefault(model => model.Id == voice.Id);
        var engineVoice = model == null
            ? null
            : LocalEngineService.VoicesFor(model, Array.Empty<LocalEngineService.WrapperVoice>()).FirstOrDefault();
        if (engine == null || model == null || engineVoice == null)
            return new QuickStartOutcome(false, Loc.GetString("QuickStartVoiceGone"));

        var (code, reason) = await Task.Run(() =>
        {
            var result = LocalEngineService.PromoteElevated(engine, engineVoice, out var why);
            return (result, why);
        });

        if (code == -2)
            return new QuickStartOutcome(false, Loc.GetString("InstallCancelled"), Cancelled: true);
        if (code == -3)
            return new QuickStartOutcome(false, Loc.GetString("DownloadModelFirst"));
        if (code != 0)
            return new QuickStartOutcome(false, Loc.GetString("VoicesPromoteFailed", voice.DisplayName)
                + (string.IsNullOrEmpty(reason) ? "" : $" — {reason}"));

        ViewModels.MainViewModel.EnableLocalCatalogEngine(engine.EngineId);
        return await Installed(LocalEngineService.TokenName(engine, engineVoice));
    }

    private static async Task<QuickStartOutcome> InstallOnlineAsync(QuickStartVoice voice)
    {
        var code = await Task.Run(() => VoicePromotionService.PromoteElevated("edge", voice.Id, "", null, voice.Gender, voice.Locale));
        if (code == -2)
            return new QuickStartOutcome(false, Loc.GetString("InstallCancelled"), Cancelled: true);
        if (code != 0)
            return new QuickStartOutcome(false, Loc.GetString("VoicesPromoteFailed", voice.DisplayName));

        RegistryService.SetFlag("NoEdgeVoices", false);
        return await Installed("Cloud-edge-" + voice.Id);
    }

    // ----- the adapter -----

    /// <summary>Every adapter installed here is registered: a voice does nothing until one is.</summary>
    public bool IsAdapterRegistered =>
        (!ComRegistrationService.IsInstalled(true) || ComRegistrationService.IsRegistered(true))
        && (!ComRegistrationService.IsInstalled(false) || ComRegistrationService.IsRegistered(false));

    public bool CanRegisterAdapter => ComRegistrationService.IsInstalled(true);

    public async Task<QuickStartOutcome> RegisterAdapterAsync()
    {
        var any = false;
        var cancelled = false;
        foreach (var is64Bit in new[] { true, false })
        {
            if (!ComRegistrationService.IsInstalled(is64Bit) || ComRegistrationService.IsRegistered(is64Bit)) continue;
            var code = await Task.Run(() => ComRegistrationService.Register(is64Bit));
            if (code == 0) any = true;
            else if (code == -2) { cancelled = true; break; }
        }
        if (any || IsAdapterRegistered) return QuickStartOutcome.Success;
        await Task.Delay(500); // as the Advanced tab does: let the registration settle
        if (cancelled)
            return new QuickStartOutcome(false, Loc.GetString("InstallCancelled"), Cancelled: true);
        return new QuickStartOutcome(false, Loc.GetString("QuickStartAdapterFailed"));
    }

    // ----- hearing it -----

    // A clip of a voice, as a WAV on the web: played as it is.
    private static async Task<QuickStartOutcome> PlayClipAsync(string url, CancellationToken cancellationToken)
    {
        try
        {
            using var http = new System.Net.Http.HttpClient { Timeout = TimeSpan.FromSeconds(30) };
            using var response = await http.GetAsync(url, System.Net.Http.HttpCompletionOption.ResponseContentRead, cancellationToken);
            response.EnsureSuccessStatusCode();
            var wav = await response.Content.ReadAsByteArrayAsync(cancellationToken);
            if (wav.Length < 44)
                return new QuickStartOutcome(false, Loc.GetString("NoAudio"));
            AudioPreview.PlayWave(wav, "vg_clip_");
            return QuickStartOutcome.Success;
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            return new QuickStartOutcome(false, Loc.GetString("PreviewFailed", ex.InnerException?.Message ?? ex.Message));
        }
    }

    public async Task<QuickStartOutcome> PreviewAsync(QuickStartVoice voice, string? text, CancellationToken cancellationToken)
    {
        // A clip of the voice, where there is one and its model is not here
        // to make it: heard at once, where the model would be a download first.
        if (voice.IsOffline && !voice.CanSynthesizeHere && voice.PreviewUrl.Length > 0)
            return await PlayClipAsync(voice.PreviewUrl, cancellationToken);

        try
        {
            switch (voice.Source)
            {
                case QuickStartSource.OfflineModel:
                {
                    // The model's folder under the app's models folder, as the Voices tab finds it.
                    var resolved = await Task.Run(() =>
                    {
                        var installed = SherpaModelService.GetInstalledModel(voice.Id);
                        if (installed?.ModelPath == null) return (modelId: "", basePath: "", sampleRate: 0);

                        var p = Path.GetDirectoryName(installed.ModelPath);
                        while (p != null && Path.GetFileName(p) != "models")
                            p = Path.GetDirectoryName(p);
                        if (p == null)
                            return (modelId: "", basePath: "", sampleRate: 0);

                        var relative = Path.GetRelativePath(p, Path.GetDirectoryName(installed.ModelPath)!);
                        return (modelId: relative.Split(Path.DirectorySeparatorChar)[0], basePath: p,
                            sampleRate: installed.SampleRate ?? 0);
                    }, cancellationToken);

                    if (resolved.modelId.Length == 0)
                        return new QuickStartOutcome(false, Loc.GetString("DownloadModelFirst"));

                    // The words typed for it, where there are any: an unverified
                    // voice reads only its own script. With none, and no line
                    // of the app's own in the language, there is nothing to read.
                    var line = text is { Length: > 0 } ? text : AudioPreview.GetSherpaPreviewText(voice.Id, voice.DisplayName);
                    if (line.Trim().Length == 0)
                        return new QuickStartOutcome(false, Loc.GetString("PreviewNoSample"));

                    var audio = await Task.Run(() =>
                    {
                        using var client = new RustTtsWrapper.TtsClient("sherpaonnx", new Dictionary<string, string>
                        {
                            { "modelId", resolved.modelId },
                            { "modelPath", resolved.basePath },
                        });
                        return client.SynthToBytes(line);
                    }, cancellationToken);
                    return Play(audio, resolved.sampleRate > 0 ? resolved.sampleRate : 24000);
                }
                case QuickStartSource.LocalCatalogue:
                {
                    var sampleRate = EngineDefinition.AvailableLocalEngines().Engines
                        .FirstOrDefault(engine => string.Equals(engine.EngineId, voice.EngineId, StringComparison.OrdinalIgnoreCase))?
                        .Models.FirstOrDefault(model => model.Id == voice.Id)?.SampleRate ?? 0;
                    var audio = await Task.Run(() =>
                    {
                        using var client = RustTtsWrapper.TtsClient.CreateForModel(voice.EngineId, voice.Id);
                        return client.SynthToBytes("Hello. This is how I sound.");
                    }, cancellationToken);
                    return Play(audio, sampleRate > 0 ? sampleRate : 24000);
                }
                default:
                {
                    var voiceId = voice.Id;
                    var audio = await Task.Run(() =>
                    {
                        using var client = new RustTtsWrapper.TtsClient("edge", new Dictionary<string, string>());
                        client.SetVoice(voiceId);
                        return client.SynthToBytes("Hello. This is how I sound.");
                    }, cancellationToken);
                    return Play(audio, 24000);
                }
            }
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (RustTtsWrapper.TtsException ex)
        {
            return new QuickStartOutcome(false, Loc.GetString("PreviewFailed", ex.Message));
        }
        catch (Exception ex)
        {
            return new QuickStartOutcome(false, Loc.GetString("PreviewFailed", ex.Message));
        }
    }

    private static QuickStartOutcome Play(byte[] audio, int sampleRate)
    {
        if (audio.Length == 0)
            return new QuickStartOutcome(false, Loc.GetString("NoAudio"));
        AudioPreview.PlayPcm(audio, sampleRate, "vg_quickstart_");
        return QuickStartOutcome.Success;
    }
}
