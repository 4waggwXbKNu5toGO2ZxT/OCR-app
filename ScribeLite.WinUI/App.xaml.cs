using Microsoft.UI.Xaml;

namespace ScribeLite;

public sealed partial class App : Application
{
    public static Window? MainWindow { get; private set; }

    public App()
    {
        try
        {
            InitializeComponent();
        }
        catch (Exception ex)
        {
            Services.SettingsStore.AppendLog($"App.InitializeComponent failed: {ex}");
            throw;
        }
    }

    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        try
        {
            MainWindow = new MainWindow();
            MainWindow.Activate();
        }
        catch (Exception ex)
        {
            Services.SettingsStore.AppendLog($"OnLaunched failed: {ex}");
            throw;
        }
    }
}
