namespace WindowMix;

public enum SampleCaptureSource
{
    DeckA,
    DeckB,
    Mix,
    WindowsOutput
}

internal sealed class SampleCapture : IDisposable
{
    internal const int MaximumSeconds = 300;
    private const int FramesPerSecond = ProcessLoopback.SampleRate;
    private const int MaximumFrames = MaximumSeconds * FramesPerSecond;
    private const int Channels = ProcessLoopback.Channels;
    private const int FramesPerBlock = FramesPerSecond;
    private const int LivePeaksPerBlock = 100;
    private const int FramesPerLivePeak = FramesPerBlock / LivePeaksPerBlock;
    private const int SpectrumWarmupFrames = FramesPerLivePeak / 4;
    private readonly object gate = new();
    private readonly ManualResetEvent stop = new(false);
    private readonly int[]?[] blocks = new int[MaximumSeconds][];
    private readonly SamplePeak[] livePeaks = new SamplePeak[MaximumSeconds * LivePeaksPerBlock];
    private readonly WaveformSpectrum liveSpectrum = new(FramesPerSecond);
    private readonly int[] nextFrame;
    private readonly Task[] readiness;
    private readonly Task workersFinished;
    private Timer? limit;
    private Task<SampleWave>? result;
    private Exception? failure;
    private double startedAt;
    private double stoppedAt;
    private int liveFrames;
    private bool recording, stopped, hasAudio;

    private delegate void PacketReader(uint processId, WaitHandle stop, Action started, ProcessLoopback.PacketHandler packet);

    private readonly bool windowsOutput;

    private SampleCapture(uint[] processIds, PacketReader readPackets,bool windowsOutput)
    {
        this.windowsOutput = windowsOutput;
        nextFrame = new int[processIds.Length];
        readiness = new Task[processIds.Length];
        var workers = new Task[processIds.Length];
        for (var index = 0; index < processIds.Length; index++)
        {
            var input = index;
            var ready = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            readiness[index] = ready.Task;
            workers[index] = done.Task;
            var worker = new Thread(() => Read(input, processIds[input], readPackets, ready, done))
            {
                IsBackground = true,
                Name = "WindowMix sample capture"
            };
            worker.SetApartmentState(ApartmentState.MTA);
            worker.Start();
        }
        workersFinished = FinishWorkersAsync(workers);
    }

    internal static async Task<SampleCapture> StartAsync(SampleCaptureSource source, uint deckAProcessId,
        uint deckBProcessId, CancellationToken cancellationToken = default)
    {
        if (!OperatingSystem.IsWindowsVersionAtLeast(10, 0, 19041))
            throw new NotSupportedException("Deck recording requires Windows 11 or an updated Windows 10 with process audio capture.");
        if (deckAProcessId != 0 && deckAProcessId == deckBProcessId)
            throw new InvalidOperationException("WindowMix could not isolate the two decks for recording.");

        uint[] processIds = source switch
        {
            SampleCaptureSource.DeckA => [deckAProcessId],
            SampleCaptureSource.DeckB => [deckBProcessId],
            SampleCaptureSource.Mix => [deckAProcessId, deckBProcessId],
            _ => throw new ArgumentOutOfRangeException(nameof(source))
        };
        if (processIds.Contains(0u))
            throw new InvalidOperationException("Wait for the selected deck or decks to finish loading.");

        return await StartCaptureAsync(processIds, SampleCaptureWorker.Read, cancellationToken).ConfigureAwait(false);
    }

    internal static Task<SampleCapture> StartSilentSelfTestAsync(CancellationToken cancellationToken) =>
        StartCaptureAsync([0], ReadSelfTestPackets, cancellationToken);

    internal static Task<SampleCapture> StartOutputAsync(OutputSession session, CancellationToken token) =>
        StartCaptureAsync([0],session.Read,token,true);

