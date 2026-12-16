using System.Windows;

namespace WindowMix;

public partial class SamplerView
{
    private SampleRange shownRange;
    private readonly object trimMergeKey = new();
    private bool ShouldJournal => History is { IsReplaying: false } && !restoringSession && !closed;
    internal EditHistory? History
    {
        get;
        init
        {
            field = value;
            if (value is null) return;
            value.Available = () => CanBrowseLanes && !renderingClip;
            value.Changed += RefreshClipUndoButtons;
            value.Watch(PreviewSpeed);
            value.Watch(rawGain.Knob);
            value.Watch(TrimStart);
            value.Watch(TrimEnd);
            Waveform.History = value;
            PreviewSpeed.ValueChanged += (_, e) =>
            {
                if (!ShouldJournal) return;
                var before = e.OldValue;
                var after = e.NewValue;
                value.Push("Sampler speed", () => PreviewSpeed.Value = before, () => PreviewSpeed.Value = after, PreviewSpeed);
            };
            UndoClipButton.Content = "Undo";
            UndoClipButton.ToolTip = RedoClipButton.ToolTip = "Undo or redo the latest edit across the whole mixer. Open History for the list.";
            RefreshClipUndoButtons();
        }
    }

    private void RefreshClipUndoButtons()
    {
        if (History is not { } journal) return;
        UndoClipButton.IsEnabled = journal.CanUndo;
        RedoClipButton.IsEnabled = journal.CanRedo;
    }

    private void RecordRangeEdit(SampleWave take, SampleRange before)
    {
        var after = shownRange;
        if (!ShouldJournal || before.FrameCount <= 0 || before == after || !TrimStart.IsEnabled) return;
        var label = before.FrameCount == after.FrameCount ? "Slide selection" : "Trim selection";
        History!.Push(label, () => RestoreRange(before), () => RestoreRange(after), trimMergeKey);
        void RestoreRange(SampleRange range)
        {
            StopPreview();
            SetSelectionFrames(take, range.StartFrame, range.EndFrame);
        }
    }

    private sealed record Routes(SamplerStem? Solo, (bool Muted, StemGateSettings Gate, double GainDb)[] Tracks);
    private void TrackRouting(string label, Action change, object? key = null)
    {
        if (!ShouldJournal || CurrentStemSet is not { } set) { change(); return; }
        Routes Capture() => new(set.Solo, set.Items.Select(t => (t.Muted, t.Gate, t.GainDb)).ToArray());
        var before = Capture();
        change();
        var after = Capture();
        if (before.Solo == after.Solo && before.Tracks.SequenceEqual(after.Tracks)) return;
        History!.Push(label, () => Restore(before), () => Restore(after), key);
        void Restore(Routes state)
        {
            set.Solo = state.Solo;
            for (var index = 0; index < set.Items.Length; index++)
                (set.Items[index].Muted, set.Items[index].Gate, set.Items[index].GainDb) = state.Tracks[index];
            ApplyStemRouting(set);
        }
    }

    private void RestoreClipEdit(StemTakeSet set, ClipChange change, bool forward)
    {
        StopPreview();
        var track = set.Items[change.Track];
        var layout = forward ? change.After : change.Before;
        var wave = layout.Render(track.Original);
        var peaks = ReferenceEquals(wave, track.Original) ? track.OriginalPeaks : wave.GetEnvelope(640);
        track.Layout = layout;
        track.Wave = wave;
        track.Peaks = peaks;
        set.SelectedTrack = change.Track;
        set.SelectedClip = forward ? change.AfterId : change.BeforeId;
        InvalidateStemRender();
        ResetStemLaneExportCache();
        displayedStems = null;
        RefreshStemRows(set);
        if (cueFrame is { } cue && sample is { } take) SetPlaybackPosition(cue / (double)take.FrameCount);
    }
}
