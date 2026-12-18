using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using VoiceGarden.UI.Localization;
using VoiceGarden.UI.Models;
using VoiceGarden.UI.Services;

namespace VoiceGarden.UI.ViewModels;

public enum AggregatedVoiceKind
{
    /// <summary>SherpaOnnx offline model from the downloadable catalog.</summary>
    SherpaModel,
    /// <summary>Cloud voice fetched with credentials.</summary>
    Cloud,
    /// <summary>Edge Read-Aloud voice (no credentials).</summary>
    EdgeFree,
    /// <summary>
    /// Voice of a local engine: one whose files VoiceGarden downloads itself
    /// (Qwen3-TTS, OmniVoice — GGUF) or one the speech runtime catalogues
    /// (Phonon). Downloaded, then installed, like a Sherpa model.
    /// </summary>
    LocalGguf,
    Clone,
}

/// <summary>One voice row in the aggregated Voices tab.</summary>
public partial class VoiceEntry : ObservableObject
{
    public string EngineId { get; init; } = "";
    public string EngineName { get; init; } = "";
    public string Id { get; init; } = "";
    public string Name { get; init; } = "";
    public string Language { get; init; } = "";
    public string Gender { get; init; } = "";
    public string Quality { get; init; } = "";
    public AggregatedVoiceKind Kind { get; init; }
    public int SampleRate { get; init; } = 24000;

    /// <summary>Catalog entry for downloadable Sherpa models; null for cloud voices.</summary>
    public SherpaModelService.CatalogModel? CatalogModel { get; init; }

    /// <summary>Engine catalog entry for local-engine voices; null otherwise.</summary>
    public LocalEngineService.LocalEngine? LocalEngine { get; init; }

    /// <summary>Voice within the local engine; null otherwise.</summary>
    public LocalEngineService.EngineVoice? LocalVoice { get; init; }

    public bool IsSherpa => Kind == AggregatedVoiceKind.SherpaModel;
    public bool IsLocalGguf => Kind == AggregatedVoiceKind.LocalGguf;
    public bool IsCloud => Kind is AggregatedVoiceKind.Cloud or AggregatedVoiceKind.EdgeFree;
    public string SapiName { get; init; } = "";

    [ObservableProperty] private bool isSelected;
    [ObservableProperty] private bool isInstalled;
    [ObservableProperty] private bool isDownloaded;
    [ObservableProperty] private bool isDownloading;
    [ObservableProperty] private int downloadProgress;
    [ObservableProperty] private string downloadStatus = "";

    /// <summary>Show the internal ID on the row — only set for duplicate display names.</summary>
    [ObservableProperty] private bool showId;

    public string TokenName => Kind == AggregatedVoiceKind.Clone ? Id : IsSherpa
        ? $"Sherpa-{Id}"
        : IsLocalGguf && LocalEngine is { } local && LocalVoice is { } localVoice
            ? LocalEngineService.TokenName(local, localVoice)
            : $"Cloud-{EngineId}-{Id}".Replace("/", "_").Replace("\\", "_");

    public bool CanPreview => (IsSherpa || IsLocalGguf) ? IsDownloaded : true;

    public bool CanPromote => !IsInstalled && ((IsSherpa || IsLocalGguf) ? IsDownloaded : true);

    public bool ShowDownload => !IsDownloaded && (IsLocalGguf || CatalogModel?.CanDownload == true);

    /// <summary>
    /// The runtime has not checked this voice's model. It is still offered —
    /// these are the only offline voice some thousand languages have — said
    /// to be so, and listed after the voices the runtime has checked.
    /// </summary>
    public bool IsUnverified => CatalogModel?.IsUnverified == true;

    public string UnverifiedBadge => IsUnverified ? Loc.GetString("UnverifiedVoice") : "";

    public string UnverifiedToolTip => IsUnverified ? Loc.GetString("UnverifiedVoiceToolTip") : "";

    public string QualityBadge => string.IsNullOrEmpty(Quality) || Quality == "unknown" ? "" : Quality;

    public string Quantization { get; init; } = "";

    /// <summary>Weight-type badge for quantized builds (int8/fp16/…); fp32 is the silent default.</summary>
    public string QuantizationBadge =>
        !string.IsNullOrEmpty(Quantization) && Quantization != "fp32" ? Quantization : "";

    /// <summary>
    /// Disambiguates rows that share a display name (e.g. the three Urdu
    /// script variants) — and, for a local voice, is all a screen reader gets
    /// of the row: its check box carries this name in place of the row's
    /// content, so the badges drawn inside are not read out. What must be
    /// heard is said here: a licence that forbids commercial use, and a model
    /// the runtime flags as experimental.
    /// </summary>
    public string AutomationLabel
    {
        get
        {
            if (!IsLocalGguf) return Id == Name ? Name : $"{Name} ({Id})";
            var label = $"{EngineName}, {Name}";
            if (LicenseBadge.Length > 0) label += $", {LicenseBadge}";
            if (ExperimentalBadge.Length > 0) label += $", {ExperimentalBadge}";
            if (ShowId && IdOrModel.Length > 0) label += $", {IdOrModel}";
            return label;
        }
    }

    partial void OnShowIdChanged(bool value) => OnPropertyChanged(nameof(AutomationLabel));

    /// <summary>
    /// The voice's own id — or, before its model is installed and the
    /// runtime has not named its voices yet, the model's id.
    /// </summary>
    public string IdOrModel => Id.Length > 0 ? Id : LocalVoice?.ModelId ?? "";

    public string GenderLabel => Gender is "Male" or "Female" ? Gender : "";

    /// <summary>
    /// Download size shown on the row: the Sherpa model's, the catalogue
    /// model's, or — for an engine whose voices share one download — that
    /// download's.
    /// </summary>
    public string SizeText => CatalogModel is { FileSizeMb: > 0 } cm
        ? $"{cm.FileSizeMb:F0} MB"
        : ModelFileSizeMb > 0
            ? $"{ModelFileSizeMb:F0} MB"
            : LocalEngine is { } le ? le.ApproxSizeText : "";

    /// <summary>Download size of the wrapper catalogue model this voice speaks with; 0 when the runtime does not say.</summary>
    public double ModelFileSizeMb { get; init; }

