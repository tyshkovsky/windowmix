using System.Buffers.Binary;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using NAudio.Wave;

namespace WindowMix;

public partial class SamplerView
{
    private async Task<object> CheckStemMixerWorkflow(string folder, StemFixture fixture,
        IReadOnlyDictionary<SamplerStem, SampleWave> stems, Func<StemTestPreviewDevice?> getPlayback)
    {
        ClickStemButton(ViewStemMixButton);
        RequireStemCheck(StemMixerActive && StemLanesFrame.Visibility == Visibility.Visible &&
            ReferenceEquals(sample, fixture.Mix), "Opening the stem mixer did not retain the original take.");
        var inset = fixture.Mix.SampleRate / 5;
        var selection = new SampleRange(fixture.Slice.StartFrame + inset, fixture.Slice.EndFrame - inset);
        var relative = new SampleRange(inset, fixture.Slice.FrameCount - inset);
        RestoreStemLanes();
        UpdateLayout();
        var waveform = stemLanes[SamplerStem.Vocals].Waveform;
        var startX = waveform.ActualWidth * relative.StartFrame / fixture.Slice.FrameCount;
        var endX = waveform.ActualWidth * relative.EndFrame / fixture.Slice.FrameCount;
        var gesture = waveform.GetGesture(startX, ModifierKeys.Shift);
        RequireStemCheck(gesture == SampleWaveform.Gesture.Select, "The stem waveform did not accept a new selection.");
        waveform.ApplySelectionGesture(gesture, startX, endX);
        RequireStemCheck(Selection(fixture.Mix) == selection,
            "The stem waveform did not apply its range relative to the original split.");

        var all = await Task.Run(() => SumStemSignalsForCheck(stems[SamplerStem.Bass], stems.Values.ToArray()));
        var noDrums = await Task.Run(() => SumStemSignalsForCheck(stems[SamplerStem.Bass],
            stems.Where(entry => entry.Key != SamplerStem.Drums).Select(entry => entry.Value).ToArray()));
        PreviewSpeed.Value = 1;
        await StartPreview();
        var player = getPlayback() ?? throw new InvalidOperationException("The stem transport did not create its streaming source.");
        RequireStemCheck(player.IsPlaying && player.Source.FrameCount == relative.FrameCount,
            "The stem transport did not play the shared selection.");
        VerifyStemTransportBlock(player, all, relative.StartFrame, "The all-stems playback was not the sum of the selected tracks.");
        RefreshPreviewPosition();
        var beforeMute = Waveform.PreviewPosition;
        RequireStemCheck(beforeMute is > 0, "The shared stem playhead did not advance.");

        ClickStemButton(stemLanes[SamplerStem.Drums].Mute);
        RequireStemCheck(stemLanes[SamplerStem.Drums].Row.Visibility == Visibility.Visible &&
            stemLanes[SamplerStem.Drums].Waveform.Opacity < 1 &&
            stemLanes[SamplerStem.Drums].Mute.IsEnabled && stemLanes[SamplerStem.Drums].Mute.IsVisible,
            "Muting a stem should fade its waveform while leaving its control reachable.");
        RequireStemTransportRetained(player, getPlayback, fixture.Mix, selection, beforeMute);
        VerifyStemTransportBlock(player, noDrums, relative.StartFrame, "Mute did not remove the drums from live playback.");

        ClickStemButton(stemLanes[SamplerStem.Bass].Solo);
        VerifyStemTransportBlock(player, stems[SamplerStem.Bass], relative.StartFrame, "Bass Solo did not isolate the bass.");
        ClickStemButton(stemLanes[SamplerStem.Vocals].Solo);
        RequireStemCheck(CurrentStemSet?.Solo == SamplerStem.Vocals &&
            Equals(stemLanes[SamplerStem.Vocals].Solo.Content, "Unsolo") &&
            Equals(stemLanes[SamplerStem.Bass].Solo.Content, "Solo"), "Solo should be exclusive.");
        VerifyStemTransportBlock(player, stems[SamplerStem.Vocals], relative.StartFrame, "Vocal Solo did not replace the bass solo.");
        ClickStemButton(stemLanes[SamplerStem.Vocals].Solo);
        VerifyStemTransportBlock(player, noDrums, relative.StartFrame, "Leaving Solo did not restore the muted set.");

        RefreshPreviewPosition();
        var beforeAllMuted = Waveform.PreviewPosition;
        foreach (var stem in StemOrder.Where(stem => stem != SamplerStem.Drums)) ClickStemButton(stemLanes[stem].Mute);
        RequireStemCheck(AllStemsMutedPanel.Visibility == Visibility.Visible &&
            stemLanes.Values.All(lane => lane.Row.Visibility == Visibility.Visible && lane.Waveform.Opacity < 1), "All-muted view must retain faded waveforms.");
        RequireStemTransportRetained(player, getPlayback, fixture.Mix, selection, beforeAllMuted);
        player.Advance(512); // Let the provider's 5 ms route fade settle.
        RequireStemCheck(player.Advance(1024).All(value => value == 0), "All-muted playback was not digital silence.");
        ClickStemButton(stemLanes[SamplerStem.Bass].Mute);
        RequireStemCheck(AllStemsMutedPanel.Visibility != Visibility.Visible &&
            stemLanes[SamplerStem.Bass].Row.Visibility == Visibility.Visible, "Unmute did not restore the bass waveform.");
        VerifyStemTransportBlock(player, stems[SamplerStem.Bass], relative.StartFrame, "Unmute did not recover bass audio.");
        ClickStemButton(stemLanes[SamplerStem.Bass].Mute);
        ClickStemButton(AllStemsMutedPanel.Children.OfType<Button>().Single());
        RequireStemCheck(stemLanes.Values.All(lane => lane.Row.Visibility == Visibility.Visible) &&
            AllStemsMutedPanel.Visibility != Visibility.Visible, "Restore did not bring the four lanes back.");
        VerifyStemTransportBlock(player, all, relative.StartFrame, "Restore did not resume the four-stem mix.");
        RequireStemCheck(ReferenceEquals(getPlayback(), player) && !player.Disposed && Selection(fixture.Mix) == selection,
            "Mute, Solo, and Restore recreated the player or moved the shared marks.");
        StopPreview();

        var mixFile = await CheckStemExport(folder, fixture.Mix, new SamplerRender(all, relative), "stem-mix");
        var gateTest = await CheckLiveStemGate(fixture.Mix, selection, relative, stems[SamplerStem.Other], getPlayback);
        var paths = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var (stem, wave) in stems)
        {
            var speed = stem == SamplerStem.Vocals ? 1.25 : 1;
            PreviewSpeed.Value = speed;
            var gate = stem == SamplerStem.Other ? gateTest.Settings : new StemGateSettings(false);
            var expected = await Task.Run(() => StemDsp.RenderStem(wave, relative, speed, gate, CancellationToken.None));
            RequireStemCheck(expected.Range.FrameCount == (int)Math.Round(relative.FrameCount / speed, MidpointRounding.AwayFromZero),
                $"{stem} at {speed}× did not retain its selected duration.");
            if (stem == SamplerStem.Vocals)
            {
                ClickStemButton(stemLanes[stem].Solo);
                await StartPreview();
                var pitched = getPlayback() ?? throw new InvalidOperationException("The pitched vocal transport did not start.");
                RequireStemCheck(pitched.Source.FrameCount == expected.Range.FrameCount,
                    "The pitched vocal preview and export had different durations.");
                RequireStemMixMatches(pitched.Advance(4096), expected.Wave, expected.Range.StartFrame,
                    "The 1.25× vocal preview did not match the individual export.");
                StopPreview();
                ClickStemButton(stemLanes[stem].Solo);
            }
            var file = Path.Combine(folder, stem.ToString() + ".wav");
            await WriteStemLaneWav(stem, file);
            var data = await PrepareStemLaneDrag(stem, "Stem scratch selection.wav");
            RequireStemCheck(SamplerFileDropCheck.Matches(CreateFileDrop(file), expected.Wave, expected.Range) &&
                SamplerFileDropCheck.Matches(data, expected.Wave, expected.Range),
                $"{stem} save or file drag did not match that lane's selection, speed, and gate.");
            paths.Add(stem.ToString(), file);
        }

