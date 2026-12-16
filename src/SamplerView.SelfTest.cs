using System.Buffers.Binary;
using System.IO;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using NAudio.Wave;

namespace WindowMix;

public partial class SamplerView
{
    internal static void RunSelfTest(Application app)
    {
        var folder = Path.Combine(AppContext.BaseDirectory, "test-profiles", "sampler-waveform");
        Directory.CreateDirectory(folder);
        SilentPreview? playback = null;
        var sampler = new SamplerView((_, token) => SampleCapture.StartSilentSelfTestAsync(token), folder,
            rendered => playback = new SilentPreview(rendered));
        var dock = new ContentControl();
        var toolbar = new Button { Content = "Sampler", HorizontalAlignment = HorizontalAlignment.Left };
        var layout = new DockPanel();
        DockPanel.SetDock(toolbar, Dock.Top);
        layout.Children.Add(toolbar);
        layout.Children.Add(dock);
        var owner = new Window
        {
            Title = "WindowMix — Sampler self-test",
            Width = 660,
            Height = 580,
            Content = layout
        };
        var host = new SamplerHost(owner, dock, sampler);
        toolbar.Click += (_, _) => host.ToggleVisibility();
        owner.Loaded += async (_, _) =>
        {
            var passed = false;
            object report;
            try
            {
                report = await sampler.CheckWaveformAndExport(host, dock, toolbar, () => playback, folder);
                passed = true;
            }
            catch (Exception ex) { report = new { passed, error = ex.ToString() }; }
            File.WriteAllText(Path.Combine(folder, "self-test.json"), JsonSerializer.Serialize(report,
                new JsonSerializerOptions { WriteIndented = true }));
            host.Dispose();
            app.Shutdown(passed ? 0 : 1);
        };
        host.Dock();
        owner.Show();
    }

