using System.Buffers.Binary;
using System.IO;
using NAudio.Dsp;
using NAudio.Wave;

namespace WindowMix;

internal readonly record struct StemGateSettings(bool Enabled, double ThresholdDb = StemGateSettings.DefaultThresholdDb)
{
    internal const double DefaultThresholdDb = -42;
    internal const double MinimumThresholdDb = -60;
    internal const double MaximumThresholdDb = -24;
    internal static StemGateSettings Default => new(false, DefaultThresholdDb);

    internal float ThresholdPower()
    {
        if (!Enabled) return 0;
        if (!double.IsFinite(ThresholdDb) || ThresholdDb is < MinimumThresholdDb or > MaximumThresholdDb)
            throw new ArgumentOutOfRangeException(nameof(ThresholdDb));
        return (float)Math.Pow(10, ThresholdDb / 10);
    }
}

internal readonly record struct StemLaneSettings(bool Audible, StemGateSettings Gate, double GainDb = 0);

internal static class StemDsp
{
    internal const int BlockFrames = 4096;

    internal static int OutputFrames(int sourceFrames, double speed)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(sourceFrames);
        if (!double.IsFinite(speed) || speed is < SamplerSpeed.Minimum or > SamplerSpeed.Maximum)
            throw new ArgumentOutOfRangeException(nameof(speed));
        return Math.Max(1, checked((int)Math.Round(sourceFrames / speed, MidpointRounding.AwayFromZero)));
    }

    internal static SamplerRender RenderStem(SampleWave take, SampleRange range, double speed, StemGateSettings gate,
        CancellationToken token = default, double gainDb = 0)
    {
        // The established renderer retains the original buffer byte-for-byte at 1×.
        if (!gate.Enabled && gainDb == 0) return SamplerSpeed.Render(take, range, speed, token);
        return RenderMix([take], range, speed, [new StemLaneSettings(true, gate, gainDb)], token);
    }

    internal static SamplerRender RenderMix(IReadOnlyList<SampleWave> tracks, SampleRange range, double speed,
        IReadOnlyList<StemLaneSettings> routing, CancellationToken token = default)
    {
        token.ThrowIfCancellationRequested();
        using var source = new StemMixSource(tracks, range, speed, routing);
        var align = source.WaveFormat.BlockAlign;
        var pcm = new byte[checked(align * source.FrameCount)];
        var position = 0;
        while (position < pcm.Length)
        {
            token.ThrowIfCancellationRequested();
            var read = source.Read(pcm, position, Math.Min(pcm.Length - position, align * BlockFrames));
            if (read == 0) throw new InvalidDataException("A stem ended before its selected range.");
            position += read;
        }
        var wave = new SampleWave(pcm, source.WaveFormat.SampleRate, source.WaveFormat.Channels);
        return new SamplerRender(wave, wave.FullRange);
    }
}

// Each lane is read and rate-converted in fixed blocks. The audio thread owns
// signal history, while the UI can replace one immutable routing snapshot.
internal sealed class StemMixSource : IWaveProvider, IDisposable
{
    private readonly Lane[] lanes;
    private readonly float[] scratch;
    private readonly float[] mixed;
    private RoutingState routing;
    private Routing[] applied;
    private readonly int outputFrames;
    private int remaining;
    private bool disposed;

