using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using VoiceGarden.UI.Services;

namespace VoiceGarden.UI.ViewModels;

/// <summary>What the quick start has to work with, once the catalogues are read.</summary>
public sealed record QuickStartSources(
    IReadOnlyList<OfflineVoice> Offline,
    IReadOnlyList<OnlineVoice> Online,
    IReadOnlyDictionary<string, IReadOnlyList<string>> KeyedEngineLanguages,
    string PreferredLocale,
    string OnlineProblem = "")
{
    public static readonly QuickStartSources Empty = new(
        Array.Empty<OfflineVoice>(),
        Array.Empty<OnlineVoice>(),
        new Dictionary<string, IReadOnlyList<string>>(),
        "");
}

/// <summary>
/// How an action of the quick start ended. <paramref name="Message"/> says why
/// when it did not; <paramref name="InstalledName"/> is the voice's name in SAPI
/// once it is installed — what a speech app shows.
/// </summary>
public sealed record QuickStartOutcome(bool Ok, string Message, bool Cancelled = false, string? InstalledName = null)
{
    public static readonly QuickStartOutcome Success = new(true, "");
}

/// <summary>
/// Everything the quick start needs done: reading the catalogues, installing a
/// voice, playing it, and the adapter's registration. The app supplies the real
/// one; tests supply their own.
/// </summary>
public interface IQuickStartActions
{
    Task<QuickStartSources> LoadAsync(CancellationToken cancellationToken);

    /// <summary>Downloads the voice if it is not on this computer, then installs it to SAPI.</summary>
    Task<QuickStartOutcome> InstallAsync(QuickStartVoice voice, IProgress<(int percent, string status)>? progress, CancellationToken cancellationToken);

    /// <summary>
    /// Plays a short sample in the voice: <paramref name="text"/> where some
    /// is given, and otherwise the app's own line for the voice's language.
    /// </summary>
    Task<QuickStartOutcome> PreviewAsync(QuickStartVoice voice, string? text, CancellationToken cancellationToken);

    /// <summary>Whether every adapter installed on this computer is registered with SAPI.</summary>
    bool IsAdapterRegistered { get; }

    /// <summary>Whether the adapter is installed here at all, so that it can be registered.</summary>
    bool CanRegisterAdapter { get; }

    Task<QuickStartOutcome> RegisterAdapterAsync();
}

/// <summary>A language as the list shows it.</summary>
public sealed class QuickStartLanguageRow
{
    public required QuickStartLanguage Language { get; init; }
    public string NativeName => Language.NativeName;
    public string EnglishName => Language.EnglishName;

    /// <summary>What exists for it, in a line: "12 offline · free online".</summary>
    public required string Availability { get; init; }

    /// <summary>Services that need a key and are known to list it; empty when none is.</summary>
    public required string KeyNote { get; init; }
    public bool HasKeyNote => KeyNote.Length > 0;

    // What a screen reader says for the row: automation takes an item's name
    // from this, and would otherwise read the name of its class.
    public override string ToString() =>
        $"{NativeName}, {EnglishName}. {Availability}{(KeyNote.Length > 0 ? ". " + KeyNote : "")}";
}

/// <summary>A voice as the list shows it.</summary>
public sealed class QuickStartVoiceRow
{
    public required QuickStartVoice Voice { get; init; }
    public string Title => Voice.DisplayName;

    /// <summary>Whose voice it is: "Piper", "Kokoro", "Microsoft Edge · en-GB".</summary>
    public required string Family { get; init; }

    /// <summary>What it asks of you: "Works offline · 20 MB", "Online · free · no key · female".</summary>
    public required string Kind { get; init; }

    /// <summary>Why it is here: "Recommended", "Higher quality"; empty when there is nothing to add.</summary>
    public required string Note { get; init; }
    public bool HasNote => Note.Length > 0;

    /// <summary>"Installed", when it is; empty when it is not.</summary>
    public required string Installed { get; init; }

    public bool IsInstalled => Voice.IsInstalled;
    public bool IsOffline => Voice.IsOffline;

    /// <summary>
    /// The runtime has not checked this voice. Its note says so — in the
    /// colour of a caution, not of a recommendation.
    /// </summary>
    public bool IsUnverified => Voice.IsUnverified;
    public bool NoteIsCaution => Voice.IsUnverified;

    /// <summary>The note, when it is neither a caution nor absent; empty otherwise.</summary>
    public string PlainNote => NoteIsCaution ? "" : Note;