    private async Task<object> CheckWaveformAndExport(SamplerHost host, ContentControl dock, Button toolbar,
        Func<SilentPreview?> getPlayback, string folder)
    {
        CaptureSource.SelectedIndex = 1;
        await BeginRecording();
        await WaitForCondition(() => Waveform.HasLiveSignal && Waveform.CapturedSeconds > .25);
        var firstSeconds = Waveform.CapturedSeconds;
        var firstWidth = Waveform.LiveWaveformWidth;
        await WaitForCondition(() => Waveform.CapturedSeconds > firstSeconds + .5);
        var secondSeconds = Waveform.CapturedSeconds;
        var secondWidth = Waveform.LiveWaveformWidth;
        if (firstWidth <= 0 || secondWidth <= firstWidth || !Waveform.HasLiveSignal)
            throw new InvalidOperationException("The live audio waveform did not grow.");

        await FinishRecording();
        var take = sample ?? throw new InvalidOperationException("The recording did not finish.");
        var width = Waveform.ActualWidth;
        if (Waveform.HasLiveSignal || finishedPeaks.Length == 0 || Selection(take) != take.FullRange ||
            Waveform.GetGesture(.5 * width, ModifierKeys.None) != SampleWaveform.Gesture.Export)
            throw new InvalidOperationException("The completed waveform is not ready to edit.");

        var select = Waveform.GetGesture(.25 * width, ModifierKeys.Shift);
        if (select != SampleWaveform.Gesture.Select) throw new InvalidOperationException("Shift cannot reselect the full waveform.");
        Waveform.ApplySelectionGesture(select, .25 * width, .70 * width);
        var outside = Waveform.GetGesture(.10 * width, ModifierKeys.None);
        if (outside != SampleWaveform.Gesture.Select) throw new InvalidOperationException("Dragging outside does not reselect.");
        Waveform.ApplySelectionGesture(outside, .10 * width, .80 * width);
        var edge = Waveform.GetGesture(.10 * width, ModifierKeys.None);
        if (edge != SampleWaveform.Gesture.TrimStart) throw new InvalidOperationException("The waveform edge is not draggable.");
        Waveform.ApplySelectionGesture(edge, .10 * width, .20 * width);
        var actual = Selection(take);
        var expected = new SampleRange((int)Math.Round(.20 * take.FrameCount), (int)Math.Round(.80 * take.FrameCount));
        if (actual != expected || Waveform.GetGesture(.5 * width, ModifierKeys.None) != SampleWaveform.Gesture.Export)
            throw new InvalidOperationException("The waveform did not select the expected export range.");

        var configuredRate = PreviewSpeed.Value;
        if (configuredRate != 1) throw new InvalidOperationException("Preview speed did not default to 1×.");
        var atNormalSpeed = await CheckNormalPreview(take, expected, getPlayback);
        var unityDrag = PrepareSelectionDrag(take, "WindowMix scratch sample.wav");
        if (!SamplerFileDropCheck.Matches(unityDrag, take, expected))
            throw new InvalidOperationException("The 1× Windows file drop did not contain exactly the selected PCM frames.");

        var name = SampleName.Text;
        var dockedWindow = Window.GetWindow(this);
        PreviewSpeed.Value = 2;
        HostButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        if (!host.IsPoppedOut || ReferenceEquals(dock.Content, this) || !ReferenceEquals(sample, take) ||
            Window.GetWindow(this) is not { } floatingWindow || floatingWindow == dockedWindow || Selection(take) != expected ||
            SampleName.Text != name || PreviewSpeed.Value != 2)
            throw new InvalidOperationException("Popping out did not preserve the sample, selection, name and speed.");
        var atChangedSpeed = await CheckChangedPreview(take, expected, getPlayback);
        var rendered = getPlayback()?.Rendered ?? throw new InvalidOperationException("No 2× preview render was produced.");
        var peaks = finishedPeaks;
        Window.GetWindow(this)!.Close();
        if (host.IsPoppedOut || dock.Visibility == Visibility.Visible)
            throw new InvalidOperationException("Closing the pop-out did not hide the sampler.");
        toolbar.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        if (!host.IsPoppedOut || !ReferenceEquals(sample, take) || !ReferenceEquals(finishedPeaks, peaks) ||
            Selection(take) != expected || SampleName.Text != name || PreviewSpeed.Value != 2 || CaptureSource.SelectedIndex != 1)
            throw new InvalidOperationException("Closing and reopening the pop-out lost its waveform, sample, selection, name, source or speed.");
        HostButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        if (host.IsPoppedOut || !ReferenceEquals(dock.Content, this) || Window.GetWindow(this) != dockedWindow || !ReferenceEquals(sample, take) ||
            Selection(take) != expected || SampleName.Text != name || PreviewSpeed.Value != 2)
            throw new InvalidOperationException("Docking did not preserve the sample, selection, name and speed.");
        toolbar.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        if (dock.Visibility == Visibility.Visible || host.IsPoppedOut)
            throw new InvalidOperationException("The toolbar did not hide the docked Sampler.");
        toolbar.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        if (dock.Visibility != Visibility.Visible || host.IsPoppedOut || !ReferenceEquals(dock.Content, this) ||
            !ReferenceEquals(sample, take) || !ReferenceEquals(finishedPeaks, peaks) || Selection(take) != expected ||
            SampleName.Text != name || PreviewSpeed.Value != 2 || CaptureSource.SelectedIndex != 1)
            throw new InvalidOperationException("Hiding and reopening the docked Sampler lost its take or edit state.");

        var data = PrepareSelectionDrag(take, "WindowMix scratch sample.wav");
        var path = Path.Combine(folder, "WindowMix scratch saved.wav");
        await WriteSelectionWav(take, path);
        var trimmed = CopySelection(take, expected);
        var reference = SamplerSpeed.Render(trimmed, trimmed.FullRange, 2);
        if (rendered.Range.FrameCount != (int)Math.Round(expected.FrameCount / 2d, MidpointRounding.AwayFromZero) ||
            !SamplerFileDropCheck.Matches(data, reference.Wave, reference.Range) ||
            !SamplerFileDropCheck.Matches(CreateFileDrop(path), reference.Wave, reference.Range))
            throw new InvalidOperationException("The 2× save and Windows file drop did not match the trimmed preview render.");
        var at330Hz = ToneAmplitude(rendered, 330);
        var at660Hz = ToneAmplitude(rendered, 660);
        if (at660Hz < .03 || at660Hz < at330Hz * 5)
            throw new InvalidOperationException("The 2× audition did not double the 330 Hz input pitch.");
        var changedSpeedWavPath = lastDrag?.Path;

        ResetSpeedButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        await WriteSelectionWav(take, path);
        if (PreviewSpeed.Value != 1 ||
            !SamplerFileDropCheck.Matches(PrepareSelectionDrag(take, "WindowMix scratch sample.wav"), take, expected) ||
            !SamplerFileDropCheck.Matches(CreateFileDrop(path), take, expected))
            throw new InvalidOperationException("Resetting to 1× did not restore native-frame export.");
        await CheckGrabAndRestore(take, trimmed, peaks, expected, name);
        var silentHardwarePreview = await CheckSilentHardwarePreview();
        return new
        {
            passed = true,
            liveSeconds = new[] { firstSeconds, secondSeconds },
            liveWidths = new[] { firstWidth, secondWidth },
            recordedFrames = take.FrameCount,
            selectionStart = expected.StartFrame,
            selectionEnd = expected.EndFrame,
            previewPositionsAt1x = atNormalSpeed[..2],
            previewPositionsAfterSpeedChange = atNormalSpeed[2..],
            previewPositionsAt2x = atChangedSpeed,
            changedSpeedFrames = rendered.Range.FrameCount,
            changedSpeedToneAt330Hz = at330Hz,
            changedSpeedToneAt660Hz = at660Hz,
            dockAndPopOutPreserved = true,
            closeAndReopenPreserved = true,
            dockHideAndReopenPreserved = true,
            recentGrabAndRestore = true,
            speedReset = true,
            silentHardwarePreview,
            wavPath = changedSpeedWavPath
        };
    }