    private static async Task<SampleCapture> StartCaptureAsync(uint[] processIds, PacketReader readPackets,
        CancellationToken cancellationToken, bool windowsOutput = false)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var capture = new SampleCapture(processIds, readPackets,windowsOutput);
        using var cancel = cancellationToken.Register(capture.Dispose);
        try
        {
            await Task.WhenAll(capture.readiness).ConfigureAwait(false);
            lock (capture.gate)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (capture.stopped)
                    throw new InvalidOperationException("Windows stopped the recording before it started.", capture.failure);

                // Both loopbacks are ready before the shared recording clock starts.
                capture.startedAt = ProcessLoopback.ClockSeconds;
                capture.recording = true;
                capture.limit = new Timer(_ => capture.End(), null, TimeSpan.FromSeconds(MaximumSeconds), Timeout.InfiniteTimeSpan);
            }
            return capture;
        }
        catch
        {
            capture.Dispose();
            await capture.workersFinished.ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();
            if (capture.failure is { } failure)
                throw new InvalidOperationException((windowsOutput ? "Windows Output unavailable. " : "Windows could not start deck-only audio recording: ") +
                    failure.GetBaseException().Message, failure);
            throw;
        }
    }

    internal double ElapsedSeconds
    {
        get
        {
            lock (gate)
                return recording ? Math.Clamp((stopped ? stoppedAt : ProcessLoopback.ClockSeconds) - startedAt, 0, MaximumSeconds) : 0;
        }
    }

    internal bool HasStopped { get { lock (gate) return stopped; } }

    internal SamplePeak[] GetLivePeaks(int columns, out double durationSeconds)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(columns, 1);
        lock (gate)
        {
            durationSeconds = liveFrames / (double)FramesPerSecond;
            var count = (liveFrames + FramesPerLivePeak - 1) / FramesPerLivePeak;
            if (count == 0) return [];

            // Read only the bounded 10 ms summaries. Even a full take needs no PCM copy.
            var peaks = new SamplePeak[Math.Min(columns, count)];
            for (var index = 0; index < peaks.Length; index++)
            {
                var first = index * count / peaks.Length;
                var end = (index + 1) * count / peaks.Length;
                var minimum = livePeaks[first].Minimum;
                var maximum = livePeaks[first].Maximum;
                var bands = livePeaks[first].Bands;
                for (var bin = first + 1; bin < end; bin++)
                {
                    minimum = Math.Min(minimum, livePeaks[bin].Minimum);
                    maximum = Math.Max(maximum, livePeaks[bin].Maximum);
                    bands += livePeaks[bin].Bands;
                }
                peaks[index] = new SamplePeak(minimum, maximum, bands);
            }
            return peaks;
        }
    }

    private void Read(int input, uint processId, PacketReader readPackets, TaskCompletionSource ready, TaskCompletionSource done)
    {
        try
        {
            readPackets(processId, stop, () => ready.TrySetResult(),
                (samples, frames, time, discontinuity) => AddPacket(input, samples, frames, time, discontinuity));
        }
        catch (Exception ex)
        {
            lock (gate) failure ??= ex;
            End();
            ready.TrySetException(ex);
        }
        finally
        {
            ready.TrySetCanceled();
            done.TrySetResult();
        }
    }

    private void AddPacket(int input, ReadOnlySpan<short> samples, int frames, double time, bool discontinuity)
    {
        lock (gate)
        {
            if (!recording || stopped) return;

            var frameTime = (time - startedAt) * FramesPerSecond;
            if (!double.IsFinite(frameTime) || frameTime >= MaximumFrames || frameTime + frames <= 0) return;
            var packetStart = (int)Math.Round(frameTime);
            // Use each packet's common QPC timestamp. Absorb small timestamp jitter
            // without compressing genuine gaps or doubling overlapping packets.
            if (nextFrame[input] > 0 && !discontinuity && Math.Abs(packetStart - nextFrame[input]) <= 64)
                packetStart = nextFrame[input];
            var start = Math.Max(packetStart, nextFrame[input]);
            var end = Math.Min(packetStart + frames, MaximumFrames);
            if (end <= start) return;
            nextFrame[input] = end;
            liveFrames = Math.Max(liveFrames, end);
            if (samples.IsEmpty) return;

            // Process loopback already contains the Windows session gains applied
            // by the fader. Sum the two deck-only signals on the same timeline.
            while (start < end)
            {
                var blockIndex = start / FramesPerBlock;
                var block = blocks[blockIndex] ??= new int[FramesPerBlock * Channels];
                var frameInBlock = start % FramesPerBlock;
                var count = Math.Min(end - start, FramesPerBlock - frameInBlock);
                var sourceOffset = (start - packetStart) * Channels;
                var targetOffset = frameInBlock * Channels;
                for (var i = 0; i < count * Channels; i++)
                {
                    var value = samples[sourceOffset + i];
                    block[targetOffset + i] += value;
                    hasAudio |= value is > 3 or < -3;
                }
                UpdateLivePeaks(blockIndex, block, frameInBlock, count);
                start += count;
            }
        }
    }

    private void UpdateLivePeaks(int blockIndex, int[] block, int firstFrame, int frameCount)
    {
        var firstPeak = firstFrame / FramesPerLivePeak;
        var availableFrames = Math.Min(FramesPerBlock, liveFrames - blockIndex * FramesPerBlock);
        var affectedEnd = Math.Min(availableFrames, firstFrame + frameCount + SpectrumWarmupFrames);
        var lastPeak = (affectedEnd - 1) / FramesPerLivePeak;
        // Rescan touched bins after summing: a second deck can add to or cancel earlier audio.
        for (var peak = firstPeak; peak <= lastPeak; peak++)
        {
            var start = peak * FramesPerLivePeak;
            var end = Math.Min(availableFrames, start + FramesPerLivePeak);
            liveSpectrum.Reset();
            for (var frame = Math.Max(0, start - SpectrumWarmupFrames); frame < start; frame++)
                liveSpectrum.AddFrame(ClampPcm(block[frame * Channels]), ClampPcm(block[frame * Channels + 1]));
            liveSpectrum.TakeEnergy();
            var minimum = short.MaxValue;
            var maximum = short.MinValue;
            for (var frame = start; frame < end; frame++)
            {
                var left = ClampPcm(block[frame * Channels]);
                var right = ClampPcm(block[frame * Channels + 1]);
                minimum = Math.Min(minimum, Math.Min(left, right));
                maximum = Math.Max(maximum, Math.Max(left, right));
                liveSpectrum.AddFrame(left, right);
            }
            livePeaks[blockIndex * LivePeaksPerBlock + peak] = new SamplePeak(
                minimum / 32768f, maximum / 32768f, liveSpectrum.TakeEnergy());
        }
    }

    private static short ClampPcm(int value) => (short)Math.Clamp(value, short.MinValue, short.MaxValue);

    private async Task FinishWorkersAsync(Task[] workers)
    {
        await Task.WhenAll(workers).ConfigureAwait(false);
        lock (gate)
        {
            limit?.Dispose();
            stop.Dispose();
        }
    }

    private void End()
    {
        lock (gate)
        {
            if (stopped) return;
            stopped = true;
            stoppedAt = ProcessLoopback.ClockSeconds;
            stop.Set();
        }
    }

    internal Task<SampleWave> StopAsync()
    {
        End();
        lock (gate) return result ??= Task.Run(BuildWaveAsync);
    }

    private async Task<SampleWave> BuildWaveAsync()
    {
        await workersFinished.ConfigureAwait(false);
        if (failure != null)
            throw new InvalidOperationException((windowsOutput ? "Windows Output stopped. " : "Deck recording stopped: ") + failure.GetBaseException().Message, failure);
        var frames = (int)(ElapsedSeconds * FramesPerSecond);
        if (!hasAudio || frames == 0)
            throw new InvalidOperationException(windowsOutput ? "No signal on this playback device. Check the output route. ASIO may bypass it." :
                "No audible deck audio was recorded. Start playback and bring up the deck before recording.");

        var audio = new byte[frames * ProcessLoopback.BlockAlign];
        for (var i = 0; i < blocks.Length && i * FramesPerBlock < frames; i++)
        {
            if (blocks[i] is not { } block) continue;
            var samples = Math.Min(FramesPerBlock, frames - i * FramesPerBlock) * Channels;
            var offset = i * FramesPerBlock * ProcessLoopback.BlockAlign;
            for (var sample = 0; sample < samples; sample++)
            {
                var value = Math.Clamp(block[sample], short.MinValue, short.MaxValue);
                audio[offset++] = unchecked((byte)value);
                audio[offset++] = unchecked((byte)(value >> 8));
            }
        }
        return new SampleWave(audio, FramesPerSecond, Channels);
    }

    public void Dispose() => End();

    internal static bool TryRunWorker(string[] args, out int exitCode) => SampleCaptureWorker.TryRun(args, out exitCode);

    private static void ReadSelfTestPackets(uint _, WaitHandle stop, Action started, ProcessLoopback.PacketHandler packet)
    {
        var samples = new short[FramesPerLivePeak * Channels];
        var startTime = ProcessLoopback.ClockSeconds;
        var firstFrame = 0;
        started();
        while (!stop.WaitOne(10))
        {
            var receivedFrames = Math.Min(MaximumFrames, (int)((ProcessLoopback.ClockSeconds - startTime) * FramesPerSecond));
            while (firstFrame + FramesPerLivePeak <= receivedFrames && !stop.WaitOne(0))
            {
                for (var frame = 0; frame < FramesPerLivePeak; frame++)
                {
                    var time = (firstFrame + frame) / (double)FramesPerSecond;
                    var volume = .4 + .25 * Math.Sin(time * 2 * Math.PI * 1.35);
                    var sample = (short)(volume * short.MaxValue * Math.Sin(time * 2 * Math.PI * 330));
                    for (var channel = 0; channel < Channels; channel++)
                        samples[frame * Channels + channel] = sample;
                }
                packet(samples, FramesPerLivePeak, startTime + firstFrame / (double)FramesPerSecond, false);
                firstFrame += FramesPerLivePeak;
            }
        }
    }
}
