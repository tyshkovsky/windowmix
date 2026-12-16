using System.Buffers.Binary;
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using NAudio.Wave;

namespace WindowMix;

public partial class SamplerView
{
    internal static void RunLoopTransportSelfTest(Application app)
    {
        var folder = Directory.CreateDirectory(Path.Combine(AppContext.BaseDirectory, "test-profiles", "sampler-loop")).FullName;
        LoopTestPreview? player = null;
        var view = new SamplerView((_, _) => throw new InvalidOperationException("The loop fixture must not start capture."),
            folder, createTransportPreview: source => player = new LoopTestPreview(source));
        var window = new Window { Title = "WindowMix Sampler loop self-test", Width = 740, Height = 680, Content = view };
        window.Loaded += async (_, _) =>
        {
            var passed = false;
            object report;
            try
            {
                var raw = await view.CheckRawLoopTransport(folder, () => player);
                var stems = await view.CheckStemLoopTransport(() => player);
                var clips = await view.CheckClipWorkflow(folder, () => player);
                passed = true;
                report = new { passed, raw, stems, clips, usedAudioDevice = false };
            }
            catch (Exception ex) { report = new { passed, error = ex.ToString(), status = view.SamplerStatus.Text }; }
            try
            {
                File.WriteAllText(Path.Combine(AppContext.BaseDirectory, "sampler-loop-self-test.json"),
                    JsonSerializer.Serialize(report, new JsonSerializerOptions { WriteIndented = true }));
            }
            finally
            {
                view.Dispose();
                app.Shutdown(passed ? 0 : 1);
            }
        };
        window.Show();
    }

    private async Task<object> CheckRawLoopTransport(string folder, Func<LoopTestPreview?> player)
    {
        var take = MakeLoopTestWave(6000, 7);
        var selection = new SampleRange(800, 2400);
        LoadSample(take, take.GetEnvelope(120), SampleCaptureSource.DeckA);
        SetSelectionFrames(take, selection.StartFrame, selection.EndFrame);
        UpdateButtons();
        RequireLoopFixture(LoopToggle.IsChecked != true, "Loop should start off.");

        PreviewSpeed.Value = 2;
        var pitched = SamplerSpeed.Render(take, selection, 2);
        var pitchedPcm = LoopTestPcm(pitched);
        await StartPreview();
        var raw = RequireLoopPlayer(player);
        const int wrapped = 73;
        var firstBlock = raw.Advance(wrapped);
        LoopToggle.IsChecked = true;
        RequireLoopFixture(ReferenceEquals(raw, player()) && firstBlock.Concat(raw.Advance(pitched.Range.FrameCount)).SequenceEqual(
            pitchedPcm.Concat(pitchedPcm.Take(wrapped * pitched.Wave.Channels * sizeof(short)))),
            "Enabling Loop should repeat speed-adjusted PCM through the existing raw player.");
        RefreshPreviewPosition();
        RequirePlayhead(take, selection.StartFrame + wrapped * 2);

        LoopToggle.IsChecked = false;
        RequireLoopFixture(ReferenceEquals(raw, player()) && raw.Playing,
            "Disabling Loop should let the current pass finish with the same player.");
        var tail = raw.Advance(pitched.Range.FrameCount);
        RequireLoopFixture(tail.SequenceEqual(pitchedPcm.Skip(wrapped * take.Channels * sizeof(short))),
            "Disabling Loop should stop at the current pass's Out point.");
        await WaitForCondition(() => raw.Disposed);
        RequirePlayhead(take, selection.EndFrame);

        PreviewSpeed.Value = 1;
        const int inside = 1420;
        PlaceCue(inside / (double)take.FrameCount);
        var insidePlayer = await StartLoopCueForCheck(player);
        RequirePlayhead(take, inside);
        var insidePcm = LoopTestPcm(new SamplerRender(take, new SampleRange(inside, selection.EndFrame)));
        RequireLoopFixture(insidePlayer.Advance(take.FrameCount).SequenceEqual(insidePcm),
            "A cue inside the selection should play precisely from the cue to Out.");
        await WaitForCondition(() => insidePlayer.Disposed);
        RequirePlayhead(take, selection.EndFrame);

        const int before = 350;
        LoopToggle.IsChecked = true;
        RequireLoopFixture(ReferenceEquals(insidePlayer, player()) && !insidePlayer.Playing,
            "Enabling Loop after playback finished should leave transport stopped.");
        PlaceCue(before / (double)take.FrameCount);
        var outsidePlayer = await StartLoopCueForCheck(player);
        RequirePlayhead(take, before);
        var intro = LoopTestPcm(new SamplerRender(take, new SampleRange(before, take.FrameCount)));
        var selected = LoopTestPcm(new SamplerRender(take, selection));
        RequireLoopFixture(outsidePlayer.Advance(take.FrameCount - before + selection.FrameCount + wrapped).SequenceEqual(
            intro.Concat(selected).Concat(selected.Take(wrapped * take.Channels * sizeof(short)))),
            "A cue outside the selection should continue to the audio end, then repeat only the selection.");
        RefreshPreviewPosition();
        RequirePlayhead(take, selection.StartFrame + wrapped);

        var path = Path.Combine(folder, "one-pass.wav");
        await WriteSelectionWav(take, path);
        var drag = PrepareSelectionDrag(take, "one-pass drag.wav");
        RequireLoopFixture(SamplerFileDropCheck.Matches(CreateFileDrop(path), take, selection) &&
            SamplerFileDropCheck.Matches(drag, take, selection), "Save and drag should each export one selected range.");
        TogglePreviewFromKey();
        RequireLoopFixture(outsidePlayer.Disposed && Waveform.PreviewPosition is null,
            "The Space transport route should stop looping and clear the playhead.");
        LoopToggle.IsChecked = false;
        return new { speed = 2, contiguousRepeat = true, liveLoopOn = true, liveLoopOff = true, inside, outside = before, onePassExport = true };
    }

