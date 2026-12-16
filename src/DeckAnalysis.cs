using System.IO;
using System.Runtime.InteropServices;
using NAudio.Wave;

namespace WindowMix;

internal sealed class DeckAnalysis
{
    private const int ChunkSize = 32768;
    private readonly List<short[]> mono = [];
    internal bool Cached => mono.Count > 0;
    internal WaveformBands[] Bands { get; private set; } = [];
    private long frames;
    private int sampleRate;

    // Keep an overview for long sets even when they exceed the 64 MiB jog cache.
    internal static (DeckAnalysis Audio, float[] Peaks) Read(Stream stream, CancellationToken token)
    {
        using WaveStream reader = IsWave(stream)
            ? new WaveFileReader(stream)
            : new StreamMediaFoundationReader(stream, new MediaFoundationReader.MediaFoundationReaderSettings());
        var source = reader.ToSampleProvider();
        var channels = source.WaveFormat.Channels;
        var audio = new DeckAnalysis { sampleRate = source.WaveFormat.SampleRate };
        var buffer = new float[4096 * channels];
        var peaks = new float[4096];
        // Keep filter state across bins and decoder chunks. Sum energies, never
        // downmix for colour (opposite-phase stereo must not disappear).
        var filters = Enumerable.Range(0,(channels+1)/2).Select(_ => new WaveformSpectrum(audio.sampleRate)).ToArray();
        var bands = new WaveformBands[peaks.Length];
        long stride = 64;
        void FinishBin(int bin)
        {
            WaveformBands measured = default;
            foreach (var filter in filters) measured += filter.TakeEnergy();
            bands[bin] = peaks[bin] == 0 ? default : measured;
        }
        while (true)
        {
            token.ThrowIfCancellationRequested();
            var count = source.Read(buffer, 0, buffer.Length);
            if (count == 0) break;
            if (count % channels != 0) throw new InvalidDataException();
            for (var i = 0; i < count; i += channels)
            {
                if (audio.frames == stride * peaks.Length)
                {
                    for (int j = 0; j < peaks.Length / 2; j++)
                    {
                        peaks[j] = Math.Max(peaks[j * 2], peaks[j * 2 + 1]);
                        bands[j] = bands[j * 2] + bands[j * 2 + 1];
                    }
                    Array.Clear(peaks, peaks.Length / 2, peaks.Length / 2);
                    stride *= 2;
                }
                ref var peak = ref peaks[audio.frames / stride];
                float sum = 0;
                for (int c = 0; c < channels; c++)
                {
                    var value = float.IsFinite(buffer[i+c]) ? Math.Clamp(buffer[i+c], -1, 1) : 0;
                    peak = Math.Max(peak, Math.Abs(value));
                    buffer[i+c] = value;
                    sum += value;
                }
                for (int c = 0; c < channels; c += 2)
                    filters[c/2].AddFrame(buffer[i+c], c+1 < channels ? buffer[i+c+1] : 0);
                if (audio.frames < 1024L * ChunkSize)
                {
                    var offset = (int)(audio.frames % ChunkSize);
                    if (offset == 0) audio.mono.Add(new short[ChunkSize]);
                    audio.mono[^1][offset] = (short)(sum / channels * short.MaxValue);
                }
                else if (audio.mono.Count > 0) audio.mono.Clear();
                audio.frames++;
                if (audio.frames % stride == 0) FinishBin((int)(audio.frames / stride)-1);
            }
        }
        if (audio.frames == 0) throw new InvalidDataException();
        if (audio.frames % stride != 0) FinishBin((int)(audio.frames / stride));
        var length = (int)((audio.frames + stride - 1) / stride);
        audio.Bands = bands[..length];
        return (audio, peaks[..length]);
    }

    private static bool IsWave(Stream stream)
    {
        Span<byte> header = stackalloc byte[12];
        stream.ReadExactly(header);
        stream.Position = 0;
        return header[..4].SequenceEqual("RIFF"u8) && header[8..].SequenceEqual("WAVE"u8);
    }

    // Short, bounded audition grains. Reverse motion reads PCM in reverse order.
    internal string Grain(double from, double to, double elapsed)
    {
        if (mono.Count == 0 || from == to) return "";
        var length = (int)(48000 * Math.Clamp(elapsed, .008, .04));
        Span<short> output = stackalloc short[length];
        var end = to * sampleRate;
        var delta = Math.Clamp((to - from) * sampleRate, -sampleRate * .16, sampleRate * .16);
        for (int i = 0; i < length; i++)
        {
            var frame = (long)Math.Clamp(end - delta * (length - i) / length, 0, frames - 1);
            var fade = Math.Min(1, Math.Min(i, length - 1 - i) / 72d);
            output[i] = (short)(mono[(int)(frame / ChunkSize)][frame % ChunkSize] * fade);
        }
        return Convert.ToBase64String(MemoryMarshal.AsBytes(output));
    }
}
