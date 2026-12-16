using System.Runtime.InteropServices;

namespace WindowMix;

// The playback thread owns the ramp. The UI only publishes a new target.
internal sealed class SamplerGain(int rate, int channels, double initialDb)
{
    internal const double Limit = 18;
    private float target = Linear(initialDb);
    private float level = Linear(initialDb);
    internal static float Linear(double db) => double.IsFinite(db) && Math.Abs(db)<=Limit
        ? (float)Math.Pow(10,db/20) : throw new ArgumentOutOfRangeException(nameof(db));

    internal void Set(double db) => Volatile.Write(ref target, Linear(db));

    private float destination = Linear(initialDb);
    private float step;
    private int remaining;
    internal void Process(Span<byte> buffer)
    {
        float next = Volatile.Read(ref target);
        if (next != destination)
        {
            destination = next;
            remaining = Math.Max(1,rate/200);
            step = (next-level)/remaining;
        }
        if (level==1 && remaining==0) return;
        var samples = MemoryMarshal.Cast<byte,short>(buffer);
        for (int i=0;i<samples.Length;i+=channels)
        {
            if (remaining>0) level = --remaining==0 ? destination : level+step;
            for (int c=0;c<channels;c++)
                samples[i+c]=(short)Math.Clamp(MathF.Round(samples[i+c]*level),short.MinValue,short.MaxValue);
        }
    }

    internal static SamplerRender Render(SamplerRender input,double db,CancellationToken token=default)
    {
        if (db==0) return input;
        var source=input.Wave;
        var gain=new SamplerGain(source.SampleRate,source.Channels,db);
        using var stream=source.OpenPcmStream(input.Range);
        var pcm=new byte[checked((int)stream.Length)];
        for (int offset=0;offset<pcm.Length;offset+=16384)
        {
            token.ThrowIfCancellationRequested();
            var block=pcm.AsSpan(offset,Math.Min(16384,pcm.Length-offset));
            stream.ReadExactly(block);
            gain.Process(block);
        }
        var wave=new SampleWave(pcm,source.SampleRate,source.Channels);
        return new(wave,wave.FullRange);
    }
}