        return new
        {
            selectedFrames = relative.FrameCount, multiStemPlayback = true, mutedPlaybackWasSilent = true,
            exclusiveSolo = true, restoredAll = true, previewWasContinuous = true, perStemSpeed = 1.25,
            gateThresholdDb = gateTest.Settings.ThresholdDb, gateTest.DuringPlaybackRmsRatio,
            gateTest.SettledRmsRatio, mixFile, perStemFiles = paths
        };
    }

    private async Task<(StemGateSettings Settings, double DuringPlaybackRmsRatio, double SettledRmsRatio)> CheckLiveStemGate(
        SampleWave original, SampleRange selection, SampleRange relative, SampleWave stem, Func<StemTestPreviewDevice?> getPlayback)
    {
        var settings = new StemGateSettings(true, StemGateSettings.MaximumThresholdDb);
        var lane = stemLanes[SamplerStem.Other];
        ClickStemButton(lane.Solo);
        lane.Gate.IsChecked = false;
        await StartPreview();
        var player = getPlayback() ?? throw new InvalidOperationException("The Other stem did not start.");
        VerifyStemTransportBlock(player, stem, relative.StartFrame, "Gate off should play the original stem samples.");
        RefreshPreviewPosition();
        var beforeGate = Waveform.PreviewPosition;
        lane.Threshold.Value = settings.ThresholdDb;
        lane.Gate.IsChecked = true;
        RequireStemTransportRetained(player, getPlayback, original, selection, beforeGate);
        player.Advance(original.SampleRate / 2);
        var blockStart = relative.StartFrame + (int)player.PositionFrames;
        var gatedBlock = player.Advance(original.SampleRate / 10);
        var rawRange = new SampleRange(blockStart, blockStart + gatedBlock.Length / stem.Channels);
        var liveRatio = MeasureStemRms(gatedBlock) / MeasureStemRms(stem, rawRange);
        RequireStemCheck(liveRatio is > 0 and < .8, $"Live Gate should attenuate a quiet stem gently. Measured ratio {liveRatio:F3}.");
        StopPreview();

        // A new playback using settled controls and an exported lane must use
        // the same detector, speed, and region from the first rendered frame.
        var expected = await Task.Run(() => StemDsp.RenderStem(stem, relative, 1, settings, CancellationToken.None));
        await StartPreview();
        var steady = getPlayback() ?? throw new InvalidOperationException("The steady gated preview did not start.");
        var head = steady.Advance(4096);
        RequireStemMixMatches(head, expected.Wave, expected.Range.StartFrame, "The new gate preview did not match the offline export signal.");
        StopPreview();
        var settledRatio = MeasureStemRms(expected.Wave, expected.Range) / MeasureStemRms(stem, relative);
        RequireStemCheck(settledRatio is > 0 and < .8, $"The saved gate did not gently attenuate quiet audio ({settledRatio:F3}).");
        return (settings, liveRatio, settledRatio);
    }

    private void RequireStemTransportRetained(StemTestPreviewDevice player, Func<StemTestPreviewDevice?> getPlayback,
        SampleWave original, SampleRange selection, double? previous)
    {
        RefreshPreviewPosition();
        var stemRange = CurrentStemSet!.OriginalRange;
        var expectedLanePosition = (previous.GetValueOrDefault() * original.FrameCount - stemRange.StartFrame) / stemRange.FrameCount;
        RequireStemCheck(ReferenceEquals(getPlayback(), player) && player.IsPlaying && !player.Disposed &&
            Selection(original) == selection && previous is not null && Waveform.PreviewPosition == previous &&
            stemLanes.Values.All(lane => lane.Waveform.PreviewPosition is { } position &&
                Math.Abs(position - expectedLanePosition) < 1e-8),
            "A stem edit moved the selection, moved the playhead, or recreated the running device.");
    }

    private static void ClickStemButton(Button button) => button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

    private static void VerifyStemTransportBlock(StemTestPreviewDevice player, SampleWave expected, int relativeStart, string detail)
    {
        player.Advance(512);
        var frame = relativeStart + (int)player.PositionFrames;
        RequireStemMixMatches(player.Advance(1024), expected, frame, detail);
    }

    private static SampleWave SumStemSignalsForCheck(SampleWave timing, params SampleWave[] enabled)
    {
        var frames = timing.FrameCount;
        var bytes = new byte[checked(frames * timing.Channels * sizeof(short))];
        var signals = enabled.Select(wave => ReadStemSamples(wave, wave.FullRange)).ToArray();
        for (var index = 0; index < frames * timing.Channels; index++)
        {
            var sum = 0;
            foreach (var signal in signals) sum += signal[index];
            var sampleValue = (short)Math.Clamp(sum, short.MinValue, short.MaxValue);
            BinaryPrimitives.WriteInt16LittleEndian(bytes.AsSpan(index * sizeof(short)), sampleValue);
        }
        return new SampleWave(bytes, timing.SampleRate, timing.Channels);
    }

    private static double MeasureStemRms(SampleWave wave, SampleRange range) => MeasureStemRms(ReadStemSamples(wave, range));

    private static double MeasureStemRms(short[] samples)
    {
        double energy = 0;
        foreach (var value in samples)
        {
            var normalized = value / 32768d;
            energy += normalized * normalized;
        }
        return Math.Sqrt(energy / samples.Length);
    }

    private static void RequireStemMixMatches(short[] actual, SampleWave expected, int startFrame, string detail)
    {
        var frames = actual.Length / expected.Channels;
        var reference = ReadStemSamples(expected, new SampleRange(startFrame, startFrame + frames));
        RequireStemCheck(actual.AsSpan().SequenceEqual(reference), detail);
    }

    private sealed class StemTestPreviewDevice(StemMixSource source) : ISamplerPreview
    {
        public event EventHandler<StoppedEventArgs>? PlaybackStopped;
        public double PositionFrames { get; private set; }
        public bool IsPlaying { get; private set; }
        public bool Disposed { get; private set; }
        public StemMixSource Source { get; } = source;

        public void Play() => IsPlaying = true;

        public short[] Advance(int requestedFrames)
        {
            RequireStemCheck(IsPlaying, "The silent stem preview was not running.");
            var bytes = new byte[requestedFrames * Source.WaveFormat.BlockAlign];
            var received = Source.Read(bytes, 0, bytes.Length);
            PositionFrames += received / Source.WaveFormat.BlockAlign;
            if (received < bytes.Length)
            {
                IsPlaying = false;
                PlaybackStopped?.Invoke(this, new StoppedEventArgs(null));
            }
            var samples = new short[received / sizeof(short)];
            for (var index = 0; index < samples.Length; index++)
                samples[index] = BinaryPrimitives.ReadInt16LittleEndian(bytes.AsSpan(index * sizeof(short)));
            return samples;
        }

        public void Dispose()
        {
            IsPlaying = false;
            Disposed = true;
            Source.Dispose();
        }
    }
}
