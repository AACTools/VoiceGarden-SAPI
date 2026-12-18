using Avalonia;
using Avalonia.Markup.Xaml;
using Microsoft.Win32;
using VoiceGarden.UI.Services;

namespace VoiceGarden.UI;

public partial class App : Application
{
    private const string RegPath = @"SOFTWARE\VoiceGardenSAPIAdapter";

    /// <summary>
    /// Bump this when onboarding content changes to force all users to see it again.
    /// Also used to detect fresh installs (stored version = 0).
    /// v2: walkthrough rewritten for the 3-tab Engines/Credentials/Voices flow.
    /// v3: the quick start, which installs a voice. On an upgrade it is shown
    ///     only to those who have no VoiceGarden voice installed yet.
    /// </summary>
    private const int CurrentOnboardingVersion = 3;

    public override void Initialize()
    {
        AvaloniaXamlLoader.Load(this);
    }

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is Avalonia.Controls.ApplicationLifetimes.IClassicDesktopStyleApplicationLifetime desktop)
        {
            var main = new ViewModels.MainViewModel();
            var mainWindow = new MainWindow
            {
                DataContext = main,
            };
            desktop.MainWindow = mainWindow;
            mainWindow.Show();

            if (ShouldShowQuickStart())
            {
                MarkOnboardingShown();
                var quickStart = new QuickStartWindow(main);
                quickStart.ShowDialog(mainWindow);
                quickStart.Closed += (_, _) =>
                {
                    if (quickStart.ShareUsageData)
                    {
                        AnalyticsService.IsEnabled = true;
                        AnalyticsService.Track("analytics_opted_in");
                    }
                    // It may have installed a voice: everything counted is counted again.
                    main.AfterQuickStart();
                };
            }
        }

        base.OnFrameworkInitializationCompleted();
    }

    /// <summary>
    /// Show the quick start if:
    /// - Never seen before (OnboardingVersion missing = 0): a fresh install, OR
    /// - An earlier version was seen, and no VoiceGarden voice is installed
    ///   yet: someone who never got as far as a voice, OR
    /// - Analytics consent was never answered (PromptShown missing)
    /// Those who have a voice, and saw the earlier walkthrough, go straight to
    /// the app; the Advanced tab runs the quick start again.
    /// </summary>
    private static bool ShouldShowQuickStart()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(RegPath);
            if (key == null) return true;

            var storedVersion = (int)(key.GetValue("OnboardingVersion") ?? 0);
            if (storedVersion == 0) return true;
            if (storedVersion < CurrentOnboardingVersion)
            {
                try
                {
                    return VoicePromotionService.ListPromoted().Count == 0;
                }
                catch
                {
                    return true;
                }
            }

            return key.GetValue("AnalyticsPromptShown") == null;
        }
        catch
        {
            return true;
        }
    }

    /// <summary>
    /// Record that onboarding was shown. AnalyticsId is preserved so PostHog
    /// tracks the same machine across reinstalls/upgrades.
    /// </summary>
    private static void MarkOnboardingShown()
    {
        try
        {
            using var key = Registry.CurrentUser.CreateSubKey(RegPath, writable: true);
            key?.SetValue("OnboardingVersion", CurrentOnboardingVersion, RegistryValueKind.DWord);
            key?.SetValue("AnalyticsPromptShown", 1, RegistryValueKind.DWord);
        }
        catch { }
    }
}
