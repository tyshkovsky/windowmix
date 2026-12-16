using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace WindowMix;

public partial class SamplerView
{
    private const int MaximumPreviousTakes = 4;
    private const long MaximumHistoryBytes = 160L * 1024 * 1024;
    private readonly List<SamplerEdit> takeHistory = [];
    private Func<SampleCaptureSource, SampleWave>? grabFromHistory;
    private bool grabbing;
    private bool showingGrab;
    private SampleCaptureSource takeSource;
    private bool updatingHistoryPicker;
    private int undoIndex;

    private readonly record struct SamplerEdit(SampleWave Take, SamplePeak[] Peaks, SampleRange Range, string Name,
        SampleCaptureSource Source, double Speed, bool IsGrab, StemTakeSet? ActiveGroup);

    private bool CanBrowseLanes => !closed && !grabbing && stemSplit is null &&
        !finishing && recording is null && connecting is null;
    private bool CanBrowseHistory => takeHistory.Count > 0 && CanBrowseLanes;
    internal bool CanRestorePreviousTake => CanBrowseHistory && undoIndex < takeHistory.Count;

    internal bool RestorePreviousTake() => RestoreHistoryTake(undoIndex, undo: true);

    internal void SetHistorySource(Func<SampleCaptureSource, SampleWave> grab)
    {
        grabFromHistory = grab;
        UpdateButtons();
    }

    private async void GrabRecent(object sender, RoutedEventArgs e) => await GrabRecentSample();

    private async Task GrabRecentSample()
    {
        if (grabFromHistory is not { } grab || grabbing || recording is not null || connecting is not null || finishing) return;
        CancelStemSplit();
        var source = (SampleCaptureSource)CaptureSource.SelectedIndex;
        grabbing = true;
        UpdateButtons();
        try
        {
            // Flush already-rendered packets before taking the immutable copy.
            CheckRollingSource();
            await DrainRolling();
            if (closed || grab != grabFromHistory) return;
            var (take, peaks) = await Task.Run(() =>
            {
                var buffered = grab(source);
                return (buffered, buffered.GetEnvelope(640));
            });
            if (closed || grab != grabFromHistory) return;
            CheckRollingSource();
            if (grab != grabFromHistory) return;
            CommitCompletedTake(take, peaks, source, isGrab: true);
            SamplerStatus.Text = $"Grabbed {take.DurationSeconds:0.0} seconds from the selected source.";
        }
        catch (Exception ex)
        {
            if (!closed && grab == grabFromHistory) SamplerStatus.Text = "Could not grab recent audio. " + ex.Message;
        }
        finally
        {
            grabbing = false;
            if (!closed) UpdateButtons();
        }
    }

    private void RestoreManualRecording(object sender, RoutedEventArgs e)
    {
        if (showingGrab && RestoreHistoryTake(takeHistory.FindIndex(edit => !edit.IsGrab)))
            SamplerStatus.Text = "Manual recording restored.";
    }

    private void CommitCompletedTake(SampleWave take, SamplePeak[] peaks, SampleCaptureSource source, bool isGrab)
    {
        CommitSession(isGrab ? "Grab recent audio" : "Record new take", () =>
        {
            RememberCurrentTake(take);
            LoadSample(take, peaks, source);
            undoIndex = 0;
            showingGrab = isGrab;
            if (isGrab) SampleName.Text += " recent";
            RefreshHistoryPicker();
        });
    }

    private void RememberCurrentTake(SampleWave incoming)
    {
        takeHistory.RemoveAll(edit => ReferenceEquals(edit.Take, incoming));
        if (sample is not { } current || ReferenceEquals(current, incoming)) return;
        RememberLaneRange(current);
        var edit = new SamplerEdit(current, finishedPeaks, Selection(current), SampleName.Text,
            takeSource, Speed, showingGrab, StemMixerActive ? CurrentStemSet : null);
        LaneFor(current).Saved = edit;
        takeHistory.Insert(0, edit);
        // Repeated grabs must still leave a way back to the last manual take.
        var lastManual = takeHistory.FindIndex(edit => !edit.IsGrab);
        long bytes = takeHistory.Sum(edit => ByteCount(edit.Take));
        while (takeHistory.Count > MaximumPreviousTakes || bytes > MaximumHistoryBytes)
        {
            var drop = takeHistory.Count - 1;
            if (drop > 0 && drop == lastManual) drop--;
            bytes -= ByteCount(takeHistory[drop].Take);
            takeHistory.RemoveAt(drop);
            if (drop < lastManual) lastManual--;
        }

        static long ByteCount(SampleWave wave) => (long)wave.FrameCount * wave.Channels * sizeof(short);
    }

    private bool RestoreHistoryTake(int index, bool undo = false)
    {
        if (!CanBrowseHistory || index < 0 || index >= takeHistory.Count) return false;
        CommitSession(undo ? "Restore previous take" : "Choose recent take",
            () => LoadLaneEdit(takeHistory[index], undo ? index + 1 : 0));
        return true;
    }

    private void LoadLaneEdit(SamplerEdit edit, int nextUndo)
    {
        StopPreview();
        CancelRender();
        RememberCurrentTake(edit.Take);
        // The displaced recording remains available in the picker. Subsequent
        // Ctrl+Z presses should step farther back instead of swapping two takes.
        undoIndex = nextUndo;
        CaptureSource.SelectedIndex = (int)edit.Source;
        LoadSample(edit.Take, edit.Peaks, edit.Source);
        showingGrab = edit.IsGrab;
        SampleName.Text = edit.Name;
        PreviewSpeed.Value = edit.Speed;
        if (edit.ActiveGroup is { } group)
        {
            var rawTrim = LaneFor(edit.Take).RawTrim;
            SetSelectionFrames(edit.Take, rawTrim.StartFrame, rawTrim.EndFrame);
            ShowGroup(group);
        }
        SetSelectionFrames(edit.Take, edit.Range.StartFrame, edit.Range.EndFrame);
        SamplerStatus.Text = "Take restored.";
        RefreshHistoryPicker();
        UpdateButtons();
    }

    private void RestoreHistoryPick(object sender, SelectionChangedEventArgs e)
    {
        if (!updatingHistoryPicker && TakeHistory.SelectedIndex > 0)
            RestoreHistoryTake(TakeHistory.SelectedIndex - 1);
    }

    private void RefreshHistoryPicker()
    {
        updatingHistoryPicker = true;
        TakeHistory.ItemsSource = new[] { "Take history" }.Concat(takeHistory.Select(edit =>
            $"{(string.IsNullOrWhiteSpace(edit.Name) ? "Untitled take" : edit.Name)} · {FormatTime(edit.Take.DurationSeconds, true)}")).ToArray();
        TakeHistory.SelectedIndex = 0;
        updatingHistoryPicker = false;
        RefreshLanePicker();
        CommandManager.InvalidateRequerySuggested();
    }
}
