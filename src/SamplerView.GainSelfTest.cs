using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;

namespace WindowMix;

public partial class SamplerView
{
    private async Task<object> CheckGain(string folder,SamplerHost host)
    {
        const int frames=44100;
        static SampleWave Signal(int value)
        {
            var bytes=new byte[frames*4];
            for (int i=0;i<frames;i++)
            {
                BitConverter.TryWriteBytes(bytes.AsSpan(4*i),(short)value);
                BitConverter.TryWriteBytes(bytes.AsSpan(4*i+2),(short)-value);
            }
            return new(bytes);
        }
        static void Check(bool state,string label)
        {
            if (!state) throw new InvalidOperationException(label);
        }
        static int At(int input,double db) => (int)Math.Round(input*Math.Pow(10,db/20));
        var owner=Window.GetWindow(this);
        owner.Width=1180;
        owner.Height=510;
        var take=Signal(4000);
        CommitCompletedTake(take,take.GetEnvelope(120),SampleCaptureSource.DeckA,false);
        UpdateButtons();
        var reports=new List<object>();
        void Layout(string label,GainControl control)
        {
            control.BringIntoView();
            Window.GetWindow(this).UpdateLayout();
            var knob=control.Knob;
            Check(knob.IsVisible && knob.IsEnabled && knob.ActualHeight>=16 && knob.ActualWidth>=24 &&
                knob.Focusable && AutomationProperties.GetName(knob).Contains("decibels") &&
                control.Reset.IsVisible && control.Reset.ActualWidth>=52,label+" layout "+knob.ActualHeight);
            reports.Add(new {label,knob.ActualWidth,knob.ActualHeight});
        }
        async Task Wav(string label,int value,SamplerStem? lane=null)
        {
            var expected=Signal(value);
            string file=Path.Combine(folder,label+".wav");
            if (lane.HasValue) await WriteStemLaneWav(lane.Value,file);
            else await WriteSelectionWav(take,file);
            var drop=lane.HasValue ? await PrepareStemLaneDrag(lane.Value,"gain.wav") : PrepareSelectionDrag(take,"gain.wav");
            Check(SamplerFileDropCheck.Matches(CreateFileDrop(file),expected,expected.FullRange) &&
                SamplerFileDropCheck.Matches(drop,expected,expected.FullRange),label+" WAV / native drop");
        }
        Layout("raw dock",rawGain);
        Check(rawGain.Knob.Value==0,"Raw default");
        await Wav("unity",4000);
        rawGain.Knob.Value=6;
        Check(History!.Undo() && RawDb==0 && History.Redo() && RawDb==6,"Raw gain journal");
        int boost=At(4000,6);
        await Wav("raw",boost);
        await StartPreview();
        byte[] Read()
        {
            var data=new byte[512*4];
            Check(previewAudio!.Read(data,0,data.Length)==data.Length,"Preview read");
            return data;
        }
        Check(BitConverter.ToInt16(Read())==boost,"Raw preview");
        rawGain.Knob.Value=-6;
        var ramp=Read();
        Check(BitConverter.ToInt16(ramp)>boost-50 && BitConverter.ToInt16(ramp,220*4)==At(4000,-6),"Raw ramp");
        StopPreview();
        await Wav("attenuate",At(4000,-6));
        rawGain.Reset.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Check(RawDb==0,"Unity reset");
        rawGain.Knob.Value=6;
        host.PopOut();
        var floating=Window.GetWindow(this);
        floating.Width=365;
        Layout("raw float",rawGain);
        host.Dock();
        GrooveMode(true);
        Layout("raw compact",rawGain);
        GrooveMode(false);
        var inputs=new[]{1000,2000,3000,4000};
        var levels=new[]{6d,-6d,3d,-3d};
        var tracks=inputs.Select(value=>{
            var wave=Signal(value);
            return new StemTrack(wave,wave.GetEnvelope(120));
        }).ToArray();
        var group=new StemTakeSet(take.FullRange,tracks);
        CacheStemTake(take,group);
        ShowGroup(group);
        Check(RawDb==0 && !rawGain.IsVisible,"Stacked raw gain");
        await Wav("mix-unity",10000);
        for (int i=0;i<4;i++)
        {
            var stem=StemOrder[i];
            var lane=stemLanes[stem];
            Layout(stem+" dock",lane.Gain);
            Check(lane.Gain.Knob.Value==0,"Stem default");
            lane.Gain.Knob.Value=levels[i];
            Check(History.Undo() && lane.Gain.Knob.Value==0 && History.Redo() && lane.Gain.Knob.Value==levels[i],"Stem journal");
            await Wav(stem.ToString(),At(inputs[i],levels[i]),stem);
        }
        int Sum(params int[] indices) => (int)Math.Round(indices.Sum(i=>inputs[i]*Math.Pow(10,levels[i]/20)));
        int mixed=Sum(0,1,2,3);
        await Wav("mixed",mixed);
        await StartPreview();
        Check(BitConverter.ToInt16(Read())==mixed,"Mix preview");
        var voice=stemLanes[SamplerStem.Vocals];
        voice.Gain.Knob.Value=0;
        var live=Read();
        Check(Math.Abs(BitConverter.ToInt16(live)-mixed)<8 && BitConverter.ToInt16(live,220*4)==1000+Sum(1,2,3),"Stem ramp");
        StopPreview();
        await Wav("voice-reset",1000,SamplerStem.Vocals);
        voice.Gain.Knob.Value=6;
        ClickStemButton(voice.Mute);
        await Wav("muted",Sum(1,2,3));
        ClickStemButton(stemLanes[SamplerStem.Bass].Solo);
        await Wav("solo",Sum(2));
        await Wav("independent",At(1000,6),SamplerStem.Vocals);
        Check(ReferenceEquals((await GetStemLaneRender(CaptureStemLaneExport(SamplerStem.Bass) with { GainDb=0 })).Wave,tracks[2].Wave),"Analysis gain");
        host.PopOut();
        Window.GetWindow(this).Width=365;
        foreach (var lane in stemLanes.Values) Layout("floating stem",lane.Gain);
        host.Dock();
        GrooveMode(true);
        foreach (var (stem,lane) in stemLanes)
        {
            Layout(stem+" compact",lane.Gain);
            var route=grooveRouting[stem];
            Check(route.mute.IsVisible && route.solo.IsVisible && lane.Waveform.ActualWidth>100,"Compact routing");
        }
        GrooveMode(false);
        SetStemMixerActive(false);
        Check(RawDb==6 && ReferenceEquals(take,sample),"Raw restore");
        var hot=Signal(20000);
        CommitCompletedTake(hot,hot.GetEnvelope(120),SampleCaptureSource.Mix,false);
        Check(RawDb==0,"New take inherited gain");
        rawGain.Knob.Value=18;
        await StartPreview();
        var clipped=Read();
        Check(BitConverter.ToInt16(clipped)==32767 && BitConverter.ToInt16(clipped,2)==-32768,"Saturation");
        StopPreview();
        var path=Path.Combine(folder,"clipped.wav");
        await WriteSelectionWav(hot,path);
        var saved=File.ReadAllBytes(path);
        Check(saved.AsSpan(44,clipped.Length).SequenceEqual(clipped) &&
            SamplerFileDropCheck.MatchesFile(PrepareSelectionDrag(hot,"clipped.wav"),".wav",
                file=>File.ReadAllBytes(file).SequenceEqual(saved)),"Clipped WAV / native drop");
        Check(RestorePreviousTake() && RawDb==6,"Take recall");
        return new {passed=true,boost,cut=At(4000,-6),mixed,muted=Sum(1,2,3),solo=Sum(2),reports};
    }
}
