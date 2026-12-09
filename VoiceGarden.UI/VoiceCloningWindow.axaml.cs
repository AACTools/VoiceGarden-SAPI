using System.Globalization;
using Avalonia.Controls;
using Avalonia.Markup.Xaml;
using Avalonia.Platform.Storage;

namespace VoiceGarden.UI;

/// <summary>
/// Voice-cloning dialog. The view model owns all behaviour; this class only
/// bridges the two things that need a TopLevel — the file picker and
/// closing the window — and announces changes for screen readers.
/// </summary>
public partial class VoiceCloningWindow : Window
{
    private readonly VoiceCloningViewModel _vm;
    private readonly Action _browseHandler;

    public VoiceCloningWindow()
    {
        InitializeComponent();
        _vm = new VoiceCloningViewModel();
        DataContext = _vm;

        _browseHandler = async () => await PickReferenceAsync();
        _vm.RequestClose += Close;
        _vm.RequestBrowse += _browseHandler;

        FlowDirection = CultureInfo.CurrentUICulture.TextInfo.IsRightToLeft
            ? (Avalonia.Media.FlowDirection)1
            : (Avalonia.Media.FlowDirection)0;

        Announce(Localization.Loc.GetString("CloneWindowTitle"));
    }

    private async Task PickReferenceAsync()
    {
        try
        {
            var storage = TopLevel.GetTopLevel(this)?.StorageProvider;
            if (storage is null) return;

            var files = await storage.OpenFilePickerAsync(new FilePickerOpenOptions
            {
                Title = Localization.Loc.GetString("CloneReferenceLabel"),
                AllowMultiple = false,
                FileTypeFilter = new[]
                {
                    new FilePickerFileType("WAV audio") { Patterns = new[] { "*.wav" } },
                    new FilePickerFileType("All files") { Patterns = new[] { "*.*" } },
                },
            });

            var file = files.FirstOrDefault();
            if (file?.TryGetLocalPath() is string path)
                _vm.SetReferencePath(path);
        }
        catch (Exception)
        {
            // Picker unavailable (no desktop platform, dialog dismissed) — nothing to do.
        }
    }

    private void Announce(string message)
    {
        PageAnnouncer.Text = message;
    }

    protected override void OnClosed(EventArgs e)
    {
        _vm.RequestClose -= Close;
        _vm.RequestBrowse -= _browseHandler;
        base.OnClosed(e);
    }
}
