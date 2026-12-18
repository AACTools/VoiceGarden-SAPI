using Avalonia.Controls;
using VoiceGarden.UI.Localization;
using VoiceGarden.UI.Services;
using VoiceGarden.UI.ViewModels;

namespace VoiceGarden.UI;

/// <summary>
/// The quick start: choose a language, choose a voice, have it installed.
/// Shown over the main window on a first run, and from the Advanced tab, since
/// it can be run again.
/// </summary>
public partial class QuickStartWindow : Window
{
    private readonly QuickStartViewModel _vm;

    /// <summary>Whether the user chose to share anonymous usage data.</summary>
    public bool ShareUsageData => _vm.ShareUsageData;

    /// <summary>For a window with no main window to act on (the designer): the pages, and nothing behind them.</summary>
    public QuickStartWindow()
    {
        InitializeComponent();
        _vm = new QuickStartViewModel(new DoNothingActions(), (key, args) => Loc.GetString(key, args));
        DataContext = _vm;
    }

    public QuickStartWindow(MainViewModel main) : this()
    {
        _vm = new QuickStartViewModel(new QuickStartActions(main.Engines), (key, args) => Loc.GetString(key, args));
        DataContext = _vm;
        _vm.RequestClose += Close;
        Opened += async (_, _) => await _vm.StartAsync();
    }

    private sealed class DoNothingActions : IQuickStartActions
    {
        public Task<QuickStartSources> LoadAsync(CancellationToken cancellationToken) => Task.FromResult(QuickStartSources.Empty);
        public Task<QuickStartOutcome> DownloadAsync(QuickStartVoice voice, IProgress<(int percent, string status)>? progress, CancellationToken cancellationToken) => Task.FromResult(QuickStartOutcome.Success);
        public Task<QuickStartOutcome> InstallAsync(QuickStartVoice voice, IProgress<(int percent, string status)>? progress, CancellationToken cancellationToken) => Task.FromResult(QuickStartOutcome.Success);
        public Task<QuickStartOutcome> PreviewAsync(QuickStartVoice voice, string? text, CancellationToken cancellationToken) => Task.FromResult(QuickStartOutcome.Success);
        public bool IsAdapterRegistered => true;
        public bool CanRegisterAdapter => false;
        public Task<QuickStartOutcome> RegisterAdapterAsync() => Task.FromResult(QuickStartOutcome.Success);
    }
}
