using VoiceGarden.UI.Services;
using VoiceGarden.UI.ViewModels;
using Xunit;

namespace VoiceGarden.UI.Tests;

public class QuickStartViewModelTests
{
    /// <summary>Stands in for the catalogues, the registry and SAPI: nothing here touches the computer.</summary>
    private sealed class FakeActions : IQuickStartActions
    {
        public QuickStartSources Sources { get; set; } = QuickStartSources.Empty;
        public Exception? LoadThrows { get; set; }
        public List<QuickStartVoice> Installed { get; } = new();
        public QuickStartOutcome InstallResult { get; set; } = new(true, "", false, "Piper amy (VoiceGarden)");
        public QuickStartOutcome PreviewResult { get; set; } = QuickStartOutcome.Success;
        public bool IsAdapterRegistered { get; set; } = true;
        public bool CanRegisterAdapter { get; set; } = true;
        public QuickStartOutcome RegisterResult { get; set; } = QuickStartOutcome.Success;
        public int Registrations { get; private set; }
        public int Loads { get; private set; }

        public Task<QuickStartSources> LoadAsync(CancellationToken cancellationToken)
        {
            Loads++;
            if (LoadThrows != null) throw LoadThrows;
            return Task.FromResult(Sources);
        }

        public Task<QuickStartOutcome> InstallAsync(QuickStartVoice voice, IProgress<(int percent, string status)>? progress, CancellationToken cancellationToken)
        {
            if (InstallResult.Ok)
            {
                Installed.Add(voice);
                progress?.Report((50, "halfway"));
                // As SAPI would have it afterwards.
                Sources = Sources with
                {
                    Offline = Sources.Offline.Select(v => v.Id == voice.Id
                        ? v with { IsInstalled = true, InstalledName = InstallResult.InstalledName ?? "" } : v).ToList(),
                };
            }
            return Task.FromResult(InstallResult);
        }

        public string? PreviewedText { get; private set; }
        public QuickStartVoice? PreviewedVoice { get; private set; }
        public List<QuickStartVoice> Fetched { get; } = new();
        public QuickStartOutcome FetchResult { get; set; } = QuickStartOutcome.Success;

        public Task<QuickStartOutcome> DownloadAsync(QuickStartVoice voice, IProgress<(int percent, string status)>? progress, CancellationToken cancellationToken)
        {
            Fetched.Add(voice);
            if (FetchResult.Ok && voice.Source == QuickStartSource.OfflineModel)
            {
                // As the lists would have it afterwards.
                Sources = Sources with
                {
                    Offline = Sources.Offline.Select(v => v.Id == voice.Id ? v with { IsDownloaded = true } : v).ToList(),
                };
            }
            return Task.FromResult(FetchResult);
        }

        public Task<QuickStartOutcome> PreviewAsync(QuickStartVoice voice, string? text, CancellationToken cancellationToken)
        {
            PreviewedVoice = voice;
            PreviewedText = text;
            return Task.FromResult(PreviewResult);
        }

        public Task<QuickStartOutcome> RegisterAdapterAsync()
        {
            if (RegisterResult.Ok) Registrations++;
            return Task.FromResult(RegisterResult);
        }
    }

    private static QuickStartSources EnglishAndGerman() => new(
        new[]
        {
            new OfflineVoice("piper-en_US-amy-medium-int8", "sherpaonnx", "piper", "Amy", "en", "Female", "medium", 20, 1, false, false),
            new OfflineVoice("piper-en_US-ryan-medium-int8", "sherpaonnx", "piper", "Ryan", "en", "Male", "medium", 20, 1, false, false),
            new OfflineVoice("piper-de_DE-thorsten-medium-int8", "sherpaonnx", "piper", "Thorsten", "de", "Male", "medium", 20, 1, false,
                IsInstalled: true, InstalledName: "Thorsten (VoiceGarden)"),
        },
        new[]
        {
            new OnlineVoice("en-US-AvaNeural", "Ava", "en-US", "Female", false),
            new OnlineVoice("de-DE-KatjaNeural", "Katja", "de-DE", "Female", false),
        },
        new Dictionary<string, IReadOnlyList<string>> { ["Azure"] = new[] { "en" } },
        PreferredLocale: "de-DE");