    /// <summary>The note, when it is a caution; empty otherwise.</summary>
    public string CautionNote => NoteIsCaution ? Note : "";

    public override string ToString() =>
        $"{Title}, {Family}. {Kind}{(Note.Length > 0 ? ". " + Note : "")}{(Installed.Length > 0 ? ". " + Installed : "")}";
}

/// <summary>
/// The quick start: choose a language, choose a voice, have it installed.
/// Three pages and a done page, and nothing here touches the computer except
/// through <see cref="IQuickStartActions"/>.
/// </summary>
public partial class QuickStartViewModel : ObservableObject
{
    public enum Page { Language, Voice, Installing, Done }

    private readonly IQuickStartActions _actions;
    private readonly Func<string, object?[]?, string> _text;
    private QuickStartSources _sources = QuickStartSources.Empty;
    private CancellationTokenSource? _cancellation;
    private bool _started;

    /// <param name="actions">What does the work.</param>
    /// <param name="text">Gives a string of the UI's language for a key, with its arguments.</param>
    public QuickStartViewModel(IQuickStartActions actions, Func<string, object?[]?, string> text)
    {
        _actions = actions;
        _text = text;
    }

    private string T(string key) => _text(key, null);
    private string T(string key, params object?[] args) => _text(key, args);

    /// <summary>The user is finished; the window may close.</summary>
    public event Action? RequestClose;

