using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using VoiceGarden.UI.Localization;
using VoiceGarden.UI.Services;

namespace VoiceGarden.UI;

/// <summary>One row in the saved-clones list.</summary>
public partial class CloneRow : ObservableObject
{
    public required Services.SavedClone Clone { get; init; }

    public string Name => Clone.Name;
    public string Detail => Clone.Engine == VoiceCloneService.Qwen3Engine
        ? Loc.GetString("CloneEngineQwen3")
        : Clone.ModelId;

    [ObservableProperty] private bool isInstalled;
    [ObservableProperty] private bool isBusy;
    [ObservableProperty] private string status = "";
    [ObservableProperty] private bool confirmingDelete;
}

/// <summary>
/// Voice cloning dialog: create a voice from a reference recording (Qwen3
/// in-context cloning, or a sherpa zero-shot model), preview it, and
/// install / remove it as a SAPI voice. Mirrors VoiceGarden-AVSynth's
/// cloning view; the store and token mapping live in VoiceCloneService.
/// </summary>
public partial class VoiceCloningViewModel : ObservableObject
{
    public VoiceCloningViewModel()
    {
        _ = InitializeAsync();
    }

    public ObservableCollection<VoiceCloneService.CloneTarget> Targets { get; } = new();
    public ObservableCollection<CloneRow> Clones { get; } = new();

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(TranscriptRequired))]
    [NotifyPropertyChangedFor(nameof(HasTargets))]
    [NotifyPropertyChangedFor(nameof(CanSave))]
    [NotifyPropertyChangedFor(nameof(CanDownload))]
    private VoiceCloneService.CloneTarget? selectedTarget;

    [ObservableProperty] private string voiceName = "";
    [ObservableProperty] private string referencePath = "";
    [ObservableProperty] private string transcript = "";
    [ObservableProperty] private string language = "en";
    [ObservableProperty] private string statusText = "";
    [ObservableProperty] private string? errorText;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(CanSave))] private bool isBusy;
    [ObservableProperty] private string transcriptionStatus = "";
    [ObservableProperty] private string downloadStatus = "";
    [ObservableProperty] private bool isTranscribing;
    [ObservableProperty] private bool noTargets;

    public bool HasTargets => Targets.Count > 0;
    public bool TranscriptRequired => SelectedTarget?.RequiresTranscript ?? true;
    public bool CanSave => SelectedTarget?.IsReady == true && !IsBusy && !IsTranscribing;
    public bool CanDownload => SelectedTarget?.Download != null;
    partial void OnIsTranscribingChanged(bool value) => OnPropertyChanged(nameof(CanSave));

    /// <summary>The view picks the file (StorageProvider needs a TopLevel).</summary>
    public event Action? RequestBrowse;
    public event Action? RequestClose;
    /// <summary>Raised after clones are created / installed / removed.</summary>
    public event Action? ClonesChanged;

    private async Task InitializeAsync()
    {
        try
        {
            var targets = await VoiceCloneService.AvailableTargetsAsync(includeSetup: true);
            Targets.Clear();
            foreach (var t in targets) Targets.Add(t);
            SelectedTarget = Targets.FirstOrDefault();
            NoTargets = Targets.Count == 0;
        }
        catch (Exception ex)
        {
            ShowError(Loc.GetString("CloneTargetsFailed"), ex.Message);
        }
        OnPropertyChanged(nameof(HasTargets));
        await RefreshClonesAsync();
    }

    public void SetReferencePath(string path)
    {
        ReferencePath = path;
        TranscriptionStatus = "";
        ClearError();
    }

    private void ShowError(string friendly, string? detail = null)
    {
        ErrorText = detail is null ? friendly : $"{friendly} {detail}";
    }

    private void ClearError() => ErrorText = null;

    [RelayCommand]
    private void Browse() => RequestBrowse?.Invoke();

    [RelayCommand]
    private async Task DownloadTargetAsync()
    {
        var target = SelectedTarget;
        if (target?.Download == null || IsBusy) return;
        IsBusy = true;
        ClearError();
        try
        {
            await target.Download(new Progress<(int, string)>(p => DownloadStatus = p.Item2));
            var ready = (await VoiceCloneService.AvailableTargetsAsync())
                .First(t => t.Engine == target.Engine && t.ModelId == target.ModelId);
            Targets[Targets.IndexOf(target)] = ready;
            SelectedTarget = ready;
            DownloadStatus = Loc.GetString("DownloadedStatus");
        }
        catch (Exception ex) { DownloadStatus = $"{Loc.GetString("DownloadFailedTitle", target.DisplayName)} {ex.Message}"; }
        finally { IsBusy = false; }
    }

    [RelayCommand]
    private async Task TranscribeAsync()
    {
        if (IsTranscribing) return;
        if (!File.Exists(ReferencePath))
        {
            TranscriptionStatus = Loc.GetString("CloneChooseWav");
            return;
        }
        IsTranscribing = true;
        TranscriptionStatus = Loc.GetString("CloneTranscribing");
        try
        {
            var path = ReferencePath;
            var lang = language;
            var original = Transcript;
            string? detail = null;
            var text = await Task.Run(() => ReferenceTranscriber.Transcribe(path, lang, out detail));
            if (ReferencePath != path || Language != lang || Transcript != original)
            {
                TranscriptionStatus = "";
                return;
            }
            if (!string.IsNullOrWhiteSpace(text))
            {
                Transcript = text;
                TranscriptionStatus = Loc.GetString("CloneTranscribed");
                ClearError();
            }
            else
            {
                TranscriptionStatus = $"{Loc.GetString("CloneTranscribeFailed")} {detail}".TrimEnd();
            }
        }
        catch (Exception ex) { TranscriptionStatus = $"{Loc.GetString("CloneTranscribeFailed")} {ex.Message}"; }
        finally
        {
            IsTranscribing = false;
        }
    }

    private bool ValidateForm(out VoiceCloneService.CloneTarget target)
    {
        target = SelectedTarget ?? throw new InvalidOperationException();
        var problems = VoiceCloneService.Validate(VoiceName, target, ReferencePath, Transcript, VoiceCloneService.Load());
        if (problems.Count == 0) return true;
        ShowError(string.Join(" ", problems));
        return false;
    }

    [RelayCommand]
    private async Task SaveAsync()
    {
        await SaveCoreAsync(install: false);
    }

    [RelayCommand]
    private async Task SaveAndInstallAsync()
    {
        await SaveCoreAsync(install: true);
    }

    private async Task SaveCoreAsync(bool install)
    {
        if (!CanSave) return;
        if (!ValidateForm(out var target)) return;

        IsBusy = true;
        try
        {
            var (name, wav, text, lang) = (VoiceName, ReferencePath, Transcript, language);
            var clone = await Task.Run(() => VoiceCloneService.Create(name, target, wav, text, lang));
            StatusText = Loc.GetString("CloneSaved", clone.Name);

            if (install)
            {
                var rc = await Task.Run(() => VoiceCloneService.PromoteElevated(clone));
                if (rc != 0)
                    ShowError(rc == -2 ? Loc.GetString("InstallCancelled") : Loc.GetString("VoicesPromoteFailed", clone.Name));
            }

            VoiceName = "";
            ReferencePath = "";
            Transcript = "";
            TranscriptionStatus = "";
            ClonesChanged?.Invoke();
        }
        catch (InvalidDataException ex)
        {
            ShowError(Loc.GetString("CloneBadRecording"), ex.Message);
        }
        catch (Exception ex)
        {
            ShowError(Loc.GetString("CloneSaveFailed"), ex.Message);
        }
        finally
        {
            IsBusy = false;
            await RefreshClonesAsync();
        }
    }

    private async Task RefreshClonesAsync()
    {
        var rows = await Task.Run(() => VoiceCloneService.Load()
            .Select(c => new CloneRow { Clone = c, IsInstalled = VoiceCloneService.IsPromoted(c) })
            .ToList());
        Clones.Clear();
        foreach (var r in rows) Clones.Add(r);
    }

    [RelayCommand]
    private async Task PreviewAsync(CloneRow? row)
    {
        if (row is null || row.IsBusy) return;
        row.IsBusy = true;
        row.Status = Loc.GetString("ClonePreviewing");
        try
        {
            var engineId = row.Clone.Engine;
            var creds = VoiceCloneService.PreviewCredentials(row.Clone);
            if (creds is null)
            {
                row.Status = Loc.GetString("CloneModelMissing");
                return;
            }
            var voice = VoiceCloneService.PreviewVoice(row.Clone);
            var text = Loc.GetString("ClonePreviewText");
            var audio = await Task.Run(() =>
            {
                using var client = new RustTtsWrapper.TtsClient(engineId, creds);
                if (voice != null) client.SetVoice(voice);
                return client.SynthToBytes(text);
            });
            if (audio.Length > 0)
            {
                AudioPreview.PlayPcm(audio, VoiceCloneService.ReferenceSampleRate, "vg_clone_");
                row.Status = "";
            }
            else
            {
                row.Status = Loc.GetString("NoAudio");
            }
        }
        catch (RustTtsWrapper.TtsException ex)
        {
            row.Status = Loc.GetString("PreviewFailed", ex.Message);
        }
        catch (Exception ex)
        {
            row.Status = Loc.GetString("PreviewFailed", ex.Message);
        }
        finally
        {
            row.IsBusy = false;
        }
    }

    [RelayCommand]
    private async Task ToggleInstalledAsync(CloneRow? row)
    {
        if (row is null || row.IsBusy) return;
        row.IsBusy = true;
        try
        {
            var rc = await Task.Run(() => row.IsInstalled
                ? VoiceCloneService.Unpromote(row.Clone)
                : VoiceCloneService.PromoteElevated(row.Clone));
            if (rc == 0)
            {
                row.IsInstalled = !row.IsInstalled;
                row.Status = row.IsInstalled ? Loc.GetString("Installed") : Loc.GetString("RemovedVoices", 1);
                ClonesChanged?.Invoke();
            }
            else
            {
                row.Status = rc == -2
                    ? Loc.GetString("InstallCancelled")
                    : rc == -3 ? Loc.GetString("CloneModelMissing") : Loc.GetString("VoicesPromoteFailed", row.Name);
            }
        }
        finally
        {
            row.IsBusy = false;
        }
    }

    [RelayCommand]
    private void RequestDelete(CloneRow row) => row.ConfirmingDelete = true;

    [RelayCommand]
    private void CancelDelete(CloneRow row) => row.ConfirmingDelete = false;

    [RelayCommand]
    private async Task RemoveAsync(CloneRow? row)
    {
        if (row is null || row.IsBusy || !row.ConfirmingDelete) return;
        row.ConfirmingDelete = false;
        row.IsBusy = true;
        try
        {
            if (row.IsInstalled)
            {
                var rc = await Task.Run(() => VoiceCloneService.Unpromote(row.Clone));
                if (rc != 0)
                {
                    row.Status = rc == -2
                        ? Loc.GetString("InstallCancelled")
                        : Loc.GetString("VoicesUnpromoteFailed", 0, 1);
                    return; // keep the clone if its SAPI voice could not be removed
                }
            }
            await Task.Run(() => VoiceCloneService.Delete(row.Clone));
            Clones.Remove(row);
            StatusText = Loc.GetString("CloneRemoved", row.Name);
            ClonesChanged?.Invoke();
        }
        finally
        {
            row.IsBusy = false;
        }
    }

    [RelayCommand]
    private void Close() => RequestClose?.Invoke();
}
