using System.IO;
using System.Windows;
using System.Windows.Controls;
using NAudio.Midi;

namespace WindowMix;

public partial class SamplerView
{
    private async Task<object> CheckNotes(string folder)
    {
        static void Check(bool ok,string detail) { if (!ok) throw new InvalidOperationException(detail); }
        static SampleWave Fixture(params (int Key,int Start,int End,int Gain)[] notes)
        {
            var bytes = new byte[44100*4*2];
            for (int i=0;i<88200;i++)
            {
                double value = 0;
                foreach (var n in notes)
                    if (i*1000 >= n.Start*44100 && i*1000 < n.End*44100)
                        value += n.Gain*Math.Sin(2*Math.PI*MapNote.Hz(n.Key)*i/44100);
                for (int c=0;c<2;c++) BitConverter.TryWriteBytes(bytes.AsSpan(i*4+2*c),(short)value);
            }
            return new(bytes);
        }

        static NoteMap Analyze(SampleWave wave) => NoteMap.Analyze(new(wave,wave.FullRange));
        Check(Analyze(Fixture()).Notes.Count == 0,"Silence produced notes");
        var chord = Analyze(Fixture((60,100,900,5000),(64,100,900,5000),(67,100,900,5000)));
        foreach (int pitch in new[]{60,64,67})
            Check(chord.Energy[20,pitch-NoteMap.Low] > 45,"Chord peak missing");
        var chordFile = Path.Combine(folder,"manual-chord.mid");
        var chordEditor = new NoteMapWindow(chord,new(Fixture(),new(0,88200)),"Chord",folder);
        foreach (var pitch in new[]{60,64,67}) chordEditor.Add(pitch,100);
        chordEditor.Save(chordFile);
        chordEditor.Close();
        var chordEvents = new MidiFile(chordFile,true).Events[0].OfType<NoteOnEvent>().ToArray();
        Check(chordEvents.Select(e=>e.NoteNumber).SequenceEqual(new[]{60,64,67}) &&
            chordEvents.All(e=>e.AbsoluteTime==96 && e.NoteLength==240),"Manual chord export");
        var melodic = Analyze(Fixture((40,100,400,7000),(57,550,850,9000),(76,1000,1300,11000)));
        Check(melodic.Notes.Select(n=>n.Key).SequenceEqual(new[]{40,57,76}),"Bass/voice/lead range");
        var raw = Fixture((69,500,900,7000),(72,1100,1500,14000));
        var bass = Fixture((45,300,700,6000),(48,900,1300,13000));
        var selection = new SampleRange(17640,70560);
        // Map identical PCM twice. Silence on the second parent catches accidental raw fallback.
        var phrase = Fixture((69,500,700,7000),(69,900,1100,11000),(72,1200,1500,14000));
        var split = new SampleRange(8820,88200);
        var silent = Fixture();
        var cached = new StemTakeSet(split,StemOrder.Select(stem => {
            var clip = CopySelection(stem==SamplerStem.Bass ? phrase : silent,split);
            return new StemTrack(clip,clip.GetEnvelope(120));
        }).ToArray());
        var matched = new List<object>();
        foreach (bool lane in new[]{false,true})
        {
            var parent = lane ? silent : phrase;
            LoadSample(parent,parent.GetEnvelope(120),SampleCaptureSource.Mix);
            if (lane) { CacheStemTake(parent,cached); SetStemMixerActive(true); }
            SetSelectionFrames(parent,selection.StartFrame,selection.EndFrame);
            UpdateButtons();
            var name = lane ? "matched-bass" : "matched-raw";
            var button = lane ? noteButtons[SamplerStem.Bass] : MapButton;
            bool verified = false;
            inspectMap = (editor,data) =>
            {
                Check(data.Duration==1200 && data.Notes.Select(n=>n.Key).SequenceEqual(new[]{69,69,72}),
                    $"{name} repeated pitch or lane");
                editor.CheckTransport();
                var original = data.Notes.ToArray();
                editor.Toggle(original[2]);
                editor.Shift(1);
                editor.Toggle(original[0]);
                editor.Toggle(original[1]);
                var file = Path.Combine(folder,name+".mid");
                editor.Save(file);
                string? drag = null;
                Check(SamplerFileDropCheck.MatchesFile(editor.MidiDrop(),".mid",path => {
                    drag = Path.GetRelativePath(folder,path);
                    return File.ReadAllBytes(file).SequenceEqual(File.ReadAllBytes(path));
                }),"Native MIDI payload");
                var midi = new MidiFile(file,true);
                var notes = midi.Events[0].OfType<NoteOnEvent>().Where(n=>n.Velocity>0).ToArray();
                Check(midi.FileFormat==0 && midi.DeltaTicksPerQuarterNote==480 &&
                    notes.Select(n=>n.NoteNumber).SequenceEqual(new[]{69,69,73}) &&
                    notes.Select(n=>n.AbsoluteTime).SequenceEqual(new long[]{96,480,768}) &&
                    notes.Select(n=>n.NoteLength).SequenceEqual(new[]{192,192,288}) &&
                    notes.Select(n=>n.Velocity).SequenceEqual(original.Select(n=>n.Velocity)),name+" MIDI events");
                matched.Add(new {name,drag,original});
                verified = true;
            };
            Check(button.IsEnabled,"Map disabled");
            button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await WaitForCondition(()=>!mapping);
            inspectMap = null;
            Check(verified,SamplerStatus.Text);
            Check(sample==parent && Selection(parent)==selection && stemSplit==null &&
                (lane ? CurrentStemSet==cached && cached.Solo==null : !StemMixerActive),"Source or split changed");
        }
        Check(!Directory.EnumerateFiles(folder,"*.wav",SearchOption.AllDirectories).Any(),"Unexpected WAV");
        LoadSample(raw,raw.GetEnvelope(120),SampleCaptureSource.Mix);
        SetSelectionFrames(raw,selection.StartFrame,selection.EndFrame);
        UpdateButtons();
        var reports = new List<object>();
        async Task Run(Button button,int expected)
        {
            bool passed = false;
            inspectMap = (editor,data) =>
            {
                Check(data.Duration == 1200 && data.Notes.Count == 2, $"Region: {data.Duration}, {string.Join(",",data.Notes)}");
                var first = data.Notes[0];
                var next = data.Notes[1];
                Check(first.Key == expected && next.Key == expected+3 && first.Velocity < next.Velocity,"Wrong lane or dynamics");
                Check(Math.Abs(first.Start-100)<=20 && Math.Abs(next.Start-700)<=20 &&
                    Math.Abs(first.End-500)<=20 && Math.Abs(next.End-1100)<=20,"Timing or rest");
                editor.Toggle(first);
                editor.Toggle(next);
                editor.Toggle(next);
                editor.Shift(1);
                editor.Move(1,false);
                editor.Move(-1,true);
                editor.Add(expected+7,710);
                var tone = editor.Synthesize();
                Check(ToneAmplitude(new(tone.Wave,new SampleRange(0,11025)),(int)Math.Round(MapNote.Hz(expected+1)))>.01,"Pitch audition");
                var file = Path.Combine(folder,$"map-{expected}.mid");
                editor.Save(file);
                var payload = editor.MidiDrop();
                Check(SamplerFileDropCheck.MatchesFile(payload,".mid", path =>
                    File.ReadAllBytes(file).SequenceEqual(File.ReadAllBytes(path))),"Native MIDI drop differs from Save");
                editor.ApplyGrid();
                Check(data.Notes[0].Start==125 && data.Notes[0].End==500,"Snap");
                editor.UpdateLayout();
                var bitmap = new System.Windows.Media.Imaging.RenderTargetBitmap((int)editor.ActualWidth,(int)editor.ActualHeight,
                    96,96,System.Windows.Media.PixelFormats.Pbgra32);
                bitmap.Render((UIElement)editor.Content);
                var encoder = new System.Windows.Media.Imaging.PngBitmapEncoder();
                encoder.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(bitmap));
                using var capture = File.Create(Path.Combine(folder,$"map-{expected}.png"));
                encoder.Save(capture);
                var midi = new MidiFile(file,true);
                var events = midi.Events[0].OfType<NoteOnEvent>().Where(n=>n.Velocity>0).ToArray();
                Check(midi.FileFormat==0 && midi.DeltaTicksPerQuarterNote==480 && events.Length==2 &&
                    events[0].NoteNumber==expected+1 && events[0].Velocity==first.Velocity &&
                    events[0].AbsoluteTime==(long)Math.Round((first.Start+10)*.96) &&
                    events[0].OffEvent.AbsoluteTime==(long)Math.Round(first.End*.96) &&
                    events[1].NoteNumber==expected+7 && events[1].AbsoluteTime==682,"Independent MIDI read");
                reports.Add(new { first,next, selected = events.Select(n=>new {n.NoteNumber,n.AbsoluteTime,n.NoteLength,n.Velocity}).ToArray() });
                passed = true;
            };
            Check(button.IsEnabled,"Map disabled");
            button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await WaitForCondition(()=>!mapping);
            Check(passed,SamplerStatus.Text);
            Check(sample==raw && Selection(raw)==selection,"Source changed");
            inspectMap = null;
        }
        await Run(MapButton,69);
        var region = new SampleRange(8820,88200);
        var tracks = StemOrder.Select(stem => {
            var wave = stem==SamplerStem.Bass ? bass : raw;
            var trimmed = CopySelection(wave,new(0,region.FrameCount));
            return new StemTrack(trimmed,trimmed.GetEnvelope(120));
        }).ToArray();
        var group = new StemTakeSet(region,tracks);
        CacheStemTake(raw,group);
        SetStemMixerActive(true);
        SetSelectionFrames(raw,selection.StartFrame,selection.EndFrame);
        UpdateButtons();
        Check(!noteButtons.ContainsKey(SamplerStem.Drums),"Drums offered");
        await Run(noteButtons[SamplerStem.Bass],45);
        Check(CurrentStemSet==group && group.Solo==null && stemSplit==null,"Split or routing changed");
        return new { passed=true, matched, reports, chordPeaks=3, chordSuggestions=chord.Notes.Count-3, manualChord=chordEvents.Length, silence=true, melodic=melodic.Notes };
    }
}
