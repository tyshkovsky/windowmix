using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using NAudio.Wave;

namespace WindowMix;

public partial class SamplerView
{
    private async Task<object> CheckGateAndLaneLayout(SamplerHost host, string folder)
    {
        const int rate = 44100;
        const int frames = 3 * rate;
        var waves = StemOrder.ToDictionary(stem => stem, _ => new byte[frames * 4]);
        var mix = new byte[frames * 4];
        for (var index = 0; index < frames; index++)
        {
            var seconds = index / (double)rate;
            var amplitude = seconds is < .60 or > 2.15 ? .27 : .006;
            var voice = amplitude * Math.Sin(Math.Tau * 367 * seconds);
            var drums = .04 * Math.Sin(Math.Tau * 153 * seconds);
            var bass = .05 * Math.Sin(Math.Tau * 71 * seconds);
            var other = .04 * Math.Sin(Math.Tau * 551 * seconds);
            WriteStemFixtureFrame(waves[SamplerStem.Vocals], index, voice, voice * .8);
            WriteStemFixtureFrame(waves[SamplerStem.Drums], index, drums, drums);
            WriteStemFixtureFrame(waves[SamplerStem.Bass], index, bass, bass);
            WriteStemFixtureFrame(waves[SamplerStem.Other], index, other, other);
            WriteStemFixtureFrame(mix, index, voice + drums + bass + other, voice * .8 + drums + bass + other);
        }
        var take = new SampleWave(mix);
        var stems = waves.ToDictionary(entry => entry.Key, entry => new SampleWave(entry.Value));
        var set = await Task.Run(() => CollectStems(take, take.FullRange, stems, CancellationToken.None));
        CommitCompletedTake(take, take.GetEnvelope(640), SampleCaptureSource.Mix, isGrab: false);
        CacheStemTake(take, set);
        ShowGroup(set);
        PreviewSpeed.Value = 1;

        var docked = Window.GetWindow(this);
        RequireStemCheck(!host.IsPoppedOut && docked is not null, "The gate test must start docked.");
        docked!.Height = 425;
        docked.UpdateLayout();
        var dockedRows = await CheckFixedGateLanes(take);
        try
        {
            host.PopOut();
            RequireStemCheck(host.IsPoppedOut && Window.GetWindow(this) is { } floating && floating != docked,
                "The gate test did not open the floating Sampler.");
            var floatingRows = await CheckFixedGateLanes(take);
            var gate = await CheckGateReduction(take, stems[SamplerStem.Vocals], folder);
            return new { dockedRows, floatingRows, gate };
        }
        finally
        {
            testDropTarget = null;
            StopPreview();
            host.Dock();
        }
    }

