using System.Runtime.InteropServices;

namespace WindowMix;

// The armed source pushes PCM. The ring never opens a device or process.
internal sealed class SamplerRollingCapture : IDisposable
{
    internal const int MaximumSeconds = 30;
    private const int SampleRate = ProcessLoopback.SampleRate;
    private const int Channels = ProcessLoopback.Channels;
    private const int Capacity = MaximumSeconds * SampleRate;
    private readonly object gate = new();
    private readonly DeckBuffer? deckA;
    private readonly DeckBuffer? deckB;
    private readonly Func<double> clock;
    private readonly double startedAt;
    private readonly SampleCaptureSource source;
    private bool disposed;

    internal SamplerRollingCapture(SampleCaptureSource source, Func<double> clock)
    {
        this.source = source;
        this.clock = clock;
        startedAt = clock();
        if (source is SampleCaptureSource.DeckA or SampleCaptureSource.Mix or SampleCaptureSource.WindowsOutput) deckA = new();
        if (source is SampleCaptureSource.DeckB or SampleCaptureSource.Mix) deckB = new();
        if (deckA == null && deckB == null) throw new ArgumentOutOfRangeException(nameof(source));
    }

    internal long ElapsedFrames => Math.Max(0, (long)Math.Round((clock() - startedAt) * SampleRate));
    internal long FrameAt(double time) => (long)Math.Round((time-startedAt)*SampleRate);
    internal int Seconds => (int)Math.Min(MaximumSeconds, ElapsedFrames / SampleRate);

    internal void Push(bool right, ReadOnlySpan<short> pcm, long firstFrame, float gain = 1)
    {
        lock (gate)
        {
            var deck = right ? deckB : deckA;
            if (disposed || deck == null || pcm.IsEmpty) return;
            if (firstFrame < 0 || pcm.Length % Channels != 0 || !float.IsFinite(gain))
                throw new ArgumentException("Expected aligned stereo PCM and a finite gain.");
            deck.Append(pcm, pcm.Length / Channels, firstFrame, gain);
        }
    }

    // A short, non-blocking read of the same stereo mix used by Grab Recent.
    internal (double L, double R)? Meter()
    {
        if (!Monitor.TryEnter(gate)) return null;
        try
        {
            if (disposed || deckA == null || deckB == null) return null;
            var end = Math.Min(ElapsedFrames, Math.Min(deckA.Next, deckB.Next));
            if (end == 0 || ElapsedFrames - end > SampleRate / 4) return null;
            double left = 0, right = 0;
            const int count = SampleRate / 20;
            for (long i = end - count; i < end; i++)
            {
                double l = (deckA.At(i,0) + deckB.At(i,0)) / 32768d;
                double r = (deckA.At(i,1) + deckB.At(i,1)) / 32768d;
                left += l*l; right += r*r;
            }
            return (Math.Sqrt(left / count),Math.Sqrt(right / count));
        }
        finally { Monitor.Exit(gate); }
    }

    internal SampleWave Snapshot(SampleCaptureSource selected)
    {
        lock (gate)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            if (selected != source) throw new InvalidOperationException("The selected source changed. Arm again.");
            var end = ElapsedFrames;
            var start = Math.Max(0, end - Capacity);
            if (start >= end)
                throw new InvalidOperationException("There is no recent audio yet.");
            var frameCount = (int)(end - start);
            var pcm = new byte[frameCount * ProcessLoopback.BlockAlign];
            var samples = MemoryMarshal.Cast<byte, short>(pcm.AsSpan());
            var hasAudio = false;
            for (var index = 0; index < frameCount; index++)
            {
                var frame = start + index;
                var output = index * Channels;
                for (var channel = 0; channel < Channels; channel++)
                {
                    var a = deckA?.At(frame, channel) ?? 0;
                    var b = deckB?.At(frame, channel) ?? 0;
                    var signal = (short)Math.Clamp(a + b, short.MinValue, short.MaxValue);
                    samples[output + channel] = signal;
                    hasAudio |= signal is > 3 or < -3;
                }
            }
            if (!hasAudio)
                throw new InvalidOperationException(source == SampleCaptureSource.WindowsOutput ?
                    "No signal on this playback device in the buffer. ASIO may bypass it." :
                    "No audible deck audio was buffered in the last 30 seconds. Start playback and bring up the deck.");
            return new SampleWave(pcm, SampleRate, Channels);
        }
    }

    public void Dispose()
    {
        lock (gate)
        {
            disposed = true;
            deckA?.Wipe();
            deckB?.Wipe();
        }
    }

    private sealed class DeckBuffer
    {
        private readonly short[] pcm = new short[Capacity * Channels];
        private long next;
        internal long Next => next;

        internal void Append(ReadOnlySpan<short> samples, int frames, long first, float gain)
        {
            // Timestamps are monotonic capture frames, independent of track seeks.
            var end = first + frames;
            if (end <= next) return;
            var start = Math.Max(Math.Max(first, next), end - Capacity);
            // A capture can resume without sending packets for the elapsed silence.
            // Clear gaps so the ring cannot reveal content overwritten a cycle ago.
            Clear(Math.Max(next, start - Capacity), start);
            while (start < end)
            {
                var position = (int)(start % Capacity);
                var count = (int)Math.Min(end - start, Capacity - position);
                var target = pcm.AsSpan(position * Channels, count * Channels);
                var input = samples.Slice((int)(start - first) * Channels, target.Length);
                if (gain == 1) input.CopyTo(target);
                else for (var i = 0; i < input.Length; i++)
                    target[i] = (short)Math.Clamp(MathF.Round(input[i] * gain), short.MinValue, short.MaxValue);
                start += count;
            }
            next = end;
        }

        private void Clear(long start, long end)
        {
            while (start < end)
            {
                var position = (int)(start % Capacity);
                var count = (int)Math.Min(end - start, Capacity - position);
                pcm.AsSpan(position * Channels, count * Channels).Clear();
                start += count;
            }
        }

        internal void Wipe() => Array.Clear(pcm);

        internal short At(long frame, int channel) =>
            frame >= Math.Max(0, next - Capacity) && frame < next
                ? pcm[(int)(frame % Capacity) * Channels + channel]
                : (short)0;
    }
}
