using System.Buffers.Binary;
using System.IO;
using System.Windows;

namespace WindowMix;

public partial class MainWindow
{
    private SamplerHost? samplerHost;
    private SamplerRollingCapture? recentDeckCapture;
    private (uint A, uint B) recentDeckProcesses;

    private void OpenSampler(object sender, RoutedEventArgs e)
    {
        if (samplerHost is null)
        {
            var folder = FixtureMode ? Path.Combine(AppContext.BaseDirectory, "test-profiles", "dragged-samples") :
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "WindowMix", "DraggedSamples");
            var view = new SamplerView(StartSampleCapture, folder) { History = history };
            view.SetHistorySource(source => Volatile.Read(ref recentDeckCapture)?.Snapshot(source)
                ?? throw new InvalidOperationException("Wait for both browser decks to finish loading."));
            samplerHost = new SamplerHost(this, SamplerDock, view);
        }
        samplerHost.ToggleVisibility();
    }

    private void ConnectRecentSampler()
    {
        if (FixtureMode || !OperatingSystem.IsWindowsVersionAtLeast(10, 0, 19041) || !a.Ready || !b.Ready) return;
        var processes = (A: a.Browser.CoreWebView2.BrowserProcessId, B: b.Browser.CoreWebView2.BrowserProcessId);
        if (processes == recentDeckProcesses || processes.A == 0 || processes.B == 0 || processes.A == processes.B) return;
        recentDeckProcesses = processes;
        var capture = new SamplerRollingCapture(processes.A, processes.B);
        Interlocked.Exchange(ref recentDeckCapture, capture)?.Dispose();
    }

    private void DisconnectRecentSampler()
    {
        recentDeckProcesses = default;
        Interlocked.Exchange(ref recentDeckCapture, null)?.Dispose();
    }

    private void ResizeSamplerDock(object sender, SizeChangedEventArgs e)
    {
        SizeSampler(e.NewSize.Height);
    }

    private void SizeSampler(double height)
    {
        if (grooveActive)
        {
            SamplerDock.Height = Math.Clamp(height * .37, 166, 342);
            return;
        }
        // Keep the tempo strips above the dock in a shorter desktop window.
        var maximumDock = Math.Clamp(height - 365, 205, 445);
        SamplerDock.Height = Math.Min(maximumDock, height * .47);
    }

    private Task<SampleCapture> StartSampleCapture(SampleCaptureSource source, CancellationToken token)
    {
        if (closed || !mixingStarted) throw new InvalidOperationException("The browser decks are still starting.");
        var deckA = a.Ready ? a.Browser.CoreWebView2.BrowserProcessId : 0u;
        var deckB = b.Ready ? b.Browser.CoreWebView2.BrowserProcessId : 0u;
        return SampleCapture.StartAsync(source, deckA, deckB, token);
    }

    private async Task<bool> RunSamplerSelfTest()
    {
        var fader = Crossfader.Value;
        var folder = Path.Combine(AppContext.BaseDirectory, "test-profiles", "dragged-samples");
        try
        {
            foreach (var (source, position) in new[] {
                (SampleCaptureSource.DeckA, 0d), (SampleCaptureSource.DeckB, 1d), (SampleCaptureSource.Mix, .5),
                (SampleCaptureSource.DeckA, 0d)
            })
            {
                Crossfader.Value = position;
                await Task.Delay(180);
                using var capture = await StartSampleCapture(source, CancellationToken.None);
                if (source == SampleCaptureSource.Mix)
                {
                    await Task.Delay(750);
                    Crossfader.Value = 1;
                    await Task.Delay(750);
                }
                else await Task.Delay(1000);
                var sample = await capture.StopAsync();
                if (sample.DurationSeconds < .5) return false;
                var selection = sample.GetRange(.2, .5);
                var toneA = TestToneAmplitude(sample, selection, 220);
                var toneB = TestToneAmplitude(sample, selection, 330);
                SelfTestTrace($"Sample {source}: {sample.DurationSeconds:0.000}s, tones {toneA:0.00000} / {toneB:0.00000}");
                var isolationMatches = source switch
                {
                    SampleCaptureSource.DeckA => toneA > .0003 && toneA > toneB * 3,
                    SampleCaptureSource.DeckB => toneB > .0003 && toneB > toneA * 3,
                    _ => toneA > .0003 && toneB > .0003
                };
                if (!isolationMatches) return false;
                if (source == SampleCaptureSource.Mix)
                {
                    if (sample.DurationSeconds < 1.3) return false;
                    var afterFade = sample.GetRange(1, 1.3);
                    var fadedA = TestToneAmplitude(sample, afterFade, 220);
                    var fadedB = TestToneAmplitude(sample, afterFade, 330);
                    if (fadedB <= .0003 || fadedB <= fadedA * 3) return false;
                }
                var file = SamplerView.WriteDragFile(folder, $"{source}.wav", sample, selection);
                var drop = SamplerView.CreateFileDrop(file).GetData(DataFormats.FileDrop) as string[];
                if (drop is not { Length: 1 } || drop[0] != file ||
                    new FileInfo(file).Length != 44L + selection.FrameCount * sample.Channels * sizeof(short))
                    return false;
            }
            return true;
        }
        finally { Crossfader.Value = fader; }
    }

    private static double TestToneAmplitude(SampleWave sample, SampleRange selection, int frequency)
    {
        using var pcm = sample.OpenPcmStream(selection);
        Span<byte> frame = stackalloc byte[4];
        var angle = 2 * Math.PI * frequency / sample.SampleRate;
        double sine = 0, cosine = 0;
        for (var index = 0; index < selection.FrameCount; index++)
        {
            pcm.ReadExactly(frame[..(sample.Channels * sizeof(short))]);
            var value = BinaryPrimitives.ReadInt16LittleEndian(frame) / 32768d;
            sine += value * Math.Sin(index * angle);
            cosine += value * Math.Cos(index * angle);
        }
        return 2 * Math.Sqrt(sine * sine + cosine * cosine) / selection.FrameCount;
    }
}
