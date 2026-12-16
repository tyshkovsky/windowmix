using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Win32;

namespace WindowMix;

public partial class SamplerView : UserControl, IDisposable
{
    private readonly Func<SampleCaptureSource, CancellationToken, Task<SampleCapture>> startRecording;
    private readonly Func<SamplerRender, ISamplerPreview>? createPreview;
    private readonly Func<StemMixSource, ISamplerPreview>? createStemPreview;
    private readonly Func<SamplerPreviewSource, ISamplerPreview> createTransportPreview;
    private readonly string dragFolder;
    private readonly DispatcherTimer recordTimer;
    private readonly DispatcherTimer renderDelay;
    private CancellationTokenSource? connecting;
    private SampleCapture? recording;
    private SampleWave? sample;
    private SamplePeak[] finishedPeaks = [];
    private bool finishing;
    private bool closed;
    private bool changingSelection;
    private ISamplerPreview? output;
    private bool renderingTransport;
    private TimeSpan? lastTransportFrame;
    private int previewRequest;
    private bool preparingPreview;
    private (double Frame, SampleRange Range)? previewResume;
    private SampleRange previewSourceRange;
    private SamplerPreviewTimeline previewTimeline;
    private SamplerPreviewSource? previewAudio;
    private CancellationTokenSource? previewPreparation;
    private (SampleWave Take, SampleRange Range, double Speed, long StemRevision, Task<SamplerRender> Task, CancellationTokenSource Cancel)? renderCache;
    private (SampleRange Range, double Speed, long StemRevision, string Name, string Path)? lastDrag;

