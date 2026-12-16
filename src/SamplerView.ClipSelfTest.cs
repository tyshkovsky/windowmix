using System.IO;
using System.Windows;
using System.Windows.Controls;

namespace WindowMix;

public partial class SamplerView
{
    private async Task<object> CheckClipWorkflow(string folder, Func<LoopTestPreview?> player)
    {
        const int length = 40000, cut = 16000, shift = 6000, origin = 1000;
        var raw = MakeLoopTestWave(length + 3000, 67);
        CommitCompletedTake(raw, raw.GetEnvelope(240), SampleCaptureSource.Mix, false);
        var original = Enumerable.Range(1, 4).Select(n => MakeLoopTestWave(length, n)).ToArray();
        var group = new StemTakeSet(new SampleRange(origin, origin + length),
            original.Select(wave => new StemTrack(wave, wave.GetEnvelope(300))).ToArray());
        CacheStemTake(raw, group);
        ShowGroup(group);
        PreviewSpeed.Value = 1;
        EditClips.IsChecked = true;
        EditClips.RaiseEvent(new RoutedEventArgs(CheckBox.ClickEvent));
        UpdateLayout();
        var strip = stemLanes[SamplerStem.Vocals].Strip;
        var width = strip.ActualWidth;
        RequireLoopFixture(strip.IsVisible && width > 100, "No clip strip in the active stem mix.");
        var initial = Selection(raw);
        RequireLoopFixture(strip.Begin(.4 * width), "Clip selection failed.");
        strip.Complete(.4 * width);
        RequireLoopFixture(cueFrame == origin + cut && Selection(raw) == initial, "Strip click changed the trim or placed an incorrect cue.");
        ClickStemButton(SplitClipButton);
        var vocal = group.Items[0];
        RequireLoopFixture(vocal.Layout.Clips.Count == 2 && vocal.Layout.Clips[0].Length == cut &&
            ReferenceEquals(vocal.Wave, original[0]), "A pure split changed the audio.");
        void Move(double from, double to)
        {
            RequireLoopFixture(strip.Begin(from * width), "Could not start clip drag.");
            strip.Move((from + to) / 2 * width);
            strip.Move(to * width);
            strip.Complete(to * width);
        }

        Move(.70, .55);
        RequireLoopFixture(group.EditIndex == 2 && vocal.Layout.Clips[1].Start == cut - shift &&
            vocal.Layout.Clips[1].Length == length - cut && Selection(raw) == initial &&
            group.Items.Skip(1).Select(track => track.Wave).SequenceEqual(original.Skip(1)), "Moving the clip changed another lane, duration, selection or edit count.");
        var expectedBytes = LoopTestPcm(new SamplerRender(original[0], original[0].FullRange));
        Buffer.BlockCopy(expectedBytes, cut * 4, expectedBytes, (cut - shift) * 4, (length - cut) * 4);
        Array.Clear(expectedBytes, (length - shift) * 4, shift * 4);
        var expected = new SampleWave(expectedBytes);
        RequireLoopFixture(LoopTestPcm(new SamplerRender(vocal.Wave, vocal.Wave.FullRange)).SequenceEqual(expectedBytes),
            "Moved audio did not match the independent overlap and gap reference.");
        ClickStemButton(UndoClipButton);
        RequireLoopFixture(ReferenceEquals(vocal.Wave, original[0]), "Undo did not reproduce the source.");
        ClickStemButton(RedoClipButton);
        RequireLoopFixture(strip.Begin(.35 * width, true), "Cannot reach covered clip.");
        strip.Complete(.35 * width);
        RequireLoopFixture(group.SelectedClip == 1, "The lower clip edge failed to select the covered piece.");
        Move(.08, .18);
        RequireLoopFixture(vocal.Layout.Clips.Last().Start == 4000 && vocal.Layout.Clips.Last().Length == cut,
            "Moving the first clip later failed.");
        ClickStemButton(UndoClipButton);
        RequireLoopFixture(strip.Begin(.65 * width), "Could not grab a clip for cancellation.");
        strip.Move(.75 * width);
        strip.Cancel();
        RequireLoopFixture(group.EditIndex == 2 && group.Edits.Count == 3, "Canceled clip drag added an edit.");

        var selection = new SampleRange(origin + 5000, origin + 38000);
        var relative = new SampleRange(5000, 38000);
        SetSelectionFrames(raw, selection.StartFrame, selection.EndFrame);
        LoopToggle.IsChecked = true;
        var summed = SumStemSignalsForCheck(original[1], expected, original[1], original[2], original[3]);
        var bytes = LoopTestPcm(new SamplerRender(summed, relative));
        await StartPreview();
        var mix = RequireLoopPlayer(player);
        RequireLoopFixture(mix.Advance(2 * relative.FrameCount).SequenceEqual(bytes.Concat(bytes)),
            "Rearranged lanes lost alignment in the user-selected loop.");
        StopPreview();
        var saved = Path.Combine(folder, "arranged-mix.wav");
        await WriteSelectionWav(raw, saved);
        RequireLoopFixture(SamplerFileDropCheck.Matches(CreateFileDrop(saved), summed, relative) &&
            SamplerFileDropCheck.Matches(PrepareSelectionDrag(raw, "arranged.wav"), summed, relative),
            "Mix export did not match one pass through the edited loop.");
        SetStemSolo(SamplerStem.Vocals, true);
        SetStemGate(SamplerStem.Vocals, new StemGateSettings(true, -24));
        PreviewSpeed.Value = 1.25;
        var gated = StemDsp.RenderStem(expected, relative, 1.25, vocal.Gate);
        await StartPreview();
        RequireLoopFixture(RequireLoopPlayer(player).Advance(gated.Range.FrameCount).SequenceEqual(LoopTestPcm(gated)),
            "Soloed preview lost edit timing, speed or gate.");
        StopPreview();
        var path = Path.Combine(folder, "arranged-vocal.wav");
        await WriteStemLaneWav(SamplerStem.Vocals, path);
        var drop = await PrepareStemLaneDrag(SamplerStem.Vocals, "arranged-vocal-drop.wav");
        RequireLoopFixture(SamplerFileDropCheck.Matches(CreateFileDrop(path), gated.Wave, gated.Range) &&
            SamplerFileDropCheck.Matches(drop, gated.Wave, gated.Range), "Individual stem WAV does not match preview.");
        SetStemMuted(SamplerStem.Vocals, true);
        RequireLoopFixture(group.Solo == null && vocal.Muted, "Mute did not cancel Solo.");
        PreviewSpeed.Value = 1;
        await StartPreview();
        var unaffected = SumStemSignalsForCheck(original[1], original[1], original[2], original[3]);
        RequireLoopFixture(RequireLoopPlayer(player).Advance(relative.FrameCount)
            .SequenceEqual(LoopTestPcm(new SamplerRender(unaffected, relative))), "Muted moved lane leaked audio.");
        StopPreview();
        SetStemMuted(SamplerStem.Vocals, false);
        PlaceCue(.44);
        await Dispatcher.InvokeAsync(UpdateLayout, System.Windows.Threading.DispatcherPriority.ApplicationIdle);
        CaptureSamplerReview();
        return new { cut, shift, sameDuration = true, untouchedLanes = 3, canceledDrag = true, undoRedo = true,
            loopFrames = relative.FrameCount, repeatedPcmExact = true, overlapAndSilence = true, mixAndStemDrops = true };
    }
}
