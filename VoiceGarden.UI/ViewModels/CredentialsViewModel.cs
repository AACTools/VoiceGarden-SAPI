using System;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using VoiceGarden.UI.Localization;
using VoiceGarden.UI.Models;
using VoiceGarden.UI.Services;

namespace VoiceGarden.UI.ViewModels;

/// <summary>
/// One credential form row in the Credentials tab. Wraps the persistent
/// CloudEngineSetting and derives field labels from the engine's declared
/// credential keys. Carries its own verify command so XAML never needs
/// cross-tree bindings.
/// </summary>
public partial class CredentialsForm : ObservableObject
{
    /// <summary>
    /// The app's name for the credential an engine works without but that
    /// unlocks more of it: today the token for a catalogued engine's gated
    /// models. Not a wrapper credential — the runtime reads it from the
    /// environment (see HuggingFaceToken).
    /// </summary>
    public const string OptionalCredentialKey = "hfToken";

    public CloudEngineSetting Setting { get; }

    /// <summary>Invoked after a verification completes (parent refreshes key badges).</summary>
    public Action? Verified { get; set; }

    /// <summary>An optional credential: the engine works without it; it unlocks more of the engine.</summary>
    public bool IsOptional { get; }

    public CredentialsForm(CloudEngineSetting setting, bool isOptional = false)
    {
        Setting = setting;
        IsOptional = isOptional;
        var def = EngineDefinition.DiscoverAll()
            .FirstOrDefault(d => d.Id.Equals(setting.Id, StringComparison.OrdinalIgnoreCase));
        var keys = def?.CredentialKeys ?? (isOptional ? new[] { OptionalCredentialKey } : Array.Empty<string>());

        PrimaryLabel = EngineCatalogItem.CredentialKeyLabel(
            keys.FirstOrDefault(k => k is "apiKey" or "subscriptionKey" or "accessKeyId" or "token")
            ?? keys.FirstOrDefault()
            ?? "apiKey");

        var secondaryKey = keys.FirstOrDefault(k => k is "region" or "userId" or "secretAccessKey");
        SecondaryLabel = secondaryKey != null ? EngineCatalogItem.CredentialKeyLabel(secondaryKey) : "";
    }

    public string Id => Setting.Id;
    public string DisplayName => Setting.DisplayName;
    public string PrimaryLabel { get; }
    public string SecondaryLabel { get; }
    public bool NeedsSecondary => SecondaryLabel.Length > 0;

    /// <summary>What the screen reader calls the token box ("OpenAI API key", "Phonon TTS Hugging Face token").</summary>
    public string KeyAutomationName => $"{DisplayName} {PrimaryLabel}";

    /// <summary>Why an optional credential is offered and what it does not do; empty for required ones.</summary>
    public string Note => IsOptional ? Loc.GetString("OptionalTokenNote", DisplayName) : "";

    [ObservableProperty] private bool isVerifying;

    [RelayCommand]
    private async Task Verify()
    {
        if (IsVerifying) return;

        if (string.IsNullOrWhiteSpace(Setting.ApiKey))
        {
            Setting.VerificationStatus = Loc.GetString(IsOptional ? "EnterHuggingFaceToken" : "EnterApiKey");
            return;
        }

        IsVerifying = true;
        Setting.VerificationStatus = Loc.GetString("Validating");

        try
        {
            if (IsOptional)
            {
                await VerifyToken();
                return;
            }

            var engineId = Setting.Id;
            var key = Setting.ApiKey ?? "";
            var region = Setting.Region ?? "";

            var result = await Task.Run(() =>
            {
                var creds = TtsCredentialBuilder.Build(engineId, key, region);
                if (creds == null)
                    return (ok: false, count: 0, error: Loc.GetString("UnknownEngine"));

                try
                {
                    using var client = new RustTtsWrapper.TtsClient(engineId, creds);
                    var voices = client.GetVoices();
                    return voices.Count > 0
                        ? (ok: true, count: voices.Count, error: "")
                        : (ok: false, count: 0, error: Loc.GetString("VerifyNoVoices"));
                }
                catch (Exception ex)
                {
                    return (ok: false, count: 0, error: ex.Message);
                }
            });

            Setting.VerificationStatus = result.ok
                ? $"✓ {Loc.GetString("ValidResult", result.count)}"
                : $"✗ {result.error}";
        }
        finally
        {
            IsVerifying = false;
            Verified?.Invoke();
        }
    }

    /// <summary>
    /// A token for gated models is confirmed with Hugging Face itself (see
    /// HuggingFaceToken.WhoIsAsync): it says whose token this is, and that
    /// each model's own access is checked when that model is downloaded.
    /// </summary>
    private async Task VerifyToken()
    {
        var (account, problem) = await HuggingFaceToken.WhoIsAsync(Setting.ApiKey ?? "");
        Setting.VerificationStatus = problem switch
        {
            null => $"✓ {Loc.GetString("ValidHfToken", account)}",
            "rejected" => $"✗ {Loc.GetString("RejectedHfToken")}",
            "timeout" => $"✗ {Loc.GetString("HuggingFaceNotReachable")}",
            _ => $"✗ {problem}",
        };
    }
}

/// <summary>
/// Tab 2 — credential forms for the engines selected in Tab 1 that need
/// credentials, with per-engine validation.
/// </summary>
public partial class CredentialsViewModel : ObservableObject
{
    private readonly MainViewModel _owner;

    public CredentialsViewModel(MainViewModel owner)
    {
        _owner = owner;
    }

    public ObservableCollection<CredentialsForm> Forms { get; } = new();

    [ObservableProperty] private string statusText = "";

    /// <summary>Rebuild the form list from the engines currently selected in Tab 1: the ones that need a credential, then the ones that offer an optional one.</summary>
    public void Refresh()
    {
        var required = _owner.Engines.SelectedCredsEngines()
            .Select(e => e.CloudSetting)
            .Where(s => s != null)
            .Select(s => s!)
            .ToList();
        var optional = _owner.Engines.SelectedOptionalCredsEngines()
            .Select(e => e.OptionalCredential)
            .Where(s => s != null)
            .Select(s => s!)
            .ToList();

        // Keep existing forms (verification state, in-progress edits) where possible.
        var existing = Forms.ToList();
        Forms.Clear();
        foreach (var setting in required.Concat(optional))
        {
            var form = existing.FirstOrDefault(f => f.Id.Equals(setting.Id, StringComparison.OrdinalIgnoreCase))
                       ?? new CredentialsForm(setting, isOptional: optional.Contains(setting));
            form.Verified = RefreshKeyHints;
            Forms.Add(form);
        }

        StatusText = Forms.Count == 0
            ? Loc.GetString("CredentialsNoneNeeded")
            : Loc.GetString("CredentialsIntro");
    }

    private void RefreshKeyHints() => _owner.Engines.RefreshKeyHints();

    [RelayCommand]
    private void GoToEngines() => _owner.GoToEngines();

    [RelayCommand]
    private void GoToVoices() => _owner.GoToVoices();
}
