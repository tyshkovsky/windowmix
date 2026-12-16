using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Microsoft.Win32.SafeHandles;

namespace WindowMix;

[SupportedOSPlatform("windows")]
internal sealed class SamplerRollingCapture : IDisposable
{
    internal const int MaximumSeconds = 30;
    private const int SampleRate = ProcessLoopback.SampleRate;
    private const int Channels = ProcessLoopback.Channels;
    private const int Capacity = MaximumSeconds * SampleRate;
    private readonly object gate = new();
    private readonly ManualResetEvent stop = new(false);
    private readonly DeckBuffer deckA = new();
    private readonly DeckBuffer deckB = new();
    private readonly Func<double> clock;
    private readonly double startedAt;
    private int workersRemaining = 2;
    private bool disposed;

    internal delegate void PacketReader(uint processId, WaitHandle stop, Action started,
        ProcessLoopback.PacketHandler packet);

    internal SamplerRollingCapture(uint deckAProcessId, uint deckBProcessId)
        : this(deckAProcessId, deckBProcessId, ReadContinuously, static () => ProcessLoopback.ClockSeconds,
            trackProcessLifetime: true)
    { }

    internal SamplerRollingCapture(uint deckAProcessId, uint deckBProcessId, PacketReader read, Func<double> clock,
        bool trackProcessLifetime = false)
    {
        if (deckAProcessId == 0 || deckBProcessId == 0 || deckAProcessId == deckBProcessId)
            throw new ArgumentException("Wait for both separate decks to finish loading.");
        this.clock = clock;
        startedAt = clock();
        StartWorker(deckA, deckAProcessId);
        StartWorker(deckB, deckBProcessId);

        void StartWorker(DeckBuffer deck, uint processId)
        {
            var worker = new Thread(() => Collect(deck, processId, read, trackProcessLifetime))
            {
                IsBackground = true,
                Name = "WindowMix rolling deck capture"
            };
            worker.Start();
        }
    }

    private static void ReadContinuously(uint processId, WaitHandle stop, Action started, ProcessLoopback.PacketHandler packet) =>
        SampleCaptureWorker.Read(processId, stop, started, packet, continuous: true);

    internal bool IsReady(SampleCaptureSource source)
    {
        lock (gate) return !disposed && ReadyFrame(source) is not null;
    }

