using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Markup.Xaml;
using VoiceGarden.UI.ViewModels;

namespace VoiceGarden.UI.Views;

public partial class AdvancedView : UserControl
{
    public AdvancedView()
    {
        InitializeComponent();
        AvaloniaXamlLoader.Load(this);
    }

    // Run the quick start again, over the main window. As the Voices tab opens
    // its cloning window: the owner is whatever window holds this view.
    private async void OnRunQuickStartClick(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not MainViewModel main)
            return;

        var quickStart = new QuickStartWindow(main);
        quickStart.Closed += (_, _) => main.AfterQuickStart();

        if (TopLevel.GetTopLevel(this) is Window owner)
            await quickStart.ShowDialog(owner);
        else
            quickStart.Show();
    }
}
