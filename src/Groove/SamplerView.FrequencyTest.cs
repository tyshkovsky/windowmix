using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace WindowMix;

public partial class MainWindow
{
    // Check the actual WPF result, including compact resampling and selection dimming.
    private void CheckFrequencyPixels(FrameworkElement wave,bool reverse=false,int shift=0)
    {
        foreach (double scale in new[]{1,1.5,2})
        {
            int w=(int)(wave.ActualWidth*scale), h=(int)(wave.ActualHeight*scale);
            var shot = new RenderTargetBitmap((int)((Shell.ActualWidth+12)*scale),
                (int)((Shell.ActualHeight+12)*scale),96*scale,96*scale,PixelFormats.Pbgra32);
            shot.Render(Shell);
            var origin = wave.TranslatePoint(new Point(),Shell) + VisualTreeHelper.GetOffset(Shell);
            var pixels = new byte[w*h*4];
            shot.CopyPixels(new Int32Rect((int)(origin.X*scale),(int)(origin.Y*scale),w,h),pixels,w*4,0);
            for (int section=0;section<3;section++)
            {
                int physical=(section+5-shift)%5;
                var rgb = new int[3];
                for (int x=(int)(w*(physical+.25)/5);x<w*(physical+.75)/5;x++)
                {
                    int offset=(h/2*w+x)*4;
                    for (int c=0;c<3;c++) rgb[c]+=pixels[offset+2-c];
                }
                int band=reverse ? 2-section : section;
                RequireDeckCheck(rgb[band]>0 && Array.IndexOf(rgb,rgb.Max())==band,
                    $"Wrong colour on {wave.Name} at {scale}x, section {section}, RGB {string.Join(",",rgb)}");
            }
        }
    }
}

public partial class SamplerView
{
    internal void CheckLaneBounds()
    {
        foreach (var (stem,lane) in stemLanes)
        {
            var routing=grooveRouting[stem];
            foreach (FrameworkElement control in new FrameworkElement[]{lane.Gain.Knob,lane.Gain.Reset,routing.mute,routing.solo,lane.Waveform})
            {
                double y=control.TranslatePoint(new Point(),lane.Row).Y;
                if (control.ActualHeight<15 || y < -1 || y+control.ActualHeight>lane.Row.ActualHeight+1)
                    throw new InvalidOperationException($"{stem} {control.GetType().Name} clipped at {y}+{control.ActualHeight} in {lane.Row.ActualHeight}");
            }
        }
    }

    internal SampleWaveform[] FixtureLanes => StemOrder.Select(stem=>stemLanes[stem].Waveform).ToArray();

    // Five equal sections. The two stereo channels cancel if downmixed.
    private static SampleWave FrequencyFixture(int shift, bool reverse = false)
    {
        const int rate = 44100;
        var bytes = new byte[10*rate*4];
        for (int i=0;i<10*rate;i++)
        {
            double t = (i % (rate*2))/(double)rate;
            double phase = Math.Tau*t;
            int band = (i/(rate*2)+shift)%5;
            if (reverse && band<3) band=2-band;
            double tone = band switch
            {
                0 => Math.Sin(70*phase),
                1 => Math.Sin(800*phase),
                2 => Math.Sin(8000*phase),
                3 => (Math.Sin(70*phase)+Math.Sin(800*phase)+Math.Sin(8000*phase))/3,
                _ => 0
            };
            var level = .78 - .48*(t*2%1);
            WriteStemFixtureFrame(bytes,i,tone*level,-tone*level);
        }
        return new SampleWave(bytes);
    }

    internal static void WriteFrequencyFixture(string first,string second)
    {
        var wave = FrequencyFixture(0);
        wave.WriteWav(first,wave.FullRange,overwrite:true);
        FrequencyFixture(0,true).WriteWav(second,wave.FullRange,overwrite:true);
        using var input = File.OpenRead(first);
        var (audio,peaks) = DeckAnalysis.Read(input,CancellationToken.None);
        var raw = wave.GetEnvelope(640);
        static void Check(bool ok,string message)
        {
            if (!ok) throw new InvalidDataException(message);
        }
        Check(audio.Bands.Length==peaks.Length && peaks.Length<=4096,"Deck bin count");
        for (int i=0;i<5;i++)
        {
            int bin = (2*i+1)*peaks.Length/10;
            var measured = audio.Bands.Skip(bin-8).Take(16).Aggregate(default(WaveformBands),(a,b)=>a+b);
            foreach (var energy in new[]{ measured,raw[64+128*i].Bands })
            {
                float[] values = [energy.Bass,energy.Mid,energy.Treble];
                var total = values.Sum();
                Check(i switch {
                    <3 => values[i] > .94*total,
                    3 => values.All(v=>v>.25*total && v<.4*total),
                    _ => total==0
                },$"Section {i} energy {energy}");
            }
        }
        // Compare each deck peak to an independent PCM min/max pass at the same stride.
        using var reader = new BinaryReader(wave.OpenPcmStream(wave.FullRange));
        for (int bin=0;bin<peaks.Length;bin++)
        {
            float peak=0;
            for (int j=0;j<128*2 && reader.BaseStream.Position<reader.BaseStream.Length;j++)
                peak=Math.Max(peak,Math.Abs(reader.ReadInt16()/32768f));
            Check(peak==peaks[bin],"Amplitude changed");
        }
        // Mono, over the 64 MiB preview cap, ending in an incomplete bin.
        const int frames = 33554432+24000;
        using var longInput = new MemoryStream(44+frames*2);
        using var writer = new BinaryWriter(longInput);
        writer.Write("RIFF"u8); writer.Write(36+frames*2); writer.Write("WAVEfmt "u8);
        writer.Write(16); writer.Write((short)1); writer.Write((short)1);
        writer.Write(48000); writer.Write(96000); writer.Write((short)2); writer.Write((short)16);
        writer.Write("data"u8); writer.Write(frames*2);
        longInput.Position = 44+2*(frames-24000);
        for (int i=0;i<24000;i++) writer.Write((short)(20000*Math.Sin(i*Math.Tau/6)));
        longInput.Position=0;
        var result=DeckAnalysis.Read(longInput,CancellationToken.None);
        var tail=result.Audio.Bands[^1];
        Check(!result.Audio.Cached && result.Peaks.Length<=4096 && result.Audio.Bands.Length==result.Peaks.Length &&
            result.Peaks[^1]>.5 && tail.Treble>10*(tail.Mid+tail.Bass) && result.Audio.Bands[0]==default,"Long overview");
    }

    internal async Task LoadFrequencyFixture()
    {
        var (wave,peaks,group) = await Task.Run(() =>
        {
            var take=FrequencyFixture(0);
            var lanes=StemOrder.Select((stem,i)=>(stem,wave:FrequencyFixture(i))).ToDictionary(p=>p.stem,p=>p.wave);
            return (take,take.GetEnvelope(640),CollectStems(take,take.FullRange,lanes,CancellationToken.None));
        });
        LoadAppearanceFixture(wave,peaks);
        SampleName.Text="Low Mid High Mix";
        CacheStemTake(wave,group);
        ShowFixtureStems(true);
    }

    internal void ShowFixtureStems(bool active)
    {
        SetStemMixerActive(active);
        SetPlaybackPosition(.47);
        UpdateButtons();
    }
}