    // The text function gives the key, and its arguments after a bar, so a
    // test can tell what was asked for.
    private static QuickStartViewModel Make(FakeActions actions) =>
        new(actions, (key, args) => args is null || args.Length == 0 ? key : $"{key}|{string.Join(",", args)}");

    [Fact]
    public async Task An_unverified_voice_is_heard_with_words_typed_for_it_and_is_not_chosen_by_default()
    {
        // An MMS model that is on this computer already, so that it can be heard.
        var mms = new OfflineVoice("mms_eng", "sherpaonnx", "MMS", "MMS", "en", "Neutral", "unknown", 0, 1, false, false,
            IsDownloaded: true, IsUnverified: true, LanguageName: "English");
        var actions = new FakeActions
        {
            Sources = new QuickStartSources(
                new[] { mms },
                new[] { new OnlineVoice("en-US-AvaNeural", "Ava", "en-US", "Female", false) },
                new Dictionary<string, IReadOnlyList<string>>(),
                PreferredLocale: "en-US"),
        };
        var vm = Make(actions);
        await vm.StartAsync();
        vm.NextCommand.Execute(null);

        // The language says what its one offline voice is.
        Assert.Equal("QuickStartBadgeOfflineUnverifiedOne · QuickStartBadgeOnline", vm.Languages.Single().Availability);

        // With a checked voice to go to, the unverified one is not chosen by default.
        var unverified = Assert.Single(vm.Suggestions, row => row.IsUnverified);
        Assert.Equal("mms_eng", unverified.Voice.Id);
        Assert.Equal("QuickStartUnverifiedNote", unverified.CautionNote);
        Assert.Equal("", unverified.PlainNote);
        Assert.Equal("en-US-AvaNeural", vm.SelectedVoice?.Voice.Id);
        Assert.False(vm.TypesPreview);
        Assert.True(vm.PreviewCommand.CanExecute(null));

        // Chosen, it is heard only with words typed for it, and those are what is read.
        vm.SelectedVoice = unverified;
        Assert.True(vm.TypesPreview);
        Assert.Equal("QuickStartTypeToHear|English", vm.PreviewWatermark);
        Assert.False(vm.PreviewCommand.CanExecute(null));
        vm.PreviewText = "  ";
        Assert.False(vm.PreviewCommand.CanExecute(null));
        vm.PreviewText = "hello there";
        Assert.True(vm.PreviewCommand.CanExecute(null));
        await vm.PreviewCommand.ExecuteAsync(null);
        Assert.Equal("hello there", actions.PreviewedText);

        // A checked voice is heard with the app's own line, and what was typed is not read.
        vm.SelectedVoice = vm.Suggestions.First(row => !row.IsUnverified);
        Assert.False(vm.TypesPreview);
        await vm.PreviewCommand.ExecuteAsync(null);
        Assert.Null(actions.PreviewedText);
    }

    [Fact]
    public async Task Where_an_unverified_voice_is_all_a_language_has_it_is_what_is_chosen()
    {
        var mms = new OfflineVoice("mms_guj", "sherpaonnx", "MMS", "MMS", "gu", "Neutral", "unknown", 0, 1, false, false,
            IsUnverified: true, LanguageName: "Gujarati");
        var actions = new FakeActions
        {
            Sources = new QuickStartSources(new[] { mms }, Array.Empty<OnlineVoice>(),
                new Dictionary<string, IReadOnlyList<string>>(), PreferredLocale: "gu-IN"),
        };
        var vm = Make(actions);
        await vm.StartAsync();

        var gujarati = Assert.Single(vm.Languages);
        Assert.Equal("gu", gujarati.Language.Key);
        vm.NextCommand.Execute(null);

        // With nothing checked to go to, the unverified voice is what is chosen, and says so.
        Assert.Equal("mms_guj", vm.SelectedVoice?.Voice.Id);
        Assert.True(vm.TypesPreview);
        Assert.Equal("QuickStartUnverifiedNote", vm.SelectedVoice?.CautionNote);
        Assert.True(vm.InstallCommand.CanExecute(null));
    }