    private async Task CheckGrabAndRestore(SampleWave manual, SampleWave recent, SamplePeak[] peaks,
        SampleRange selection, string name)
    {
        SampleCaptureSource? observedSource = null;
        SetHistorySource(source =>
        {
            observedSource = source;
            return recent;
        });
        CaptureSource.SelectedIndex = (int)SampleCaptureSource.Mix;
        PreviewSpeed.Value = 1.5;
        await GrabRecentSample();
        if (observedSource != SampleCaptureSource.Mix || !ReferenceEquals(sample, recent) ||
            Selection(recent) != recent.FullRange || RestoreRecordingButton.Visibility != Visibility.Visible)
            throw new InvalidOperationException("Grabbing recent audio did not load the chosen live source with its full range.");
        PreviewSpeed.Value = .75;
        RestoreRecordingButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        if (!ReferenceEquals(sample, manual) || !ReferenceEquals(finishedPeaks, peaks) ||
            Selection(manual) != selection || SampleName.Text != name || PreviewSpeed.Value != 1.5 ||
            takeSource != SampleCaptureSource.DeckB || CaptureSource.SelectedIndex != (int)SampleCaptureSource.DeckB)
            throw new InvalidOperationException("Restoring the manual take lost the waveform, trim, name, source, or speed.");
    }

    private static async Task<object> CheckSilentHardwarePreview()
    {
        const int silenceFrames = 88200;
        const int stereoBlockSize = 2 * sizeof(short);
        var silence = new SampleWave(new byte[silenceFrames * stereoBlockSize]);
        SamplerPreview preview;
        try { preview = new SamplerPreview(new SamplerRender(silence, silence.FullRange)); }
        catch (Exception ex) when (ex is COMException or InvalidOperationException or NotSupportedException)
        {
            return new { passed = (bool?)null, reason = ex.GetBaseException().Message };
        }

        using (preview)
        {
            preview.Play();
            await WaitForCondition(() => preview.PositionFrames >= 2000);
            var first = preview.PositionFrames;
            await WaitForCondition(() => preview.PositionFrames >= first + 2000);
            var second = preview.PositionFrames;
            if (first < 1 || second <= first || second >= silenceFrames)
                throw new InvalidOperationException("The real WASAPI playback cursor did not move during a silent clip.");
            return new { passed = true, outputFrames = new[] { first, second } };
        }
    }

