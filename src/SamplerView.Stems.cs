using System.IO;
using System.Windows;

namespace WindowMix;

public partial class SamplerView
{
    private static readonly SamplerStem[] StemOrder = [SamplerStem.Vocals, SamplerStem.Drums, SamplerStem.Bass, SamplerStem.Other];
    private StemTakeSet? displayedStems;
    private CancellationTokenSource? stemSplit;
    private StemMixSource? stemPlaybackSource;
    private long stemMixRevision;
    private bool StemMixerActive { get; set; }
    private bool HasStemResults => CurrentStemSet is not null;
    private StemTakeSet? CurrentStemSet => sample is { } take ? LaneFor(take).SelectedGroup : null;

    private sealed record StemTrack(SampleWave Original, SamplePeak[] OriginalPeaks)
    {
        internal ClipLayout Layout { get; set; } = new(Original.FrameCount);
        internal SampleWave Wave { get; set; } = Original;
        internal SamplePeak[] Peaks { get; set; } = OriginalPeaks;
        internal bool Muted { get; set; }
        internal StemGateSettings Gate { get; set; } = StemGateSettings.Default;
    }

    private sealed record StemTakeSet(SampleRange OriginalRange, StemTrack[] Items)
    {
        internal SampleRange Trim { get; set; } = OriginalRange;
        internal int Number { get; set; }
        internal readonly List<ClipChange> Edits = [];
        internal int EditIndex;
        internal int SelectedTrack;
        internal int SelectedClip = 1;
        internal SamplerStem? Solo { get; set; }
        internal long ByteCount => Items.Sum(item => (long)item.Wave.FrameCount * item.Wave.Channels * sizeof(short));
    }

    private sealed record StemMixPlan(SampleWave[] Tracks, StemLaneSettings[] Routing, SampleRange OriginalRange)
    {
        internal SampleRange RelativeRange(SampleRange absolute) =>
            new(absolute.StartFrame - OriginalRange.StartFrame, absolute.EndFrame - OriginalRange.StartFrame);

        internal SamplerRender Render(SampleRange absolute, double speed, CancellationToken token) =>
            StemDsp.RenderMix(Tracks, RelativeRange(absolute), speed, Routing, token);

        internal StemMixSource Open(SampleRange absolute, double speed, int outputOffset = 0) =>
            new(Tracks, RelativeRange(absolute), speed, Routing, outputOffset);
    }

    private StemMixPlan? CaptureStemMix(SampleWave take) =>
        StemMixerActive && ReferenceEquals(sample, take) && CurrentStemSet is { } set
            ? new StemMixPlan(set.Items.Select(item => item.Wave).ToArray(), Routing(set), set.OriginalRange)
            : null;

    private static StemLaneSettings[] Routing(StemTakeSet set) => set.Items.Select((track, index) =>
        new StemLaneSettings(set.Solo is { } solo ? solo == StemOrder[index] : !track.Muted, track.Gate)).ToArray();

    private async void ToggleStemSplit(object sender, RoutedEventArgs e)
    {
        if (stemSplit is not null)
        {
            CancelStemSplit();
            SetStemStatus("Canceling stem separation…");
            UpdateStemControls();
            return;
        }
        await SplitCurrentSelection();
    }

    private async Task SplitCurrentSelection()
    {
        if (sample is not { } take || StemMixerActive || stemSplit is not null ||
            recording is not null || connecting is not null || finishing || grabbing || closed) return;

        var range = Selection(take);
        var raw = LaneFor(take);
        if (raw.Groups.FirstOrDefault(group => group.OriginalRange == range) is { } existing)
        {
            CommitSession("Open existing split", () => ShowGroup(existing));
            SetStemStatus("Opened the existing split for this range.");
            return;
        }
        if (!CanPinSplit(take, range))
        {
            SetStemStatus("Stem memory limit reached. Save your work before starting another session.");
            return;
        }
        using var request = new CancellationTokenSource();
        stemSplit = request;
        StemProgress.Value = 0;
        SetStemStatus("Splitting the selected audio…");
        UpdateButtons();
        try
        {
            var readingBackendProgress = true;
            var progress = new Progress<double>(value =>
            {
                if (!closed && readingBackendProgress && ReferenceEquals(stemSplit, request) &&
                    !request.IsCancellationRequested && double.IsFinite(value))
                    StemProgress.Value = .9 * Math.Clamp(value, 0, 1);
            });
            var waves = await StemSeparator.SplitAsync(take, range, progress, request.Token);
            readingBackendProgress = false;
            request.Token.ThrowIfCancellationRequested();
            if (closed || !ReferenceEquals(sample, take)) return;
            StemProgress.Value = .9;
            SetStemStatus("Preparing stem waveforms…");
            var separated = await Task.Run(() => CollectStems(take, range, waves, request.Token), request.Token);
            if (closed || !ReferenceEquals(sample, take) || request.IsCancellationRequested) return;

            CompleteStemSplit(take, separated);
        }
        catch (OperationCanceledException) when (request.IsCancellationRequested)
        {
            if (!closed && ReferenceEquals(sample, take)) SetStemStatus("Split canceled.");
        }
        catch (Exception ex)
        {
            if (!closed && ReferenceEquals(sample, take) && !request.IsCancellationRequested)
                SetStemStatus("Could not split the selection. " + ex.Message);
        }
        finally
        {
            stemSplit = null;
            if (!closed) UpdateButtons();
        }
    }

