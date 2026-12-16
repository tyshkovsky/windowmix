using System.Buffers.Binary;
using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;

namespace WindowMix;

public partial class SamplerView
{
    private static readonly int[] StemBassNotes = [33, 29, 36, 31];
    private static readonly int[] StemHarmonyNotes = [57, 53, 60, 55];

    internal static void RunStemSelfTest(Application app)
    {
        var folder = Directory.CreateDirectory(Path.Combine(AppContext.BaseDirectory, "test-profiles", "stem-fixtures")).FullName;
        var library = Directory.CreateDirectory(Path.Combine(folder, "exports")).FullName;
        SilentPreview? playback = null;
        StemTestPreviewDevice? stemPlayback = null;
        var sampler = new SamplerView((_, token) => SampleCapture.StartSilentSelfTestAsync(token), library,
            rendered => playback = new SilentPreview(rendered), source => stemPlayback = new StemTestPreviewDevice(source));
        var window = new Window
        {
            Title = "WindowMix — Stem self-test",
            Width = 680,
            Height = 640,
            Content = sampler
        };
        window.Loaded += async (_, _) =>
        {
            var passed = false;
            object report;
            try
            {
                report = await sampler.CheckStemWorkflow(folder, () => playback, () => stemPlayback);
                passed = true;
            }
            catch (Exception ex)
            {
                report = new { passed, error = ex.ToString(), samplerStatus = sampler.SamplerStatus.Text, stemStatus = sampler.StemStatus.Text };
            }
            File.WriteAllText(Path.Combine(AppContext.BaseDirectory, "stem-self-test.json"),
                JsonSerializer.Serialize(report, new JsonSerializerOptions { WriteIndented = true }));
            sampler.Dispose();
            app.Shutdown(passed ? 0 : 1);
        };
        window.Show();
    }

    private async Task<object> CheckStemWorkflow(string folder, Func<SilentPreview?> getPlayback,
        Func<StemTestPreviewDevice?> getStemPlayback)
    {
        var fixture = await Task.Run(BuildStemFixture);
        LoadSample(fixture.Mix, await Task.Run(() => fixture.Mix.GetEnvelope(640)), SampleCaptureSource.Mix);
        SetSelectionFrames(fixture.Mix, fixture.Slice.StartFrame, fixture.Slice.EndFrame);
        UpdateButtons();
        await CheckMissingStemRuntime(folder, fixture);
        var cancellationProgress = await CheckStemCancellation(fixture);

        var clock = Stopwatch.StartNew();
        await SplitCurrentSelection().WaitAsync(TimeSpan.FromMinutes(4));
        var elapsed = clock.Elapsed.TotalSeconds;
        var separated = CurrentStemSet ?? throw new InvalidOperationException("The real model did not return selectable stems.");
        RequireStemCheck(separated.OriginalRange == fixture.Slice && separated.Items.Length == StemOrder.Length,
            "The decoded stems did not represent the selected source span.");
        SetStemMixerActive(false);
        RequireStemCheck(ReferenceEquals(sample, fixture.Mix) && Selection(fixture.Mix) == fixture.Slice,
            "The original take or selected range changed during splitting.");
        var original = new SamplerRender(fixture.Mix, fixture.Slice);
        var originalBefore = await CheckStemExport(folder, fixture.Mix, original, "original-before");
        await StartPreview();
        var originalPlayer = getPlayback();
        RequireStemCheck(originalPlayer is { IsPlaying: true } && StemRenderMatches(originalPlayer.Rendered, original),
            "The original preview did not contain exactly the selected take.");
        StopPreview();
        var estimates = StemOrder.Zip(separated.Items).ToDictionary(pair => pair.First, pair => pair.Second.Wave);
        RequireStemCheck(estimates.Values.Distinct(ReferenceEqualityComparer.Instance).Count() == StemOrder.Length &&
            estimates.Values.All(wave => !ReferenceEquals(wave, fixture.Mix) && wave.FrameCount == fixture.Slice.FrameCount &&
                wave.SampleRate == fixture.Mix.SampleRate && wave.Channels == fixture.Mix.Channels),
            "Expected four distinct stems with the selected source duration and format.");
        var mixer = await CheckStemMixerWorkflow(folder, fixture, estimates, getStemPlayback);

        SetStemMixerActive(false);
        RequireStemCheck(ReferenceEquals(sample, fixture.Mix), "Returning from the mixer did not restore the original take.");
        SetSelectionFrames(fixture.Mix, fixture.Slice.StartFrame, fixture.Slice.EndFrame);
        PreviewSpeed.Value = 1;
        var originalAfter = await CheckStemExport(folder, fixture.Mix, original, "original-after");
        RequireStemCheck(File.ReadAllBytes(originalBefore).AsSpan().SequenceEqual(File.ReadAllBytes(originalAfter)),
            "The original WAV changed after cycling through stems.");

        var scores = await Task.Run(() => MeasureStemQuality(fixture, estimates));
        RequireStemCheck(scores.Count == 4 && scores.All(score => score.SiSdrImprovementDb > .5 && score.Rms > .0001),
            "The model did not show measurable separation on every generated reference track. " + JsonSerializer.Serialize(scores));
        var independentSplits = await CheckAdditionalLocalSplits(fixture, separated);
        return new
        {
            passed = true, elapsedSeconds = elapsed,
            fixture = "Procedural musical mixture with a synthetic voiced melody",
            splitRange = new { startFrame = fixture.Slice.StartFrame, endFrame = fixture.Slice.EndFrame },
            sampleRate = fixture.Mix.SampleRate, channels = fixture.Mix.Channels,
            scores, originalPreserved = true, missingRuntimeHandled = true, cancelled = true, cancellationProgress,
            noAudiblePlayback = true, mixer, independentSplits
        };
    }

