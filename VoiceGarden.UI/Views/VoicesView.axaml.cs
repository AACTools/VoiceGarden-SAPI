using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Markup.Xaml;

namespace VoiceGarden.UI.Views;

public partial class VoicesView : UserControl
{
    public VoicesView()
    {
        InitializeComponent();
        AvaloniaXamlLoader.Load(this);
    }

    /// <summary>
    /// Opens the voice-cloning dialog. Cloned voices install as SAPI tokens
    /// behind this tab, so the installed state is re-read afterwards.
    /// </summary>
    private async void OnCloneVoiceClick(object? sender, RoutedEventArgs e)
    {
        var owner = TopLevel.GetTopLevel(this) as Window;
        var dialog = new VoiceCloningWindow();
        if (owner is not null)
            await dialog.ShowDialog(owner);
        else
            dialog.Show();

        if (DataContext is ViewModels.VoicesViewModel vm && vm.RefreshInstalledCommand.CanExecute(null))
            await vm.RefreshInstalledCommand.ExecuteAsync(null);
    }
}