    public string DetailsToolTip
    {
        get
        {
            var parts = new List<string> { $"{EngineName}: {Name}" };
            if (!string.IsNullOrEmpty(Id)) parts.Add(Id);
            // A catalogue voice is named by its model when its own id is still unknown.
            if (LocalVoice?.ModelId is { } catalogueModel) parts.Add(catalogueModel);
            if (!string.IsNullOrEmpty(Language)) parts.Add(Language);
            if (!string.IsNullOrEmpty(QualityBadge)) parts.Add($"Quality: {Quality}");
            if (!string.IsNullOrEmpty(GenderLabel)) parts.Add($"Voice: {Gender}");
            if (CatalogModel is { } cm)
            {
                if (!string.IsNullOrEmpty(cm.Quantization) && cm.Quantization != "fp32")
                    parts.Add($"Weights: {cm.Quantization}");
                if (!string.IsNullOrEmpty(cm.License)) parts.Add($"Licence: {cm.License}");
                if (!string.IsNullOrEmpty(cm.MinSherpaOnnxVersion)) parts.Add($"Needs sherpa-onnx {MinVersionText(cm)}+");
                if (cm.Deprecated == true) parts.Add("Deprecated upstream — inference keeps working");
                if (cm.IsUnverified) parts.Add(Loc.GetString("UnverifiedVoiceToolTip"));
            }
            if (LocalCatalogueModel is { } localModel)
            {
                if (localModel.Experimental) parts.Add(Loc.GetString("ExperimentalEngine"));
                if (localModel.License.Length > 0) parts.Add(EngineCatalogItem.LicenceText(localModel.License));
            }
            if (FixedProsodyText.Length > 0) parts.Add(FixedProsodyText);
            return string.Join(" | ", parts);
        }
    }

    /// <summary>
    /// What an app's rate and pitch sliders cannot change for this voice, as
    /// the runtime says of its engine — "Speed cannot be changed"; empty when
    /// both work, or for voices of engines the runtime does not describe.
    /// </summary>
    public string FixedProsodyText
    {
        get
        {
            if (LocalEngine is not { } engine || engine.EngineId.Length == 0) return "";
            var fixedParts = new List<string>();
            if (!engine.SupportsRate) fixedParts.Add(Loc.GetString("RateNotAdjustable"));
            if (!engine.SupportsPitch) fixedParts.Add(Loc.GetString("PitchNotAdjustable"));
            return string.Join(", ", fixedParts);
        }
    }

    /// <summary>The runtime's catalogue entry for the local model this voice speaks with; null for other kinds of voice.</summary>
    private LocalEngineService.LocalModel? LocalCatalogueModel =>
        LocalVoice?.ModelId is { } id
        && LocalEngine?.Models.FirstOrDefault(m => m.Id.Equals(id, StringComparison.OrdinalIgnoreCase)) is { } model
            ? model
            : null;

    /// <summary>"Non-commercial" for a voice whose model's licence forbids commercial use; empty otherwise.</summary>
    public string LicenseBadge =>
        LocalEngineService.IsNonCommercialLicense(LocalCatalogueModel?.License) ? Loc.GetString("LicenseNonCommercial") : "";

    /// <summary>The model's licence — with what it means, where that is short to say.</summary>
    public string LicenseToolTip =>
        LocalCatalogueModel is { License.Length: > 0 } model ? EngineCatalogItem.LicenceText(model.License) : "";

    /// <summary>
    /// "Experimental" when the runtime flags this voice's model as one it
    /// does not stand behind; empty otherwise.
    /// </summary>
    public string ExperimentalBadge =>
        LocalCatalogueModel is { Experimental: true } ? Loc.GetString("ExperimentalEngine") : "";

    private static string MinVersionText(SherpaModelService.CatalogModel cm) =>
        cm.MinSherpaOnnxVersion ?? "";

    partial void OnIsDownloadedChanged(bool value)
    {
        OnPropertyChanged(nameof(CanPreview));
        OnPropertyChanged(nameof(CanPromote));
        OnPropertyChanged(nameof(ShowDownload));
    }

    partial void OnIsInstalledChanged(bool value) => OnPropertyChanged(nameof(CanPromote));
}

/// <summary>
/// Tab 3 — every voice available from the engines selected in Tab 1,
/// aggregated: SherpaOnnx catalog models (installed + downloadable), Edge
/// Read-Aloud voices and credentialed cloud voices. Filters, preview and
/// promote (single + bulk) all live here.
/// </summary>
public partial class VoicesViewModel : ObservableObject
{
    private readonly MainViewModel _owner;
    private readonly HashSet<string> _loadedEngines = new(StringComparer.OrdinalIgnoreCase);

    public VoicesViewModel(MainViewModel owner)
    {
        _owner = owner;
        ResetFilterOptions();
    }

    public ObservableCollection<VoiceEntry> AllVoices { get; } = new();
    public ObservableCollection<VoiceEntry> FilteredVoices { get; } = new();

    public ObservableCollection<string> EngineOptions { get; } = new();
    public ObservableCollection<string> LanguageOptions { get; } = new();
    public ObservableCollection<string> GenderOptions { get; } = new();
    public ObservableCollection<string> QualityOptions { get; } = new();

    [ObservableProperty] private string? engineFilter;
    [ObservableProperty] private string? languageFilter;
    [ObservableProperty] private string? genderFilter;
    [ObservableProperty] private string? qualityFilter;
    [ObservableProperty] private string searchText = "";
    [ObservableProperty] private string statusText = "";
    [ObservableProperty] private bool isLoading;
    [ObservableProperty] private int totalCount;
    [ObservableProperty] private int selectedCount;
    [ObservableProperty] private int installedCount;

    /// <summary>Filter toggle: show only voices already installed to SAPI.</summary>
    [ObservableProperty] private bool installedOnly;

    partial void OnInstalledOnlyChanged(bool value) => ApplyFilter();

    /// <summary>Error banner at the top of the Voices tab (icon + text, cleared by the next action).</summary>
    [ObservableProperty] private string? errorText;

    /// <summary>Optional technical detail line under the banner (file paths, raw messages).</summary>
    [ObservableProperty] private string? errorDetail;

    public bool HasError => !string.IsNullOrEmpty(ErrorText);

    /// <summary>True when the list is empty and idle — show the guiding empty state.</summary>
    public bool ShowEmptyState => !IsLoading && TotalCount == 0 && !HasError;

    partial void OnErrorTextChanged(string? value)
    {
        OnPropertyChanged(nameof(HasError));
        OnPropertyChanged(nameof(ShowEmptyState));
    }

    partial void OnIsLoadingChanged(bool value) => OnPropertyChanged(nameof(ShowEmptyState));

    private void ShowError(string friendly, string? detail = null)
    {
        ErrorText = friendly;
        ErrorDetail = detail;
    }

    private void ClearError()
    {
        ErrorText = null;
        ErrorDetail = null;
    }

    /// <summary>True when the loaded list no longer reflects the engine selection.</summary>
    public bool IsStale { get; private set; } = true;

    /// <summary>Flag for reload on the next Voices tab activation.</summary>
    public void MarkStale() => IsStale = true;