    internal StemMixSource(IReadOnlyList<SampleWave> tracks, SampleRange commonRange, double speed,
        IReadOnlyList<StemLaneSettings> routing, int outputOffset = 0)
    {
        if (tracks.Count == 0 || tracks.Count > 4)
            throw new ArgumentException("Choose one to four aligned stems.", nameof(tracks));
        var first = tracks[0];
        if (commonRange.StartFrame < 0 || commonRange.EndFrame > first.FrameCount ||
            commonRange.EndFrame <= commonRange.StartFrame)
            throw new ArgumentOutOfRangeException(nameof(commonRange));
        if (tracks.Any(track => track.Channels != first.Channels || track.SampleRate != first.SampleRate ||
            track.FrameCount != first.FrameCount))
            throw new ArgumentException("The selected tracks must have the same format and sample alignment.", nameof(tracks));

        outputFrames = StemDsp.OutputFrames(commonRange.FrameCount, speed);
        if (outputOffset < 0 || outputOffset >= outputFrames)
            throw new ArgumentOutOfRangeException(nameof(outputOffset));
        FrameCount = outputFrames - outputOffset;
        WaveFormat = new WaveFormat(first.SampleRate, SampleWave.BitsPerSample, first.Channels);
        scratch = new float[StemDsp.BlockFrames * first.Channels];
        mixed = new float[scratch.Length];
        applied = CreateRouting(routing, tracks.Count);
        this.routing = new RoutingState(applied);
        lanes = new Lane[tracks.Count];

        // A rate change can resume mid-trim. Warm the rate filter and gate
        // from the preceding second without replaying the complete selection.
        var warmStart = Math.Max(0, outputOffset - first.SampleRate);
        remaining = outputFrames - warmStart;
        try
        {
            for (var index = 0; index < tracks.Count; index++)
                lanes[index] = new Lane(tracks[index], commonRange, speed, warmStart, outputFrames, applied[index]);
            var warmFrames = outputOffset - warmStart;
            while (warmFrames > 0)
            {
                var frames = Math.Min(warmFrames, StemDsp.BlockFrames);
                RenderBlock(frames);
                warmFrames -= frames;
            }
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    public WaveFormat WaveFormat { get; }
    internal int FrameCount { get; }

    internal void SetRouting(IReadOnlyList<StemLaneSettings> settings) =>
        Volatile.Write(ref routing.Settings, CreateRouting(settings, lanes.Length));

    internal void FollowRoutingFrom(StemMixSource source) => routing = source.routing;

    internal double GateReductionDb(int index) => lanes[index].GateReductionDb;

    internal void Rewind()
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        foreach (var lane in lanes) lane.Rewind();
        remaining = outputFrames;
    }

    private static Routing[] CreateRouting(IReadOnlyList<StemLaneSettings> settings, int count)
    {
        if (settings.Count != count) throw new ArgumentException("Each stem needs one routing choice.", nameof(settings));
        var result = new Routing[count];
        for (var index = 0; index < count; index++)
        {
            var settingsAtLane = settings[index];
            result[index] = new Routing(settingsAtLane.Audible ? SamplerGain.Linear(settingsAtLane.GainDb) : 0, settingsAtLane.Gate.ThresholdPower());
        }
        return result;
    }

    public int Read(byte[] buffer, int offset, int count)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        var output = buffer.AsSpan(offset, count);
        var align = WaveFormat.BlockAlign;
        var requested = Math.Min(count / align, remaining);
        var written = 0;
        while (written < requested)
        {
            var frames = Math.Min(requested - written, StemDsp.BlockFrames);
            RenderBlock(frames);
            var data = output[(written * align)..];
            for (var index = 0; index < frames * WaveFormat.Channels; index++)
            {
                var sample = (short)Math.Clamp(MathF.Round(mixed[index] * 32768), short.MinValue, short.MaxValue);
                BinaryPrimitives.WriteInt16LittleEndian(data[(index * sizeof(short))..], sample);
            }
            written += frames;
        }
        return written * align;
    }

    private void RenderBlock(int frames)
    {
        var next = Volatile.Read(ref routing.Settings);
        if (!ReferenceEquals(applied, next))
        {
            for (var index = 0; index < lanes.Length; index++) lanes[index].Apply(next[index]);
            applied = next;
        }

        var length = frames * WaveFormat.Channels;
        Array.Clear(mixed, 0, length);
        foreach (var lane in lanes)
        {
            lane.Read(scratch.AsSpan(0, length), frames);
            lane.Mix(scratch, mixed, length);
        }
        remaining -= frames;
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        foreach (var lane in lanes) lane?.Dispose();
    }

    private readonly record struct Routing(float Level, float ThresholdPower);

    private sealed class RoutingState(Routing[] initial)
    {
        internal Routing[] Settings = initial;
    }

    private sealed class Lane : IDisposable
    {
        private readonly RateReader reader;
        private readonly int channels;
        private readonly int muteRampFrames;
        private readonly NoiseGate gate;
        private float audibility;
        private float muteTarget;
        private float muteStep;
        private int muteRemaining;
        private float publishedGateGain = 1;

        internal Lane(SampleWave wave, SampleRange range, double speed, int outputStart, int outputFrames, Routing routing)
        {
            reader = new RateReader(wave, range, speed, outputStart, outputFrames);
            channels = wave.Channels;
            muteRampFrames = Math.Max(1, wave.SampleRate / 200);
            audibility = muteTarget = routing.Level;
            gate = new NoiseGate(wave.SampleRate, routing.ThresholdPower);
        }

        internal void Read(Span<float> samples, int frames) => reader.Read(samples, frames);

        internal void Rewind() => reader.Rewind();

        internal double GateReductionDb => -20 * Math.Log10(Volatile.Read(ref publishedGateGain));

        internal void Apply(Routing routing)
        {
            gate.ThresholdPower = routing.ThresholdPower;
            var target = routing.Level;
            if (target == muteTarget) return;
            muteTarget = target;
            muteRemaining = muteRampFrames;
            muteStep = (muteTarget - audibility) / muteRampFrames;
        }

        internal void Mix(float[] samples, float[] destination, int length)
        {
            for (var index = 0; index < length; index += channels)
            {
                if (muteRemaining > 0)
                    audibility = --muteRemaining == 0 ? muteTarget : audibility + muteStep;
                var left = samples[index];
                var right = channels == 1 ? left : samples[index + 1];
                var multiplier = gate.Level(left, right) * audibility;
                destination[index] += left * multiplier;
                if (channels == 2) destination[index + 1] += right * multiplier;
            }
            Volatile.Write(ref publishedGateGain, gate.Gain);
        }

        public void Dispose() => reader.Dispose();
    }

