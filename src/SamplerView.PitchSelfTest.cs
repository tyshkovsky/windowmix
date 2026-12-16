using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;

namespace WindowMix;

internal sealed partial class NoteMapWindow
{
    internal async Task<SampleWave> CheckPitchPreview(string capture)
    {
        SamplerView.SilentPreview? player=null;
        testPreview=r=>player=new(r);
        try
        {
            Play(audio,0,"Source");
            if (player?.Rendered!=audio) throw new InvalidOperationException("Source bypass");
            await RenderPitch(false);
            if (player==null || player.Rendered==audio || transport!="Corrected")
                throw new InvalidOperationException("Corrected preview");
            player.PositionFrames=8820;
            UpdateCursor();
            if (Math.Abs(Canvas.GetLeft(cursor)/Scale-200)>.01) throw new InvalidOperationException("Corrected clock");
            Width=MinWidth;
            Height=MinHeight;
            await Dispatcher.InvokeAsync(UpdateLayout,System.Windows.Threading.DispatcherPriority.ApplicationIdle);
            player.PositionFrames=66150;
            UpdateCursor();
            await Dispatcher.InvokeAsync(UpdateLayout,System.Windows.Threading.DispatcherPriority.ApplicationIdle);
            double top=Y(selected.Single().Key)-viewport.VerticalOffset;
            if (top<0 || top+Row>viewport.ViewportHeight)
                throw new InvalidOperationException("Selected note outside compact viewport");
            double x=Canvas.GetLeft(cursor)-viewport.HorizontalOffset;
            if (viewport.HorizontalOffset<=0 || x<0 || x>viewport.ViewportWidth || !cursor.IsVisible ||
                !commit.IsVisible || !undoPitch.IsEnabled || viewport.ViewportHeight<50)
                throw new InvalidOperationException("Compact pitch follow");
            var bitmap=new System.Windows.Media.Imaging.RenderTargetBitmap((int)ActualWidth,(int)ActualHeight,
                96,96,System.Windows.Media.PixelFormats.Pbgra32);
            bitmap.Render((UIElement)Content);
            var encoder=new System.Windows.Media.Imaging.PngBitmapEncoder();
            encoder.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(bitmap));
            using (var stream=File.Create(capture)) encoder.Save(stream);
            player.Finish();
            await Dispatcher.InvokeAsync(()=>{},System.Windows.Threading.DispatcherPriority.ApplicationIdle);
            if (!player.Disposed || clock.IsEnabled || cursor.IsVisible)
                throw new InvalidOperationException("Pitch transport did not reset on end");
            return player.Rendered.Wave;
        }
        finally { Stop(); testPreview=null; }
    }
}

