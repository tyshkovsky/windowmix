using System.Runtime.InteropServices;

namespace WindowMix;

// Two fractional read heads one local period apart. Crossfade at each
// wrap so pitch changes without advancing the underlying phrase clock.
internal static class NotePitch
{
    internal const int Limit = 6;
    internal static SampleWave Render(SamplerRender source, IReadOnlyList<MapNote> detected, IReadOnlyList<MapNote> edited)
    {
        int rate = source.Wave.SampleRate, channels = source.Wave.Channels;
        var bytes = new byte[checked(source.Range.FrameCount*channels*2)];
        using (var stream = source.Wave.OpenPcmStream(source.Range)) stream.ReadExactly(bytes);
        var pcm = MemoryMarshal.Cast<byte,short>(bytes.AsSpan());
        int Frame(int ms) => Math.Clamp((int)Math.Round(ms*rate/1000d),0,source.Range.FrameCount);
        for (int i=0;i<detected.Count;i++)
        {
            var n = detected[i];
            int delta = edited[i].Key-n.Key;
            if (delta==0) continue;
            if (Math.Abs(delta)>Limit) throw new InvalidOperationException("Keep pitch changes within ±6 semitones.");
            int start = Frame(n.Start), length = Frame(n.End)-start;
            var region = pcm.Slice(start*channels,length*channels);
            Shift(region.ToArray(),region,channels,rate,rate/MapNote.Hz(n.Key),Math.Pow(2,delta/12d));
        }
        return new(bytes,rate,channels);
    }

    private static void Shift(short[] input,Span<short> output,int channels,int rate,double nominal,double ratio)
    {
        int frames=input.Length/channels;
        if (frames<4*nominal) throw new InvalidOperationException("Choose a longer note (at least four cycles).");
        double l=0,r=0;
        for (int i=0;i<input.Length;i+=channels)
        {
            l+=input[i]*input[i];
            r+=input[i+channels-1]*input[i+channels-1];
        }
        int side=l>=r ? 0 : channels-1;
        double Read(double frame,int c)
        {
            frame=Math.Clamp(frame,0,frames-1);
            int i=(int)frame, j=Math.Min(frames-1,i+1);
            return input[i*channels+c]*(1-(frame-i))+input[j*channels+c]*(frame-i);
        }

        // Refine the rounded MIDI estimate using the strongest channel.
        // Apply exactly the same delays to both sides, even in anti-phase.
        double Period(int center)
        {
            int radius=(int)Math.Max(rate*.012,nominal*1.6);
            int low=(int)(nominal*.94),high=(int)Math.Ceiling(nominal*1.06);
            int end=Math.Min(frames-high-1,center+radius);
            double Error(int lag)
            {
                double sum=0;
                for (int i=Math.Max(0,center-radius);i<end;i+=Math.Max(1,low/32))
                {
                    double diff=input[i*channels+side]-input[(i+lag)*channels+side];
                    sum+=diff*diff;
                }
                return sum;
            }
            int best=low;
            double min=Error(low);
            for (int lag=low+1;lag<=high;lag++)
            {
                double value=Error(lag);
                if (value<min) { best=lag; min=value; }
            }
            if (best==low || best==high) return nominal;
            double a=Error(best-1)-min,b=Error(best+1)-min;
            return best+(a-b)/Math.Max(1,2*(a+b));
        }

        int hop=Math.Max(1,rate/40);
        double fade=Math.Min(frames*.4,Math.Max(rate*.012,nominal*1.1));
        double phase=0, period=Period(0), target=period;
        for (int i=0;i<frames;i++)
        {
            if (i%hop==0) target=Period(i+hop/2);
            period+=(target-period)/(hop-i%hop);
            double mix=.5-.5*Math.Cos(Math.PI*phase);
            double wet=.5-.5*Math.Cos(Math.PI*Math.Min(1,Math.Min(i,frames-1-i)/fade));
            double ahead=i+phase*period;
            for (int c=0;c<channels;c++)
            {
                int index=i*channels+c;
                double shifted=Read(ahead,c)*(1-mix)+Read(ahead-period,c)*mix;
                output[index]=(short)Math.Round(input[index]*(1-wet)+shifted*wet);
            }
            phase+=(ratio-1)/period;
            phase-=Math.Floor(phase);
        }
    }
}
