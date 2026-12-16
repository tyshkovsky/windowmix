using System.IO;
using System.Runtime.InteropServices;
using NAudio.Dsp;

namespace WindowMix;

internal sealed record MapNote(int Key, int Start, int End, int Velocity)
{
    internal static string Name(int key) => "C C♯ D D♯ E F F♯ G G♯ A A♯ B".Split(' ')[key % 12] + (key / 12 - 1);
    internal static double Hz(int key) => 440 * Math.Pow(2, (key - 69) / 12d);
}

// Times are integer milliseconds from the start of the rendered range.
internal sealed record NoteMap(int Duration, byte[,] Energy, List<MapNote> Notes)
{
    internal List<MapNote> Chords { get; init; } = [];
    internal const int Low = 24, High = 96, Hop = 20;
    internal static NoteMap Analyze(SamplerRender audio)
    {
        var wave = audio.Wave;
        var rate = wave.SampleRate;
        int frames = audio.Range.FrameCount, channels = wave.Channels;
        var duration = Math.Max(1, (int)Math.Round(frames * 1000d / rate));
        var columns = (duration + Hop - 1) / Hop;
        var map = new NoteMap(duration, new byte[columns, High - Low + 1], []);
        using var stream = wave.OpenPcmStream(audio.Range);
        var bytes = new byte[frames * channels * 2];
        stream.ReadExactly(bytes);
        var samples = MemoryMarshal.Cast<byte, short>(bytes);
        // Use the stronger channel to avoid cancellation in opposite-polarity stereo.
        double l = 0, r = 0;
        for (int i = 0; i < samples.Length; i += channels)
        {
            l += samples[i] * samples[i];
            r += samples[i + channels - 1] * samples[i + channels - 1];
        }
        int side = l >= r ? 0 : channels - 1;
        var signal = new float[frames / 4];
        for (int i = 0; i < signal.Length; i++)
            for (int j = 0; j < 4; j++)
                signal[i] += samples[(i * 4 + j) * channels + side] / 131072f;

        const int size = 4096, window = 1152;
        var fft = new Complex[size];
        var hann = Enumerable.Range(0, window).Select(i => (float)(.5 - .5 * Math.Cos(2*Math.PI*i/(window-1)))).ToArray();
        double bin = rate / (4d * size);
        var bins = Enumerable.Range(Low, High-Low+1).Select(k => (int)Math.Round(MapNote.Hz(k)/bin)).ToArray();
        var tracker = new ChordTracker(bin);
        var mag = new double[size / 2];
        int active = -1, start = 0;
        double level = 0;
        for (int col = 0; col <= columns; col++)
        {
            int key = -1, center = (int)((col + .5) * Hop * rate / 4000d);
            double rms = 0;
            if (col < columns)
            {
                Array.Clear(fft);
                for (int i = 0; i < window; i++)
                {
                    int j = center + i - window/2;
                    if ((uint)j >= signal.Length) continue;
                    fft[i].X = signal[j] * hann[i];
                    if (Math.Abs(i-window/2) < 110) rms += signal[j]*signal[j];
                }
                rms = Math.Sqrt(rms / 220);
                FastFourierTransform.FFT(true, 12, fft);
                double peak = 0;
                for (int i = 1; i < mag.Length; i++)
                {
                    mag[i] = Math.Sqrt(fft[i].X*fft[i].X + fft[i].Y*fft[i].Y);
                    peak = Math.Max(peak, mag[i]);
                }
                for (int row = 0; row < bins.Length; row++)
                    map.Energy[col,row] = (byte)Math.Clamp(240 + 80*Math.Log10(mag[bins[row]] + 1e-8),0,255);
                tracker.Observe(col*Hop,mag,peak,rms);
                if (rms > .004 && peak > .0002)
                    for (int i = bins[0]; i <= bins[^1]; i++)
                    {
                        if (mag[i] < peak*.48 || mag[i] <= mag[i-1] || mag[i] < mag[i+1]) continue;
                        var offset = .5*(mag[i+1]-mag[i-1])/(2*mag[i]-mag[i+1]-mag[i-1]);
                        key = Math.Clamp((int)Math.Round(69 + 12*Math.Log2((i+offset)*bin/440)),Low,High);
                        break;
                    }
            }
            if (key != active)
            {
                int end = Math.Min(duration,col*Hop);
                if (active >= 0 && end-start >= 60)
                    map.Notes.Add(new(active,start,end,(int)Math.Clamp(Math.Round(127*Math.Sqrt(level*1.41)),1,127)));
                active = key;
                start = end;
                level = 0;
            }
            level = Math.Max(level,rms);
        }
        return map with { Chords = tracker.Finish(duration) };
    }

    internal static byte[] Midi(IEnumerable<MapNote> chosen, int bpm)
    {
        int tempo = (int)Math.Round(60000000d / bpm);
        int Tick(int ms) => (int)Math.Round(ms * 480000d / tempo);
        var events = new List<(int Tick, int Status, int Key, int Velocity)>();
        foreach (var group in chosen.GroupBy(n => n.Key))
        {
            int previous = -1;
            foreach (var n in group.OrderBy(n => n.Start))
            {
                int start = Tick(n.Start), end = Math.Max(start+1, Tick(n.End));
                if (start < previous) throw new InvalidOperationException("Separate overlapping notes of the same pitch.");
                events.Add((start,144,n.Key,n.Velocity));
                events.Add((end,128,n.Key,0));
                previous = end;
            }
        }
        if (events.Count == 0) throw new InvalidOperationException("Select notes first.");
        using var track = new MemoryStream();
        track.Write([0,255,81,3,(byte)(tempo>>16),(byte)(tempo>>8),(byte)tempo]);
        int last = 0;
        foreach (var e in events.Order())
        {
            Delta(e.Tick-last);
            track.Write([(byte)e.Status,(byte)e.Key,(byte)e.Velocity]);
            last = e.Tick;
        }
        track.Write([0,255,47,0]);
        using var file = new MemoryStream();
        file.Write("MThd"u8);
        file.Write([0,0,0,6,0,0,0,1,1,224]);
        file.Write("MTrk"u8);
        for (int shift = 24; shift >= 0; shift -= 8) file.WriteByte((byte)(track.Length >> shift));
        track.WriteTo(file);
        return file.ToArray();

        void Delta(int value, bool continuation = false)
        {
            if (value >= 128) Delta(value >> 7,true);
            track.WriteByte((byte)((value & 127) | (continuation ? 128 : 0)));
        }
    }
}
