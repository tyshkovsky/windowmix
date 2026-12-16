namespace WindowMix;

public partial class SamplerView
{
    // Uses the same picker, completion and restore paths as recording, with a
    // synthetic split result to exercise many groups without more model jobs.
    private async Task<object> CheckTakeLanes()
    {
        static SampleWave Silence(int frames) => new(new byte[frames * 4]);
        void NewTake(SampleWave wave)
        {
            CommitCompletedTake(wave, wave.GetEnvelope(640), SampleCaptureSource.Mix, false);
            UpdateButtons();
        }
        StemTakeSet SplitFixture(SampleWave wave)
        {
            var range = Selection(wave);
            var results = StemOrder.ToDictionary(stem => stem, _ => Silence(range.FrameCount));
            var group = CollectStems(wave, range, results, CancellationToken.None);
            CacheStemTake(wave, group);
            SetStemMixerActive(true);
            return group;
        }
        LaneChoice[] Choices() => LanePicker.Items.Cast<LaneChoice>().ToArray();
        void Pick(SampleWave wave, StemTakeSet? group)
        {
            var row = Choices().Single(row => row.Lane.Take == wave && ReferenceEquals(row.Group, group));
            LanePicker.SelectedItem = row;
            RequireStemCheck(ReferenceEquals(sample, wave) && StemMixerActive == (group is not null) &&
                (group is null || ReferenceEquals(CurrentStemSet, group)), "Lane picker switched to the wrong audio.");
        }

        var first = Silence(44100);
        NewTake(first);
        SetSelectionFrames(first, 200, 20200);
        var original = SplitFixture(first);
        SetSelectionFrames(first, 500, 19800);
        SetStemMuted(SamplerStem.Vocals, true);
        SetStemSolo(SamplerStem.Vocals, true);
        RequireStemCheck(!original.Items[0].Muted && original.Solo == SamplerStem.Vocals,
            "Solo did not visibly unmute its stem.");
        SetStemMuted(SamplerStem.Vocals, true);
        RequireStemCheck(original.Solo is null, "Muting a soloed stem did not clear Solo.");
        SetStemGate(SamplerStem.Bass, new StemGateSettings(true, -35));

        var beforeCancel = Selection(first);
        var priorHistoryCount = takeHistory.Count;
        RequireStemCheck(!ContinueButton.IsEnabled, "Continue was enabled with a stem group selected.");
        ClickStemButton(RecordButton);
        await WaitForCondition(() => recording != null && Waveform.CapturedSeconds > .13);
        ClickStemButton(CancelRecordButton);
        RequireStemCheck(StemMixerActive && ReferenceEquals(sample, first) &&
            ReferenceEquals(CurrentStemSet, original) && Selection(first) == beforeCancel &&
            takeHistory.Count == priorHistoryCount && original.Items[0].Muted && original.Items[2].Gate.Enabled,
            "Canceling Record New changed the selected split or its edits.");

        var second = Silence(33000);
        NewTake(second);
        RequireStemCheck(!StemMixerActive && !HasStemResults &&
            Choices().Any(row => ReferenceEquals(row.Group, original)), "Record New replaced a prior split.");
        var independent = SplitFixture(second);
        Pick(first, original);
        RequireStemCheck(Selection(first) == new SampleRange(500, 19800) && original.Items[0].Muted &&
            original.Items[2].Gate.Enabled && !independent.Items[0].Muted, "Stem edits leaked between takes.");
        Pick(first, null);
        RequireStemCheck(Selection(first) == original.OriginalRange, "Switching from stems changed the raw trim.");
        PreviewSpeed.Value = 1.25;

        var continued = Silence(first.FrameCount + 12000);
        CommitContinuedTake(continued, continued.GetEnvelope(640), SampleCaptureSource.DeckB);
        UpdateButtons();
        var appended = new SampleRange(first.FrameCount, continued.FrameCount);
        RequireStemCheck(Selection(continued) == appended && ReferenceEquals(CurrentStemSet, original) &&
            Choices().Count(row => ReferenceEquals(row.Group, original)) == 1, "Append did not retain the earlier split.");
        var added = SplitFixture(continued);
        RequireStemCheck(added.OriginalRange == appended && added != original &&
            !CanAppendTo(continued, int.MaxValue), "Appended split or pinned memory guard failed.");
        RequireStemCheck(RestorePreviousTake() && ReferenceEquals(sample, first) &&
            Selection(first) == original.OriginalRange && Speed == 1.25 && !StemMixerActive,
            "Undo did not retrieve the pre-append version and trim.");
        await SplitCurrentSelection();
        RequireStemCheck(StemMixerActive && ReferenceEquals(CurrentStemSet, original),
            "An identical range should reopen the existing split.");
        Pick(first, null);
        SetSelectionFrames(first, 22000, 38000);
        var olderVersionGroup = SplitFixture(first);
        RequireStemCheck(Choices().Count(row => ReferenceEquals(row.Group, original)) == 1 &&
            Choices().Any(row => ReferenceEquals(row.Group, added)),
            "Splitting an older version duplicated or removed another group.");
        Pick(continued, added);
        RequireStemCheck(Selection(continued) == appended, "The continued version lost its later split.");
        Pick(continued, original);
        RequireStemCheck(Selection(continued) == new SampleRange(500, 19800) && original.Items[0].Muted &&
            original.Items[2].Gate.Enabled, "Opening the older split changed its trim or routing.");
        Pick(continued, null);
        RequireStemCheck(Selection(continued) == appended, "The newly recorded raw selection was lost.");

        for (var i = 0; i < MaximumPreviousTakes + 2; i++) NewTake(Silence(64));
        Pick(second, independent);
        Pick(first, olderVersionGroup);
        Pick(continued, added);
        RequireStemCheck(Choices().Count(row => ReferenceEquals(row.Group, original)) == 1 &&
            ReferenceEquals(LaneFor(continued).Groups[0], original) && takeHistory.Count <= MaximumPreviousTakes,
            "Bounded recent history discarded or duplicated a completed stem group.");
        return new { syntheticGroups = 4, cancelWhileSplit = true, olderVersionSplit = true,
            identicalRangeReused = true, independentTakes = true, appendRange = appended,
            priorRange = original.OriginalRange, appendUndo = true, pinnedBeyondRecentHistory = true };
    }
}