    private string AllEnginesLabel => Loc.GetString("FilterAnyEngine");
    private string AnyLanguageLabel => Loc.GetString("FilterAnyLanguage");
    private string AnyGenderLabel => Loc.GetString("FilterAnyGender");
    private string AnyQualityLabel => Loc.GetString("FilterAnyQuality");

    partial void OnSearchTextChanged(string value) => ApplyFilter();
    partial void OnEngineFilterChanged(string? value) => ApplyFilter();
    partial void OnLanguageFilterChanged(string? value) => ApplyFilter();
    partial void OnGenderFilterChanged(string? value) => ApplyFilter();
    partial void OnQualityFilterChanged(string? value) => ApplyFilter();

    public string CountSummary => Loc.GetString("VoicesCountSummary", TotalCount, SelectedCount, InstalledCount);

    partial void OnTotalCountChanged(int value)
    {
        OnPropertyChanged(nameof(CountSummary));
        OnPropertyChanged(nameof(ShowEmptyState));
    }
    partial void OnSelectedCountChanged(int value) => OnPropertyChanged(nameof(CountSummary));
    partial void OnInstalledCountChanged(int value) => OnPropertyChanged(nameof(CountSummary));

    [RelayCommand]
    private async Task LoadVoices()
    {
        if (IsLoading) return;
        ClearError();
        var selected = _owner.Engines.SelectedEngines();
        IsLoading = true;
        AllVoices.Clear();
        FilteredVoices.Clear();
        _loadedEngines.Clear();
        var notes = new LoadNotes();
        var skippedNoKey = new List<string>();

        try
        {
            foreach (var engine in selected)
            {
                switch (engine.Kind)
                {
                    case EngineKind.OfflineModel:
                        await LoadSherpaEntries(notes);
                        break;
                    case EngineKind.LocalGguf or EngineKind.LocalCatalog:
                        if (engine.LocalEngine is { } local)
                            await LoadLocalEngineEntriesAsync(local, notes);
                        break;
                    case EngineKind.CloudFree:
                        await FetchCloudVoices("edge", engine.DisplayName, "", "", notes);
                        break;
                    case EngineKind.CloudCreds:
                    {
                        var setting = engine.CloudSetting;
                        if (setting == null) break;
                        if (!setting.HasKey)
                        {
                            skippedNoKey.Add(setting.DisplayName);
                            break;
                        }
                        await FetchCloudVoices(setting.Id, setting.DisplayName, setting.ApiKey ?? "", setting.Region ?? "", notes);
                        break;
                    }
                }
            }

            await RefreshInstalledStatus();
            if (selected.Count == 0 && AllVoices.Count == 0)
                ShowError(Loc.GetString("VoicesEmptyNoEngines"));

            // Voices installed before 0.7.1 record no sample rate, and the
            // adapter then plays them at 24 kHz whatever their model is. Bring
            // them up to date whenever voices load (a no-op from the second time).
            var repaired = await Task.Run(SherpaModelService.RepairPromotedSampleRates);
            if (repaired > 0)
            {
                await RefreshInstalledStatus();
                notes.Info(Loc.GetString("VoicesSampleRateFixed", repaired));
            }

            RebuildFilterOptions();
            MarkDuplicateNames();
            ApplyFilter();
            UpdateCounts();
            _owner.OnVoicesLoaded();
            IsStale = false;

            // One quiet status line: summary + a single no-key note (the
            // per-engine hint when it's the only one, a count otherwise).
            var summary = Loc.GetString("VoicesLoaded", AllVoices.Count);
            var suffixes = new List<string>();
            if (skippedNoKey.Count == 1)
                suffixes.Add(Loc.GetString("VoicesMissingKey", skippedNoKey[0]));
            else if (skippedNoKey.Count > 1)
                suffixes.Add(Loc.GetString("VoicesSkippedNoKey", skippedNoKey.Count));
            if (notes.Count > 0) suffixes.AddRange(notes.StatusLine());
            StatusText = suffixes.Count > 0 ? $"{summary} — {string.Join("; ", suffixes)}" : summary;

            // Problems (fetch failures, a catalogue that could not be read)
            // and missing keys go to the banner so they are seen even when
            // the status line scrolls away. Information does not: the banner
            // is announced assertively.
            var bannerProblems = new List<string>();
            if (skippedNoKey.Count > 0)
                bannerProblems.Add(skippedNoKey.Count == 1
                    ? Loc.GetString("VoicesMissingKey", skippedNoKey[0])
                    : Loc.GetString("VoicesSkippedNoKey", skippedNoKey.Count));
            bannerProblems.AddRange(notes.Banner());
            if (bannerProblems.Count > 0)
                ShowError(string.Join("  ·  ", bannerProblems));
        }
        finally
        {
            IsLoading = false;
        }
    }