    private static StemTakeSet CollectStems(SampleWave original, SampleRange range,
        IReadOnlyDictionary<SamplerStem, SampleWave> waves, CancellationToken token)
    {
        var stems = new StemTrack[StemOrder.Length];
        for (var index = 0; index < stems.Length; index++)
        {
            token.ThrowIfCancellationRequested();
            if (!waves.TryGetValue(StemOrder[index], out var stem) || stem.FrameCount != range.FrameCount ||
                stem.SampleRate != original.SampleRate || stem.Channels != original.Channels)
                throw new InvalidDataException("A stem did not match the selected audio.");
            stems[index] = new StemTrack(stem, stem.GetEnvelope(640));
        }
        return new StemTakeSet(range, stems);
    }

    private void CompleteStemSplit(SampleWave take, StemTakeSet separated)
    {
        CommitSession("Split into stems", () =>
        {
            CacheStemTake(take, separated);
            SetStemMixerActive(true);
        });
    }

    private void CacheStemTake(SampleWave take, StemTakeSet set)
    {
        if (!CanPinSplit(take, set.OriginalRange))
            throw new InvalidOperationException("No room for another stem group. Existing groups are unchanged.");
        var raw = LaneFor(take);
        set.Number = ++nextGroupId;
        raw.Groups.Add(set);
        raw.SelectedGroup = set;
        raw.Superseded = false;
    }

    private void ShowGroup(StemTakeSet group)
    {
        if (sample is not { } take || !LaneFor(take).Groups.Contains(group)) return;
        if (StemMixerActive && ReferenceEquals(CurrentStemSet, group)) return;
        if (StemMixerActive) SetStemMixerActive(false);
        LaneFor(take).SelectedGroup = group;
        SetStemMixerActive(true);
    }

    private void ToggleStemMix(object sender, RoutedEventArgs e)
    {
        if (!CanBrowseLanes || !HasStemResults) return;
        CommitSession(StemMixerActive ? "Listen to original" : "Show stem mix", () => SetStemMixerActive(!StemMixerActive));
    }
    private void UnmuteAllStems(object sender, RoutedEventArgs e) => TrackRouting("Unmute all stems", RestoreStemLanes);

    private void SetStemMixerActive(bool active)
    {
        if (sample is not { } take || CurrentStemSet is not { } set || StemMixerActive == active) return;
        RememberLaneRange(take);
        var range = active ? set.Trim : LaneFor(take).RawTrim;
        StopPreview();
        ResetCue();
        StemMixerActive = active;
        InvalidateStemRender();
        SetStemTrimBounds(take, active ? set.OriginalRange : take.FullRange);
        SetSelectionFrames(take, range.StartFrame, range.EndFrame);
        var times = OriginalStemTimes(take, set.OriginalRange);
        SetStemStatus(active ? $"Stem mix #{set.Number} · {times}" : $"Stems #{set.Number} available for {times}.");
        RefreshLanePicker();
        UpdateButtons();
    }

    private (int First, int Last) ConstrainStemSelection(SampleWave take, int firstFrame, int lastFrame)
    {
        if (!StemMixerActive || !ReferenceEquals(take, sample) || CurrentStemSet is not { } set)
            return (firstFrame, lastFrame);
        var bounds = set.OriginalRange;
        if (lastFrame <= bounds.StartFrame || firstFrame >= bounds.EndFrame)
            return (bounds.StartFrame, bounds.EndFrame);
        return (Math.Max(firstFrame, bounds.StartFrame), Math.Min(lastFrame, bounds.EndFrame));
    }