    private async Task<object> CheckAdditionalLocalSplits(StemFixture fixture, StemTakeSet first)
    {
        var slice = CopySelection(fixture.Mix, fixture.Slice);
        CommitCompletedTake(slice, slice.GetEnvelope(640), SampleCaptureSource.DeckB, false);
        UpdateButtons();
        RequireStemCheck(!StemMixerActive && !HasStemResults && LaneFor(fixture.Mix).Groups.Single() == first,
            "Record New invalidated the earlier split.");
        await SplitCurrentSelection().WaitAsync(TimeSpan.FromMinutes(3));
        var second = CurrentStemSet ?? throw new InvalidOperationException("Second lane failed to split. " + StemStatus.Text);
        RequireStemCheck(!ReferenceEquals(first, second) && second.OriginalRange == slice.FullRange &&
            ReferenceEquals(LaneFor(fixture.Mix).Groups.Single(), first), "The second lane changed the first group.");
        SetStemMixerActive(false);
        var combined = slice.Append(slice, slice.FrameCount * 2);
        CommitContinuedTake(combined, combined.GetEnvelope(640), SampleCaptureSource.DeckA);
        UpdateButtons();
        var tail = Selection(combined);
        RequireStemCheck(tail == new SampleRange(slice.FrameCount, combined.FrameCount), "Split target did not default to the appended range.");
        await SplitCurrentSelection().WaitAsync(TimeSpan.FromMinutes(3));
        var third = CurrentStemSet ?? throw new InvalidOperationException("Append failed to split. " + StemStatus.Text);
        RequireStemCheck(third.OriginalRange == tail && LaneFor(combined).Groups.Count == 2 &&
            ReferenceEquals(LaneFor(combined).Groups[0], second) && ReferenceEquals(LaneFor(fixture.Mix).Groups.Single(), first),
            "An appended-range split replaced an earlier group.");
        SetStemMixerActive(false);
        await SplitCurrentSelection();
        RequireStemCheck(ReferenceEquals(CurrentStemSet, third) && nextGroupId == 3,
            "Revisiting an existing range split it twice.");
        return new { jobs = nextGroupId, independentLanes = 2, appendedRange = tail, retainedGroups = true };
    }

