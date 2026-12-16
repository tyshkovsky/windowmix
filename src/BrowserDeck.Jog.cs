using System.Diagnostics;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;

namespace WindowMix;

public sealed partial class BrowserDeck
{
    private readonly LocalDeckTransport transport = new();
    internal ILocalDeckTransport LocalTransport => transport;
    private readonly DispatcherTimer transportTimer = new(DispatcherPriority.Input) { Interval = TimeSpan.FromMilliseconds(20) };
    private readonly Stopwatch grainClock = new();
    private DeckAnalysis? analysis;
    private CancellationTokenSource? analyzing;
    private DeckWaveform overview = null!;
    private bool polling;
    private readonly bool silentFixture = System.Environment.GetCommandLineArgs().Contains("--no-audio-device");
    private double lastPosition;
    private JogSource? lastHeld;
    internal event Action? LocalPositionChanged;

    private void SetupJog(StackPanel footer)
    {
        overview = new(transport) { Visibility = Visibility.Collapsed };
        footer.Children.Insert(0, overview);
        NavigationChanged += StopJog;
        DeckEqPageReady += StartJog;
        transportTimer.Tick += async (_, _) => await RefreshPosition();
    }

    private void StopJog()
    {
        transportTimer.Stop();
        analyzing?.Cancel();
        analyzing?.Dispose();
        analyzing = null;
        analysis = null;
        lastHeld = null;
        transport.Reset();
        overview.SetBands([]);
        overview.Visibility = Visibility.Collapsed;
        LocalPositionChanged?.Invoke();
    }

    private async void StartJog()
    {
        if (!IsLocalAudioPage(Browser.Source) || localAudio is not { } track) return;
        StopJog();
        overview.ToolTip = "Analyzing waveform… Drag to seek.";
        overview.Visibility = Visibility.Visible;
        transportTimer.Start();
        analyzing = new();
        var token = analyzing.Token;
        try
        {
            using var stream = track.OpenSlice(0, track.Length);
            var result = await Task.Run(() => DeckAnalysis.Read(stream, token), token);
            if (token.IsCancellationRequested) return;
            analysis = result.Audio;
            transport.Peaks = result.Peaks;
            overview.SetBands(analysis.Bands);
            transport.CanScratch = analysis.Cached;
            LocalPositionChanged?.Invoke();
            overview.ToolTip = analysis.Cached ? "Drag to seek. Turn the record to jog." :
                "Drag to seek. This track exceeds the scratch preview limit.";
        }
        catch (Exception) when (token.IsCancellationRequested) { }
        catch (Exception)
        {
            overview.ToolTip = "Waveform unavailable for this format. Click to seek.";
        }
    }

    private async Task RefreshPosition()
    {
        if (polling || !Ready || !IsLocalAudioPage(Browser.Source)) return;
        polling = true;
        var revision = transport.Revision;
        var position = transport.Position;
        try
        {
            var grain = "";
            if (transport.Pending && position.Held is JogSource.Mouse or JogSource.Midi &&
                position.Held == lastHeld && analysis != null && !silentFixture)
                grain = analysis.Grain(lastPosition, position.Seconds, grainClock.Elapsed.TotalSeconds);
            if (position.Seconds != lastPosition || lastHeld != position.Held) grainClock.Restart();
            lastPosition = position.Seconds;
            lastHeld = position.Held;
            var command = transport.Pending ? JsonSerializer.Serialize(new
            {
                time = position.Seconds, play = position.Playing, grain
            }) : "null";
            var origin = JsonSerializer.Serialize(Browser.Source.AbsoluteUri);
            var result = await Browser.ExecuteScriptAsync(
                $"location.href === {origin} ? window.localTransport?.({command}) : null");
            if (result == "null" || revision != transport.Revision) return;
            if (JsonSerializer.Deserialize<double[]>(result) is [var seconds, var duration, var playing])
            {
                if (!transport.Pending && position.Seconds == seconds && position.Duration == duration &&
                    position.Playing == (playing == 1)) return;
                transport.Observe(revision, seconds, duration, playing == 1);
                overview.InvalidateVisual();
                LocalPositionChanged?.Invoke();
            }
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.Runtime.InteropServices.COMException or JsonException)
        {
            // The page can disappear while WebView2 has a command in flight.
        }
        finally { polling = false; }
    }
}