    /// <summary>
    /// Show the internal model ID only where the display name is duplicated
    /// (e.g. the three Urdu script variants) — otherwise the row stays clean.
    /// </summary>
    private void MarkDuplicateNames()
    {
        var duplicated = AllVoices
            .GroupBy(v => v.Name, StringComparer.OrdinalIgnoreCase)
            .Where(g => g.Count() > 1)
            .Select(g => g.Key)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var v in AllVoices)
            v.ShowId = duplicated.Contains(v.Name);
    }

    /// <summary>
    /// Local engine voices. The voices of a hand-downloaded engine share one
    /// set of files, so IsDownloaded reflects the engine install state. A
    /// wrapper-catalogued engine is re-read from the wrapper first — off the
    /// UI thread, as it is the runtime's slower call — so the rows show what
    /// is installed now, including the real voices of a model installed since
    /// the Engines tab was built. Its gated models are listed only when the
    /// user has entered a token for them; otherwise a note says how many are
    /// held back. When the runtime cannot answer, that is a note too: the tab
    /// does not fall back to an old list.
    /// </summary>
    private async Task LoadLocalEngineEntriesAsync(LocalEngineService.LocalEngine engine, LoadNotes notes)
    {
        if (!engine.IsWrapperManaged)
        {
            AddLocalEngineEntries(engine);
            return;
        }

        var engineId = engine.EngineId;
        var engineName = engine.DisplayName;
        var includeGated = LocalEngineService.HasGatedModelsAccess(engine);
        LocalEngineService.LocalEngine? fresh;
        try
        {
            fresh = await Task.Run(() => LocalEngineService.FromWrapper(engineId, includeGated));
        }
        catch (Exception ex)
        {
            notes.Problem(Loc.GetString("LocalEngineCatalogueFailed", engineName, ex.Message));
            return;
        }
        if (fresh == null)
        {
            notes.Info(Loc.GetString("LocalEngineNoModels", engineName));
            return;
        }

        var heldBack = LocalEngineService.GatedModelsMissingToken(fresh);
        if (heldBack > 0)
            // Information, not an error: a voice the user could have with a token.
            notes.Info(Loc.GetString("VoicesGatedModelsNote", engineName, heldBack) + EngineCatalogItem.LicenceNote(fresh.GatedLicenses));
        // This reading is newer than the Engines tab's: its languages and the
        // Credentials tab's note follow it.
        _owner.Engines.RefreshCatalogueEngine(fresh);
        AddLocalEngineEntries(fresh);
    }

    private void AddLocalEngineEntries(LocalEngineService.LocalEngine engine)
    {
        var engineName = engine.IsWrapperManaged
            ? engine.DisplayName
            : Loc.GetString(engine.EngineId == "qwen3-local"
                ? "Qwen3LocalEngineName" : "OmniVoiceLocalEngineName");
        foreach (var voice in engine.Voices)
        {
            var model = engine.Models.FirstOrDefault(m => m.Id.Equals(voice.ModelId, StringComparison.OrdinalIgnoreCase));
            AllVoices.Add(new VoiceEntry
            {
                Kind = AggregatedVoiceKind.LocalGguf,
                EngineId = engine.EngineId,
                EngineName = engineName,
                Id = voice.Id,
                Name = voice.Display,
                Language = engine.IsWrapperManaged ? EngineCatalogItem.LanguageDisplayName(voice.Bcp47) : voice.Bcp47,
                SampleRate = model is { SampleRate: > 0 } ? model.SampleRate : 24000,
                ModelFileSizeMb = model?.FileSizeMb ?? 0,
                LocalEngine = engine,
                LocalVoice = voice,
                IsDownloaded = LocalEngineService.IsInstalled(engine, voice),
            });
        }
    }

    private async Task LoadSherpaEntries(LoadNotes notes)
    {
        StatusText = Loc.GetString("LoadingCatalog");
        try
        {
            // Catalog load + item mapping off the UI thread (1300+ models).
            var entries = await Task.Run(async () =>
            {
                List<SherpaModelService.CatalogModel> catalog;
                try
                {
                    catalog = await SherpaModelService.LoadCatalogAsync();
                }
                catch (Exception ex)
                {
                    notes.Problem(Loc.GetString("VoicesFetchFailed", Loc.GetString("SherpaOnnxEngineName"), ex.Message));
                    catalog = new();
                }

                var installed = SherpaModelService.ScanInstalledModels()
                    .Where(model => model.ModelPath != null)
                    .ToDictionary(model => model.Id, StringComparer.OrdinalIgnoreCase);

                var list = new List<VoiceEntry>(catalog.Count);
                foreach (var cat in catalog)
                {
                    var isDownloaded = installed.Remove(cat.Id);
                    if (!cat.CanDownload && !isDownloaded) continue;
                    list.Add(new VoiceEntry
                    {
                        Kind = AggregatedVoiceKind.SherpaModel,
                        EngineId = "sherpaonnx",
                        EngineName = Loc.GetString("SherpaOnnxEngineName"),
                        Id = cat.Id,
                        Name = string.IsNullOrEmpty(cat.Name) ? cat.Id : cat.Name,
                        Language = cat.Language?.FirstOrDefault()?.LanguageName ?? Loc.GetString("UnknownLanguage"),
                        Quality = cat.Quality ?? "",
                        Quantization = cat.Quantization ?? "",
                        Gender = SherpaModelService.DeriveSherpaGender(cat.Id, cat.Name, cat.NumSpeakers ?? 1),
                        SampleRate = cat.SampleRate ?? 24000,
                        CatalogModel = cat,
                        IsDownloaded = isDownloaded,
                    });
                }

                // Installed models not present in the catalog
                foreach (var inst2 in installed.Values)
                {
                    list.Add(new VoiceEntry
                    {
                        Kind = AggregatedVoiceKind.SherpaModel,
                        EngineId = "sherpaonnx",
                        EngineName = Loc.GetString("SherpaOnnxEngineName"),
                        Id = inst2.Id,
                        Name = inst2.Id,
                        Language = Loc.GetString("UnknownLanguage"),
                        IsDownloaded = true,
                    });
                }

                return list;
            });

            foreach (var e in entries) AllVoices.Add(e);
            _loadedEngines.Add("sherpaonnx");
        }
        catch (Exception ex)
        {
            notes.Problem(Loc.GetString("VoicesFetchFailed", Loc.GetString("SherpaOnnxEngineName"), ex.Message));
        }
    }

    private async Task FetchCloudVoices(string engineId, string engineName, string key, string region, LoadNotes notes)
    {
        StatusText = Loc.GetString("FetchingVoices", engineName);
        try
        {
            var voices = await Task.Run(() =>
            {
                var creds = TtsCredentialBuilder.Build(engineId, key, region) ?? new Dictionary<string, string>();
                using var client = new RustTtsWrapper.TtsClient(engineId, creds);
                return client.GetVoices();
            });

            var languages = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var v in voices)
            {
                // The voice's language as a tag ("de-DE"). The runtime may
                // describe it in words, with the tag in brackets; the tag is
                // what names the language for SAPI — an app asks for a voice
                // by it, and xml:lang in SSML uses it.
                var lang = LanguageKey.Tag(v.Language);
                if (lang.Length == 0) lang = "en-US";
                languages.Add(lang);
                AllVoices.Add(new VoiceEntry
                {
                    Kind = engineId == "edge" ? AggregatedVoiceKind.EdgeFree : AggregatedVoiceKind.Cloud,
                    EngineId = engineId,
                    EngineName = engineName,
                    Id = v.Id ?? "",
                    Name = v.Name ?? v.Id ?? "",
                    Language = lang,
                    // Only surface known genders; "Unknown" would be list noise
                    Gender = v.Gender is "Male" or "Female" ? v.Gender : "",
                });
            }
            _loadedEngines.Add(engineId);

            // Feed the languages back to the Engines tab filter.
            _owner.Engines.UpdateEngineLanguages(engineId, languages);
        }
        catch (Exception ex)
        {
            notes.Problem(Loc.GetString("VoicesFetchFailed", engineName, ex.Message));
        }
    }

    [RelayCommand]
    private async Task RefreshInstalled()
    {
        await RefreshInstalledStatus();
        RebuildFilterOptions();
        MarkDuplicateNames();
        ApplyFilter();
        UpdateCounts();
        StatusText = Loc.GetString("RescannedVoices", InstalledCount);
    }

    private async Task RefreshInstalledStatus()
    {
        var promoted = await Task.Run(VoicePromotionService.ListPromoted);
        var promotedTokens = promoted
            .Select(p => p.TokenName)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        foreach (var old in AllVoices.Where(v => v.Kind == AggregatedVoiceKind.Clone && !promotedTokens.Contains(v.Id)).ToList())
            AllVoices.Remove(old);
        var existing = AllVoices.Where(v => v.Kind == AggregatedVoiceKind.Clone)
            .Select(v => v.Id).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var cloneTokens = promoted.Where(p => p.TokenName.StartsWith("Clone-", StringComparison.OrdinalIgnoreCase) && !existing.Contains(p.TokenName)).ToList();
        var saved = cloneTokens.Count == 0 ? new List<SavedClone>() : await Task.Run(() => VoiceCloneService.Load());
        foreach (var token in cloneTokens)
        {
            var clone = saved.FirstOrDefault(c => string.Equals(VoiceCloneService.TokenNameFor(c), token.TokenName, StringComparison.OrdinalIgnoreCase));
            var model = clone == null ? token.Engine : VoiceCloneService.IsQwen3(clone) ? "Qwen3-TTS" :
                clone.ModelId.Contains("zipvoice", StringComparison.OrdinalIgnoreCase) ? "ZipVoice" : "PocketTTS";
            AllVoices.Add(new VoiceEntry {
                Kind = AggregatedVoiceKind.Clone, Id = token.TokenName, Name = clone?.Name ?? token.DisplayName,
                SapiName = token.DisplayName, EngineId = token.Engine, Language = clone?.Language ?? "",
                EngineName = Loc.GetString("CloneEngineBadge", model),
            });
        }
        foreach (var v in AllVoices)
            v.IsInstalled = promotedTokens.Contains(v.TokenName);
    }

    [RelayCommand]
    private void SelectAll()
    {
        foreach (var v in FilteredVoices) v.IsSelected = true;
        UpdateCounts();
    }

    [RelayCommand]
    private void SelectNone()
    {
        foreach (var v in AllVoices) v.IsSelected = false;
        UpdateCounts();
    }

    [RelayCommand]
    private async Task Preview(VoiceEntry? voice)
    {
        if (voice == null) return;

        if ((voice.IsSherpa || voice.IsLocalGguf) && !voice.IsDownloaded)
        {
            StatusText = Loc.GetString("DownloadModelFirst");
            return;
        }

        StatusText = Loc.GetString("PreviewingVoice", voice.Name);
        try
        {
            if (!voice.IsLocalGguf) ReleaseLocalPreview();
            if (voice.Kind == AggregatedVoiceKind.Clone)
            {
                await Task.Run(() =>
                {
                    using var synth = new System.Speech.Synthesis.SpeechSynthesizer();
                    synth.SelectVoice(voice.SapiName);
                    synth.Speak(Loc.GetString("ClonePreviewText"));
                });
            }
            else if (voice.IsLocalGguf)
            {
                var engine = voice.LocalEngine!;
                var voiceId = voice.Id;
                var modelId = voice.LocalVoice?.ModelId;
                var sampleRate = voice.SampleRate > 0 ? voice.SampleRate : 24000;
                var installDir = engine.InstallDir;
                var audio = await Task.Run(() =>
                {
                    // One cached context per engine + model: a catalogued
                    // model's context is bound to that model.
                    var previewKey = engine.EngineId + "\n" + (modelId ?? "");
                    if (_previewKey != previewKey || _localPreview == null)
                    {
                        ReleaseLocalPreview();
                        // A catalogued model: the wrapper resolves its files.
                        _localPreview = engine.IsWrapperManaged
                            ? RustTtsWrapper.TtsClient.CreateForModel(engine.EngineId, modelId!)
                            : new RustTtsWrapper.TtsClient(engine.EngineId, engine.EngineId == "qwen3-local"
                                ? new Dictionary<string, string> { ["modelsDir"] = installDir }
                                : new Dictionary<string, string>
                                {
                                    ["modelPath"] = Path.Combine(installDir, "omnivoice-base-Q8_0.gguf"),
                                    ["codecPath"] = Path.Combine(installDir, "omnivoice-tokenizer-F32.gguf"),
                                    // Match the installed voice's 16 steps; the wrapper
                                    // default is 32, which doubles preview generation time.
                                    ["numSteps"] = "16",
                                });
                        _previewKey = previewKey;
                    }
                    if (!string.IsNullOrEmpty(voiceId)) _localPreview.SetVoice(voiceId); // empty = the model's default voice
                    return _localPreview.SynthToBytes("Hello, this is a local voice preview.");
                });

                if (audio.Length > 0)
                {
                    AudioPreview.PlayPcm(audio, sampleRate, "vg_localgguf_");
                    StatusText = Loc.GetString("PreviewingVoice", voice.Name);
                }
                else
                {
                    StatusText = Loc.GetString("NoAudio");
                }
            }
            else if (voice.IsSherpa)
            {
                // Scan + path derivation off the UI thread (the scan takes
                // the archive lock and loads the catalog — seconds, and can
                // deadlock against a finishing download if run on the UI thread).
                var resolved = await Task.Run(() =>
                {
                    var installed = SherpaModelService.GetInstalledModel(voice.Id);
                    if (installed?.ModelPath == null) return (modelId: "", basePath: "");

                    var p = System.IO.Path.GetDirectoryName(installed.ModelPath);
                    while (p != null && System.IO.Path.GetFileName(p) != "models")
                        p = System.IO.Path.GetDirectoryName(p);
                    if (p == null || System.IO.Path.GetFileName(p) != "models")
                        return (modelId: "", basePath: "");

                    var rel = System.IO.Path.GetRelativePath(p, System.IO.Path.GetDirectoryName(installed.ModelPath)!);
                    return (modelId: rel.Split(System.IO.Path.DirectorySeparatorChar)[0], basePath: p);
                });

                if (string.IsNullOrEmpty(resolved.modelId))
                {
                    StatusText = Loc.GetString("ModelFilesNotFound");
                    return;
                }
                var modelId = resolved.modelId;
                var modelBasePath = resolved.basePath;

                var audio = await Task.Run(() =>
                {
                    using var client = new RustTtsWrapper.TtsClient("sherpaonnx", new Dictionary<string, string>
                    {
                        { "modelId", modelId },
                        { "modelPath", modelBasePath }
                    });
                    return client.SynthToBytes(AudioPreview.GetSherpaPreviewText(voice.Id, voice.Name));
                });

                if (audio.Length > 0)
                {
                    AudioPreview.PlayPcm(audio, voice.SampleRate > 0 ? voice.SampleRate : 24000, "vg_sherpa_");
                    StatusText = Loc.GetString("PreviewingVoice", voice.Name);
                }
                else
                {
                    StatusText = Loc.GetString("NoAudio");
                }
            }
            else
            {
                var (key, region) = GetEngineCredentials(voice.EngineId);
                if (voice.Kind == AggregatedVoiceKind.Cloud && string.IsNullOrWhiteSpace(key))
                {
                    StatusText = Loc.GetString("EnterApiKeyFirst");
                    return;
                }

                var engineId = voice.EngineId;
                var voiceId = voice.Id;
                var audio = await Task.Run(() =>
                {
                    var creds = TtsCredentialBuilder.Build(engineId, key, region) ?? new Dictionary<string, string>();
                    using var client = new RustTtsWrapper.TtsClient(engineId, creds);
                    client.SetVoice(voiceId);
                    return client.SynthToBytes($"Hello, my name is {voice.Name}.");
                });

                if (audio.Length > 0)
                {
                    AudioPreview.PlayPcm(audio, 24000, "voicegarden_preview_");
                    StatusText = Loc.GetString("PreviewingVoice", voice.Name);
                }
                else
                {
                    StatusText = Loc.GetString("NoAudio");
                }
            }
        }
        catch (RustTtsWrapper.TtsException ex)
        {
            StatusText = Loc.GetString("PreviewFailed", ex.Message);
            ShowError(Loc.GetString("PreviewFailedTitle", voice.Name), ex.Message);
        }
        catch (Exception ex)
        {
            StatusText = Loc.GetString("PreviewFailed", ex.Message);
            ShowError(Loc.GetString("PreviewFailedTitle", voice.Name), ex.Message);
        }
    }

    [RelayCommand]
    private async Task Download(VoiceEntry? voice)
    {
        if (voice == null || voice.IsDownloading) return;
        if (!voice.ShowDownload) return;
        if (voice.IsLocalGguf && voice.LocalEngine == null) return;
        ClearError();

        if (voice.IsLocalGguf)
        {
            await DownloadLocalEngine(voice);
            return;
        }

        var sizeMb = voice.CatalogModel!.FileSizeMb > 0 ? $"{voice.CatalogModel.FileSizeMb:F0}MB" : "??MB";
        voice.IsDownloading = true;
        voice.DownloadProgress = 0;
        voice.DownloadStatus = Loc.GetString("DownloadingModel", voice.Id, sizeMb);
        StatusText = Loc.GetString("DownloadingModel", voice.Name, sizeMb);

        try
        {
            var progress = new Progress<(int pct, string msg)>(p =>
            {
                voice.DownloadProgress = p.pct;
                voice.DownloadStatus = p.msg;
            });

            await SherpaModelService.DownloadModelAsync(voice.CatalogModel, (IProgress<(int, string)>)progress);
            voice.IsDownloaded = true;
            voice.DownloadProgress = 100;
            voice.DownloadStatus = Loc.GetString("DownloadedStatus");
            StatusText = Loc.GetString("DownloadedStatus");
        }
        catch (Exception ex)
        {
            var detail = ex.InnerException?.Message ?? ex.Message;
            voice.DownloadStatus = $"Failed: {detail}";
            StatusText = Loc.GetString("DownloadFailedSingle", voice.Name);
            ShowError(Loc.GetString("DownloadFailedTitle", voice.Name), detail);
        }
        finally
        {
            voice.IsDownloading = false;
        }
    }

    /// <summary>
    /// One cached preview context per engine and model (a catalogue model's
    /// context is bound to that model); <see cref="_previewKey"/> names the pair.
    /// </summary>
    private RustTtsWrapper.TtsClient? _localPreview;
    private string? _previewKey;

    private void ReleaseLocalPreview()
    {
        _localPreview?.Dispose();
        _localPreview = null;
        _previewKey = null;
    }

    public async Task ClosePreviewAsync()
    {
        // The command serializes previews. Don't free a context during inference.
        if (PreviewCommand.ExecutionTask is { } running) await running;
        ReleaseLocalPreview();
    }

    /// <summary>
    /// Download a local engine's models. The voices of a hand-downloaded
    /// engine share every file; the voices of a wrapper-catalogued engine
    /// share only their model's. Progress AND the in-flight state mirror
    /// onto every sibling row (their Download buttons disable for the
    /// duration too).
    /// </summary>
    private async Task DownloadLocalEngine(VoiceEntry voice)
    {
        var engine = voice.LocalEngine!;
        var modelId = voice.LocalVoice?.ModelId;
        var siblings = AllVoices
            .Where(v => v.IsLocalGguf && v.EngineId == engine.EngineId && v.LocalVoice?.ModelId == modelId)
            .ToList();
        foreach (var s in siblings)
        {
            s.IsDownloading = true;
            s.DownloadProgress = 0;
            s.DownloadStatus = Loc.GetString("DownloadingModel", engine.DisplayName, engine.IsWrapperManaged ? s.SizeText : engine.ApproxSizeText);
        }
        StatusText = voice.DownloadStatus;

        try
        {
            var progress = new Progress<(int pct, string msg)>(p =>
            {
                foreach (var sibling in siblings)
                {
                    sibling.DownloadProgress = p.pct;
                    sibling.DownloadStatus = $"{p.pct}% - {engine.DisplayName}";
                }
            });

            if (engine.IsWrapperManaged)
            {
                var model = engine.Models.FirstOrDefault(m => m.Id.Equals(modelId, StringComparison.OrdinalIgnoreCase))
                    ?? throw new InvalidOperationException($"{engine.EngineId}: no catalogued model '{modelId}'");
                // A gated model needs the user's token for this one call.
                await LocalEngineService.DownloadModelAsync(engine, model, (IProgress<(int, string)>)progress,
                    gatedToken: LocalEngineService.GatedModelsToken(engine.EngineId));
            }
            else
            {
                await LocalEngineService.DownloadAsync(engine, (IProgress<(int, string)>)progress);
            }
            foreach (var sibling in siblings)
            {
                sibling.IsDownloaded = true;
                sibling.DownloadProgress = 100;
                sibling.DownloadStatus = Loc.GetString("DownloadedStatus");
            }
            StatusText = Loc.GetString("DownloadedStatus");
        }
        catch (Exception ex)
        {
            var detail = ex.InnerException?.Message ?? ex.Message;
            voice.DownloadStatus = $"Failed: {detail}";
            StatusText = Loc.GetString("DownloadFailedSingle", engine.DisplayName);
            ShowError(Loc.GetString("DownloadFailedTitle", engine.DisplayName), detail);
        }
        finally
        {
            foreach (var sibling in siblings) sibling.IsDownloading = false;
        }
    }

    [RelayCommand]
    private async Task Promote(VoiceEntry? voice)
    {
        if (voice == null) return;

        if ((voice.IsSherpa || voice.IsLocalGguf) && !voice.IsDownloaded)
        {
            StatusText = Loc.GetString("DownloadModelFirst");
            return;
        }

        IsLoading = true;
        try
        {
            var (ok, message) = voice.IsSherpa
                ? await PromoteSherpaModels(new[] { voice.Id })
                : voice.IsLocalGguf
                    ? await PromoteLocalEngineVoice(voice)
                    : await PromoteCloudVoice(voice);

            if (ok)
            {
                voice.IsInstalled = true;
                StatusText = Loc.GetString("VoicesPromotedSingle", voice.Name);
                ClearError();
            }
            else
            {
                StatusText = message;
                ShowError(message);
            }
        }
        finally
        {
            IsLoading = false;
            UpdateCounts();
        }
    }

    [RelayCommand]
    private async Task PromoteSelected()
    {
        var selected = AllVoices.Where(v => v.IsSelected && !v.IsInstalled).ToList();
        if (selected.Count == 0)
        {
            StatusText = Loc.GetString("SelectVoicesFirst");
            return;
        }

        IsLoading = true;
        int promoted = 0, failed = 0;
        var lastError = "";

        try
        {
            // Sherpa models — one elevated .reg import for the whole batch
            var sherpaIds = selected.Where(v => v.IsSherpa && v.IsDownloaded).Select(v => v.Id).ToList();
            if (sherpaIds.Count > 0)
            {
                var (ok, message) = await PromoteSherpaModels(sherpaIds);
                if (ok) promoted += sherpaIds.Count;
                else { failed += sherpaIds.Count; lastError = message; }
            }

            // Cloud / Edge voices — one by one (local engines only when
            // their shared models are downloaded, mirroring the sherpa filter)
            var localSelected = selected.Where(v => v.IsLocalGguf && v.IsDownloaded).ToList();
            foreach (var voice in localSelected)
            {
                var (ok, message) = await PromoteLocalEngineVoice(voice);
                if (ok) promoted++;
                else { failed++; lastError = message; }
            }

            foreach (var voice in selected.Where(v => v.IsCloud))
            {
                var (ok, message) = await PromoteCloudVoice(voice);
                if (ok) promoted++;
                else { failed++; lastError = message; }
            }

            // Selected local voices skipped because the models aren't
            // downloaded yet — say so instead of a silent count mismatch.
            var skippedLocal = selected.Count(v => v.IsLocalGguf && !v.IsDownloaded);

            await RefreshInstalledStatus();
            UpdateCounts();

            var skippedNote = skippedLocal > 0
                ? Loc.GetString("DownloadModelFirst") + $" ({skippedLocal})"
                : "";

            if (failed == 0)
            {
                var summary = Loc.GetString("InstalledVoicesHKLM", promoted);
                StatusText = skippedNote.Length > 0 ? $"{summary} — {skippedNote}" : summary;
                ClearError();
                if (skippedNote.Length > 0) ShowError(summary, skippedNote);
            }
            else
            {
                var friendly = Loc.GetString("InstalledModelsFailed", promoted, failed);
                var detail = string.Join("; ", new[] { lastError, skippedNote }.Where(s => s.Length > 0));
                StatusText = friendly + (detail.Length > 0 ? $" ({detail})" : "");
                ShowError(friendly, detail.Length > 0 ? detail : null);
            }
        }
        finally
        {
            IsLoading = false;
        }
    }

    [RelayCommand]
    private async Task UnpromoteOne(VoiceEntry? voice)
    {
        if (voice == null || !voice.IsInstalled) return;

        IsLoading = true;
        try
        {
            var rc = await Task.Run(() => VoicePromotionService.UnpromoteElevated(voice.TokenName));
            // The registry decides whether the voice is gone, not the exit
            // code of the import (a token the import could not touch is
            // still there, and must still read as installed). The refresh
            // also drops a clone's row, which has no life without its token;
            // every other voice keeps its row, ready to install again.
            await RefreshInstalledStatus();
            ApplyFilter(); // a clone whose token is gone is out of AllVoices, and so of the list
            if (rc == 0 && (!AllVoices.Contains(voice) || !voice.IsInstalled))
            {
                StatusText = Loc.GetString("RemovedVoices", 1);
                ClearError();
            }
            else
            {
                var msg = rc == -2 ? Loc.GetString("RemoveCancelled") : Loc.GetString("VoicesUnpromoteFailed", 0, 1);
                StatusText = msg;
                ShowError(msg);
            }
        }
        finally
        {
            IsLoading = false;
            UpdateCounts();
        }
    }

    [RelayCommand]
    private async Task UnpromoteSelected()
    {
        var selected = AllVoices.Where(v => v.IsSelected && v.IsInstalled).ToList();
        if (selected.Count == 0)
        {
            StatusText = Loc.GetString("SelectVoicesFirst");
            return;
        }

        IsLoading = true;
        var cancelled = 0;
        try
        {
            foreach (var voice in selected)
            {
                var rc = await Task.Run(() => VoicePromotionService.UnpromoteElevated(voice.TokenName));
                // One prompt per voice; a decline ends the batch rather than
                // asking again for each voice left.
                if (rc == -2) { cancelled++; break; }
            }

            // Recompute from the registry rather than trusting per-call
            // results — the "Installed" badges must reflect actual token
            // state even when an elevated import raced or failed silently,
            // and a clone whose token is gone has no row.
            await RefreshInstalledStatus();
            ApplyFilter();
            UpdateCounts();
            var removed = selected.Count(voice => !AllVoices.Contains(voice) || !voice.IsInstalled);
            var failed = selected.Count - removed;

            if (failed == 0)
            {
                StatusText = Loc.GetString("RemovedVoices", removed);
                ClearError();
            }
            else
            {
                var friendly = Loc.GetString("VoicesUnpromoteFailed", removed, failed);
                if (cancelled == failed) friendly = Loc.GetString("RemoveCancelled");
                StatusText = friendly;
                ShowError(friendly);
            }
        }
        finally
        {
            IsLoading = false;
        }
    }

    private async Task<(bool ok, string message)> PromoteSherpaModels(IReadOnlyList<string> modelIds)
    {
        // Everything here (directory scan, catalog load, HKLM writes) runs off
        // the UI thread: ScanInstalledModels takes the archive lock, and if a
        // download's continuation is waiting on the UI thread to release it,
        // running this synchronously deadlocks the whole window.
        return await Task.Run(() =>
        {
            // Direct write works when running elevated
            var anyDirect = false;
            var failures = 0;
            foreach (var id in modelIds)
            {
                var installed = SherpaModelService.GetInstalledModel(id);
                if (installed?.ModelPath == null) { failures++; continue; }
                try
                {
                    SherpaModelService.PromoteSherpaModel(installed);
                    anyDirect = true;
                }
                catch
                {
                    failures++;
                }
            }

            if (anyDirect && failures == 0) return (true, "");

            // Not elevated — one .reg import for the whole batch via UAC
            var (promoted, failed, error) = SherpaModelService.PromoteModelsElevated(modelIds);
            if (promoted > 0) return (true, "");
            if (error == "UAC cancelled") return (false, Loc.GetString("InstallCancelled"));
            return (false, Loc.GetString("InstallFailed", error));
        });
    }

    private async Task<(bool ok, string message)> PromoteCloudVoice(VoiceEntry voice)
    {
        var (key, region) = GetEngineCredentials(voice.EngineId);
        var engineId = voice.EngineId;
        var voiceId = voice.Id;
        var gender = voice.Gender;
        var language = voice.Language;

        var rc = await Task.Run(() =>
            VoicePromotionService.PromoteElevated(engineId, voiceId, key, region, gender, language));

        return rc switch
        {
            0 => (true, ""),
            -2 => (false, Loc.GetString("InstallCancelled")),
            _ => (false, Loc.GetString("VoicesPromoteFailed", voice.Name)),
        };
    }

    private async Task<(bool ok, string message)> PromoteLocalEngineVoice(VoiceEntry voice)
    {
        // Distinct message when the models aren't downloaded yet — the
        // generic "administrator approval may be required" hint misleads.
        if (!voice.IsDownloaded)
            return (false, Loc.GetString("DownloadModelFirst"));

        var engine = voice.LocalEngine!;
        var engineVoice = voice.LocalVoice!;

        var (rc, error) = await Task.Run(() =>
        {
            var code = LocalEngineService.PromoteElevated(engine, engineVoice, out var reason);
            return (code, reason);
        });

        // When the install could say why it failed, the user reads that too.
        return rc switch
        {
            0 => (true, ""),
            -2 => (false, Loc.GetString("InstallCancelled")),
            -3 => (false, Loc.GetString("DownloadModelFirst")),
            _ => (false, Loc.GetString("VoicesPromoteFailed", voice.Name)
                         + (string.IsNullOrEmpty(error) ? "" : $" — {error}")),
        };
    }

    private (string key, string region) GetEngineCredentials(string engineId)
    {
        var setting = _owner.CloudEngines.FirstOrDefault(
            s => s.Id.Equals(engineId, StringComparison.OrdinalIgnoreCase));
        return (setting?.ApiKey ?? "", setting?.Region ?? "");
    }

    private void UpdateCounts()
    {
        TotalCount = AllVoices.Count;
        SelectedCount = AllVoices.Count(v => v.IsSelected);
        InstalledCount = AllVoices.Count(v => v.IsInstalled);
    }

    private void ResetFilterOptions()
    {
        EngineOptions.Clear();
        EngineOptions.Add(AllEnginesLabel);
        LanguageOptions.Clear();
        LanguageOptions.Add(AnyLanguageLabel);
        GenderOptions.Clear();
        GenderOptions.Add(AnyGenderLabel);
        GenderOptions.Add("Female");
        GenderOptions.Add("Male");
        QualityOptions.Clear();
        QualityOptions.Add(AnyQualityLabel);

        EngineFilter = AllEnginesLabel;
        LanguageFilter = AnyLanguageLabel;
        GenderFilter = AnyGenderLabel;
        QualityFilter = AnyQualityLabel;
    }

    private void RebuildFilterOptions()
    {
        // Engines
        var engines = AllVoices.Select(v => v.EngineName).Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(n => n, StringComparer.CurrentCulture).ToList();
        var prevEngine = EngineFilter;
        EngineOptions.Clear();
        EngineOptions.Add(AllEnginesLabel);
        foreach (var e in engines) EngineOptions.Add(e);
        EngineFilter = prevEngine != null && EngineOptions.Contains(prevEngine) ? prevEngine : AllEnginesLabel;

        // Languages
        var languages = AllVoices.Select(v => v.Language).Where(l => l.Length > 0)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(n => n, StringComparer.CurrentCulture).ToList();
        var prevLang = LanguageFilter;
        LanguageOptions.Clear();
        LanguageOptions.Add(AnyLanguageLabel);
        foreach (var l in languages) LanguageOptions.Add(l);
        LanguageFilter = prevLang != null && LanguageOptions.Contains(prevLang) ? prevLang : AnyLanguageLabel;

        // Quality tiers
        var qualities = AllVoices.Select(v => string.IsNullOrEmpty(v.Quality) ? "unknown" : v.Quality)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(q => q, StringComparer.CurrentCulture).ToList();
        var prevQuality = QualityFilter;
        QualityOptions.Clear();
        QualityOptions.Add(AnyQualityLabel);
        foreach (var q in qualities) QualityOptions.Add(q);
        QualityFilter = prevQuality != null && QualityOptions.Contains(prevQuality) ? prevQuality : AnyQualityLabel;

        // Gender options are static (Any/Female/Male).
    }

    private void ApplyFilter()
    {
        var search = SearchText?.Trim() ?? "";
        var engineActive = EngineFilter is { Length: > 0 } && EngineFilter != AllEnginesLabel;
        var languageActive = LanguageFilter is { Length: > 0 } && LanguageFilter != AnyLanguageLabel;
        var genderActive = GenderFilter is { Length: > 0 } && GenderFilter != AnyGenderLabel;
        var qualityActive = QualityFilter is { Length: > 0 } && QualityFilter != AnyQualityLabel;

        FilteredVoices.Clear();
        IEnumerable<VoiceEntry> query = AllVoices;

        if (InstalledOnly) query = query.Where(v => v.IsInstalled);

        if (engineActive) query = query.Where(v => string.Equals(v.EngineName, EngineFilter, StringComparison.OrdinalIgnoreCase));
        if (languageActive) query = query.Where(v => string.Equals(v.Language, LanguageFilter, StringComparison.OrdinalIgnoreCase));
        if (genderActive) query = query.Where(v => string.Equals(v.Gender, GenderFilter, StringComparison.OrdinalIgnoreCase));
        if (qualityActive)
        {
            var wanted = QualityFilter!;
            query = query.Where(v =>
            {
                var tier = string.IsNullOrEmpty(v.Quality) ? "unknown" : v.Quality;
                return string.Equals(tier, wanted, StringComparison.OrdinalIgnoreCase);
            });
        }
        if (search.Length > 0)
        {
            query = query.Where(v =>
                v.Name.Contains(search, StringComparison.OrdinalIgnoreCase) ||
                v.IdOrModel.Contains(search, StringComparison.OrdinalIgnoreCase) || // a catalogue voice's model id before its own is known
                v.Language.Contains(search, StringComparison.OrdinalIgnoreCase) ||
                v.EngineName.Contains(search, StringComparison.OrdinalIgnoreCase));
        }

        foreach (var v in query) FilteredVoices.Add(v);
    }
}