    // A short, non-blocking read of the same stereo mix used by Grab Recent.
    internal (double L, double R)? Meter()
    {
        if (!Monitor.TryEnter(gate)) return null;
        try
        {
            if (disposed || ReadyFrame(SampleCaptureSource.Mix) == null) return null;
            var end = FrameAt(clock());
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

    internal SampleWave Snapshot(SampleCaptureSource source)
    {
        lock (gate)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            var readyAt = ReadyFrame(source);
            if (readyAt is null)
                throw new InvalidOperationException("The selected deck audio is still connecting.",
                    source == SampleCaptureSource.DeckB ? deckB.Failure : deckA.Failure ?? deckB.Failure);

            var end = FrameAt(clock());
            var start = Math.Max(readyAt.Value, end - Capacity);
            if (start >= end)
                throw new InvalidOperationException("There is no recent deck audio yet.");
            var frameCount = (int)(end - start);
            var pcm = new byte[frameCount * ProcessLoopback.BlockAlign];
            var samples = MemoryMarshal.Cast<byte, short>(pcm.AsSpan());
            var useDeckA = source != SampleCaptureSource.DeckB;
            var useDeckB = source != SampleCaptureSource.DeckA;
            var hasAudio = false;
            for (var index = 0; index < frameCount; index++)
            {
                var frame = start + index;
                var output = index * Channels;
                for (var channel = 0; channel < Channels; channel++)
                {
                    var a = useDeckA ? deckA.At(frame, channel) : 0;
                    var b = useDeckB ? deckB.At(frame, channel) : 0;
                    var signal = (short)Math.Clamp(a + b, short.MinValue, short.MaxValue);
                    samples[output + channel] = signal;
                    hasAudio |= signal is > 3 or < -3;
                }
            }
            if (!hasAudio)
                throw new InvalidOperationException("No audible deck audio was buffered in the last 30 seconds. Start playback and bring up the deck.");
            return new SampleWave(pcm, SampleRate, Channels);
        }
    }

    private long? ReadyFrame(SampleCaptureSource source) => source switch
    {
        SampleCaptureSource.DeckA => deckA.ReadyFrame,
        SampleCaptureSource.DeckB => deckB.ReadyFrame,
        SampleCaptureSource.Mix when deckA.ReadyFrame is { } a && deckB.ReadyFrame is { } b => Math.Min(a, b),
        SampleCaptureSource.Mix => null,
        _ => throw new ArgumentOutOfRangeException(nameof(source))
    };

    private long FrameAt(double seconds) => (long)Math.Round((seconds - startedAt) * SampleRate);

    private void Collect(DeckBuffer deck, uint processId, PacketReader read, bool trackProcessLifetime)
    {
        try
        {
            // Hold the original browser process object through retries so a
            // recycled numeric PID cannot select another application's audio.
            using var target = trackProcessLifetime ? new CaptureTarget(processId) : null;
            while (!stop.WaitOne(0) && target?.WaitOne(0) != true)
            {
                try
                {
                    read(processId, stop, () =>
                    {
                        lock (gate)
                        {
                            deck.ReadyFrame ??= Math.Max(0, FrameAt(clock()));
                            deck.Failure = null;
                        }
                    }, (samples, frames, time, discontinuity) =>
                    {
                        var first = FrameAt(time);
                        lock (gate)
                            if (!disposed) deck.Append(samples, frames, first, discontinuity);
                    });
                }
                catch (Exception ex)
                {
                    lock (gate) deck.Failure = ex;
                }
                if (stop.WaitOne(TimeSpan.FromSeconds(5))) break;
            }
        }
        catch (Win32Exception ex)
        {
            lock (gate) deck.Failure = ex;
        }
        finally
        {
            lock (gate)
                if (--workersRemaining == 0) stop.Dispose();
        }
    }

    private sealed class CaptureTarget : WaitHandle
    {
        private const uint Synchronize = 0x00100000;

        internal CaptureTarget(uint processId)
        {
            var process = OpenProcess(Synchronize, false, processId);
            if (process.IsInvalid)
            {
                var error = Marshal.GetLastWin32Error();
                process.Dispose();
                throw new Win32Exception(error, "Could not track the browser process for recent audio.");
            }
            SafeWaitHandle = process;
        }

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern SafeWaitHandle OpenProcess(uint desiredAccess,
            [MarshalAs(UnmanagedType.Bool)] bool inheritHandle, uint processId);
    }

    public void Dispose()
    {
        lock (gate)
        {
            if (disposed) return;
            disposed = true;
            stop.Set();
        }
    }

    private sealed class DeckBuffer
    {
        private readonly short[] pcm = new short[Capacity * Channels];
        private long next;

        internal long? ReadyFrame { get; set; }
        internal Exception? Failure { get; set; }

        internal void Append(ReadOnlySpan<short> samples, int frames, long first, bool discontinuity)
        {
            if (next > 0 && !discontinuity && Math.Abs(first - next) <= 64) first = next;
            var end = first + frames;
            if (end <= next) return;
            var start = Math.Max(first, next);
            // A capture can resume without sending packets for the elapsed silence.
            // Clear gaps so the ring cannot reveal content overwritten a cycle ago.
            Clear(Math.Max(next, start - Capacity), start);
            while (start < end)
            {
                var position = (int)(start % Capacity);
                var count = (int)Math.Min(end - start, Capacity - position);
                var target = pcm.AsSpan(position * Channels, count * Channels);
                if (samples.IsEmpty) target.Clear();
                else samples.Slice((int)(start - first) * Channels, target.Length).CopyTo(target);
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

        internal short At(long frame, int channel) =>
            frame >= Math.Max(0, next - Capacity) && frame < next
                ? pcm[(int)(frame % Capacity) * Channels + channel]
                : (short)0;
    }
}