    private sealed class NoiseGate
    {
        private const float FloorGain = .25118864f; // −12 dB
        private const float Hysteresis = .63095734f; // −2 dB in power
        private readonly float detectorAttack;
        private readonly float detectorRelease;
        private readonly float gateAttack;
        private readonly float gateRelease;
        private readonly int holdFrames;
        private float power;
        private double gain = 1;
        private bool open = true;
        private int holdLeft;

        internal NoiseGate(int sampleRate, float thresholdPower)
        {
            ThresholdPower = thresholdPower;
            detectorAttack = Coefficient(3);
            detectorRelease = Coefficient(40);
            gateAttack = Coefficient(12);
            gateRelease = Coefficient(120);
            holdFrames = holdLeft = Math.Max(1, (int)Math.Round(sampleRate * .045));

            float Coefficient(int milliseconds) => (float)(1 - Math.Exp(-1000d / (milliseconds * (double)sampleRate)));
        }

        internal float ThresholdPower { get; set; }
        internal float Gain => (float)gain;

        internal float Level(float left, float right)
        {
            // Stereo linking preserves a stereo image even if a bleed signal is panned.
            var signal = Math.Max(left * left, right * right);
            power += (signal - power) * (signal > power ? detectorAttack : detectorRelease);
            if (power >= ThresholdPower)
            {
                open = true;
                holdLeft = holdFrames;
            }
            else if (power < ThresholdPower * Hysteresis && holdLeft == 0)
                open = false;
            else if (holdLeft > 0)
                holdLeft--;

            var target = open || ThresholdPower == 0 ? 1 : FloorGain;
            gain += (target - gain) * (target > gain ? gateAttack : gateRelease);
            if (Math.Abs(target - gain) < .00001) gain = target;
            return (float)gain;
        }
    }

    private sealed class RateReader : IDisposable
    {
        private readonly Stream input;
        private readonly int channels;
        private readonly WdlResampler? resampler;
        private readonly float[] values;
        private readonly float[] finalFrame;
        private readonly int sourceFrames;
        private readonly int renderedFrames;
        private byte[] raw = [];
        private int inputRemaining;
        private int outputRemaining;
        private int available;
        private int offset;

        internal RateReader(SampleWave wave, SampleRange range, double speed, int start, int end)
        {
            channels = wave.Channels;
            var exact = start * speed;
            var whole = Math.Min(range.FrameCount - 1, (int)exact);
            input = wave.OpenPcmStream(range);
            input.Position = (long)whole * channels * sizeof(short);
            sourceFrames = range.FrameCount;
            renderedFrames = end;
            inputRemaining = sourceFrames - whole;
            outputRemaining = end - start;
            values = new float[StemDsp.BlockFrames * channels];
            finalFrame = new float[channels];
            if (speed == 1) return;
            resampler = new WdlResampler();
            resampler.SetMode(true, 0, true, 32, 32);
            resampler.SetRates(wave.SampleRate * speed, wave.SampleRate);
            resampler.Reset(exact - whole);
        }

        internal void Rewind()
        {
            input.Position = 0;
            inputRemaining = sourceFrames;
            outputRemaining = renderedFrames;
            available = offset = 0;
            resampler?.Reset(0);
        }

        internal void Read(Span<float> samples, int frames)
        {
            var copied = 0;
            while (copied < frames)
            {
                if (available == 0) Fill();
                var count = Math.Min(available, frames - copied);
                values.AsSpan(offset * channels, count * channels).CopyTo(samples[(copied * channels)..]);
                copied += count;
                offset += count;
                available -= count;
            }
        }

        private void Fill()
        {
            var frames = Math.Min(StemDsp.BlockFrames, outputRemaining);
            if (frames == 0) throw new InvalidDataException("A stem ended before its selected range.");
            offset = 0;
            if (resampler is null)
            {
                ReadPcm(values.AsSpan(0, frames * channels));
                available = frames;
            }
            else
            {
                var required = resampler.ResamplePrepare(frames, channels, out var buffer, out var start);
                var fromSource = Math.Min(required, inputRemaining);
                if (fromSource > 0)
                {
                    ReadPcm(buffer.AsSpan(start, fromSource * channels));
                    buffer.AsSpan(start + (fromSource - 1) * channels, channels).CopyTo(finalFrame);
                }
                for (var frame = fromSource; frame < required; frame++)
                    finalFrame.CopyTo(buffer.AsSpan(start + frame * channels, channels));
                available = resampler.ResampleOut(values, 0, required, frames, channels);
                if (available <= 0) throw new InvalidDataException("The stem could not be played at this speed.");
            }
            outputRemaining -= available;
        }

        private void ReadPcm(Span<float> destination)
        {
            var bytes = destination.Length * sizeof(short);
            if (raw.Length < bytes) raw = new byte[bytes];
            input.ReadExactly(raw.AsSpan(0, bytes));
            for (var index = 0; index < destination.Length; index++)
                destination[index] = BinaryPrimitives.ReadInt16LittleEndian(raw.AsSpan(index * sizeof(short))) / 32768f;
            inputRemaining -= destination.Length / channels;
        }

        public void Dispose() => input.Dispose();
    }
}
