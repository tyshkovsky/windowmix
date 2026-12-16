using System.Windows;
using System.Windows.Controls;

namespace WindowMix;

public partial class SamplerView
{
    private async Task<object> CheckRecordingModes()
    {
        var before = sample;
        CaptureSource.SelectedIndex = (int)SampleCaptureSource.DeckA;
        ClickStemButton(RecordButton);
        await WaitForCondition(() => recording != null && Waveform.CapturedSeconds > .26);
        RequireStemCheck(ReferenceEquals(sample, before) && !ContinueButton.IsEnabled && !PreviewButton.IsEnabled &&
            !SplitStemsButton.IsEnabled && !LanePicker.IsEnabled && !CaptureSource.IsEnabled, "Record New did not isolate its draft.");
        ClickStemButton(RecordButton);
        await WaitForCondition(() => !finishing && recording is null);
        var original = sample ?? throw new InvalidOperationException("Record New did not create audio.");
        RequireStemCheck(!ReferenceEquals(before, original) && ContinueButton.IsEnabled, "The new raw take could not be continued.");
        var range = new SampleRange(7, original.FrameCount - 5);
        SetSelectionFrames(original, range.StartFrame, range.EndFrame);
        var originalPcm = ReadStemSamples(original, original.FullRange);
        var existingHistory = takeHistory.Count;
        foreach (var button in new[] { ContinueButton, RecordButton })
        {
            ClickStemButton(button);
            await WaitForCondition(() => recording != null && Waveform.CapturedSeconds > .13);
            ClickStemButton(CancelRecordButton);
            RequireStemCheck(ReferenceEquals(original, sample) && Selection(original) == range &&
                takeHistory.Count == existingHistory && recording == null && !Waveform.HasLiveSignal,
                "Canceling a capture altered a committed take, selection or history.");
        }
        CaptureSource.SelectedIndex = (int)SampleCaptureSource.DeckB;
        ClickStemButton(ContinueButton);
        await WaitForCondition(() => recording != null && Waveform.CapturedSeconds > .25);
        ClickStemButton(RecordButton);
        await WaitForCondition(() => !finishing && recording is null);
        var joined = sample ?? throw new InvalidOperationException("No continued recording.");
        RequireStemCheck(joined.FrameCount > original.FrameCount && Selection(joined) == new SampleRange(original.FrameCount, joined.FrameCount)
            && ReadStemSamples(joined, original.FullRange).SequenceEqual(originalPcm) &&
            ReadStemSamples(joined, Selection(joined)).Any(x => x != 0), "Append altered the prefix or lost the selected tail.");
        RequireStemCheck(RestorePreviousTake() && ReferenceEquals(sample, original) && Selection(original) == range,
            "Undo did not recover the take before append.");
        return new { originalFrames = original.FrameCount, appendedFrames = joined.FrameCount - original.FrameCount,
            cancelNew = true, cancelAppend = true, exactPrefix = true, undo = true };
    }
}
