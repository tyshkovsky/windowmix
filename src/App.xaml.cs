using System.Windows;

namespace WindowMix;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        ShutdownMode = ShutdownMode.OnExplicitShutdown;
        var reviewingForSetup = e.Args.Contains("--review-distribution-terms", StringComparer.Ordinal);
        if (!DistributionConsent.EnsureAccepted(reviewingForSetup))
        {
            Shutdown(reviewingForSetup ? 2 : 0);
            return;
        }
        if (reviewingForSetup)
        {
            Shutdown();
            return;
        }

        MainWindow = new MainWindow();
        ShutdownMode = ShutdownMode.OnLastWindowClose;
        MainWindow.Show();
    }
}
