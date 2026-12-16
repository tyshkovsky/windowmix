using System.Windows;
using System.Windows.Input;

namespace WindowMix;

public partial class SamplerView
{
    // Undo retains small edit lists. A lane owns the source and only its current render.
    private sealed record ClipChange(int Track, int BeforeId, int AfterId, ClipLayout Before, ClipLayout After);
    private const int ClipHistoryLength = 48;
    private bool renderingClip;
    private bool EditingClips => StemMixerActive && EditClips.IsChecked == true && CanBrowseLanes;
    internal bool CanUndoActiveClip => !renderingClip && EditingClips && CurrentStemSet is { EditIndex: > 0 };
    internal void UndoActiveClip() => UndoClip(UndoClipButton, new RoutedEventArgs());

    private void ToggleClipTools(object sender, RoutedEventArgs e)
    {
        if (CurrentStemSet is { } set) RefreshClipTools(set);
        Focus();
    }

    private void RefreshClipTools(StemTakeSet set)
    {
        var visible = EditClips.IsChecked == true;
        ClipActions.Visibility = ClipHelp.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
        for (var index = 0; index < StemOrder.Length; index++)
        {
            var item = set.Items[index];
            var lane = stemLanes[StemOrder[index]];
            lane.Strip.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
            lane.Row.Height = visible ? 69 : 42;
            if (visible)
            {
                lane.Strip.Opacity = lane.Waveform.Opacity;
                lane.Strip.ShowClips(item.Layout.Clips, item.Wave.FrameCount,
                    index == set.SelectedTrack ? set.SelectedClip : null);
                lane.Strip.SetHead(lane.Waveform.PreviewPosition);
            }
        }
        if (cassetteParts != null) RefreshGrooveRows();
        var indexText = set.SelectedClip > 0 ? $" · clip {set.SelectedClip}" : " · gap";
        ClipHelp.Text = $"{StemOrder[set.SelectedTrack]}{indexText}   Click to cue. Drag the strip to move audio.";
        SplitClipButton.IsEnabled = !renderingClip && set.SelectedClip != 0;
        if (History is null)
        {
            UndoClipButton.IsEnabled = !renderingClip && set.EditIndex > 0;
            RedoClipButton.IsEnabled = !renderingClip && set.EditIndex < set.Edits.Count;
        }
        else RefreshClipUndoButtons();
        CommandManager.InvalidateRequerySuggested();
    }

    private void SelectClipAt(SamplerStem stem, int frame)
    {
        if (CurrentStemSet is not { } set || !EditingClips) return;
        set.SelectedTrack = Array.IndexOf(StemOrder, stem);
        set.SelectedClip = set.Items[set.SelectedTrack].Layout.Clips
            .LastOrDefault(c => c.Start <= frame && c.Start + c.Length > frame).Id;
        RefreshClipTools(set);
    }

    private void PickClip(SamplerStem stem, int id, int frame)
    {
        if (!EditingClips || sample is not { } take || CurrentStemSet is not { } set) return;
        set.SelectedTrack = Array.IndexOf(StemOrder, stem);
        set.SelectedClip = id;
        PlaceCue((set.OriginalRange.StartFrame + frame) / (double)take.FrameCount);
        RefreshClipTools(set);
    }

    private async void SplitAtHead(object sender, RoutedEventArgs e)
    {
        if (renderingClip || !EditingClips || CurrentStemSet is not { } set || sample is not { } take) return;
        RefreshPreviewPosition();
        var head = Waveform.PreviewPosition is { } p ? (int)Math.Round(p * take.FrameCount) : cueFrame;
        if (head is null)
        {
            ClipHelp.Text = "Click inside the strip where you want to split.";
            return;
        }
        var frame = head.Value - set.OriginalRange.StartFrame;
        var old = set.Items[set.SelectedTrack].Layout;
        var chosen = old.Clips.FirstOrDefault(c => c.Id == set.SelectedClip);
        if (frame <= chosen.Start || frame >= chosen.Start + chosen.Length)
        {
            ClipHelp.Text = "Place the playhead inside the selected clip.";
            return;
        }
        if (old.Clips.Count >= ClipLayout.MaximumClips)
        {
            ClipHelp.Text = $"This lane has reached {ClipLayout.MaximumClips} clips.";
            return;
        }
        var next = old.Split(chosen.Id, frame);
        PlaceCue(head.Value / (double)take.FrameCount);
        await ApplyClipChange(set, new ClipChange(set.SelectedTrack, chosen.Id, next.Clips.Count, old, next), 0);
    }