    // ----- which page -----

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsLanguagePage))]
    [NotifyPropertyChangedFor(nameof(IsVoicePage))]
    [NotifyPropertyChangedFor(nameof(IsInstallingPage))]
    [NotifyPropertyChangedFor(nameof(IsDonePage))]
    [NotifyPropertyChangedFor(nameof(PageTitle))]
    [NotifyPropertyChangedFor(nameof(StepCount))]
    private Page currentPage = Page.Language;

    public bool IsLanguagePage => CurrentPage == Page.Language;
    public bool IsVoicePage => CurrentPage == Page.Voice;
    public bool IsInstallingPage => CurrentPage == Page.Installing;
    public bool IsDonePage => CurrentPage == Page.Done;

    public string PageTitle => CurrentPage switch
    {
        Page.Language => T("QuickStartStepLanguage"),
        Page.Voice => T("QuickStartStepVoice"),
        Page.Installing => T("QuickStartStepInstall"),
        _ => T("QuickStartStepDone"),
    };

    public string StepCount => CurrentPage == Page.Done
        ? T("QuickStartStepReady")
        : T("QuickStartStepOf", (int)CurrentPage + 1);

    // ----- loading, and what went wrong -----

    [ObservableProperty] private bool isLoading;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasProblem))]
    private string problemText = "";

    public bool HasProblem => ProblemText.Length > 0;

    // ----- the language -----

    [ObservableProperty] private string languageFilter = "";
    partial void OnLanguageFilterChanged(string value) => RebuildLanguages();

    [ObservableProperty] private bool offlineOnly;
    partial void OnOfflineOnlyChanged(bool value) => RebuildLanguages();

    public ObservableCollection<QuickStartLanguageRow> Languages { get; } = new();

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(NextCommand))]
    [NotifyPropertyChangedFor(nameof(VoicePageHeading))]
    [NotifyPropertyChangedFor(nameof(NoSuggestionsText))]
    private QuickStartLanguageRow? selectedLanguage;

    public bool NoLanguages => Languages.Count == 0;

    /// <summary>Why there are no online voices, when the list of them could not be had.</summary>
    public string OnlineNote => _sources.OnlineProblem.Length == 0 ? "" : T("QuickStartOnlineProblem", _sources.OnlineProblem);
    public bool HasOnlineNote => _sources.OnlineProblem.Length > 0;

    // ----- the voice -----

    public ObservableCollection<QuickStartVoiceRow> Suggestions { get; } = new();

    public string VoicePageHeading => SelectedLanguage is null
        ? T("QuickStartStepVoice")
        : T("QuickStartVoicesFor", SelectedLanguage.NativeName);

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(InstallCommand))]
    [NotifyCanExecuteChangedFor(nameof(PreviewCommand))]
    [NotifyPropertyChangedFor(nameof(InstallButtonText))]
    [NotifyPropertyChangedFor(nameof(CanHearSelected))]
    [NotifyPropertyChangedFor(nameof(TypesPreview))]
    [NotifyPropertyChangedFor(nameof(PreviewWatermark))]
    private QuickStartVoiceRow? selectedVoice;

    /// <summary>What the user typed, to hear an unverified voice with.</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(PreviewCommand))]
    private string previewText = "";

    /// <summary>
    /// The chosen voice is heard with words typed for it. An unverified voice
    /// reads only its own language's script, and the app has a line in few of
    /// their languages: its sample would be a second of noise, which would
    /// sound like a bad voice.
    /// </summary>
    public bool TypesPreview => SelectedVoice?.Voice.IsUnverified == true;

    public string PreviewWatermark => T("QuickStartTypeToHear", SelectedLanguage?.Language.EnglishName ?? "");

    public bool HasSuggestions => Suggestions.Count > 0;

    /// <summary>Whether the chosen voice can be played where it is; an offline one cannot until its model is here.</summary>
    public bool CanHearSelected => SelectedVoice?.Voice.CanHear == true;

    public string NoSuggestionsText => SelectedLanguage is null
        ? ""
        : T("QuickStartNoVoices", SelectedLanguage.NativeName);

    public string InstallButtonText => SelectedVoice?.Voice.IsInstalled == true
        ? T("QuickStartAlreadyInstalled")
        : T("QuickStartInstall");

    // ----- installing -----

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(InstallCommand))]
    [NotifyCanExecuteChangedFor(nameof(PreviewCommand))]
    private bool isInstalling;

    [ObservableProperty] private string installStatus = "";
    [ObservableProperty] private int installProgress;
    [ObservableProperty] private string installingName = "";

    // ----- done -----

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(DoneTitle))]
    [NotifyPropertyChangedFor(nameof(DoneDetail))]
    private string doneVoiceName = "";

    [ObservableProperty] private bool shareUsageData;

    public string DoneTitle => DoneVoiceName.Length == 0
        ? T("QuickStartDoneHeading")
        : T("QuickStartDoneTitle", DoneVoiceName);

    /// <summary>What to do next: which voice to pick in the speech app, and to reopen it if it was open.</summary>
    public string DoneDetail => DoneVoiceName.Length == 0 ? "" : T("QuickStartDoneDetail", DoneVoiceName);

    // ----- what happens -----

    /// <summary>Reads the catalogues and fills the language list. Call once, when the window opens.</summary>
    public async Task StartAsync()
    {
        if (_started) return;
        _started = true;
        IsLoading = true;
        try
        {
            _sources = await _actions.LoadAsync(CancellationToken.None);
            OnPropertyChanged(nameof(OnlineNote));
            OnPropertyChanged(nameof(HasOnlineNote));
            RebuildLanguages();

            // Their own language first; English is where every voice is.
            var preferred = LanguageKey.TwoLetter(_sources.PreferredLocale);
            SelectedLanguage = Languages.FirstOrDefault(row => preferred != null && LanguageKey.EqualsKey(row.Language.Key, preferred))
                            ?? Languages.FirstOrDefault(row => LanguageKey.EqualsKey(row.Language.Key, "en"))
                            ?? Languages.FirstOrDefault();
        }
        catch (Exception ex)
        {
            ProblemText = T("QuickStartLoadProblem", ex.Message);
        }
        finally
        {
            IsLoading = false;
        }
    }

    private void RebuildLanguages()
    {
        var selected = SelectedLanguage?.Language.Key;
        var filter = LanguageFilter.Trim();

        Languages.Clear();
        foreach (var language in QuickStartCatalog.Languages(_sources.Offline, _sources.Online, _sources.KeyedEngineLanguages, OfflineOnly))
        {
            if (filter.Length > 0
                && !language.NativeName.Contains(filter, StringComparison.OrdinalIgnoreCase)
                && !language.EnglishName.Contains(filter, StringComparison.OrdinalIgnoreCase)
                && !LanguageKey.EqualsKey(language.Key, filter))
                continue;

            var parts = new List<string>();
            if (language.OfflineVoices > 0)
                parts.Add(language.OfflineVoices == 1
                    ? T("QuickStartBadgeOfflineOne")
                    : T("QuickStartBadgeOffline", language.OfflineVoices));
            // A voice the runtime has not checked is counted, and said to be
            // what it is: "2 offline · 1 offline, unverified · Free online".
            if (language.UnverifiedOfflineVoices > 0)
                parts.Add(language.UnverifiedOfflineVoices == 1
                    ? T("QuickStartBadgeOfflineUnverifiedOne")
                    : T("QuickStartBadgeOfflineUnverified", language.UnverifiedOfflineVoices));
            if (language.HasFreeOnline)
                parts.Add(T("QuickStartBadgeOnline"));

            Languages.Add(new QuickStartLanguageRow
            {
                Language = language,
                Availability = string.Join(" · ", parts),
                // Three services are named and the rest counted: for a language
                // every service has, the row is not the place to list them all.
                KeyNote = language.KeyedEngines.Count switch
                {
                    0 => "",
                    > 3 => T("QuickStartKeyNoteMore", string.Join(", ", language.KeyedEngines.Take(3)), language.KeyedEngines.Count - 3),
                    _ => T("QuickStartKeyNote", string.Join(", ", language.KeyedEngines)),
                },
            });
        }

        OnPropertyChanged(nameof(NoLanguages));
        SelectedLanguage = Languages.FirstOrDefault(row => selected != null && LanguageKey.EqualsKey(row.Language.Key, selected))
                        ?? Languages.FirstOrDefault();
    }

    private void RebuildSuggestions()
    {
        var key = SelectedLanguage?.Language.Key;
        Suggestions.Clear();
        if (key != null)
        {
            foreach (var voice in QuickStartCatalog.Suggest(key, !OfflineOnly, _sources.Offline, _sources.Online, _sources.PreferredLocale))
                Suggestions.Add(ToRow(voice));
        }
        OnPropertyChanged(nameof(HasSuggestions));

        // The recommended one, unless it is already installed: then the next
        // the runtime has checked. An unverified voice is chosen, not fallen into.
        SelectedVoice = Suggestions.FirstOrDefault(row => row.Voice.Note == QuickStartNote.Recommended && !row.IsInstalled)
                        ?? Suggestions.FirstOrDefault(row => !row.IsInstalled && !row.IsUnverified)
                        ?? Suggestions.FirstOrDefault(row => !row.IsInstalled)
                        ?? Suggestions.FirstOrDefault();
    }

    private QuickStartVoiceRow ToRow(QuickStartVoice voice)
    {
        var kind = !voice.IsOffline
            ? T("QuickStartKindOnline")
            : voice.SizeMb > 0
                ? T("QuickStartKindOfflineSize", voice.SizeMb)
                : T("QuickStartKindOffline");
        // Said only for the online voices, where the runtime states it: what
        // can be told of an offline voice from its name is not worth printing.
        if (voice.Source == QuickStartSource.OnlineFree)
        {
            if (string.Equals(voice.Gender, "Female", StringComparison.OrdinalIgnoreCase))
                kind += " · " + T("QuickStartGenderFemale");
            else if (string.Equals(voice.Gender, "Male", StringComparison.OrdinalIgnoreCase))
                kind += " · " + T("QuickStartGenderMale");
        }
        // An unverified voice is said to be so, whatever else would be said of it.
        var note = voice.IsUnverified ? T("QuickStartUnverifiedNote") : voice.Note switch
        {
            QuickStartNote.Recommended => T("QuickStartNoteRecommended"),
            QuickStartNote.HigherQuality => T("QuickStartNoteHigherQuality"),
            QuickStartNote.SmallAndFast => T("QuickStartNoteSmallFast"),
            _ => "",
        };
        var family = voice.Source == QuickStartSource.OnlineFree
            ? T("QuickStartFamilyEdge") + (voice.Locale.Length > 0 ? " · " + voice.Locale : "")
            : voice.Family.Length > 0
                ? char.ToUpperInvariant(voice.Family[0]) + voice.Family[1..]
                : "";

        return new QuickStartVoiceRow
        {
            Voice = voice, Family = family, Kind = kind, Note = note,
            Installed = voice.IsInstalled ? T("QuickStartInstalled") : "",
        };
    }

    private bool CanChooseVoice() => SelectedLanguage is not null;

    [RelayCommand(CanExecute = nameof(CanChooseVoice))]
    private void Next()
    {
        if (SelectedLanguage is null) return;
        ProblemText = "";
        RebuildSuggestions();
        CurrentPage = Page.Voice;
    }

    [RelayCommand]
    private void Back()
    {
        if (IsInstalling) return;
        ProblemText = "";
        RebuildLanguages();
        CurrentPage = Page.Language;
    }

    private bool CanInstall() => SelectedVoice is not null && !IsInstalling;

    [RelayCommand(CanExecute = nameof(CanInstall))]
    private async Task InstallAsync()
    {
        var row = SelectedVoice;
        if (row is null || IsInstalling) return;

        var voice = row.Voice;
        ProblemText = "";
        if (voice.IsInstalled)
        {
            // Nothing to do: the voice is in SAPI already.
            ShowDone(voice, voice.InstalledName);
            return;
        }

        IsInstalling = true;
        InstallingName = voice.DisplayName;
        InstallProgress = 0;
        InstallStatus = T("QuickStarting");
        CurrentPage = Page.Installing;
        _cancellation = new CancellationTokenSource();

        try
        {
            // A voice does nothing until the adapter is registered with SAPI.
            if (!_actions.IsAdapterRegistered)
            {
                if (!_actions.CanRegisterAdapter)
                {
                    ProblemText = T("QuickStartAdapterMissing");
                    CurrentPage = Page.Voice;
                    return;
                }

                InstallStatus = T("QuickStartRegistering");
                var registration = await _actions.RegisterAdapterAsync();
                if (!registration.Ok)
                {
                    ProblemText = registration.Cancelled ? T("InstallCancelled") : registration.Message;
                    CurrentPage = Page.Voice;
                    return;
                }
            }

            var progress = new Progress<(int percent, string status)>(p =>
            {
                InstallProgress = p.percent;
                InstallStatus = p.status;
            });
            var outcome = await _actions.InstallAsync(voice, progress, _cancellation.Token);
            if (outcome.Ok)
            {
                ShowDone(voice, outcome.InstalledName ?? voice.InstalledName);
            }
            else
            {
                ProblemText = outcome.Cancelled
                    ? T("InstallCancelled")
                    : outcome.Message.Length > 0 ? outcome.Message : T("InstallFailed", "");
                CurrentPage = Page.Voice;
                RebuildSuggestions();
            }
        }
        catch (OperationCanceledException)
        {
            ProblemText = T("InstallCancelled");
            CurrentPage = Page.Voice;
        }
        catch (Exception ex)
        {
            ProblemText = T("InstallFailed", ex.Message);
            CurrentPage = Page.Voice;
        }
        finally
        {
            IsInstalling = false;
            _cancellation.Dispose();
            _cancellation = null;
        }
    }

    // The name a speech app shows is the one read back from SAPI; what the
    // list called it is only a stand-in.
    private void ShowDone(QuickStartVoice voice, string? name)
    {
        var shown = name;
        if (string.IsNullOrWhiteSpace(shown))
            shown = voice.DisplayName;
        DoneVoiceName = shown.Length > 0 ? shown : voice.DisplayName;
        CurrentPage = Page.Done;
    }

    [RelayCommand]
    private void CancelInstall() => _cancellation?.Cancel();

    /// <summary>From the done page: choose another voice for the same language. What is installed is read again first.</summary>
    [RelayCommand]
    private async Task PickAnother()
    {
        ProblemText = "";
        try
        {
            // A voice may have been installed since the lists were read.
            _sources = await _actions.LoadAsync(CancellationToken.None);
            OnPropertyChanged(nameof(OnlineNote));
            OnPropertyChanged(nameof(HasOnlineNote));
        }
        catch (Exception ex)
        {
            // The lists as they were will do.
            ProblemText = T("QuickStartLoadProblem", ex.Message);
        }
        RebuildLanguages();
        RebuildSuggestions();
        CurrentPage = Page.Voice;
    }

    // Only a voice that can be played where it is: an offline one needs its
    // model on this computer first, and downloading it is what Install does.
    // An unverified one needs words in its own language to read.
    private bool CanPreview() => SelectedVoice is { Voice.CanHear: true } row && !IsInstalling
        && (!row.Voice.IsUnverified || PreviewText.Trim().Length > 0);

    [RelayCommand(CanExecute = nameof(CanPreview))]
    private async Task PreviewAsync()
    {
        var voice = SelectedVoice?.Voice;
        if (voice is null) return;
        ProblemText = "";
        try
        {
            var outcome = await _actions.PreviewAsync(voice, TypesPreview ? PreviewText : null, CancellationToken.None);
            if (!outcome.Ok)
                ProblemText = outcome.Message;
        }
        catch (Exception ex)
        {
            ProblemText = T("PreviewFailed", ex.Message);
        }
    }

    [RelayCommand]
    private void Finish() => RequestClose?.Invoke();
}
