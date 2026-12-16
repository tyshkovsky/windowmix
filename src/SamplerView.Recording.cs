using System.Windows;

namespace WindowMix;

public partial class SamplerView
{
    private SampleWave? appendTarget;
    private int? cueFrame;
    private Func<SampleWaveform, DataObject, DragDropEffects>? testDropTarget;
    private DragDropEffects SendSamplerDrop(SampleWaveform source, DataObject data) =>
        testDropTarget?.Invoke(source, data) ?? DragDrop.DoDragDrop(source, data, DragDropEffects.Copy);

    private bool CanContinueRecording => CanBrowseLanes && !StemMixerActive &&
        sample is { SampleRate: ProcessLoopback.SampleRate, Channels: ProcessLoopback.Channels } take &&
        take.DurationSeconds < SampleCapture.MaximumSeconds && CanAppendTo(take, 1);

    private void RefreshRecordingActions()
    {
        var active = recording != null || connecting != null;
        RecordButton.IsEnabled = !closed && connecting == null && !finishing && !grabbing && stemSplit == null;
        ContinueButton.IsEnabled = CanContinueRecording;
        ContinueButton.Visibility = active ? Visibility.Collapsed : Visibility.Visible;
        ContinueButton.ToolTip = StemMixerActive || sample == null ? "Choose a raw take to append to it."
            : sample.DurationSeconds >= SampleCapture.MaximumSeconds ? "The take has reached five minutes. Choose Record New."
            : "Append from the chosen source. The new section will be selected.";
        CancelRecordButton.Visibility = active ? Visibility.Visible : Visibility.Collapsed;
        CancelRecordButton.IsEnabled = active && connecting?.IsCancellationRequested != true;
        GrabRecentButton.Visibility = active ? Visibility.Collapsed : Visibility.Visible;
        GrabRecentButton.IsEnabled = CanBrowseLanes && grabFromHistory != null;
        LoopToggle.IsEnabled = sample != null && !active && !grabbing && !finishing;
        FromHereButton.IsEnabled = LoopToggle.IsEnabled && cueFrame.HasValue;
        TakeHistory.IsEnabled = CanBrowseHistory;
        RefreshOutputControls();
    }

    private async void ContinueRecording(object sender, RoutedEventArgs e) => await BeginRecording(append: true);

    private void CancelRecording(object sender, RoutedEventArgs e)
    {
        if (connecting is { } pending)
        {
            pending.Cancel();
            CancelRecordButton.IsEnabled = false;
            return;
        }
        if (recording is not { } current) return;
        recording = null;
        recordTimer.Stop();
        current.Dispose();
        if (IsWindowsOutput)
        {
            outputSession = null;
            OutputPermission.IsChecked = false;
        }
        RestoreCanceledRecording();
        UpdateButtons();
    }

    private void RestoreCanceledRecording()
    {
        appendTarget = null;
        RestoreFinishedWaveform();
        SamplerStatus.Text = "Recording canceled. Previous audio and splits are unchanged.";
    }

    private void ResetCue()
    {
        if (cueFrame.HasValue && output is null) SetPlaybackPosition(null);
        cueFrame = null;
        FromHereButton.IsEnabled = false;
        FromHereButton.Content = "Play from here";
    }

    private void PlaceCue(double normalized)
    {
        if (sample is not { } take || !TrimStart.IsEnabled || !double.IsFinite(normalized)) return;
        StopPreview();
        var bounds = StemMixerActive && CurrentStemSet is { } set ? set.OriginalRange : take.FullRange;
        var frame = Math.Clamp((int)Math.Round(normalized * take.FrameCount), bounds.StartFrame, bounds.EndFrame - 1);
        cueFrame = frame;
        SetPlaybackPosition(frame / (double)take.FrameCount);
        FromHereButton.IsEnabled = rollingStop == null;
        SamplerStatus.Text = $"Cue at {FormatTime(frame / (double)take.SampleRate, true)}. Play from here uses the cue. Space plays the selection.";
    }
}
