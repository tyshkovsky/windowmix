using System.Windows;
using System.Windows.Controls;

namespace WindowMix;

public partial class SamplerView
{
    // Split groups outlive the short recent-takes stack. Reserve room up front
    // instead of silently evicting an older split when another job finishes.
    private const long PinnedPcmLimit = 384L * 1024 * 1024;
    private const int MaximumStemGroups = 64;
    private readonly Dictionary<SampleWave, RawLane> rawLanes = [];
    private int nextRawId, nextGroupId;
    private bool syncingLanePicker;

    private sealed class RawLane(int number, int version, SampleWave take)
    {
        internal readonly int Number = number;
        internal readonly int Version = version;
        internal readonly SampleWave Take = take;
        internal readonly List<StemTakeSet> Groups = [];
        internal StemTakeSet? SelectedGroup;
        internal SampleRange RawTrim = take.FullRange;
        internal SamplerEdit? Saved;
        internal bool Superseded;
        internal bool Pinned => !Superseded && Groups.Count > 0;
    }

    private sealed record LaneChoice(RawLane Lane, StemTakeSet? Group)
    {
        public override string ToString()
        {
            if (Group is { } group)
                return $"    Stems #{group.Number} · {OriginalStemTimes(Lane.Take, group.OriginalRange)}";
            var version = Lane.Version > 1 ? $" v{Lane.Version}" : "";
            return $"Raw {Lane.Number}{version} · {FormatTime(Lane.Take.DurationSeconds, true)}";
        }
    }

    private RawLane LaneFor(SampleWave take)
    {
        if (!rawLanes.TryGetValue(take, out var lane))
            rawLanes.Add(take, lane = new RawLane(++nextRawId, 1, take));
        return lane;
    }

    private void RememberLaneRange(SampleWave take)
    {
        if (StemMixerActive && CurrentStemSet is { } group) group.Trim = Selection(take);
        else LaneFor(take).RawTrim = Selection(take);
    }

    private static long RawBytes(SampleWave take) => (long)take.FrameCount * take.Channels * sizeof(short);
    private long PinnedBytes()
    {
        // A continued recording shares the same immutable stem buffers as its
        // earlier revisions, even after undo followed by a different append.
        var pinned = rawLanes.Values.Where(lane => lane.Pinned).ToArray();
        return pinned.Sum(lane => RawBytes(lane.Take)) +
            pinned.SelectMany(lane => lane.Groups).DistinctBy(group => group.Number).Sum(group => group.ByteCount);
    }

    private bool CanPinSplit(SampleWave take, SampleRange range) =>
        nextGroupId < MaximumStemGroups && PinnedBytes() + (LaneFor(take).Pinned ? 0 : RawBytes(take)) +
            (long)range.FrameCount * take.Channels * sizeof(short) * StemOrder.Length <= PinnedPcmLimit;

    private bool CanAppendTo(SampleWave raw, int additionalFrames)
    {
        if (additionalFrames <= 0) return false;
        var lane = LaneFor(raw);
        if (lane.Groups.Count == 0) return true;
        var added = (long)additionalFrames * raw.Channels * sizeof(short);
        return PinnedBytes() + added + (lane.Pinned ? 0 : RawBytes(raw)) <= PinnedPcmLimit;
    }

    private void CommitContinuedTake(SampleWave combined, SamplePeak[] peaks, SampleCaptureSource source)
    {
        if (sample is not { } previous || StemMixerActive || previous.SampleRate != combined.SampleRate ||
            previous.Channels != combined.Channels || combined.FrameCount <= previous.FrameCount)
            throw new InvalidOperationException("Choose a raw take and record matching audio to continue.");
        if (!CanAppendTo(previous, combined.FrameCount - previous.FrameCount))
            throw new InvalidOperationException("Stem memory limit reached. Your original take and stems are unchanged.");

        CommitSession("Continue recording", () =>
        {
            var old = LaneFor(previous);
            var version = rawLanes.Values.Where(lane => lane.Number == old.Number).Max(lane => lane.Version) + 1;
            var next = new RawLane(old.Number, version, combined) { SelectedGroup = old.SelectedGroup };
            next.Groups.AddRange(old.Groups);
            var name = SampleName.Text;
            RememberCurrentTake(combined);
            old.Superseded = true;
            rawLanes.Add(combined, next);
            LoadSample(combined, peaks, source);
            SampleName.Text = name;
            showingGrab = false;
            undoIndex = 0;
            SetSelectionFrames(combined, previous.FrameCount, combined.FrameCount);
            RefreshHistoryPicker();
        });
    }

    private void RefreshLanePicker()
    {
        if (LanePicker is null) return;
        var active = sample is { } current ? LaneFor(current) : null;
        foreach (var lane in rawLanes.Values.ToArray())
            if (lane != active && !lane.Pinned && !takeHistory.Any(edit => ReferenceEquals(edit.Take, lane.Take)))
                rawLanes.Remove(lane.Take);

        var rows = new List<LaneChoice>();
        var shown = new HashSet<int>();
        foreach (var lane in rawLanes.Values.Where(lane => lane == active || !lane.Superseded)
                     .OrderBy(lane => lane.Number).ThenByDescending(lane => lane == active).ThenBy(lane => lane.Version))
        {
            rows.Add(new LaneChoice(lane, null));
            foreach (var group in lane.Groups)
                if (shown.Add(group.Number)) rows.Add(new LaneChoice(lane, group));
        }
        syncingLanePicker = true;
        try
        {
            LanePicker.ItemsSource = rows;
            LanePicker.Visibility = rows.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
            var selected = StemMixerActive ? CurrentStemSet : null;
            LanePicker.SelectedItem = rows.Find(row => row.Lane == active && ReferenceEquals(row.Group, selected));
            if (LanePicker.SelectedItem is { } focus) LanePicker.ScrollIntoView(focus);
        }
        finally { syncingLanePicker = false; }
    }

    private void LanePicked(object sender, SelectionChangedEventArgs e)
    {
        if (syncingLanePicker || !CanBrowseLanes || LanePicker.SelectedItem is not LaneChoice choice) return;
        var changingTake = !ReferenceEquals(sample, choice.Lane.Take);
        if (changingTake && choice.Lane.Saved is null) return;
        if (!changingTake && ReferenceEquals(choice.Group, StemMixerActive ? CurrentStemSet : null)) return;
        CommitSession(choice.Group is null ? "Choose raw lane" : "Choose stem group", () =>
        {
            if (changingTake && choice.Lane.Saved is { } saved) LoadLaneEdit(saved, 0);
            if (choice.Group is { } group) ShowGroup(group);
            else SetStemMixerActive(false);
        });
    }
}