    private async void MoveClip(SamplerStem stem, int id, int start)
    {
        if (renderingClip || !EditingClips || CurrentStemSet is not { } set) return;
        var index = Array.IndexOf(StemOrder, stem);
        var old = set.Items[index].Layout;
        var next = old.Move(id, start);
        if (!ReferenceEquals(next, old))
            await ApplyClipChange(set, new ClipChange(index, id, id, old, next), 0);
    }

    private async void UndoClip(object sender, RoutedEventArgs e)
    {
        if (History != null) { History.Undo(); return; }
        if (CanUndoActiveClip && CurrentStemSet is { } set)
            await ApplyClipChange(set, set.Edits[set.EditIndex - 1], -1);
    }

    private async void RedoClip(object sender, RoutedEventArgs e)
    {
        if (History != null) { History.Redo(); return; }
        if (EditingClips && !renderingClip && CurrentStemSet is { } set && set.EditIndex < set.Edits.Count)
            await ApplyClipChange(set, set.Edits[set.EditIndex], 1);
    }

    private async Task ApplyClipChange(StemTakeSet set, ClipChange change, int step)
    {
        var track = set.Items[change.Track];
        var layout = step < 0 ? change.Before : change.After;
        var cutOnly = change.Before.Clips.Count != change.After.Clips.Count;
        var previousCue = cueFrame;
        StopPreview();
        renderingClip = true;
        var background = !cutOnly && track.Original.FrameCount > track.Original.SampleRate * 4;
        if (background)
        {
            ClipHelp.Text = "Updating the lane…";
            IsEnabled = false;
        }
        try
        {
            (SampleWave Audio, SamplePeak[] Peaks) Render()
            {
                if (cutOnly) return (track.Wave, track.Peaks);
                var edited = layout.Render(track.Original);
                return (edited, ReferenceEquals(edited, track.Original) ? track.OriginalPeaks : edited.GetEnvelope(640));
            }
            var result = background ? await Task.Run(Render) : Render();
            if (closed || !ReferenceEquals(set, CurrentStemSet)) return;
            track.Wave = result.Audio;
            track.Peaks = result.Peaks;
            track.Layout = layout;
            set.SelectedTrack = change.Track;
            set.SelectedClip = step < 0 ? change.BeforeId : change.AfterId;
            if (History != null)
            {
                var label = (cutOnly ? "Split " : "Move ") + StemOrder[change.Track] + " clip";
                History.Push(label, () => RestoreClipEdit(set, change, false), () => RestoreClipEdit(set, change, true));
            }
            else if (step == 0)
            {
                set.Edits.RemoveRange(set.EditIndex, set.Edits.Count - set.EditIndex);
                set.Edits.Add(change);
                if (set.Edits.Count > ClipHistoryLength) set.Edits.RemoveAt(0);
                set.EditIndex = set.Edits.Count;
            }
            else set.EditIndex += step;

            InvalidateStemRender();
            ResetStemLaneExportCache();
            stemLanes[StemOrder[change.Track]].Waveform.SetPeaks(track.Peaks);
            if (previousCue is { } cue && sample is { } take) SetPlaybackPosition(cue / (double)take.FrameCount);
            SamplerStatus.Text = cutOnly ? "Clip boundary updated. The audio is unchanged." :
                "Lane updated. The last moved clip plays on top where clips overlap.";
        }
        catch (Exception ex) { SamplerStatus.Text = "Could not update the clip. " + ex.Message; }
        finally
        {
            renderingClip = false;
            if (!closed)
            {
                if (background) IsEnabled = true;
                RefreshClipTools(set);
                History?.Notify();
                Focus();
            }
        }
    }
}