public partial class SamplerView
{
    private async Task<object> CheckPitch(string folder)
    {
        static void Check(bool ok,string error) { if (!ok) throw new InvalidOperationException(error); }
        static byte[] Bytes(SampleWave wave,SampleRange range)
        {
            using var stream=wave.OpenPcmStream(range);
            var result=new byte[range.FrameCount*4];
            stream.ReadExactly(result);
            return result;
        }
        static double Frequency(byte[] bytes,int side)
        {
            var pcm=MemoryMarshal.Cast<byte,short>(bytes.AsSpan());
            int first=-1,last=0,count=0;
            for (int i=13230;i<35280;i++)
                if (pcm[i*2+side]>0 && pcm[i*2+side-2]<=0)
                {
                    if (first<0) first=i;
                    last=i;
                    count++;
                }
            return 44100d*(count-1)/(last-first);
        }
        var results=new List<object>();
        foreach (bool stem in new[]{false,true})
        {
            int delta=stem ? -4 : 3;
            var bytes=new byte[44100*4*2];
            for (int i=0;i<88200;i++)
            {
                double t=i/44100d;
                double hz=t<1.2 ? 221.3 : 330;
                if (t<.3 || t>=1.1 && t<1.3 || t>=1.7) continue;
                double a=2*Math.PI*hz*t;
                short value=(short)(9000*Math.Sin(a)+2200*Math.Sin(2*a)+800*Math.Sin(3*a));
                BitConverter.TryWriteBytes(bytes.AsSpan(i*4),value);
                BitConverter.TryWriteBytes(bytes.AsSpan(i*4+2),(short)(-value/2));
            }
            var input=new SampleWave(bytes);
            var parent=stem ? new SampleWave(new byte[bytes.Length]) : input;
            var region=new SampleRange(4410,79380);
            var original=Bytes(input,region);
            LoadSample(parent,parent.GetEnvelope(120),SampleCaptureSource.Mix);
            if (stem)
            {
                var group=new StemTakeSet(parent.FullRange,StemOrder.Select(lane=>{
                    var wave=lane==SamplerStem.Bass ? input : parent;
                    return new StemTrack(wave,wave.GetEnvelope(120));
                }).ToArray());
                CacheStemTake(parent,group);
                SetStemMixerActive(true);
            }
            SetSelectionFrames(parent,region.StartFrame,region.EndFrame);
            UpdateButtons();
            SampleWave? audition=null;
            MapNote? note=null;
            inspectPitch=async (editor,data)=>{
                Check(data.Notes.Count==2 && data.Notes[0].Key==57,"Detection");
                note=data.Notes[0];
                editor.Mode.SelectedIndex=2;
                editor.Toggle(note);
                editor.Shift(delta);
                try { editor.Shift(Math.Sign(delta)*7); throw new Exception("Shift limit missing"); }
                catch (InvalidOperationException ex) when (ex.Message.Contains("±6")) { }
                editor.UndoPitch();
                Check(editor.VisibleNotes[0]==note,"Undo");
                editor.Toggle(note);
                editor.Shift(delta);
                editor.Mode.SelectedIndex=0;
                Check(editor.VisibleNotes[0]==note,"MIDI changed");
                editor.Mode.SelectedIndex=2;
                Check(editor.VisibleNotes[0].Key==57+delta,"Lost pitch edit");
                editor.Toggle(editor.VisibleNotes[0]);
                string midi=Path.Combine(folder,$"shift-{delta}.mid");
                editor.Save(midi);
                Check(new NAudio.Midi.MidiFile(midi,true).Events[0].OfType<NAudio.Midi.NoteOnEvent>().Single().NoteNumber==57+delta,"Pitch MIDI");
                audition=await editor.CheckPitchPreview(Path.Combine(folder,$"pitch-{delta}.png"));
                await editor.RenderPitch(true);
            };
            var button=stem ? noteButtons[SamplerStem.Bass] : MapButton;
            button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await WaitForCondition(()=>!mapping);
            inspectPitch=null;
            Check(audition!=null && sample!=parent && sample?.FrameCount==region.FrameCount,SamplerStatus.Text);
            var take=sample!;
            var outputBytes=Bytes(take,take.FullRange);
            Check(Bytes(audition!,audition!.FullRange).SequenceEqual(outputBytes),"A/B render mismatch");
            Check(Bytes(input,region).SequenceEqual(original),"Source changed");
            int start=(int)Math.Round(note!.Start*44.1),end=(int)Math.Round(note.End*44.1);
            Check(outputBytes.AsSpan(0,(start+1)*4).SequenceEqual(original.AsSpan(0,(start+1)*4)) &&
                outputBytes.AsSpan((end-1)*4).SequenceEqual(original.AsSpan((end-1)*4)),"Edges or unedited audio changed");
            double expected=221.3*Math.Pow(2,delta/12d);
            double left=Frequency(outputBytes,0),right=Frequency(outputBytes,1);
            Check(Math.Abs(left-expected)<1 && Math.Abs(right-expected)<1,$"Wrong pitch {left} / {right}");
            for (int i=0;i<outputBytes.Length;i+=4)
                Check(Math.Abs(BitConverter.ToInt16(outputBytes,i)+2*BitConverter.ToInt16(outputBytes,i+2))<=3,"Stereo relationship");
            string file=Path.Combine(folder,$"pitch-{delta}.wav");
            await WriteSelectionWav(take,file);
            Check(SamplerFileDropCheck.Matches(CreateFileDrop(file),take,take.FullRange) &&
                SamplerFileDropCheck.Matches(PrepareSelectionDrag(take,$"pitch-drag-{delta}.wav"),take,take.FullRange),"Pitch WAV");
            Check(RestorePreviousTake() && sample==parent && Selection(parent)==region,"Restore source");
            results.Add(new {stem,delta,expected,left,right,take.FrameCount,start,end});
        }
        var sweep=new List<object>();
        foreach (var (key,step) in new[]{(33,6),(45,-6),(69,1),(81,-1)})
        {
            double hz=MapNote.Hz(key);
            var pcm=new byte[44100*4];
            for (int i=0;i<44100;i++)
            {
                short v=(short)(10000*Math.Sin(2*Math.PI*hz*i/44100));
                BitConverter.TryWriteBytes(pcm.AsSpan(i*4),v);
                BitConverter.TryWriteBytes(pcm.AsSpan(i*4+2),v);
            }
            var input=new SampleWave(pcm);
            var note=new MapNote(key,0,1000,90);
            var watch=System.Diagnostics.Stopwatch.StartNew();
            var shifted=NotePitch.Render(new(input,input.FullRange),[note],[note with { Key=key+step }]);
            watch.Stop();
            double actual=Frequency(Bytes(shifted,shifted.FullRange),0);
            double cents=1200*Math.Log2(actual/MapNote.Hz(key+step));
            Check(shifted.FrameCount==44100 && Math.Abs(cents)<2,$"Pitch sweep {key} {cents}");
            sweep.Add(new {key,step,actual,cents,renderMs=watch.Elapsed.TotalMilliseconds});
        }
        return new {passed=true,results,sweep,stereo=true,undo=true,preview=true,wav=true,midi=true};
    }
}
