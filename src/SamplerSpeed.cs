using System.Buffers.Binary;
using NAudio.Dsp;

namespace WindowMix;

internal readonly record struct SamplerRender(SampleWave Wave, SampleRange Range);

internal static class SamplerSpeed
{
    internal const double Minimum = .5;
    internal const double Maximum = 2;
    private const int BlockFrames = 4096;

    internal static SamplerRender Render(SampleWave source, SampleRange range, double rate,
        CancellationToken cancellationToken = default)
    {
        if (!double.IsFinite(rate) || rate is < Minimum or > Maximum)
            throw new ArgumentOutOfRangeException(nameof(rate));
        cancellationToken.ThrowIfCancellationRequested();
        using var input = source.OpenPcmStream(range);
        if (rate == 1) return new SamplerRender(source, range);

        var channels = source.Channels;
        var blockAlign = channels * sizeof(short);
        var outputFrames = Math.Max(1, (int)Math.Round(range.FrameCount / rate, MidpointRounding.AwayFromZero));
        var pcm = new byte[checked(outputFrames * blockAlign)];
        var resampler = new WdlResampler();
        // A faster rate decimates the source, so use the band-limited interpolator.
        // Keep the output sample rate fixed; both the duration and pitch follow the rate.
        resampler.SetMode(true, 0, true, 32, 32);
        resampler.SetRates(source.SampleRate * rate, source.SampleRate);
        var result = new float[BlockFrames * channels];
        var bytes = Array.Empty<byte>();
        var lastFrame = new float[channels];
        var remaining = range.FrameCount;
        var produced = 0;
        while (produced < outputFrames)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var count = Math.Min(BlockFrames, outputFrames - produced);
            var required = resampler.ResamplePrepare(count, channels, out var buffer, out var offset);
            var frames = Math.Min(required, remaining);
            var length = frames * blockAlign;
            if (bytes.Length < length) bytes = new byte[length];
            input.ReadExactly(bytes.AsSpan(0, length));
            for (var index = 0; index < frames * channels; index++)
                buffer[offset + index] = BinaryPrimitives.ReadInt16LittleEndian(bytes.AsSpan(index * sizeof(short))) / 32768f;
            remaining -= frames;

            if (frames > 0) buffer.AsSpan(offset + (frames - 1) * channels, channels).CopyTo(lastFrame);
            // A filter window can extend past Out. Repeat the last selected frame for
            // that window so samples from beyond the user's selection never bleed in.
            for (var frame = frames; frame < required; frame++)
                lastFrame.CopyTo(buffer.AsSpan(offset + frame * channels, channels));

            var ready = resampler.ResampleOut(result, 0, required, count, channels);
            if (ready <= 0) throw new InvalidOperationException("The selected audio could not be rendered at this speed.");
            var position = produced * blockAlign;
            for (var index = 0; index < ready * channels; index++)
            {
                var sample = (short)Math.Clamp(MathF.Round(result[index] * 32768), short.MinValue, short.MaxValue);
                BinaryPrimitives.WriteInt16LittleEndian(pcm.AsSpan(position + index * sizeof(short)), sample);
            }
            produced += ready;
        }

        var wave = new SampleWave(pcm, source.SampleRate, channels);
        return new SamplerRender(wave, wave.FullRange);
    }
}