    private async Task CheckMissingStemRuntime(string folder, StemFixture fixture)
    {
        const string variable = "WINDOWMIX_STEMS_HOME";
        var existing = Environment.GetEnvironmentVariable(variable);
        Environment.SetEnvironmentVariable(variable, Path.Combine(folder, "missing-" + Guid.NewGuid().ToString("N")));
        try { await SplitCurrentSelection().WaitAsync(TimeSpan.FromSeconds(10)); }
        finally { Environment.SetEnvironmentVariable(variable, existing); }
        RequireStemCheck(!HasStemResults && StemStatus.Text.Contains("unavailable", StringComparison.OrdinalIgnoreCase) &&
            StemProgress.Visibility != Visibility.Visible && PreviewButton.IsEnabled && SaveButton.IsEnabled &&
            ReferenceEquals(fixture.Mix, sample) && Selection(fixture.Mix) == fixture.Slice,
            "The sampler should leave the original usable and explain that optional stem setup is missing.");
    }

    private async Task<double> CheckStemCancellation(StemFixture fixture)
    {
        var split = SplitCurrentSelection();
        await WaitForCondition(() => StemProgress.Visibility == Visibility.Visible);
        var deadline = Stopwatch.StartNew();
        while (!split.IsCompleted && StemProgress.Value <= 0 && deadline.Elapsed < TimeSpan.FromSeconds(20))
            await Task.Delay(20);
        var progress = StemProgress.Value;
        RequireStemCheck(!split.IsCompleted && progress > 0, "The stem worker did not reach running progress before cancellation.");
        SplitStemsButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        await split.WaitAsync(TimeSpan.FromSeconds(20));
        RequireStemCheck(!HasStemResults && StemProgress.Visibility != Visibility.Visible &&
            StemStatus.Text.Contains("canceled", StringComparison.OrdinalIgnoreCase) &&
            ReferenceEquals(fixture.Mix, sample) && Selection(fixture.Mix) == fixture.Slice,
            "Cancelling changed the selected portion of the original recording.");
        return progress;
    }

    private async Task<string> CheckStemExport(string folder, SampleWave source, SamplerRender expected, string name)
    {
        var path = Path.Combine(folder, name + ".wav");
        await WriteSelectionWav(source, path);
        var drop = PrepareSelectionDrag(source, "Stem scratch selection.wav");
        RequireStemCheck(SamplerFileDropCheck.Matches(CreateFileDrop(path), expected.Wave, expected.Range) &&
            SamplerFileDropCheck.Matches(drop, expected.Wave, expected.Range),
            $"{name} export did not match the selected PCM at the chosen speed.");
        return path;
    }

    private static bool StemRenderMatches(SamplerRender actual, SamplerRender expected) =>
        actual.Wave.SampleRate == expected.Wave.SampleRate && actual.Wave.Channels == expected.Wave.Channels &&
        actual.Range.FrameCount == expected.Range.FrameCount &&
        ReadStemSamples(actual.Wave, actual.Range).AsSpan().SequenceEqual(ReadStemSamples(expected.Wave, expected.Range));

    private static void RequireStemCheck(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }

    private sealed record StemFixture(SampleWave Mix, SampleRange Slice, IReadOnlyDictionary<SamplerStem, SampleWave> References);

    private static StemFixture BuildStemFixture()
    {
        const int rate = 44100;
        const int intro = rate;
        const int duration = rate * 8;
        const int alignment = 2 * sizeof(short);
        var rng = new Random(7126);
        var references = Enum.GetValues<SamplerStem>().ToDictionary(stem => stem, _ => new byte[duration * alignment]);
        var mixture = new byte[(duration + intro * 2) * alignment];
        var sequence = new[] { 57, 60, 64, 62, 60, 64, 67, 64, 69, 67, 64, 62, 60, 62, 64, 57 };
        double previousNoise = 0, vocalPhase = 0;
        for (var index = 0; index < duration; index++)
        {
            var time = index / (double)rate;
            var beat = (int)(time / .5);
            var tick = time % .5;
            var noise = rng.NextDouble() * 2 - 1;
            var highs = noise - previousNoise * .85;
            previousNoise = noise;

            var drum = RenderStemDrums(beat, tick, noise, highs);
            var bass = RenderStemBass(beat, tick);
            var (harmonyLeft, harmonyRight) = RenderStemHarmony(beat, tick);
            var vocal = RenderStemVocal(time, rate, sequence, noise, ref vocalPhase);
            WriteStemFixtureFrame(references[SamplerStem.Drums], index, drum + highs * .012, drum - highs * .012);
            WriteStemFixtureFrame(references[SamplerStem.Bass], index, bass, bass);
            WriteStemFixtureFrame(references[SamplerStem.Other], index, harmonyLeft, harmonyRight);
            WriteStemFixtureFrame(references[SamplerStem.Vocals], index, vocal * .96, vocal);
            WriteStemFixtureFrame(mixture, intro + index, drum + highs * .012 + bass + harmonyLeft + vocal * .96,
                drum - highs * .012 + bass + harmonyRight + vocal);
        }
        for (var index = 0; index < intro; index++)
        {
            var edge = .24 * Math.Sin(Math.Tau * 3150 * index / rate);
            WriteStemFixtureFrame(mixture, index, edge, -edge);
            WriteStemFixtureFrame(mixture, intro + duration + index, -edge, edge);
        }
        return new StemFixture(new SampleWave(mixture), new SampleRange(intro, intro + duration),
            references.ToDictionary(entry => entry.Key, entry => new SampleWave(entry.Value)));
    }

