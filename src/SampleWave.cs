using System.Buffers.Binary;
using System.IO;
using System.Text;

namespace WindowMix;

internal readonly record struct SampleRange(int StartFrame, int EndFrame)
{
    public int FrameCount => EndFrame - StartFrame;
}

internal readonly record struct SamplePeak(float Minimum, float Maximum, WaveformBands Bands = default);

internal sealed class SampleWave
{
    private readonly byte[] pcm;
    private readonly int bytesPerFrame;

    public int SampleRate { get; }
    public int Channels { get; }
    public const int BitsPerSample = 16;
    public int FrameCount => pcm.Length / bytesPerFrame;
    public double DurationSeconds => FrameCount / (double)SampleRate;
    public SampleRange FullRange => new(0, FrameCount);

    // The sample owns the settled capture buffer so trimming never copies the PCM.
    public SampleWave(byte[] pcm, int sampleRate = 44100, int channels = 2)
    {
        ArgumentNullException.ThrowIfNull(pcm);
        ArgumentOutOfRangeException.ThrowIfLessThan(channels, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(channels, 2);
        bytesPerFrame = channels * sizeof(short);
        ArgumentOutOfRangeException.ThrowIfLessThan(sampleRate, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(sampleRate, int.MaxValue / bytesPerFrame);
        if (pcm.Length == 0 || pcm.Length % bytesPerFrame != 0)
            throw new ArgumentException("PCM data must contain whole, nonempty frames.", nameof(pcm));

        this.pcm = pcm;
        SampleRate = sampleRate;
        Channels = channels;
    }

    public SampleRange GetRange(double startSeconds, double endSeconds)
    {
        if (!double.IsFinite(startSeconds) || startSeconds < 0 || startSeconds >= DurationSeconds)
            throw new ArgumentOutOfRangeException(nameof(startSeconds));
        if (!double.IsFinite(endSeconds) || endSeconds <= startSeconds || endSeconds > DurationSeconds)
            throw new ArgumentOutOfRangeException(nameof(endSeconds));

        // A shared cut point resolves to the same frame at the end of one trim and start of the next.
        var range = new SampleRange((int)Math.Round(startSeconds * SampleRate), (int)Math.Round(endSeconds * SampleRate));
        ValidateRange(range);
        return range;
    }

    internal SampleWave Append(SampleWave suffix, int maximumFrames)
    {
        if (suffix.SampleRate != SampleRate || suffix.Channels != Channels)
            throw new InvalidOperationException("The recording format changed. Use Record New to keep the new format.");
        if (maximumFrames <= FrameCount) throw new InvalidOperationException("This take is full. Use Record New.");
        var frames = Math.Min(suffix.FrameCount, maximumFrames - FrameCount);
        var joined = new byte[checked(pcm.Length + frames * bytesPerFrame)];
        pcm.CopyTo(joined, 0);
        suffix.pcm.AsSpan(0, frames * bytesPerFrame).CopyTo(joined.AsSpan(pcm.Length));
        return new SampleWave(joined, SampleRate, Channels);
    }

    public Stream OpenPcmStream(SampleRange range)
    {
        ValidateRange(range);
        return new MemoryStream(pcm, range.StartFrame * bytesPerFrame, range.FrameCount * bytesPerFrame, writable: false);
    }

    public SamplePeak[] GetEnvelope(int bins)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(bins, 1);
        var peaks = new SamplePeak[Math.Min(bins, FrameCount)];
        var spectrum = FrameCount >= SampleRate / 250d ? new WaveformSpectrum(SampleRate) : null;
        for (var index = 0; index < peaks.Length; index++)
        {
            var firstByte = (int)((long)index * FrameCount / peaks.Length) * bytesPerFrame;
            var lastByte = (int)((long)(index + 1) * FrameCount / peaks.Length) * bytesPerFrame;
            var minimum = short.MaxValue;
            var maximum = short.MinValue;
            for (var offset = firstByte; offset < lastByte; offset += bytesPerFrame)
            {
                var left = BinaryPrimitives.ReadInt16LittleEndian(pcm.AsSpan(offset));
                minimum = Math.Min(minimum, left);
                maximum = Math.Max(maximum, left);
                short right = 0;
                if (Channels == 2)
                {
                    right = BinaryPrimitives.ReadInt16LittleEndian(pcm.AsSpan(offset + sizeof(short)));
                    minimum = Math.Min(minimum, right);
                    maximum = Math.Max(maximum, right);
                }
                spectrum?.AddFrame(left, right);
            }
            peaks[index] = new SamplePeak(minimum / 32768f, maximum / 32768f, spectrum?.TakeEnergy() ?? default);
        }
        return peaks;
    }

    public void WriteWav(string path, SampleRange range, bool overwrite = false)
    {
        ValidateRange(range);
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        path = Path.GetFullPath(path);
        var temporary = Path.Combine(Path.GetDirectoryName(path)!, $".windowmix-{Guid.NewGuid():N}.tmp");
        var temporaryCreated = false;
        try
        {
            using (var output = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write))
            {
                temporaryCreated = true;
                WriteWav(output, range);
            }
            File.Move(temporary, path, overwrite);
        }
        finally
        {
            if (temporaryCreated)
            {
                try { File.Delete(temporary); }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
        }
    }

    public void WriteWav(Stream output, SampleRange range)
    {
        ValidateRange(range);
        var dataLength = range.FrameCount * bytesPerFrame;
        using var writer = new BinaryWriter(output, Encoding.ASCII, leaveOpen: true);
        writer.Write("RIFF"u8);
        writer.Write((uint)dataLength + 36);
        writer.Write("WAVEfmt "u8);
        writer.Write(16u);
        writer.Write((ushort)1); // WAVE_FORMAT_PCM
        writer.Write((ushort)Channels);
        writer.Write((uint)SampleRate);
        writer.Write((uint)(SampleRate * bytesPerFrame));
        writer.Write((ushort)bytesPerFrame);
        writer.Write((ushort)BitsPerSample);
        writer.Write("data"u8);
        writer.Write((uint)dataLength);
        writer.Write(pcm.AsSpan(range.StartFrame * bytesPerFrame, dataLength));
    }

    private void ValidateRange(SampleRange range)
    {
        if (range.StartFrame < 0 || range.EndFrame <= range.StartFrame || range.EndFrame > FrameCount)
            throw new ArgumentOutOfRangeException(nameof(range), "Choose a nonempty range in the recording.");
    }
}
