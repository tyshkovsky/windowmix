using System.Windows;
namespace WindowMix;
public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        // Packaged builds carry the terms marker. Source builds retain their MIT workflow.
        ShutdownMode = ShutdownMode.OnExplicitShutdown;
        if (!DistributionConsent.EnsureAccepted()) { Shutdown(); return; }
        ShutdownMode = ShutdownMode.OnLastWindowClose;
        base.OnStartup(e);
    }
}