    private static double RenderStemDrums(int beat, double tick, double noise, double highs)
    {
        var kick = beat % 2 == 0 ? .43 * Math.Exp(-24 * tick) *
            Math.Sin(Math.Tau * (53 * tick + 1.65 * (1 - Math.Exp(-40 * tick)))) : 0;
        var snare = beat % 2 == 1 ? .24 * Math.Exp(-27 * tick) *
            (.72 * noise + .28 * Math.Sin(Math.Tau * 172 * tick)) : 0;
        var hat = .12 * highs * Math.Exp(-43 * (tick % .25));
        return kick + snare + hat;
    }

    private static double RenderStemBass(int beat, double tick)
    {
        var note = StemBassNotes[beat / 4 % StemBassNotes.Length] + (beat % 4 == 3 ? 7 : 0);
        var phase = Math.Tau * PitchForStemFixture(note) * tick;
        var attack = Math.Min(1, tick / .012);
        var release = Math.Min(1, (.5 - tick) / .055);
        return .25 * attack * release * Math.Exp(-2.2 * tick) *
            (.74 * Math.Sin(phase) + .17 * Math.Sin(phase * 2) + .09 * Math.Sin(phase * 3 + .2));
    }

    private static (double Left, double Right) RenderStemHarmony(int beat, double tick)
    {
        var chord = beat / 4 % StemHarmonyNotes.Length;
        var root = StemHarmonyNotes[chord];
        var phaseA = Math.Tau * PitchForStemFixture(root) * tick;
        var phaseB = Math.Tau * PitchForStemFixture(root + (chord == 0 ? 3 : 4)) * tick;
        var phaseC = Math.Tau * PitchForStemFixture(root + 7) * tick;
        var attack = Math.Min(1, tick / .008);
        var release = Math.Min(1, (.5 - tick) / .038);
        var energy = .10 * attack * release * Math.Exp(-5 * tick);
        var left = .53 * Math.Sin(phaseA) + .21 * Math.Sin(phaseB) + .32 * Math.Sin(phaseC) + .08 * Math.Sin(3 * phaseA);
        var right = .37 * Math.Sin(phaseA + .31) + .37 * Math.Sin(phaseB + .23) +
            .42 * Math.Sin(phaseC + .27) + .07 * Math.Sin(3 * phaseB);
        return (energy * left, energy * right);
    }

    private static double RenderStemVocal(double time, int rate, int[] sequence, double noise, ref double phase)
    {
        var syllable = (int)(time / .485) % sequence.Length;
        var elapsed = time % .485;
        var pitch = PitchForStemFixture(sequence[syllable]) *
            (1 + .010 * Math.Sin(Math.Tau * 5.3 * time) - .035 * Math.Exp(-20 * elapsed));
        phase = (phase + Math.Tau * pitch / rate) % Math.Tau;
        if (syllable % 4 == 3 && elapsed > .32) return 0;
        var (formant1, formant2) = (syllable % 5) switch
        {
            0 => (720, 1170),
            1 => (480, 1700),
            2 => (340, 2210),
            3 => (520, 960),
            _ => (300, 930)
        };
        double sound = 0;
        for (var harmonic = 1; harmonic <= 15; harmonic++)
        {
            var frequency = pitch * harmonic;
            var resonance = .86 * Resonance(frequency, formant1, 150) +
                .46 * Resonance(frequency, formant2, 220) + .25 * Resonance(frequency, 2770, 410);
            sound += (.26 + resonance) * Math.Sin(harmonic * phase) / Math.Pow(harmonic, .7);
        }
        var envelope = Math.Min(1, elapsed / .045) * Math.Min(1, (.485 - elapsed) / .09);
        return (.13 * sound + .015 * noise) * envelope;
    }