    [Fact]
    public async Task A_language_every_service_has_names_three_and_counts_the_rest()
    {
        var five = new QuickStartSources(Array.Empty<OfflineVoice>(), Array.Empty<OnlineVoice>(),
            new Dictionary<string, IReadOnlyList<string>>
            {
                ["Azure"] = new[] { "en" }, ["OpenAI"] = new[] { "en" }, ["ElevenLabs"] = new[] { "en" },
                ["AWS Polly"] = new[] { "en" }, ["Mistral"] = new[] { "en" },
            },
            PreferredLocale: "en-US");
        var vm = Make(new FakeActions { Sources = five });
        await vm.StartAsync();
        Assert.Equal("QuickStartKeyNoteMore|Azure, OpenAI, ElevenLabs,2", Assert.Single(vm.Languages).KeyNote);

        // Up to three are all named.
        var three = five with
        {
            KeyedEngineLanguages = new Dictionary<string, IReadOnlyList<string>>
            {
                ["Azure"] = new[] { "en" }, ["OpenAI"] = new[] { "en" }, ["ElevenLabs"] = new[] { "en" },
            },
        };
        vm = Make(new FakeActions { Sources = three });
        await vm.StartAsync();
        Assert.Equal("QuickStartKeyNote|Azure, OpenAI, ElevenLabs", Assert.Single(vm.Languages).KeyNote);
    }

    // An offline voice as the lists have it before anything is fetched.
    private static OfflineVoice NotHere(string id, string key, bool unverified = false, string clip = "") =>
        new(id, "sherpaonnx", "piper", id, key, "Neutral", "medium", 20, 1, false, false, IsUnverified: unverified, PreviewUrl: clip);

    [Fact]
    public async Task An_offline_voice_with_a_clip_is_heard_from_it_without_a_download()
    {
        var actions = new FakeActions
        {
            Sources = new QuickStartSources(new[] { NotHere("mms_abi", "abi", unverified: true, clip: "https://example.test/abi.wav") },
                Array.Empty<OnlineVoice>(), new Dictionary<string, IReadOnlyList<string>>(), PreferredLocale: "abi"),
        };
        var vm = Make(actions);
        await vm.StartAsync();
        vm.NextCommand.Execute(null);

        Assert.True(vm.PlaysClip);
        // Words typed for it could not be used yet, so there is nowhere to type them.
        Assert.False(vm.TypesPreview);
        Assert.Equal("QuickStartClipNote", vm.HearItNote);
        Assert.True(vm.PreviewCommand.CanExecute(null));

        await vm.PreviewCommand.ExecuteAsync(null);
        Assert.Empty(actions.Fetched);
        Assert.Equal("mms_abi", actions.PreviewedVoice?.Id);
    }