    private void CaptureSamplerReview()
    {
        var bitmap = new System.Windows.Media.Imaging.RenderTargetBitmap((int)ActualWidth, (int)ActualHeight,
            96, 96, System.Windows.Media.PixelFormats.Pbgra32);
        bitmap.Render(this);
        var png = new System.Windows.Media.Imaging.PngBitmapEncoder();
        png.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(bitmap));
        using var file = File.Create(Path.Combine(dragFolder, Tag is "Docked" ? "sampler-docked.png" : "sampler-floating.png"));
        png.Save(file);
    }

    private async Task<int> CheckFixedGateLanes(SampleWave take)
    {
        var selection = new SampleRange(take.SampleRate / 5, take.FrameCount - take.SampleRate / 7);
        SetSelectionFrames(take, selection.StartFrame, selection.EndFrame);
        await StartPreview();
        var player = output as StemTestPreviewDevice ?? throw new InvalidOperationException("The gate layout test requires silent stem preview.");
        try
        {
            player.Advance(take.SampleRate / 4);
            RefreshPreviewPosition();
            UpdateLayout();
            var initial = StemOrder.Select(stem => GateLaneBounds(stemLanes[stem])).ToArray();
            RequireStemCheck(initial.All(bounds => bounds.Row.Width >= 100 && bounds.Wave.Width >= 100 && bounds.Wave.Height > 0),
                "One or more stem waveforms did not have usable bounds.");
            var playhead = Waveform.PreviewPosition;
            var inTime = StartTime.Text;
            var outTime = EndTime.Text;
            RequireStemCheck(playhead is > 0, "The shared playhead did not start in the gate layout test.");

            var vocals = stemLanes[SamplerStem.Vocals];
            ClickStemButton(vocals.Mute);
            AssertStable(singleMuted: true);
            CaptureSamplerReview();
            foreach (var stem in StemOrder.Where(stem => stem != SamplerStem.Vocals))
                ClickStemButton(stemLanes[stem].Mute);
            AssertStable(allMuted: true);

            var restore = AllStemsMutedPanel.Children.OfType<Button>().Single();
            ClickStemButton(restore);
            AssertStable();
            RequireStemCheck(stemLanes.Values.All(lane => lane.Waveform.Opacity == 1 && Equals(lane.Mute.Content, "Mute")),
                "Restoring muted stems did not restore their regular appearance and controls.");

            var drums = stemLanes[SamplerStem.Drums];
            ClickStemButton(vocals.Mute);
            ClickStemButton(drums.Solo);
            AssertStable(singleMuted: true);
            CaptureSamplerReview();
            RequireStemCheck(CurrentStemSet?.Solo == SamplerStem.Drums && drums.Waveform.Opacity == 1,
                "Solo no longer isolates the chosen visible lane.");
            ClickStemButton(drums.Solo);
            ClickStemButton(vocals.Mute);
            AssertStable();
            RequireStemCheck(vocals.Waveform.Opacity == 1 && Equals(vocals.Mute.Content, "Mute"),
                "Unmute did not restore the individual waveform.");
            return initial.Length;

            void AssertStable(bool singleMuted = false, bool allMuted = false)
            {
                UpdateLayout();
                var current = StemOrder.Select(stem => GateLaneBounds(stemLanes[stem])).ToArray();
                RequireStemCheck(current.AsSpan().SequenceEqual(initial) && StemLaneScroll.IsVisible &&
                    stemLanes.Values.All(lane => lane.Row.IsVisible && lane.Waveform.IsVisible && lane.Mute.IsVisible &&
                        lane.Mute.IsEnabled && lane.Solo.IsVisible && lane.Gate.IsVisible && lane.Save.IsVisible),
                    "Mute or Solo moved a waveform or removed a lane control.");
                RequireStemCheck(AllStemsMutedPanel.IsVisible == allMuted &&
                    (!singleMuted || vocals.Waveform.Opacity is > 0 and < 1 && Equals(vocals.Mute.Content, "Unmute")) &&
                    (!allMuted || stemLanes.Values.All(lane => lane.Waveform.Opacity is > 0 and < 1)),
                    "Muted lanes should stay visible and faded, including when every lane is muted.");
                RequireStemCheck(ReferenceEquals(output, player) && player.IsPlaying && Selection(take) == selection &&
                    StartTime.Text == inTime && EndTime.Text == outTime &&
                    playhead is { } time && stemLanes.Values.All(lane =>
                        lane.Waveform.PreviewPosition is { } position && Math.Abs(position - time) < 1e-8),
                    "Changing the routing moved the trim or shared playhead.");
            }
        }
        finally { StopPreview(); }
    }

    private (Rect Row, Rect Wave) GateLaneBounds(StemLane lane) =>
        (new Rect(lane.Row.TranslatePoint(new Point(), StemLaneRows), lane.Row.RenderSize),
            new Rect(lane.Waveform.TranslatePoint(new Point(), StemLaneRows), lane.Waveform.RenderSize));

    private async Task<object> CheckGateReduction(SampleWave take, SampleWave voice, string folder)
    {
        var lane = stemLanes[SamplerStem.Vocals];
        var index = Array.IndexOf(StemOrder, SamplerStem.Vocals);
        var rate = take.SampleRate;
        var quiet = new SampleRange(rate * 3 / 2, rate * 17 / 10);
        var loud = new SampleRange(rate * 26 / 10, rate * 28 / 10);
        SetSelectionFrames(take, 0, take.FrameCount);
        ResetCue();
        ClickStemButton(lane.Solo);
        lane.Threshold.Value = -24;
        lane.Gate.IsChecked = false;
        RequireStemCheck(lane.Reduction.Text == "Off", "Turning the gate off did not update its readout.");
        var off = await ReadWholeGatePreview();
        RequireStemMixMatches(off, voice, 0, "Gate off did not preview the original vocal PCM.");
        var savedOff = await CheckGateExport(lane, folder, "gate-off", new SamplerRender(voice, voice.FullRange));

        await StartPreview();
        var live = output as StemTestPreviewDevice ?? throw new InvalidOperationException("Silent gate preview did not start.");
        live.Advance(rate / 2);
        lane.Gate.IsChecked = true;
        var liveQuiet = ReadWindow(live, quiet);
        RefreshPreviewPosition();
        await WaitForCondition(() => CurrentGateReductionDb(index) > 8 && lane.Reduction.Text.Contains("dB", StringComparison.Ordinal));
        var quietReadout = lane.Reduction.Text;
        var quietMeterDb = CurrentGateReductionDb(index);
        var liveLoud = ReadWindow(live, loud);
        RefreshPreviewPosition();
        await WaitForCondition(() => CurrentGateReductionDb(index) < 1 && lane.Reduction.Text == "Open");
        var loudReadout = lane.Reduction.Text;
        RequireStemCheck(ReferenceEquals(output, live) && !live.Disposed && live.IsPlaying,
            "Enabling the gate recreated or stopped the running preview.");
        StopPreview();
        RequireStemCheck(lane.Reduction.Text == "Ready", "The enabled gate did not show Ready after preview stopped.");

        var restarted = await ReadWholeGatePreview();
        var expected = await Task.Run(() => StemDsp.RenderStem(voice, voice.FullRange, 1, new StemGateSettings(true, -24)));
        RequireStemMixMatches(restarted, expected.Wave, 0, "Restarted gated preview used different PCM from the individual WAV.");
        var savedOn = await CheckGateExport(lane, folder, "gate-on", expected);

        var quietBefore = MeasureStemRms(voice, quiet);
        var loudBefore = MeasureStemRms(voice, loud);
        var liveQuietDb = GateChangeDb(MeasureStemRms(liveQuiet), quietBefore);
        var liveLoudDb = GateChangeDb(MeasureStemRms(liveLoud), loudBefore);
        var restartedQuietDb = CompareWindow(restarted, quiet);
        var restartedLoudDb = CompareWindow(restarted, loud);
        var savedQuietDb = CompareWindow(savedOn.Saved, quiet, savedOff.Saved);
        var savedLoudDb = CompareWindow(savedOn.Saved, loud, savedOff.Saved);
        var draggedQuietDb = CompareWindow(savedOn.Dragged, quiet, savedOff.Dragged);
        var draggedLoudDb = CompareWindow(savedOn.Dragged, loud, savedOff.Dragged);
        RequireStemCheck(new[] { liveQuietDb, restartedQuietDb, savedQuietDb, draggedQuietDb }.All(db => db is >= -12.3 and <= -8) &&
            new[] { liveLoudDb, restartedLoudDb, savedLoudDb, draggedLoudDb }.All(db => Math.Abs(db) < 1),
            "At a −24 dB threshold the gate should reduce the quiet gap and preserve loud audio in preview, Save and Drag.");
        return new
        {
            thresholdDb = -24, quietReadout, loudReadout, quietMeterDb, liveQuietDb, liveLoudDb,
            restartedQuietDb, restartedLoudDb, savedQuietDb, savedLoudDb, draggedQuietDb, draggedLoudDb
        };

        async Task<short[]> ReadWholeGatePreview()
        {
            await StartPreview();
            var player = output as StemTestPreviewDevice ?? throw new InvalidOperationException("Silent gate preview did not start.");
            var result = player.Advance(take.FrameCount);
            StopPreview();
            return result;
        }

        short[] ReadWindow(StemTestPreviewDevice player, SampleRange range)
        {
            var skip = range.StartFrame - (int)player.PositionFrames;
            if (skip > 0) player.Advance(skip);
            return player.Advance(range.FrameCount);
        }

        double CompareWindow(short[] after, SampleRange range, short[]? before = null)
        {
            var start = range.StartFrame * voice.Channels;
            var end = range.EndFrame * voice.Channels;
            var previous = before is null ? MeasureStemRms(voice, range) : MeasureStemRms(before[start..end]);
            return GateChangeDb(MeasureStemRms(after[start..end]), previous);
        }
    }

    private async Task<(short[] Saved, short[] Dragged)> CheckGateExport(
        StemLane lane, string folder, string name, SamplerRender expected)
    {
        var file = Path.Combine(folder, name + ".wav");
        await WriteStemLaneWav(SamplerStem.Vocals, file);
        var waveform = lane.Waveform;
        DataObject? data = null;
        testDropTarget = (source, drop) =>
        {
            if (ReferenceEquals(source, waveform)) data = drop;
            return DragDropEffects.Copy;
        };
        try
        {
            UpdateLayout();
            var center = new Point(waveform.ActualWidth * .5, waveform.ActualHeight * .5);
            RequireStemCheck(waveform.BeginPointerGesture(center, ModifierKeys.None), "The vocal lane did not accept direct drag.");
            waveform.MovePointerGesture(new Point(center.X, waveform.ActualHeight + SystemParameters.MinimumVerticalDragDistance + 8),
                true, ModifierKeys.None);
            await WaitForCondition(() => data is not null);
            RequireStemCheck(data is not null && SamplerFileDropCheck.Matches(data, expected.Wave, expected.Range) &&
                SamplerFileDropCheck.Matches(CreateFileDrop(file), expected.Wave, expected.Range),
                "The saved vocal WAV or direct native file payload did not match the gate output.");
            if (data?.GetData(DataFormats.FileDrop) is not string[] { Length: 1 } paths)
                throw new InvalidOperationException("The gated file drop did not contain exactly one path.");
            return (ReadGateWav(file), ReadGateWav(paths[0]));
        }
        finally { testDropTarget = null; }
    }

    private static double GateChangeDb(double after, double before) => 20 * Math.Log10(after / before);

    private static short[] ReadGateWav(string path)
    {
        using var wav = new WaveFileReader(path);
        var buffer = new byte[checked((int)wav.Length)];
        wav.ReadExactly(buffer);
        var samples = new short[buffer.Length / sizeof(short)];
        Buffer.BlockCopy(buffer, 0, samples, 0, buffer.Length);
        return samples;
    }
}