    private static double Resonance(double frequency, double center, double width)
    {
        var distance = (frequency - center) / width;
        return 1 / (1 + distance * distance);
    }

    private static double PitchForStemFixture(int note) => 440 * Math.Pow(2, (note - 69) / 12d);

    private static void WriteStemFixtureFrame(byte[] destination, int frame, double left, double right)
    {
        var index = frame * 4;
        BinaryPrimitives.WriteInt16LittleEndian(destination.AsSpan(index),
            (short)Math.Round(Math.Clamp(left, -1, 1) * short.MaxValue));
        BinaryPrimitives.WriteInt16LittleEndian(destination.AsSpan(index + 2),
            (short)Math.Round(Math.Clamp(right, -1, 1) * short.MaxValue));
    }

    private sealed record StemQualityScore(string Stem, double BaselineSiSdrDb, double StemSiSdrDb,
        double SiSdrImprovementDb, double BaselineCorrelation, double StemCorrelation, double Rms);

    private static List<StemQualityScore> MeasureStemQuality(StemFixture fixture, IReadOnlyDictionary<SamplerStem, SampleWave> stems)
    {
        var mix = ReadStemSamples(fixture.Mix, fixture.Slice);
        var scores = new List<StemQualityScore>();
        var separated = new List<short[]>();
        foreach (var (stem, separatedWave) in stems)
        {
            var reference = fixture.References[stem];
            var expected = ReadStemSamples(reference, reference.FullRange);
            var actual = ReadStemSamples(separatedWave, separatedWave.FullRange);
            foreach (var other in separated)
                RequireStemCheck(CompareStemSignal(actual, other).Correlation < .98, "The model returned duplicate stem signals.");
            separated.Add(actual);
            var baseline = CompareStemSignal(expected, mix);
            var measured = CompareStemSignal(expected, actual);
            scores.Add(new StemQualityScore(stem.ToString(), baseline.SiSdrDb, measured.SiSdrDb,
                measured.SiSdrDb - baseline.SiSdrDb, baseline.Correlation, measured.Correlation, measured.Rms));
        }
        return scores;
    }

    private static short[] ReadStemSamples(SampleWave wave, SampleRange range)
    {
        using var pcm = wave.OpenPcmStream(range);
        var bytes = new byte[checked((int)pcm.Length)];
        pcm.ReadExactly(bytes);
        var samples = new short[bytes.Length / sizeof(short)];
        for (var index = 0; index < samples.Length; index++)
            samples[index] = BinaryPrimitives.ReadInt16LittleEndian(bytes.AsSpan(index * sizeof(short)));
        return samples;
    }

    private static (double SiSdrDb, double Correlation, double Rms) CompareStemSignal(short[] reference, short[] signal)
    {
        RequireStemCheck(reference.Length == signal.Length, "Stem score inputs did not have equal duration.");
        double cross = 0, refEnergy = 0, signalEnergy = 0;
        var refMean = reference.Average(value => (double)value);
        var signalMean = signal.Average(value => (double)value);
        for (var index = 0; index < reference.Length; index++)
        {
            var left = reference[index] - refMean;
            var right = signal[index] - signalMean;
            cross += left * right;
            refEnergy += left * left;
            signalEnergy += right * right;
        }
        var correlation = Math.Abs(cross) / Math.Sqrt(Math.Max(1, refEnergy * signalEnergy));
        var projection = cross * cross / Math.Max(1, refEnergy);
        var error = signalEnergy - projection;
        return (10 * Math.Log10(Math.Max(1, projection) / Math.Max(1, error)), correlation,
            Math.Sqrt(signalEnergy / signal.Length) / 32768);
    }
}