    [Fact]
    public async Task An_offline_voice_with_no_clip_is_fetched_before_it_is_heard()
    {
        var actions = new FakeActions
        {
            Sources = new QuickStartSources(new[] { NotHere("mms_xxx", "xxx", unverified: true) },
                Array.Empty<OnlineVoice>(), new Dictionary<string, IReadOnlyList<string>>(), PreferredLocale: "en-US"),
        };
        var vm = Make(actions);
        await vm.StartAsync();
        vm.NextCommand.Execute(null);

        Assert.Equal("QuickStartDownloadToHearNote", vm.HearItNote);
        Assert.True(vm.TypesPreview);
        Assert.False(vm.PreviewCommand.CanExecute(null)); // words of its own language first
        vm.PreviewText = "hello";
        Assert.True(vm.PreviewCommand.CanExecute(null));

        var pageChanges = 0;
        vm.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(vm.CurrentPage)) pageChanges++; };
        await vm.PreviewCommand.ExecuteAsync(null);

        Assert.Equal(new[] { "mms_xxx" }, actions.Fetched.Select(voice => voice.Id));
        Assert.Equal("mms_xxx", actions.PreviewedVoice?.Id);
        Assert.True(actions.PreviewedVoice?.IsDownloaded);
        Assert.Equal("hello", actions.PreviewedText);
        Assert.Equal(QuickStartViewModel.Page.Voice, vm.CurrentPage);
        Assert.Equal(2, pageChanges); // to the busy page, and back
        Assert.False(vm.IsInstalling);
    }

    [Fact]
    public async Task The_voice_page_says_how_many_of_the_offline_voices_it_lists_and_can_list_them_all()
    {
        var voices = Enumerable.Range(1, 5)
            .Select(n => new OfflineVoice($"piper-en_US-v{n}-medium", "sherpaonnx", "piper", $"V{n}", "en", "Neutral", "medium", 20, 1, false, false))
            .ToList();
        var actions = new FakeActions
        {
            Sources = new QuickStartSources(voices, Array.Empty<OnlineVoice>(), new Dictionary<string, IReadOnlyList<string>>(), PreferredLocale: "en-US"),
        };
        var vm = Make(actions);
        await vm.StartAsync();
        Assert.Equal("QuickStartBadgeOffline|5", Assert.Single(vm.Languages).Availability);
        vm.NextCommand.Execute(null);

        // The shortlist: two voices, and the row says so.
        Assert.Equal(2, vm.Suggestions.Count(row => row.IsOffline));
        Assert.Equal("QuickStartShowingSomeVoices|2,5,English", vm.VoicesCountNote);
        Assert.Equal("QuickStartShowAll", vm.AllVoicesButtonText);
        Assert.True(vm.CanToggleAllVoices);

        vm.ToggleAllVoicesCommand.Execute(null);
        Assert.Equal(5, vm.Suggestions.Count(row => row.IsOffline));
        Assert.Equal("QuickStartShowingAllVoices|5,English", vm.VoicesCountNote);
        Assert.Equal("QuickStartShowSuggested", vm.AllVoicesButtonText);
        // The suggested ones first, and the voice chosen still chosen.
        Assert.Equal("piper-en_US-v1-medium", vm.Suggestions[0].Voice.Id);
        Assert.Equal("piper-en_US-v1-medium", vm.SelectedVoice?.Voice.Id);

        vm.ToggleAllVoicesCommand.Execute(null);
        Assert.Equal(2, vm.Suggestions.Count(row => row.IsOffline));
    }

    private static async Task<QuickStartViewModel> OnTheVoicePageForEnglishAsync(FakeActions actions)
    {
        var vm = Make(actions);
        await vm.StartAsync();
        vm.SelectedLanguage = vm.Languages.Single(row => row.Language.Key == "en");
        vm.NextCommand.Execute(null);
        Assert.Equal(QuickStartViewModel.Page.Voice, vm.CurrentPage);
        return vm;
    }

    [Fact]
    public async Task Starting_fills_the_languages_offers_the_users_own_first_and_reads_once()
    {
        var actions = new FakeActions { Sources = EnglishAndGerman() };
        var vm = Make(actions);

        await vm.StartAsync();
        await vm.StartAsync();

        Assert.Equal(1, actions.Loads);
        Assert.Equal(QuickStartViewModel.Page.Language, vm.CurrentPage);
        Assert.False(vm.IsLoading);
        Assert.Equal(new[] { "de", "en" }, vm.Languages.Select(row => row.Language.Key));
        Assert.Equal("de", vm.SelectedLanguage?.Language.Key);
        Assert.Equal("QuickStartStepOf|1", vm.StepCount);
    }

    [Fact]
    public async Task Each_language_shows_what_it_has_and_which_services_need_a_key()
    {
        var actions = new FakeActions { Sources = EnglishAndGerman() };
        var vm = Make(actions);
        await vm.StartAsync();

        var english = vm.Languages.Single(row => row.Language.Key == "en");
        Assert.Equal("QuickStartBadgeOffline|2 · QuickStartBadgeOnline", english.Availability);
        Assert.Equal("QuickStartKeyNote|Azure", english.KeyNote);
        Assert.True(english.HasKeyNote);

        var german = vm.Languages.Single(row => row.Language.Key == "de");
        Assert.Equal("QuickStartBadgeOfflineOne · QuickStartBadgeOnline", german.Availability);
        Assert.False(german.HasKeyNote);
    }

    [Fact]
    public async Task Choosing_the_language_shows_its_shortlist_with_the_recommended_voice_selected()
    {
        var actions = new FakeActions { Sources = EnglishAndGerman() };
        var vm = await OnTheVoicePageForEnglishAsync(actions);

        Assert.Equal(
            new[] { "piper-en_US-amy-medium-int8", "piper-en_US-ryan-medium-int8", "en-US-AvaNeural" },
            vm.Suggestions.Select(row => row.Voice.Id));
        Assert.True(vm.HasSuggestions);
        Assert.Equal("QuickStartVoicesFor|English", vm.VoicePageHeading);
        Assert.Equal("Amy", vm.SelectedVoice?.Title);
        Assert.Equal("Piper", vm.SelectedVoice?.Family);
        Assert.Equal("QuickStartNoteRecommended", vm.SelectedVoice?.Note);
        Assert.Equal("QuickStartKindOfflineSize|20", vm.SelectedVoice?.Kind);
        Assert.Equal("QuickStartFamilyEdge · en-US", vm.Suggestions[2].Family);
        Assert.Equal("QuickStartKindOnline · QuickStartGenderFemale", vm.Suggestions[2].Kind);
        Assert.Equal("QuickStartInstall", vm.InstallButtonText);
    }

    [Fact]
    public async Task Without_a_language_there_is_no_next()
    {
        var vm = Make(new FakeActions { Sources = EnglishAndGerman() });
        await vm.StartAsync();

        Assert.True(vm.NextCommand.CanExecute(null));
        vm.SelectedLanguage = null;
        Assert.False(vm.NextCommand.CanExecute(null));
    }

    [Fact]
    public async Task Installing_ends_on_the_done_page_with_the_voice_name_as_sapi_has_it()
    {
        var actions = new FakeActions { Sources = EnglishAndGerman() };
        var vm = await OnTheVoicePageForEnglishAsync(actions);

        await vm.InstallCommand.ExecuteAsync(null);

        Assert.Equal(new[] { "piper-en_US-amy-medium-int8" }, actions.Installed.Select(voice => voice.Id));
        Assert.Equal(QuickStartViewModel.Page.Done, vm.CurrentPage);
        Assert.False(vm.IsInstalling);
        Assert.False(vm.HasProblem);
        // The name read back from SAPI, not the name the list used.
        Assert.Equal("Piper amy (VoiceGarden)", vm.DoneVoiceName);
        Assert.Equal("QuickStartDoneTitle|Piper amy (VoiceGarden)", vm.DoneTitle);
        Assert.Equal("QuickStartDoneDetail|Piper amy (VoiceGarden)", vm.DoneDetail);
        Assert.Equal("QuickStartStepReady", vm.StepCount);
    }

    [Fact]
    public async Task The_adapter_is_registered_before_the_voice_is_installed()
    {
        var actions = new FakeActions { Sources = EnglishAndGerman(), IsAdapterRegistered = false };
        var vm = await OnTheVoicePageForEnglishAsync(actions);

        await vm.InstallCommand.ExecuteAsync(null);

        Assert.Equal(1, actions.Registrations);
        Assert.Single(actions.Installed);
        Assert.Equal(QuickStartViewModel.Page.Done, vm.CurrentPage);
    }

    [Fact]
    public async Task With_no_adapter_to_register_it_says_so_and_installs_nothing()
    {
        var actions = new FakeActions { Sources = EnglishAndGerman(), IsAdapterRegistered = false, CanRegisterAdapter = false };
        var vm = await OnTheVoicePageForEnglishAsync(actions);

        await vm.InstallCommand.ExecuteAsync(null);

        Assert.Equal(0, actions.Registrations);
        Assert.Empty(actions.Installed);
        Assert.Equal(QuickStartViewModel.Page.Voice, vm.CurrentPage);
        Assert.Equal("QuickStartAdapterMissing", vm.ProblemText);
        Assert.False(vm.IsInstalling);
    }

    [Fact]
    public async Task A_registration_that_did_not_work_stops_there()
    {
        var actions = new FakeActions
        {
            Sources = EnglishAndGerman(),
            IsAdapterRegistered = false,
            RegisterResult = new QuickStartOutcome(false, "QuickStartAdapterFailed"),
        };
        var vm = await OnTheVoicePageForEnglishAsync(actions);

        await vm.InstallCommand.ExecuteAsync(null);

        Assert.Empty(actions.Installed);
        Assert.Equal(QuickStartViewModel.Page.Voice, vm.CurrentPage);
        Assert.Equal("QuickStartAdapterFailed", vm.ProblemText);
    }

    [Fact]
    public async Task A_failed_install_says_why_and_stays_to_choose_again()
    {
        var actions = new FakeActions { Sources = EnglishAndGerman(), InstallResult = new QuickStartOutcome(false, "Download failed for the voice.") };
        var vm = await OnTheVoicePageForEnglishAsync(actions);

        await vm.InstallCommand.ExecuteAsync(null);

        Assert.Equal(QuickStartViewModel.Page.Voice, vm.CurrentPage);
        Assert.Equal("Download failed for the voice.", vm.ProblemText);
        Assert.False(vm.IsInstalling);
        Assert.True(vm.InstallCommand.CanExecute(null));
    }

    [Fact]
    public async Task A_cancelled_install_says_it_was_cancelled()
    {
        var actions = new FakeActions { Sources = EnglishAndGerman(), InstallResult = new QuickStartOutcome(false, "", Cancelled: true) };
        var vm = await OnTheVoicePageForEnglishAsync(actions);

        await vm.InstallCommand.ExecuteAsync(null);

        Assert.Equal(QuickStartViewModel.Page.Voice, vm.CurrentPage);
        Assert.Equal("InstallCancelled", vm.ProblemText);
    }

    [Fact]
    public async Task An_installed_voice_needs_no_installing_and_is_named_as_it_was()
    {
        var actions = new FakeActions { Sources = EnglishAndGerman() };
        var vm = Make(actions);
        await vm.StartAsync();
        vm.NextCommand.Execute(null);   // German is the user's own language, selected first
        var installed = vm.Suggestions.Single(row => row.Voice.Id == "piper-de_DE-thorsten-medium-int8");
        Assert.True(installed.IsInstalled);
        vm.SelectedVoice = installed;
        Assert.Equal("QuickStartAlreadyInstalled", vm.InstallButtonText);

        await vm.InstallCommand.ExecuteAsync(null);

        Assert.Empty(actions.Installed);
        Assert.Equal(QuickStartViewModel.Page.Done, vm.CurrentPage);
        Assert.Equal("Thorsten (VoiceGarden)", vm.DoneVoiceName);
    }

    [Fact]
    public async Task Another_voice_then_back_then_forward_again()
    {
        var actions = new FakeActions { Sources = EnglishAndGerman() };
        var vm = await OnTheVoicePageForEnglishAsync(actions);
        await vm.InstallCommand.ExecuteAsync(null);
        Assert.Equal(QuickStartViewModel.Page.Done, vm.CurrentPage);

        await vm.PickAnotherCommand.ExecuteAsync(null);
        Assert.Equal(QuickStartViewModel.Page.Voice, vm.CurrentPage);
        // What was just installed is now said to be installed, and the choice moves to the next voice.
        var installed = vm.Suggestions.Single(row => row.Voice.Id == "piper-en_US-amy-medium-int8");
        Assert.True(installed.IsInstalled);
        Assert.Equal("QuickStartInstalled", installed.Installed);
        Assert.Equal("piper-en_US-ryan-medium-int8", vm.SelectedVoice?.Voice.Id);

        vm.BackCommand.Execute(null);
        Assert.Equal(QuickStartViewModel.Page.Language, vm.CurrentPage);

        vm.NextCommand.Execute(null);
        Assert.Equal(QuickStartViewModel.Page.Voice, vm.CurrentPage);
        Assert.NotEmpty(vm.Suggestions);
    }

    [Fact]
    public async Task A_voice_that_is_not_on_the_computer_yet_is_fetched_to_be_heard()
    {
        var actions = new FakeActions { Sources = EnglishAndGerman() };
        var vm = await OnTheVoicePageForEnglishAsync(actions);

        // The recommended offline voice: its model is not here yet, and that is said.
        Assert.Equal("piper-en_US-amy-medium-int8", vm.SelectedVoice?.Voice.Id);
        Assert.Equal("QuickStartDownloadToHearNote", vm.HearItNote);
        Assert.True(vm.PreviewCommand.CanExecute(null));

        await vm.PreviewCommand.ExecuteAsync(null);
        Assert.Equal(new[] { "piper-en_US-amy-medium-int8" }, actions.Fetched.Select(voice => voice.Id));
        Assert.Equal("piper-en_US-amy-medium-int8", actions.PreviewedVoice?.Id);
        Assert.Equal("", vm.HearItNote); // its model is here now

        // An online voice is heard as it is.
        vm.SelectedVoice = vm.Suggestions.Single(row => row.Voice.Id == "en-US-AvaNeural");
        Assert.Equal("", vm.HearItNote);
        Assert.True(vm.PreviewCommand.CanExecute(null));
    }

    [Fact]
    public async Task What_a_screen_reader_says_for_a_row_is_its_content_not_its_class()
    {
        var actions = new FakeActions { Sources = EnglishAndGerman() };
        var vm = await OnTheVoicePageForEnglishAsync(actions);

        var english = vm.Languages.Single(row => row.Language.Key == "en");
        Assert.Equal("English, English. QuickStartBadgeOffline|2 · QuickStartBadgeOnline. QuickStartKeyNote|Azure", english.ToString());

        var installed = vm.Suggestions.Single(row => row.Voice.Id == "piper-en_US-ryan-medium-int8");
        Assert.Equal("Ryan, Piper. QuickStartKindOfflineSize|20", installed.ToString());
        Assert.Equal("Amy, Piper. QuickStartKindOfflineSize|20. QuickStartNoteRecommended", vm.SelectedVoice?.ToString());
    }

    [Fact]
    public void Finish_asks_for_the_window_to_close()
    {
        var vm = Make(new FakeActions());
        var closed = 0;
        vm.RequestClose += () => closed++;

        vm.FinishCommand.Execute(null);

        Assert.Equal(1, closed);
    }

    [Fact]
    public async Task Offline_only_hides_languages_and_voices_that_need_the_internet()
    {
        var actions = new FakeActions
        {
            Sources = new QuickStartSources(
                new[] { new OfflineVoice("piper-en_US-amy-medium-int8", "sherpaonnx", "piper", "Amy", "en", "Female", "medium", 20, 1, false, false) },
                new[] { new OnlineVoice("en-US-AvaNeural", "Ava", "en-US", "Female", false), new OnlineVoice("ja-JP-NanamiNeural", "Nanami", "ja-JP", "Female", false) },
                new Dictionary<string, IReadOnlyList<string>>(),
                "en-US"),
        };
        var vm = Make(actions);
        await vm.StartAsync();
        Assert.Equal(new[] { "en", "ja" }, vm.Languages.Select(row => row.Language.Key).OrderBy(key => key));

        vm.OfflineOnly = true;

        Assert.Equal(new[] { "en" }, vm.Languages.Select(row => row.Language.Key));
        vm.NextCommand.Execute(null);
        Assert.DoesNotContain(vm.Suggestions, row => !row.IsOffline);
    }

    [Fact]
    public async Task The_language_list_can_be_typed_into_by_either_name()
    {
        var actions = new FakeActions { Sources = EnglishAndGerman() };
        var vm = Make(actions);
        await vm.StartAsync();

        vm.LanguageFilter = "ger";
        Assert.Equal(new[] { "de" }, vm.Languages.Select(row => row.Language.Key));

        vm.LanguageFilter = "engl";
        Assert.Equal(new[] { "en" }, vm.Languages.Select(row => row.Language.Key));

        vm.LanguageFilter = "deutsch";
        Assert.Equal(new[] { "de" }, vm.Languages.Select(row => row.Language.Key));

        vm.LanguageFilter = "zz";
        Assert.Empty(vm.Languages);
        Assert.True(vm.NoLanguages);
        Assert.Null(vm.SelectedLanguage);
    }

    [Fact]
    public async Task A_language_with_only_online_voices_comes_back_once_they_are_allowed()
    {
        var actions = new FakeActions
        {
            Sources = new QuickStartSources(
                Array.Empty<OfflineVoice>(),
                new[] { new OnlineVoice("ja-JP-NanamiNeural", "Nanami", "ja-JP", "Female", false) },
                new Dictionary<string, IReadOnlyList<string>>(),
                "ja-JP"),
        };
        var vm = Make(actions);
        await vm.StartAsync();
        Assert.Equal("ja", vm.SelectedLanguage?.Language.Key);

        vm.OfflineOnly = true;
        Assert.Empty(vm.Languages);
        Assert.Null(vm.SelectedLanguage);
        Assert.False(vm.NextCommand.CanExecute(null));

        vm.OfflineOnly = false;
        Assert.Equal("ja", vm.SelectedLanguage?.Language.Key);
        vm.NextCommand.Execute(null);
        Assert.Equal("ja-JP-NanamiNeural", Assert.Single(vm.Suggestions).Voice.Id);
        Assert.Equal(QuickStartNote.Recommended, vm.Suggestions[0].Voice.Note);
    }

    [Fact]
    public async Task When_the_voices_cannot_be_listed_it_says_why()
    {
        var actions = new FakeActions { LoadThrows = new InvalidOperationException("boom") };
        var vm = Make(actions);

        await vm.StartAsync();

        Assert.Equal("QuickStartLoadProblem|boom", vm.ProblemText);
        Assert.True(vm.HasProblem);
        Assert.False(vm.IsLoading);
        Assert.Empty(vm.Languages);
        Assert.False(vm.NextCommand.CanExecute(null));
    }

    [Fact]
    public async Task When_online_voices_cannot_be_listed_it_says_so_on_the_language_page()
    {
        var actions = new FakeActions { Sources = EnglishAndGerman() with { Online = Array.Empty<OnlineVoice>(), OnlineProblem = "no internet" } };
        var vm = Make(actions);

        await vm.StartAsync();

        Assert.Equal("QuickStartOnlineProblem|no internet", vm.OnlineNote);
        Assert.True(vm.HasOnlineNote);
        Assert.False(vm.HasProblem);
    }

    [Fact]
    public async Task A_preview_that_cannot_be_played_says_why()
    {
        var actions = new FakeActions { Sources = EnglishAndGerman(), PreviewResult = new QuickStartOutcome(false, "Preview failed: offline") };
        var vm = await OnTheVoicePageForEnglishAsync(actions);
        vm.SelectedVoice = vm.Suggestions.Single(row => row.Voice.Id == "en-US-AvaNeural");

        await vm.PreviewCommand.ExecuteAsync(null);

        Assert.Equal("Preview failed: offline", vm.ProblemText);
        Assert.Equal(QuickStartViewModel.Page.Voice, vm.CurrentPage);
    }

    [Fact]
    public async Task Usage_data_is_not_shared_unless_asked_for()
    {
        var actions = new FakeActions { Sources = EnglishAndGerman() };
        var vm = await OnTheVoicePageForEnglishAsync(actions);

        Assert.False(vm.ShareUsageData);
        await vm.InstallCommand.ExecuteAsync(null);
        Assert.False(vm.ShareUsageData);
    }
}
