using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;

namespace ScribeLite;

internal static class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
            Services.SettingsStore.AppendLog($"UNHANDLED: {e.ExceptionObject}");
        TaskScheduler.UnobservedTaskException += (_, e) =>
            Services.SettingsStore.AppendLog($"UNOBSERVED TASK: {e.Exception}");

        try
        {
            WinRT.ComWrappersSupport.InitializeComWrappers();

            Application.Start(p =>
            {
                var context = new DispatcherQueueSynchronizationContext(DispatcherQueue.GetForCurrentThread());
                SynchronizationContext.SetSynchronizationContext(context);
                _ = new App();
            });
            return 0;
        }
        catch (Exception ex)
        {
            Services.SettingsStore.AppendLog($"FATAL: {ex}");
            return 1;
        }
    }
}
