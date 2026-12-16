using System.Buffers.Binary;
using System.IO;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using NAudio.Wave;

namespace WindowMix;

public partial class SamplerView
{
    internal static void RunSelfTest(Application app)
    {
        var folder = Path.Combine(AppContext.BaseDirectory, "test-profiles", "sampler-waveform");
        Directory.CreateDirectory(folder);
        SilentPreview? playback = null;
        bool checkGain = Environment.GetCommandLineArgs().Contains("--check-gain") &&
            Environment.GetCommandLineArgs().Contains("--no-audio-device");
        var sampler = new SamplerView((_, token) => SampleCapture.StartSilentSelfTestAsync(token), folder,
            rendered => playback = new SilentPreview(rendered), source => new StemTestPreviewDevice(source)) { History = checkGain ? new EditHistory() : null };
        var dock = new ContentControl();
        var toolbar = new Button { Content = "Sampler", HorizontalAlignment = HorizontalAlignment.Left };
        var deckInput = new TextBox { Text = "Deck search", Width = 120 };
        var top = new StackPanel { Orientation = Orientation.Horizontal };
        top.Children.Add(toolbar);
        top.Children.Add(deckInput);
        var layout = new DockPanel();
        DockPanel.SetDock(top, Dock.Top);
        layout.Children.Add(top);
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
                if (Environment.GetCommandLineArgs().Contains("--check-modeless") &&
                    Environment.GetCommandLineArgs().Contains("--isolated-sampler-test") &&
                    Environment.GetCommandLineArgs().Contains("--no-audio-device"))
                    report = await sampler.CheckModeless(host,deckInput,toolbar);
                else if (checkGain) report = await sampler.CheckGain(folder,host);
                else if (Environment.GetCommandLineArgs().Contains("--check-output") &&
                    Environment.GetCommandLineArgs().Contains("--no-audio-device"))
                    report = await sampler.CheckOutput(folder,host);
                else if (Environment.GetCommandLineArgs().Contains("--check-pitch") &&
                    Environment.GetCommandLineArgs().Contains("--no-audio-device"))
                    report = await sampler.CheckPitch(folder);
                else if (Environment.GetCommandLineArgs().Contains("--check-chords") &&
                    Environment.GetCommandLineArgs().Contains("--no-audio-device"))
                    report = await sampler.CheckChords(folder);
                else if (Environment.GetCommandLineArgs().Contains("--check-notes") &&
                    Environment.GetCommandLineArgs().Contains("--no-audio-device"))
                    report = await sampler.CheckNotes(folder);
                else if (Environment.GetCommandLineArgs().Contains("--check-rolling") &&
                    Environment.GetCommandLineArgs().Contains("--no-audio-device"))
                    report = await sampler.CheckRolling(folder, layout);
                else report = await sampler.CheckWaveformAndExport(host, dock, toolbar, deckInput, () => playback, folder);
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

    private async Task<object> CheckWaveformAndExport(SamplerHost host, ContentControl dock, Button toolbar, TextBox deckInput,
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
            Waveform.GetGesture(.5 * width, ModifierKeys.None) != SampleWaveform.Gesture.Slide)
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
        if (actual != expected || Waveform.GetGesture(.5 * width, ModifierKeys.None) != SampleWaveform.Gesture.Slide)
            throw new InvalidOperationException("The waveform did not select the expected export range.");

        await CheckSlideGestures(host, take);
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
        LoopToggle.IsChecked = true;
        await CheckSamplerSpace(host, deckInput);
        LoopToggle.IsChecked = false;
        await CheckTakeHistory(host, toolbar, take, expected, name);
        var append = await CheckRecordingModes();
        var lanes = await CheckTakeLanes();
        host.Dock();
        var fixtureOwner = Window.GetWindow(this)!;
        fixtureOwner.Width = 1180;
        fixtureOwner.Height = 730;
        fixtureOwner.UpdateLayout();
        var gateFeedback = await CheckGateAndLaneLayout(host, folder);
        var silentHardwarePreview = Environment.GetCommandLineArgs().Contains("--no-audio-device")
            ? new { skipped = "no audio device requested" } : await CheckSilentHardwarePreview();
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
            dockedAndMovedFloatingSpace = true,
            focusedInputAndButtonKeepSpace = true,
            originalTakeUntilReplacement = true,
            takeHistoryAndScopedUndo = true,
            dockedAndFloatingSlide = true,
            append, lanes, gateFeedback,
            silentHardwarePreview,
            wavPath = changedSpeedWavPath
        };
    }

    // On a disposable desktop use the fixture thread's own active window.
    // Avoid WPF Activate's foreground request for this isolated keyboard test.
    [DllImport("user32.dll")]
    private static extern IntPtr SetActiveWindow(IntPtr handle);

    private static void ActivateFixture(Window window)
    {
        var args = Environment.GetCommandLineArgs();
        if (args.Contains("--isolated-sampler-test") && args.Contains("--no-audio-device"))
            SetActiveWindow(new WindowInteropHelper(window).Handle);
        else window.Activate();
    }

    internal async Task CheckSamplerSpace(SamplerHost host, TextBox deckInput)
    {
        var owner = Window.GetWindow(this)!;
        ActivateFixture(owner);
        await WaitForCondition(() => owner.IsActive);
        if (!deckInput.Focus() || PressSpace(deckInput) || output is not null)
            throw new InvalidOperationException("Sampler handled Space while a deck search field had focus.");

        ClickPassiveWaveform();
        await RequireSpaceToggle(owner);
        SampleName.Focus();
        if (PressSpace(SampleName) || output is not null)
            throw new InvalidOperationException("Sampler handled Space inside the sample name field.");
        RecordButton.Focus();
        if (PressSpace(RecordButton) || output is not null)
            throw new InvalidOperationException("Sampler stole Space from the focused Record button.");

        host.PopOut();
        var floating = Window.GetWindow(this)!;
        ActivateFixture(floating);
        Focus();
        await WaitForCondition(() => floating.IsActive && IsKeyboardFocused);
        var left = floating.Left;
        var top = floating.Top;
        floating.Left = left + 24;
        floating.Top = top + 18;
        await WaitForCondition(() => floating.Left > left && floating.Top > top);
        await RequireSpaceToggle(floating);
        host.Dock();
        ActivateFixture(owner);
        await WaitForCondition(() => owner.IsActive);
    }

    private void ClickPassiveWaveform() => Waveform.RaiseEvent(new MouseButtonEventArgs(
        Mouse.PrimaryDevice, Environment.TickCount, MouseButton.Left) { RoutedEvent = Mouse.PreviewMouseDownEvent });

    private async Task RequireSpaceToggle(Window window)
    {
        // Target only this fixture's own HWND. No system-wide keyboard input.
        var handle = new WindowInteropHelper(window).Handle;
        if (!window.IsActive || !IsKeyboardFocused || handle == IntPtr.Zero || output is not null)
            throw new InvalidOperationException("The selected Sampler did not acquire keyboard focus.");
        PostSpace();
        await WaitForCondition(() => output is SilentPreview { IsPlaying: true });
        var started = (SilentPreview)output!;
        if (Waveform.PreviewPosition is null)
            throw new InvalidOperationException("Space started the preview without a playhead.");
        PostSpace();
        await WaitForCondition(() => started.Disposed);
        if (output is not null || Waveform.PreviewPosition is not null)
            throw new InvalidOperationException("A second Space did not stop the preview and release its playhead.");

        void PostSpace()
        {
            const int virtualSpace = 0x20;
            const int keyDown = 0x100, keyUp = 0x101;
            if (!PostMessage(handle, keyDown, virtualSpace, 0x00390001) ||
                !PostMessage(handle, keyUp, virtualSpace, unchecked((int)0xc0390001)))
                throw new InvalidOperationException("Could not post Space to the Sampler test window.");
        }
    }

    [DllImport("user32.dll", EntryPoint = "PostMessageW")]
    private static extern bool PostMessage(IntPtr handle, int message, nint key, nint flags);

    private static bool PressSpace(FrameworkElement origin)
    {
        var down = new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(origin),
            Environment.TickCount, Key.Space) { RoutedEvent = Keyboard.PreviewKeyDownEvent };
        origin.RaiseEvent(down);
        return down.Handled;
    }

    private async Task CheckTakeHistory(SamplerHost host, Button toolbar, SampleWave original,
        SampleRange selection, string name)
    {
        PreviewSpeed.Value = 1.35;
        await BeginRecording();
        if (!ReferenceEquals(sample, original) || Selection(original) != selection || PreviewSpeed.Value != 1.35)
            throw new InvalidOperationException("Starting Record overwrote the current take before a new take was ready.");
        await WaitForCondition(() => Waveform.CapturedSeconds > .2);
        await FinishRecording();
        var replacement = sample ?? throw new InvalidOperationException("The replacement recording did not finish.");
        if (ReferenceEquals(replacement, original) || !CanRestorePreviousTake || TakeHistory.Items.Count < 3)
            throw new InvalidOperationException("The previous recording is missing from take history.");
        var replacementRange = new SampleRange(100, 440);
        SetSelectionFrames(replacement, replacementRange.StartFrame, replacementRange.EndFrame);
        PreviewSpeed.Value = .75;

        SampleName.Focus();
        var oldText = SampleName.Text;
        SampleName.AppendText(" audit");
        ApplicationCommands.Undo.Execute(null, SampleName);
        if (SampleName.Text != oldText || !ReferenceEquals(sample, replacement))
            throw new InvalidOperationException("Ctrl+Z did not stay within the focused text editor.");
        ClickPassiveWaveform();
        var undoBound = ApplicationCommands.Undo.InputGestures.OfType<KeyGesture>()
            .Any(gesture => gesture.Key == Key.Z && gesture.Modifiers == ModifierKeys.Control);
        if (!undoBound || !IsKeyboardFocused || !ApplicationCommands.Undo.CanExecute(null, this))
            throw new InvalidOperationException("Ctrl+Z is unavailable in the Sampler.");
        ApplicationCommands.Undo.Execute(null, this);
        if (!ReferenceEquals(sample, original) || Selection(original) != selection ||
            PreviewSpeed.Value != 1.35 || SampleName.Text != name)
            throw new InvalidOperationException("Sampler Ctrl+Z did not recover the preceding recording and its edits.");

        host.PopOut();
        Window.GetWindow(this)!.Close();
        toolbar.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        if (!host.IsPoppedOut || !ReferenceEquals(sample, original) || TakeHistory.Items.Count < 3)
            throw new InvalidOperationException("Closing and reopening removed the prior takes.");
        TakeHistory.SelectedIndex = 1;
        if (!ReferenceEquals(sample, replacement) || Selection(replacement) != replacementRange || PreviewSpeed.Value != .75)
            throw new InvalidOperationException("Choosing a take from history did not restore its edit state.");
        host.Dock();
        for (var index = 0; index < MaximumPreviousTakes + 2; index++)
        {
            var take = new SampleWave(new byte[64]);
            CommitCompletedTake(take, [], SampleCaptureSource.Mix, isGrab: true);
        }
        if (takeHistory.Count != MaximumPreviousTakes || TakeHistory.Items.Count != MaximumPreviousTakes + 1)
            throw new InvalidOperationException("Take history exceeded its configured bound.");
        var savedTakes = takeHistory.Select(edit => edit.Take).ToArray();
        if (!ReferenceEquals(savedTakes[^1], replacement))
            throw new InvalidOperationException("Repeated grabs evicted the last manual take.");
        foreach (var saved in savedTakes)
            if (!RestorePreviousTake() || !ReferenceEquals(saved, sample))
                throw new InvalidOperationException("Successive Undo commands did not step back through completed takes.");
        if (CanRestorePreviousTake || !TakeHistory.IsEnabled || Selection(replacement) != replacementRange)
            throw new InvalidOperationException("The undo boundary hid the remaining takes or lost the manual edit.");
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

    internal sealed class SilentPreview(SamplerRender rendered) : ISamplerPreview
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
