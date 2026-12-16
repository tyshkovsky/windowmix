using System.Buffers.Binary;
using WindowMix;

internal static class SampleWaveTests
{
    public static void Run()
    {
        const int rate = 44100;
        short[] frames = [-32768, 0, 1000, -2000, 3000, 32767, -4000, 5000];
        var pcm = new byte[frames.Length * sizeof(short)];
        for (var index = 0; index < frames.Length; index++)
            BinaryPrimitives.WriteInt16LittleEndian(pcm.AsSpan(index * sizeof(short)), frames[index]);

        var sample = new SampleWave(pcm);
        Check(sample.SampleRate == rate && sample.Channels == 2 && sample.FrameCount == 4, "capture format");
        var selection = sample.GetRange(1.0 / rate, 3.0 / rate);
        Check(selection == new SampleRange(1, 3) && sample.FullRange == new SampleRange(0, 4), "exclusive end frame");
        using (var selected = sample.OpenPcmStream(selection))
        {
            var read = new byte[8];
            selected.ReadExactly(read);
            Check(!selected.CanWrite && selected.Length == 8 && read.SequenceEqual(pcm[4..12]), "trimmed preview PCM");
            selected.Position = 0;
            Check(selected.ReadByte() == pcm[4], "preview can seek within the trim");
        }
        var peaks = sample.GetEnvelope(2);
        Check(peaks.SequenceEqual([
            new SamplePeak(-1, 1000 / 32768f),
            new SamplePeak(-4000 / 32768f, 32767 / 32768f)
        ]), "stereo waveform with both channels represented");
        Check(sample.GetEnvelope(40).Length == 4, "waveform contains no empty bins");
        CheckWaveformBands();

        using var wave = new MemoryStream();
        sample.WriteWav(wave, selection);
        wave.Position = 0;
        using var reader = new BinaryReader(wave);
        Check(reader.ReadBytes(4).SequenceEqual("RIFF"u8.ToArray()) && reader.ReadUInt32() == 44, "RIFF size");
        Check(reader.ReadBytes(8).SequenceEqual("WAVEfmt "u8.ToArray()) && reader.ReadUInt32() == 16, "PCM format chunk");
        Check(reader.ReadUInt16() == 1 && reader.ReadUInt16() == 2 && reader.ReadUInt32() == rate &&
            reader.ReadUInt32() == rate * 4 && reader.ReadUInt16() == 4 && reader.ReadUInt16() == 16, "sample rate and frame format");
        Check(reader.ReadBytes(4).SequenceEqual("data"u8.ToArray()) && reader.ReadUInt32() == 8 &&
            reader.ReadBytes(8).SequenceEqual(pcm[4..12]) && wave.Length == 52, "selected WAV payload");
        Throws<ArgumentException>(() => _ = new SampleWave(new byte[5]), "partial stereo frame");
        Throws<ArgumentOutOfRangeException>(() => sample.GetRange(double.NaN, sample.DurationSeconds), "nonfinite trim");
        Throws<ArgumentOutOfRangeException>(() => sample.GetRange(0, .1 / rate), "sub-frame trim");
        Throws<ArgumentOutOfRangeException>(() => sample.OpenPcmStream(new SampleRange(0, 5)), "out-of-range selection");

        var directory = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), $"windowmix-wav-test-{Guid.NewGuid():N}"));
        var path = Path.Combine(directory.FullName, "trim.wav");
        try
        {
            sample.WriteWav(path, selection);
            Check(File.ReadAllBytes(path).SequenceEqual(wave.ToArray()), "file export matches stream output");
            Throws<IOException>(() => sample.WriteWav(path, sample.FullRange), "default export preserves existing files");
            Check(File.ReadAllBytes(path).SequenceEqual(wave.ToArray()), "existing sample survives a conflict");
            sample.WriteWav(path, sample.FullRange, overwrite: true);
            Check(new FileInfo(path).Length == 44 + pcm.Length, "explicit overwrite exports full sample");
            Check(directory.GetFiles().Length == 1, "staging files are cleaned up");
        }
        finally
        {
            File.Delete(path);
            directory.Delete();
        }
        Console.WriteLine("PASS: sample waveform, spectral bands, exact PCM trims and DAW-ready WAV files.");
    }

    private static void CheckWaveformBands()
    {
        const int rate = 44100;
        const int framesPerBin = rate / 4;
        var pcm = new byte[framesPerBin * 4 * sizeof(short) * 2];
        for (var index = 0; index < framesPerBin * 4; index++)
        {
            double Tone(int frequency) => Math.Sin(2 * Math.PI * frequency * index / rate);
            var sample = (short)(9000 * ((index / framesPerBin) switch
            {
                0 => Tone(80),
                1 => Tone(1000),
                2 => Tone(7500),
                _ => Tone(80) + Tone(7500)
            }));
            var frame = pcm.AsSpan(index * sizeof(short) * 2);
            // Opposite stereo polarity should not erase a frequency band.
            BinaryPrimitives.WriteInt16LittleEndian(frame, sample);
            BinaryPrimitives.WriteInt16LittleEndian(frame[sizeof(short)..], (short)-sample);
        }

        var bands = new SampleWave(pcm).GetEnvelope(4).Select(peak => peak.Bands).ToArray();
        Check(bands[0].Bass > 5 * Math.Max(bands[0].Mid, bands[0].Treble), "bass energy");
        Check(bands[1].Mid > 5 * Math.Max(bands[1].Bass, bands[1].Treble), "midrange energy");
        Check(bands[2].Treble > 5 * Math.Max(bands[2].Bass, bands[2].Mid), "treble energy");
        Check(Math.Min(bands[3].Bass, bands[3].Treble) > 3 * bands[3].Mid, "mixed bass and treble energy");
        Check(new SampleWave(new byte[rate * 4]).GetEnvelope(4).All(peak => peak.Bands == default), "silent bands");
    }

    private static void Check(bool success, string description)
    {
        if (!success) throw new Exception($"Sample WAV check failed: {description}");
    }

    private static void Throws<T>(Action action, string description) where T : Exception
    {
        try { action(); }
        catch (T) { return; }
        throw new Exception($"Sample WAV check failed: {description}.");
    }
}