    private async Task<object> CheckStemLoopTransport(Func<LoopTestPreview?> player)
    {
        var take = MakeLoopTestWave(33000, 13);
        var extent = new SampleRange(1000, 31000);
        var selection = new SampleRange(3000, 23000);
        LoadSample(take, take.GetEnvelope(120), SampleCaptureSource.Mix);
        var tracks = Enumerable.Range(1, StemOrder.Length).Select(index => MakeLoopTestWave(extent.FrameCount, index)).ToArray();
        var group = new StemTakeSet(extent, tracks.Select(wave => new StemTrack(wave, wave.GetEnvelope(120))).ToArray());
        CacheStemTake(take, group);
        SetStemMixerActive(true);
        SetSelectionFrames(take, selection.StartFrame, selection.EndFrame);
        UpdateButtons();
        const double speed = 1.25;
        PreviewSpeed.Value = speed;
        LoopToggle.IsChecked = true;
        var plan = CaptureStemMix(take) ?? throw new InvalidOperationException("The stem fixture did not open its mixer.");
        var repeat = plan.Render(selection, speed, CancellationToken.None);
        var repeatPcm = LoopTestPcm(repeat);

        await StartPreview();
        var stemPlayer = RequireLoopPlayer(player);
        RequireLoopFixture(stemPlayer.Advance(repeat.Range.FrameCount * 2).SequenceEqual(repeatPcm.Concat(repeatPcm)),
            "A pitched stem loop should rewind all lanes and repeat the same PCM with no gap.");
        StopPreview();

        const int cue = 25000;
        PlaceCue(cue / (double)take.FrameCount);
        var cuePlayer = await StartLoopCueForCheck(player);
        RequirePlayhead(take, cue);
        var first = plan.Render(new SampleRange(cue, extent.EndFrame), speed, CancellationToken.None);
        const int entered = 200;
        var frameBytes = take.Channels * sizeof(short);
        RequireLoopFixture(cuePlayer.Advance(first.Range.FrameCount + entered).SequenceEqual(
            LoopTestPcm(first).Concat(repeatPcm.Take(entered * frameBytes))),
            "The stem cue should stop at the split's end and continue at the selected loop start.");
        RefreshPreviewPosition();
        RequirePlayhead(take, selection.StartFrame + entered * speed);

        group.Items[0].Gate = new StemGateSettings(true, StemGateSettings.MaximumThresholdDb);
        ApplyStemRouting(group);
        // The repeat provider must receive the original transport's live routing changes.
        cuePlayer.Advance(repeat.Range.FrameCount + 5000);
        RequireLoopFixture(CurrentGateReductionDb(0) > 5 && ReferenceEquals(cuePlayer, player()),
            "The gate should report live reduction after the stem transport moves into the repeat range.");
        StopPreview();
        RequireLoopFixture(CurrentGateReductionDb(0) == 0 && cuePlayer.Disposed,
            "A stopped loop should clear its live gate reading.");
        return new { speed, contiguousRepeat = true, cue, sharedPlayhead = true, liveGate = true };
    }

    private static SampleWave MakeLoopTestWave(int frames, int salt)
    {
        const int channels = 2;
        var data = new byte[frames * channels * sizeof(short)];
        for (var index = 0; index < frames * channels; index++)
            BinaryPrimitives.WriteInt16LittleEndian(data.AsSpan(index * sizeof(short)), (short)((index * 97 + salt * 431) % 701 - 350));
        return new SampleWave(data);
    }

    private static byte[] LoopTestPcm(SamplerRender render)
    {
        using var source = render.Wave.OpenPcmStream(render.Range);
        var bytes = new byte[checked((int)source.Length)];
        source.ReadExactly(bytes);
        return bytes;
    }

    private static LoopTestPreview RequireLoopPlayer(Func<LoopTestPreview?> player) => player() is { Playing: true } current
        ? current : throw new InvalidOperationException("The sampler did not start its device-free preview.");

    private async Task<LoopTestPreview> StartLoopCueForCheck(Func<LoopTestPreview?> player)
    {
        var before = player();
        RequireLoopFixture(FromHereButton.IsEnabled, "Placing a cue should enable Play from here.");
        FromHereButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        await WaitForCondition(() => player() is { Playing: true } next && !ReferenceEquals(before, next));
        return RequireLoopPlayer(player);
    }

    private static void RequireLoopFixture(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }

    private sealed class LoopTestPreview(SamplerPreviewSource source) : ISamplerPreview
    {
        public event EventHandler<StoppedEventArgs>? PlaybackStopped;
        public double PositionFrames { get; private set; }
        internal bool Playing { get; private set; }
        internal bool Disposed { get; private set; }

        public void Play() => Playing = true;

        internal byte[] Advance(int frames)
        {
            RequireLoopFixture(Playing, "The device-free preview must be playing before advancing its cursor.");
            var bytes = new byte[frames * source.WaveFormat.BlockAlign];
            var read = source.Read(bytes, 0, bytes.Length);
            PositionFrames += read / source.WaveFormat.BlockAlign;
            if (read == bytes.Length) return bytes;
            Playing = false;
            PlaybackStopped?.Invoke(this, new StoppedEventArgs(null));
            return bytes.AsSpan(0, read).ToArray();
        }

        public void Dispose()
        {
            Playing = false;
            Disposed = true;
            source.Dispose();
        }
    }
}
