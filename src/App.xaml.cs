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
        if (SampleCapture.TryRunWorker(e.Args, out var captureWorkerExitCode))
        {
            Shutdown(captureWorkerExitCode);
            return;
        }
        MixerAppearance.Apply(MixerTheme.Classic);
        if (e.Args.Contains("--sampler-self-test", StringComparer.Ordinal))
        {
            SamplerView.RunSelfTest(this);
            return;
        }
        if (e.Args.Contains("--sampler-loop-self-test", StringComparer.Ordinal))
        {
            SamplerView.RunLoopTransportSelfTest(this);
            return;
        }
        if (e.Args.Contains("--stem-self-test", StringComparer.Ordinal))
        {
            SamplerView.RunStemSelfTest(this);
            return;
        }

        MainWindow = new MainWindow();
        ShutdownMode = ShutdownMode.OnLastWindowClose;
        MainWindow.Show();
    }
}
