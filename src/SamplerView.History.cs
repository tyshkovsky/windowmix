namespace WindowMix;

public partial class SamplerView
{
    // One session operation can change the active take, lane, trim and speed.
    // Suppress the individual control events until the transaction completes.
    private bool restoringSession;

    private sealed record RawState(int Number, int Version, SampleWave Take, SampleRange Trim,
        StemTakeSet[] Groups, StemTakeSet? Selected, SamplerEdit? Saved, bool Superseded);
    private sealed record TrackState(ClipLayout Layout, SampleWave Wave, SamplePeak[] Peaks,
        bool Muted, StemGateSettings Gate);
    private sealed record GroupState(StemTakeSet Group, SampleRange Trim, SamplerStem? Solo,
        int SelectedTrack, int SelectedClip, ClipChange[] Edits, int EditIndex, TrackState[] Tracks);
    private sealed record SessionState(SamplerEdit? Active, RawState[] Raw, GroupState[] Groups,
        SamplerEdit[] Recent, int UndoIndex, int LastRaw, int LastGroup, int Capture, double Speed,
        bool Loop, int? Cue, string Name);

    private void CommitSession(string label, Action change)
    {
        if (restoringSession || History is not { IsReplaying: false } history)
        {
            change();
            return;
        }

        var before = CaptureSession();
        restoringSession = true;
        try { change(); }
        finally { restoringSession = false; }
        var after = CaptureSession();

        // Both directions retain PCM. Only count buffers added or displaced by
        // this action, once, including any take dropped from the recent list.
        var delta = SessionBuffers(before);
        delta.SymmetricExceptWith(SessionBuffers(after));
        history.Push(label, () => RestoreSession(before), () => RestoreSession(after), bytes: delta.Sum(RawBytes));
    }

    private static HashSet<SampleWave> SessionBuffers(SessionState state)
    {
        var retained = state.Raw.Select(lane => lane.Take).ToHashSet();
        foreach (var group in state.Groups)
        {
            foreach (var track in group.Group.Items) retained.Add(track.Original);
            foreach (var track in group.Tracks) retained.Add(track.Wave);
        }
        return retained;
    }

    private SessionState CaptureSession()
    {
        // Preserve the identity of each split and its tracks. Fine-grained
        // history entries may refer to them across an append or a lane change.
        // PCM, peak arrays and clip layouts are immutable and can be shared.
        SamplerEdit? active = sample is { } take
            ? new SamplerEdit(take, finishedPeaks, Selection(take), SampleName.Text,
                takeSource, Speed, showingGrab, StemMixerActive ? CurrentStemSet : null)
            : null;
        var raw = rawLanes.Values.Select(lane => new RawState(lane.Number, lane.Version, lane.Take,
            lane.RawTrim, lane.Groups.ToArray(), lane.SelectedGroup, lane.Saved, lane.Superseded)).ToArray();
        var groups = raw.SelectMany(lane => lane.Groups).DistinctBy(group => group.Number)
            .Select(group => new GroupState(group, group.Trim, group.Solo, group.SelectedTrack, group.SelectedClip,
                group.Edits.ToArray(), group.EditIndex, group.Items.Select(item =>
                    new TrackState(item.Layout, item.Wave, item.Peaks, item.Muted, item.Gate)).ToArray())).ToArray();
        return new SessionState(active, raw, groups, takeHistory.ToArray(), undoIndex, nextRawId, nextGroupId,
            CaptureSource.SelectedIndex, Speed, LoopToggle.IsChecked == true, cueFrame, SampleName.Text);
    }

    private void RestoreSession(SessionState state)
    {
        restoringSession = true;
        try
        {
            StopPreview();
            ResetCue();
            ResetStemSource();
            lastDrag = null;
            foreach (var snapshot in state.Groups)
            {
                var group = snapshot.Group;
                group.Trim = snapshot.Trim;
                group.Solo = snapshot.Solo;
                group.SelectedTrack = snapshot.SelectedTrack;
                group.SelectedClip = snapshot.SelectedClip;
                group.Edits.Clear();
                group.Edits.AddRange(snapshot.Edits);
                group.EditIndex = snapshot.EditIndex;
                for (var i = 0; i < snapshot.Tracks.Length; i++)
                {
                    var track = group.Items[i];
                    var saved = snapshot.Tracks[i];
                    track.Layout = saved.Layout;
                    track.Wave = saved.Wave;
                    track.Peaks = saved.Peaks;
                    track.Muted = saved.Muted;
                    track.Gate = saved.Gate;
                }
            }

            // Do not call RememberCurrentTake or LoadLaneEdit here. Replaying a
            // picker change must not reorder recent takes or evict another lane.
            rawLanes.Clear();
            foreach (var lane in state.Raw)
            {
                var restored = new RawLane(lane.Number, lane.Version, lane.Take)
                {
                    RawTrim = lane.Trim, SelectedGroup = lane.Selected, Saved = lane.Saved, Superseded = lane.Superseded
                };
                restored.Groups.AddRange(lane.Groups);
                rawLanes.Add(lane.Take, restored);
            }
            nextRawId = state.LastRaw;
            nextGroupId = state.LastGroup;
            takeHistory.Clear();
            takeHistory.AddRange(state.Recent);
            undoIndex = state.UndoIndex;
            CaptureSource.SelectedIndex = state.Capture;
            showingGrab = state.Active?.IsGrab == true;
            if (state.Active is { } active)
            {
                var take = active.Take;
                DisplaySample(take, active.Peaks, active.Source);
                if (active.ActiveGroup is { } group)
                {
                    StemMixerActive = true;
                    SetStemTrimBounds(take, group.OriginalRange);
                    SetStemStatus($"Stem mix #{group.Number} · {OriginalStemTimes(take, group.OriginalRange)}");
                }
                SetSelectionFrames(take, active.Range.StartFrame, active.Range.EndFrame);
                if (state.Cue is { } cue)
                {
                    cueFrame = cue;
                    SetPlaybackPosition(cue / (double)take.FrameCount);
                }
            }
            else
            {
                sample = null;
                finishedPeaks = [];
                TrimStart.Value = TrimEnd.Value = 0;
                StartTime.Text = EndTime.Text = FormatTime(0, true);
                RestoreFinishedWaveform();
            }
            SampleName.Text = state.Name;
            PreviewSpeed.Value = state.Speed;
            LoopToggle.IsChecked = state.Loop;
            RefreshHistoryPicker();
            UpdateButtons();
            SamplerStatus.Text = sample is null ? "Ready to record." : "Sampler edit restored.";
        }
        finally { restoringSession = false; }
    }
}