    internal SamplerView(Func<SampleCaptureSource, CancellationToken, Task<SampleCapture>> startRecording, string dragFolder,
        Func<SamplerRender, ISamplerPreview>? createPreview = null, Func<StemMixSource, ISamplerPreview>? createStemPreview = null,
        Func<SamplerPreviewSource, ISamplerPreview>? createTransportPreview = null)
    {
        this.startRecording = startRecording;
        this.dragFolder = dragFolder;
        this.createPreview = createPreview;
        this.createStemPreview = createStemPreview;
        this.createTransportPreview = createTransportPreview ?? (source => new SamplerPreview(source));
        InitializeComponent();
        InstallRawGain();
        Focusable = true;
        recordTimer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(50) };
        recordTimer.Tick += async (_, _) => await RefreshRecording();
        renderDelay = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(130) };
        renderDelay.Tick += async (_, _) => await PrepareAfterEdit();
        TrimStart.ValueChanged += (_, _) => UpdateSelection(true);
        TrimEnd.ValueChanged += (_, _) => UpdateSelection(false);
        PreviewSpeed.ValueChanged += (_, _) => SpeedChanged();
        Waveform.SelectionChanged += ApplyWaveformSelection;
        Waveform.ExportRequested += DragSelection;
        Waveform.CueRequested += PlaceCue;
        Loaded += (_, _) => SyncTransportRendering();
        Unloaded += (_, _) => SetTransportRendering(false);
        IsVisibleChanged += (_, _) => SyncTransportRendering();
        Cassette.IsVisibleChanged += (_, _) => SyncTransportRendering();
        RefreshHistoryPicker();
    }

    internal event Action? HostToggleRequested;
    private void ToggleHost(object sender, RoutedEventArgs e) => HostToggleRequested?.Invoke();
    internal void SetPoppedOut(bool poppedOut)
    {
        Tag = poppedOut ? null : "Docked";
        if (grooveDock) ShowCassette(!poppedOut);
        HostButton.Content = poppedOut ? "Dock" : "Pop out";
    }

    private void ResizeCassette(object sender, SizeChangedEventArgs e) =>
        Cassette.Width = cassetteParts != null ? double.NaN : Math.Clamp(e.NewSize.Width * .44, 94, 238);

    private async void ToggleRecord(object sender, RoutedEventArgs e)
    {
        if (recording is not null)
        {
            await FinishRecording();
            return;
        }
        await BeginRecording();
    }

    private async Task BeginRecording(bool append = false)
    {
        if (closed || connecting is not null || recording is not null || finishing || grabbing || stemSplit is not null) return;
        if (append && !CanContinueRecording) return;
        if (IsWindowsOutput && (!OutputAllowed || ring != null)) return;
        noteEditor?.Stop();
        appendTarget = append ? sample : null;
        StopPreview();
        CancelRender();
        using var request = new CancellationTokenSource();
        connecting = request;
        var source = (SampleCaptureSource)CaptureSource.SelectedIndex;
        RecordingTime.Text = "00:00";
        EmptyWaveform.Visibility = Visibility.Collapsed;
        Waveform.SetLivePeaks([], 0);
        SamplerStatus.Text = IsWindowsOutput ? "Connecting to Windows Output…" : "Connecting to deck audio…";
        UpdateButtons();
        try
        {
            var started = IsWindowsOutput ? await BeginOutputRecording(request.Token) : await startRecording(source, request.Token);
            if (closed || request.IsCancellationRequested)
            {
                started.Dispose();
                if (!closed) RestoreCanceledRecording();
                return;
            }
            recording = started;
            Cassette.SetTransportPosition(0);
            SamplerStatus.Text = append ? "Recording at the end of the selected take." : "Recording a new take.";
            recordTimer.Start();
        }
        catch (Exception ex)
        {
            if (!closed)
            {
                RestoreCanceledRecording();
                if (!request.IsCancellationRequested) SamplerStatus.Text = "Could not start recording. " + ex.Message;
            }
        }
        finally
        {
            connecting = null;
            if (IsWindowsOutput && recording == null)
            {
                outputSession = null;
                OutputPermission.IsChecked = false;
            }
            if (!closed) UpdateButtons();
        }
    }

    private async Task RefreshRecording()
    {
        if (recording is not { } current) return;
        UpdateOutputLevel();
        var elapsed = current.ElapsedSeconds;
        RecordingTime.Text = FormatTime(elapsed, false);
        var columns = (int)Math.Clamp(Waveform.ActualWidth, 100, 800);
        var peaks = current.GetLivePeaks(columns, out var duration);
        Waveform.SetLivePeaks(peaks, duration);
        if (current.HasStopped || elapsed + (appendTarget?.DurationSeconds ?? 0) >= SampleCapture.MaximumSeconds)
            await FinishRecording();
    }

    private async Task FinishRecording()
    {
        if (recording is not { } current) return;
        recording = null;
        finishing = true;
        recordTimer.Stop();
        SamplerStatus.Text = "Preparing the recording…";
        UpdateButtons();
        try
        {
            var incoming = await current.StopAsync();
            if (closed) return;
            var previous = appendTarget;
            var (take, peaks) = await Task.Run(() =>
            {
                var complete = previous?.Append(incoming, previous.SampleRate * SampleCapture.MaximumSeconds) ?? incoming;
                return (complete, complete.GetEnvelope(640));
            });
            if (closed) return;
            var source = (SampleCaptureSource)CaptureSource.SelectedIndex;
            if (previous != null)
            {
                if (!ReferenceEquals(sample, previous)) throw new InvalidOperationException("The selected take changed.");
                CommitContinuedTake(take, peaks, source);
                SamplerStatus.Text = "Recording appended. The new section is selected.";
            }
            else
            {
                CommitCompletedTake(take, peaks, source, isGrab: false);
                SamplerStatus.Text = "New recording ready.";
            }
        }
        catch (Exception ex)
        {
            if (!closed)
            {
                RestoreFinishedWaveform();
                SamplerStatus.Text = "Could not create a sample. " + ex.Message;
            }
        }
        finally
        {
            current.Dispose();
            if (IsWindowsOutput)
            {
                outputSession = null;
                OutputPermission.IsChecked = false;
            }
            appendTarget = null;
            finishing = false;
            if (!closed) UpdateButtons();
        }
    }

    private void LoadSample(SampleWave take, SamplePeak[] peaks, SampleCaptureSource source)
    {
        ResetStemSource();
        DisplaySample(take, peaks, source);
    }

    private void DisplaySample(SampleWave take, SamplePeak[] peaks, SampleCaptureSource source)
    {
        var label = source switch { SampleCaptureSource.DeckA => "Deck A", SampleCaptureSource.DeckB => "Deck B", SampleCaptureSource.WindowsOutput => "Windows Output", _ => "Mix" };
        ResetCue();
        sample = take;
        takeSource = source;
        finishedPeaks = peaks;
        lastDrag = null;
        SampleName.Text = $"{label} {DateTime.Now:yyyy-MM-dd HHmmss}";
        changingSelection = true;
        TrimStart.Maximum = TrimEnd.Maximum = take.DurationSeconds;
        TrimStart.SmallChange = TrimEnd.SmallChange = .01;
        TrimStart.LargeChange = TrimEnd.LargeChange = 1;
        TrimStart.Value = 0;
        TrimEnd.Value = take.DurationSeconds;
        changingSelection = false;
        RestoreFinishedWaveform();
    }

    private void RestoreFinishedWaveform()
    {
        Waveform.SetPeaks(finishedPeaks);
        EmptyWaveform.Visibility = sample is null ? Visibility.Visible : Visibility.Collapsed;
        RecordingTime.Text = FormatTime(sample?.DurationSeconds ?? 0, false);
        UpdateSelection(false);
    }

    private void UpdateSelection(bool startMoved)
    {
        if (changingSelection || sample is not { } take) return;
        StopPreview();
        var start = Math.Clamp((int)Math.Round(TrimStart.Value * take.SampleRate), 0, take.FrameCount - 1);
        var end = Math.Clamp((int)Math.Round(TrimEnd.Value * take.SampleRate), 1, take.FrameCount);
        if (startMoved)
            start = Math.Min(start, end - 1);
        else
            end = Math.Max(end, start + 1);
        var previous = shownRange;
        SetSelectionFrames(take, start, end);
        RecordRangeEdit(take, previous);
    }

    private SampleRange Selection(SampleWave take) => take.GetRange(TrimStart.Value, TrimEnd.Value);

    private void ApplyWaveformSelection(double start, double end)
    {
        if (sample is not { } take || !TrimStart.IsEnabled) return;
        StopPreview();
        var firstFrame = Math.Clamp((int)Math.Round(start * take.FrameCount), 0, take.FrameCount - 1);
        var lastFrame = Math.Clamp((int)Math.Round(end * take.FrameCount), firstFrame + 1, take.FrameCount);
        var previous = shownRange;
        SetSelectionFrames(take, firstFrame, lastFrame);
        RecordRangeEdit(take, previous);
    }

    private void SetSelectionFrames(SampleWave take, int firstFrame, int lastFrame)
    {
        ResetCue();
        (firstFrame, lastFrame) = ConstrainStemSelection(take, firstFrame, lastFrame);
        changingSelection = true;
        TrimStart.Value = firstFrame / (double)take.SampleRate;
        TrimEnd.Value = lastFrame / (double)take.SampleRate;
        changingSelection = false;
        ShowSelection(take);
        QueueRender();
    }

    private void ShowSelection(SampleWave take)
    {
        shownRange = Selection(take);
        StartTime.Text = FormatTime(TrimStart.Value, true);
        EndTime.Text = FormatTime(TrimEnd.Value, true);
        Waveform.SetSelection(TrimStart.Value / take.DurationSeconds, TrimEnd.Value / take.DurationSeconds, 1d / take.FrameCount);
        SyncStemSelection(take);
    }

    private static string FormatTime(double seconds, bool detailed) =>
        TimeSpan.FromSeconds(Math.Max(0, seconds)).ToString(detailed ? @"mm\:ss\.fff" : @"mm\:ss", CultureInfo.InvariantCulture);

    internal bool CanTogglePreview => !closed && PreviewButton.IsEnabled;

    internal async void TogglePreviewFromKey() => await TogglePreviewTransport();

    private async void TogglePreview(object sender, RoutedEventArgs e) => await TogglePreviewTransport();

    private async Task TogglePreviewTransport()
    {
        if (output is not null || preparingPreview || previewResume.HasValue) { StopPreview(); return; }
        await StartPreview();
    }

    private void LoopChanged(object sender, RoutedEventArgs e)
    {
        if (previewAudio is { } audio) audio.Loop = LoopToggle.IsChecked == true;
        if (ShouldJournal)
        {
            var value = LoopToggle.IsChecked == true;
            History!.Push(value ? "Enable sampler loop" : "Disable sampler loop",
                () => LoopToggle.IsChecked = !value, () => LoopToggle.IsChecked = value);
        }
    }

    private async void PlayFromHere(object sender, RoutedEventArgs e) => await PlayCue();

    private async Task PlayCue()
    {
        if (sample is not { } take || !PreviewButton.IsEnabled || cueFrame is not { } cue) return;
        var active = CaptureStemMix(take)?.OriginalRange ?? take.FullRange;
        cue = Math.Clamp(cue, active.StartFrame, active.EndFrame - 1);
        var selection = Selection(take);
        var end = cue >= selection.StartFrame && cue < selection.EndFrame ? selection.EndFrame : active.EndFrame;
        StopPreview();
        await StartPreview(initialRange: new SampleRange(cue, end));
    }

    private double Speed => Math.Round(PreviewSpeed.Value, 2);

    private void ResetPreviewSpeed(object sender, RoutedEventArgs e) => PreviewSpeed.Value = 1;

    private void SpeedChanged()
    {
        SpeedValue.Text = $"{Speed:0.##}×";
        if (sample is { } take && (output is not null || preparingPreview || previewResume.HasValue))
        {
            RefreshPreviewPosition();
            var range = previewResume?.Range ?? previewSourceRange;
            var sourceFrame = (Waveform.PreviewPosition ?? range.StartFrame / (double)take.FrameCount) * take.FrameCount;
            StopPreview();
            previewResume = (sourceFrame, range);
            SetPlaybackPosition(sourceFrame / take.FrameCount);
            PreviewButton.Content = "Stop preview";
        }
        QueueRender();
    }

    private void QueueRender()
    {
        CancelRender();
        // Stem previews stream from the lanes. Only the original waveform needs
        // a speed-adjusted drag buffer prepared ahead of a drag gesture.
        if (sample is not null && (previewResume.HasValue || !StemMixerActive && (Speed != 1 || RawDb != 0)))
            renderDelay.Start();
    }

    private void CancelRender()
    {
        renderDelay.Stop();
        CancelGainRender();
        if (renderCache is not { } cache) return;
        renderCache = null;
        cache.Cancel.Cancel();
        cache.Cancel.Dispose();
    }

    private Task<SamplerRender> GetRender(SampleWave take, SampleRange range, double speed, StemMixPlan? mix)
    {
        if (speed == 1 && mix is null) return Task.FromResult(new SamplerRender(take, range));
        var revision = stemMixRevision;
        if (renderCache is { } current && ReferenceEquals(current.Take, take) && current.Range == range &&
            current.Speed == speed && current.StemRevision == revision)
            return current.Task;
        CancelRender();
        var cancel = new CancellationTokenSource();
        var token = cancel.Token;
        var job = Task.Run(() => mix?.Render(range, speed, token) ?? SamplerSpeed.Render(take, range, speed, token), token);
        renderCache = (take, range, speed, revision, job, cancel);
        return job;
    }

    private async Task PrepareAfterEdit()
    {
        renderDelay.Stop();
        if (previewResume is { } resume)
        {
            previewResume = null;
            await StartPreview(resume.Frame, resume.Range);
            return;
        }
        if (sample is not { } take) return;
        try { await GetOutputRender(take, Selection(take), Speed, CaptureStemMix(take)); }
        catch (OperationCanceledException) { }
        catch (Exception ex) { if (!closed) SamplerStatus.Text = "Could not render this speed. " + ex.Message; }
    }

    private async Task StartPreview(double? resumeAt = null, SampleRange? initialRange = null)
    {
        if (sample is not { } take || !PreviewButton.IsEnabled) return;
        noteEditor?.Stop();
        var request = ++previewRequest;
        using var preparation = new CancellationTokenSource();
        previewPreparation = preparation;
        var loopRange = Selection(take);
        var range = initialRange ?? loopRange;
        var speed = Speed;
        preparingPreview = true;
        PreviewButton.Content = "Stop preview";
        var sourceFrame = resumeAt ?? range.StartFrame;
        previewSourceRange = range;
        SetPlaybackPosition(sourceFrame / take.FrameCount);
        Cassette.SetTransportPosition(sourceFrame / take.SampleRate);
        try
        {
            var mix = CaptureStemMix(take);
            var intro = SamplerPreviewSpan.Create(range, speed, sourceFrame);
            var repeat = SamplerPreviewSpan.Create(loopRange, speed, loopRange.StartFrame);
            ISamplerPreview device;
            if (mix is not null)
            {
                var (source, audio) = await Task.Run(() => OpenStemTransport(mix, intro, repeat, speed), preparation.Token);
                if (closed || request != previewRequest)
                {
                    audio.Dispose();
                    return;
                }
                previewAudio = audio;
                audio.Loop = LoopToggle.IsChecked == true;
                if (CaptureStemMix(take) is { } current) source.SetRouting(current.Routing);
                device = createStemPreview?.Invoke(source) ?? createTransportPreview(audio);
                stemPlaybackSource = source;
            }
            else
            {
                var repeated = await GetRender(take, loopRange, speed, null);
                if (closed || request != previewRequest) return;
                var first = range == loopRange ? repeated : await Task.Run(
                    () => SamplerSpeed.Render(take, range, speed, preparation.Token), preparation.Token);
                if (closed || request != previewRequest) return;
                first = first with { Range = first.Range with { StartFrame = first.Range.StartFrame + intro.Offset } };
                var audio = new SamplerPreviewSource(first, repeated, LoopToggle.IsChecked == true, RawDb);
                previewAudio = audio;
                device = createPreview?.Invoke(SamplerGain.Render(first,RawDb)) ?? createTransportPreview(audio);
            }
            output = device;
            var timeline = new SamplerPreviewTimeline(intro, repeat);
            previewTimeline = timeline;
            device.PlaybackStopped += (_, result) => Dispatcher.BeginInvoke(() =>
            {
                if (!ReferenceEquals(output, device)) return;
                StopPreview(result.Exception is null
                    ? timeline.Locate(device.PositionFrames, atAudioEnd: true).Frame / take.FrameCount : null);
                if (result.Exception != null) SamplerStatus.Text = "Preview stopped. " + result.Exception.Message;
            });
            device.Play();
            SyncTransportRendering();
        }
        catch (OperationCanceledException) when (request != previewRequest || closed) { }
        catch (Exception ex)
        {
            if (closed || request != previewRequest) return;
            StopPreview();
            SamplerStatus.Text = "Preview unavailable. " + ex.Message;
        }
        finally
        {
            if (ReferenceEquals(previewPreparation, preparation)) previewPreparation = null;
            if (request == previewRequest) preparingPreview = false;
        }
    }

    private static (StemMixSource Intro, SamplerPreviewSource Audio) OpenStemTransport(StemMixPlan mix,
        SamplerPreviewSpan intro, SamplerPreviewSpan repeat, double speed)
    {
        var first = mix.Open(intro.Range, speed, intro.Offset);
        StemMixSource? repeated = null;
        try
        {
            if (intro.Range != repeat.Range)
                repeated = mix.Open(repeat.Range, speed);
            return (first, new SamplerPreviewSource(first, repeated, loop: false));
        }
        catch
        {
            first.Dispose();
            repeated?.Dispose();
            throw;
        }
    }

    private void SyncTransportRendering() => SetTransportRendering(IsLoaded && IsVisible &&
        (output is not null || recording is not null && Cassette.IsVisible));

    private void SetTransportRendering(bool enabled)
    {
        if (renderingTransport == enabled) return;
        renderingTransport = enabled;
        lastTransportFrame = null;
        if (enabled)
            CompositionTarget.Rendering += OnTransportRendering;
        else
            CompositionTarget.Rendering -= OnTransportRendering;
    }

    private void OnTransportRendering(object? sender, EventArgs e)
    {
        // A dispatcher can publish the same composition time more than once.
        if (e is not RenderingEventArgs frame || frame.RenderingTime == lastTransportFrame) return;
        lastTransportFrame = frame.RenderingTime;
        if (recording is { HasStopped: false } current)
            Cassette.SetTransportPosition(current.ElapsedSeconds);
        else
            RefreshPreviewPosition();
    }

    private void RefreshPreviewPosition()
    {
        if (output is not { } device || sample is not { } take) return;
        try
        {
            var position = device.PositionFrames;
            var (range, sourceFrame) = previewTimeline.Locate(position, position >= (previewAudio?.FramesRead ?? 0));
            previewSourceRange = range;
            SetPlaybackPosition(sourceFrame / take.FrameCount);
            Cassette.SetTransportPosition(sourceFrame / take.SampleRate);
        }
        catch (Exception ex)
        {
            StopPreview();
            SamplerStatus.Text = "Preview stopped. " + ex.Message;
        }
    }

    private void StopPreview(double? position = null)
    {
        previewRequest++;
        preparingPreview = false;
        previewResume = null;
        previewPreparation?.Cancel();
        var device = output;
        var audio = previewAudio;
        output = null;
        previewAudio = null;
        stemPlaybackSource = null;
        SyncTransportRendering();
        try { device?.Dispose(); }
        finally { audio?.Dispose(); }
        SetPlaybackPosition(position);
        if (position is { } finished && sample is { } take)
            Cassette.SetTransportPosition(finished * take.DurationSeconds);
        PreviewButton.Content = "Play selection";
    }

    private double CurrentGateReductionDb(int index) => output is null ? 0 : previewAudio?.GateReductionDb(index) ?? 0;

    private void SetPlaybackPosition(double? position)
    {
        Waveform.SetPreviewPosition(position);
        SetStemPreviewPosition(position);
    }

    private string WavName()
    {
        var invalid = Path.GetInvalidFileNameChars();
        var name = new string(SampleName.Text.Select(ch => invalid.Contains(ch) ? '_' : ch).ToArray()).Trim(' ', '.');
        if (name.EndsWith(".wav", StringComparison.OrdinalIgnoreCase)) name = name[..^4].TrimEnd(' ', '.');
        return string.IsNullOrWhiteSpace(name) ? "WindowMix sample.wav" : $"WindowMix {name}.wav";
    }

    private async void SaveWav(object sender, RoutedEventArgs e)
    {
        if (sample is not { } take) return;
        var dialog = new SaveFileDialog { Filter = "WAV audio (*.wav)|*.wav", DefaultExt = ".wav", FileName = WavName() };
        if (dialog.ShowDialog(Window.GetWindow(this)) != true) return;
        try
        {
            await WriteSelectionWav(take, dialog.FileName);
            if (closed) return;
            SamplerStatus.Text = "Saved " + Path.GetFileName(dialog.FileName);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or InvalidOperationException)
        { SamplerStatus.Text = "Could not save the WAV. " + ex.Message; }
    }

    private async Task WriteSelectionWav(SampleWave take, string destination)
    {
        var range = Selection(take);
        var speed = Speed;
        var mix = CaptureStemMix(take);
        var db = RawDb;
        SamplerRender rendered;
        try { rendered = await GetOutputRender(take, range, speed, mix); }
        catch (OperationCanceledException)
        {
            // The chosen file still belongs to the range and speed at the time of Save.
            rendered = await Task.Run(() => mix?.Render(range, speed, CancellationToken.None) ?? SamplerGain.Render(SamplerSpeed.Render(take, range, speed),db));
        }
        await Task.Run(() => rendered.Wave.WriteWav(destination, rendered.Range, overwrite: true));
    }

    private async void DragSelection()
    {
        if (sample is not { } take || !TrimStart.IsEnabled) return;
        try
        {
            var name = WavName();
            var selection = Selection(take);
            var speed = Speed;
            var revision = stemMixRevision;
            var render = GetOutputRender(take, selection, speed, CaptureStemMix(take));
            if (!render.IsCompleted)
            {
                SamplerStatus.Text = "Rendering the selection…";
                await render;
                if (closed || !ReferenceEquals(sample, take) || Selection(take) != selection || Speed != speed ||
                    stemMixRevision != revision) return;
                if (testDropTarget is null && Mouse.LeftButton != MouseButtonState.Pressed)
                {
                    SamplerStatus.Text = "WAV ready. Grab the highlight again to drop it.";
                    return;
                }
            }
            var data = PrepareSelectionDrag(take, name);
            var effect = SendSamplerDrop(Waveform, data);
            SamplerStatus.Text = effect == DragDropEffects.Copy ? "Dropped " + name : "Drop canceled. Selection retained.";
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) { SamplerStatus.Text = "Could not drag the WAV. " + ex.Message; }
    }

    private DataObject PrepareSelectionDrag(SampleWave take, string name)
    {
        var selection = Selection(take);
        var speed = Speed;
        var revision = stemMixRevision;
        if (lastDrag is { } previous && previous.Range == selection && previous.Speed == speed &&
            previous.StemRevision == revision && previous.Name == name && File.Exists(previous.Path))
            return CreateFileDrop(previous.Path);
        // OLE drag must start while the button is down. The selection is normally
        // rendered in the background before the next gesture.
        var rendered = GetOutputRender(take, selection, speed, CaptureStemMix(take)).GetAwaiter().GetResult();
        var path = WriteDragFile(dragFolder, name, rendered.Wave, rendered.Range);
        lastDrag = (selection, speed, revision, name, path);
        return CreateFileDrop(path);
    }

    internal static string WriteDragFile(string folder, string name, SampleWave take, SampleRange range)
    {
        var destination = Path.Combine(folder, Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(destination);
        var path = Path.Combine(destination, name);
        take.WriteWav(path, range);
        return path;
    }

    internal static DataObject CreateFileDrop(string path) => new(DataFormats.FileDrop, new[] { Path.GetFullPath(path) });

    private void UpdateButtons()
    {
        var busy = connecting is not null || finishing || grabbing;
        var active = recording is not null;
        Cassette.SetRecording(active);
        SyncTransportRendering();
        var hasSelection = sample is not null && !active && !busy;
        CaptureSource.IsEnabled = !active && !busy;
        RecordButton.IsEnabled = !busy && stemSplit is null;
        RecordButton.Content = active ? "Stop recording" : "Record New";
        GrabRecentButton.IsEnabled = !active && !busy && grabFromHistory is not null;
        RestoreRecordingButton.Visibility = showingGrab && takeHistory.Exists(edit => !edit.IsGrab)
            ? Visibility.Visible : Visibility.Collapsed;
        RestoreRecordingButton.IsEnabled = !active && !busy;
        TakeHistory.IsEnabled = CanBrowseHistory;
        TrimStart.IsEnabled = TrimEnd.IsEnabled = hasSelection;
        PreviewButton.IsEnabled = SaveButton.IsEnabled = SampleName.IsEnabled = hasSelection;
        PreviewSpeed.IsEnabled = ResetSpeedButton.IsEnabled = !active && !busy;
        Waveform.SetSelectionEnabled(hasSelection);
        WaveformGestures.Visibility = hasSelection ? Visibility.Visible : Visibility.Collapsed;
        UpdateStemControls();
        History?.Notify();
    }

    public void Dispose()
    {
        if (closed) return;
        StopRolling();
        closed = true;
        noteEditor?.Close();
        CancelStemSplit();
        recordTimer.Stop();
        connecting?.Cancel();
        recording?.Dispose();
        recording = null;
        Cassette.SetRecording(false);
        StopPreview();
        CancelRender();
    }
}