    private void SetStemTrimBounds(SampleWave take, SampleRange bounds)
    {
        changingSelection = true;
        try
        {
            TrimStart.Minimum = TrimEnd.Minimum = 0;
            TrimStart.Maximum = TrimEnd.Maximum = bounds.EndFrame / (double)take.SampleRate;
            TrimStart.Minimum = TrimEnd.Minimum = bounds.StartFrame / (double)take.SampleRate;
        }
        finally { changingSelection = false; }
    }

    private void SetStemMuted(SamplerStem stem, bool muted)
    {
        if (CurrentStemSet is not { } set) return;
        var track = set.Items[Array.IndexOf(StemOrder, stem)];
        if (track.Muted == muted) return;
        track.Muted = muted;
        if (muted && set.Solo == stem) set.Solo = null;
        ApplyStemRouting(set);
    }

    private void SetStemSolo(SamplerStem stem, bool solo)
    {
        if (CurrentStemSet is not { } set) return;
        if (solo) set.Items[Array.IndexOf(StemOrder, stem)].Muted = false;
        set.Solo = solo ? stem : set.Solo == stem ? null : set.Solo;
        ApplyStemRouting(set);
    }

    private void SetStemGate(SamplerStem stem, StemGateSettings gate)
    {
        if (CurrentStemSet is not { } set) return;
        var track = set.Items[Array.IndexOf(StemOrder, stem)];
        if (track.Gate == gate) return;
        track.Gate = gate;
        ApplyStemRouting(set);
    }

    private void RestoreStemLanes()
    {
        if (CurrentStemSet is not { } set) return;
        foreach (var track in set.Items) track.Muted = false;
        set.Solo = null;
        ApplyStemRouting(set);
    }

    private void ApplyStemRouting(StemTakeSet set)
    {
        stemPlaybackSource?.SetRouting(Routing(set));
        InvalidateStemRender();
        RefreshStemRows(set);
        QueueRender();
    }

    private void InvalidateStemRender()
    {
        ++stemMixRevision;
        lastDrag = null;
        CancelRender();
    }

    private void ResetStemSource()
    {
        CancelStemSplit();
        StemMixerActive = false;
        if (sample is { } take) SetStemTrimBounds(take, take.FullRange);
        displayedStems = null;
        ResetStemLaneExportCache();
        InvalidateStemRender();
        SetStemStatus("");
    }

    private void CancelStemSplit() => stemSplit?.Cancel();

    private static string OriginalStemTimes(SampleWave take, SampleRange range) =>
        FormatTime(range.StartFrame / (double)take.SampleRate, true) + "–" +
        FormatTime(range.EndFrame / (double)take.SampleRate, true);

    private void SetStemStatus(string status)
    {
        StemStatus.Text = status;
        StemStatus.Visibility = status.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
    }

    private void UpdateStemControls()
    {
        var processing = stemSplit is not null;
        var canUseSample = sample is not null && recording is null && connecting is null && !finishing && !grabbing;
        var showMix = canUseSample && StemMixerActive && CurrentStemSet is not null;
        StemProgress.Visibility = processing ? Visibility.Visible : Visibility.Collapsed;
        ViewStemMixButton.Visibility = HasStemResults ? Visibility.Visible : Visibility.Collapsed;
        ViewStemMixButton.IsEnabled = canUseSample && !processing;
        ViewStemMixButton.Content = StemMixerActive ? "Listen to original" : "Show stem mix";
        SplitStemsButton.Content = processing ? "Cancel split" : "Split into stems";
        SplitStemsButton.IsEnabled = processing
            ? stemSplit is { IsCancellationRequested: false }
            : canUseSample && !StemMixerActive;
        SaveButton.Content = StemMixerActive ? "Save stem mix…" : "Save WAV…";
        OriginalWaveformFrame.Visibility = showMix ? Visibility.Collapsed : Visibility.Visible;
        StemLanesFrame.Visibility = StemControlRows.Visibility = showMix ? Visibility.Visible : Visibility.Collapsed;
        ClipTools.Visibility = showMix ? Visibility.Visible : Visibility.Collapsed;
        if (showMix && CurrentStemSet is { } set) RefreshStemRows(set);
        LanePicker.IsEnabled = canUseSample && !processing;
        RefreshRecordingActions();
    }
}