    private async Task<double[]> CheckNormalPreview(SampleWave take, SampleRange selection, Func<SilentPreview?> getPlayback)
    {
        await StartPreview();
        var output = getPlayback();
        if (output is not { IsPlaying: true })
            throw new InvalidOperationException("The 1× preview did not start.");
        var start = RequirePlayhead(take, selection.StartFrame);
        output.PositionFrames = selection.FrameCount / 8d;
        RefreshPreviewPosition();
        var shifted = RequirePlayhead(take, selection.StartFrame + selection.FrameCount / 8d);
        PreviewSpeed.Value = 2;
        await WaitForCondition(() => getPlayback() is { IsPlaying: true } current && !ReferenceEquals(current, output));
        var resumed = getPlayback()!;
        if (!output.Disposed || resumed.Rendered.Range.StartFrame <= 0)
            throw new InvalidOperationException("Changing speed during preview did not resume from the current source frame.");
        var switchPosition = RequirePlayhead(take, selection.StartFrame + selection.FrameCount / 8d);
        resumed.PositionFrames = Math.Round(selection.FrameCount / 2d, MidpointRounding.AwayFromZero) / 8d;
        RefreshPreviewPosition();
        var advanced = RequirePlayhead(take, selection.StartFrame + selection.FrameCount / 4d);
        StopPreview();
        resumed.PositionFrames *= 2;
        RefreshPreviewPosition();
        if (Waveform.PreviewPosition is not null || !resumed.Disposed)
            throw new InvalidOperationException("Stopping manually left a running preview playhead.");
        PreviewSpeed.Value = 1;
        return [start, shifted, switchPosition, advanced];
    }

    private async Task<double[]> CheckChangedPreview(SampleWave take, SampleRange selection, Func<SilentPreview?> getPlayback)
    {
        await StartPreview();
        var output = getPlayback();
        if (output is not { IsPlaying: true })
            throw new InvalidOperationException("The 2× preview did not start.");
        var start = RequirePlayhead(take, selection.StartFrame);
        output.PositionFrames = output.Rendered.Range.FrameCount / 4d;
        RefreshPreviewPosition();
        var quarter = RequirePlayhead(take, selection.StartFrame + selection.FrameCount / 4d);
        output.PositionFrames = output.Rendered.Range.FrameCount - 1;
        RefreshPreviewPosition();
        var last = RequirePlayhead(take, selection.EndFrame - 2);
        output.Finish();
        await WaitForCondition(() => output.Disposed);
        var end = RequirePlayhead(take, selection.EndFrame);
        output.PositionFrames = 0;
        RefreshPreviewPosition();
        RequirePlayhead(take, selection.EndFrame);
        return [start, quarter, last, end];
    }

    private double RequirePlayhead(SampleWave take, double frame)
    {
        if (Waveform.PreviewPosition is not { } normalized || !double.IsFinite(normalized) ||
            Math.Abs(normalized * take.FrameCount - frame) > 2)
            throw new InvalidOperationException("The waveform playhead did not match the output device cursor.");
        return normalized;
    }

    private static SampleWave CopySelection(SampleWave take, SampleRange range)
    {
        using var pcm = take.OpenPcmStream(range);
        var bytes = new byte[checked((int)pcm.Length)];
        pcm.ReadExactly(bytes);
        return new SampleWave(bytes, take.SampleRate, take.Channels);
    }

    private static double ToneAmplitude(SamplerRender rendered, int frequency)
    {
        using var input = rendered.Wave.OpenPcmStream(rendered.Range);
        Span<byte> frame = stackalloc byte[rendered.Wave.Channels * sizeof(short)];
        var radians = 2 * Math.PI * frequency / rendered.Wave.SampleRate;
        double sine = 0, cosine = 0;
        for (var index = 0; index < rendered.Range.FrameCount; index++)
        {
            input.ReadExactly(frame);
            var sampleValue = BinaryPrimitives.ReadInt16LittleEndian(frame) / 32768d;
            sine += sampleValue * Math.Sin(index * radians);
            cosine += sampleValue * Math.Cos(index * radians);
        }
        return 2 * Math.Sqrt(sine * sine + cosine * cosine) / rendered.Range.FrameCount;
    }

    private sealed class SilentPreview(SamplerRender rendered) : ISamplerPreview
    {
        public event EventHandler<StoppedEventArgs>? PlaybackStopped;
        public SamplerRender Rendered { get; } = rendered;
        public double PositionFrames { get; set; }
        public bool IsPlaying { get; private set; }
        public bool Disposed { get; private set; }

        public void Play() => IsPlaying = true;

        public void Finish()
        {
            PositionFrames = Rendered.Range.FrameCount;
            IsPlaying = false;
            PlaybackStopped?.Invoke(this, new StoppedEventArgs(null));
        }

        public void Dispose()
        {
            IsPlaying = false;
            Disposed = true;
        }
    }

    private static async Task WaitForCondition(Func<bool> ready)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(4));
        while (!ready()) await Task.Delay(TimeSpan.FromMilliseconds(20), timeout.Token);
    }
}
