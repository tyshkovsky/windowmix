using System.IO;
using System.Windows;
using System.Windows.Controls;
using NAudio.Midi;

namespace WindowMix;

public partial class SamplerView
{
    private readonly record struct Voice(int Key, int Start, int End, int Gain);

    // Independent additive test synth. The pluck position shapes string modes.
    // Keys have stretched partials and a slightly detuned companion string.
    private static SampleWave Instrument(bool guitar, int seed, params Voice[] voices)
    {
        var mix = new double[44100*3];
        var random = new Random(seed);
        foreach (var voice in voices)
        {
            double hz = 440*Math.Pow(2,(voice.Key-69+random.NextDouble()*.1-.05)/12);
            double pick = .15+random.NextDouble()*.12;
            double phase = random.NextDouble();
            for (int i=0; i*1000 < (voice.End-voice.Start)*44100; i++)
            {
                double t = i/44100d, remaining = (voice.End-voice.Start)*.001-t;
                double sound = .18*(random.NextDouble()-.5)*Math.Exp(-130*t);
                for (int h=1; h<=9; h++)
                {
                    double strength = guitar ? Math.Sin(Math.PI*h*pick)/Math.Sin(Math.PI*pick)/Math.Pow(h,1.52)
                        : h==2 ? .74 : 1/Math.Pow(h,1.24);
                    double a = 2*Math.PI*hz*h*t*Math.Sqrt(1+(guitar?.000014:.00015)*h*h);
                    double partial = guitar ? Math.Sin(a+phase*h) : .76*Math.Sin(a)+.24*Math.Sin(a*1.0017);
                    sound += partial*strength*Math.Exp(-t*((guitar?1.15:.66)+.24*(h-1)));
                }
                mix[(voice.Start+300)*441/10+i] += voice.Gain*sound*Math.Min(1,t/.004)*Math.Min(1,remaining/.014);
            }
        }
        var pcm = new byte[mix.Length*4];
        for (int i=0;i<mix.Length;i++)
        {
            BitConverter.TryWriteBytes(pcm.AsSpan(4*i),(short)Math.Clamp(mix[i],-32768,32767));
            BitConverter.TryWriteBytes(pcm.AsSpan(4*i+2),(short)Math.Clamp(mix[i]*.81,-32768,32767));
        }
        return new(pcm);
    }

    private async Task<object> CheckChords(string folder)
    {
        const int tolerance = 60;
        static void Require(bool ok,string detail) { if (!ok) throw new InvalidOperationException(detail); }
        var results = new List<object>();
        var diagnostics = new List<object>();
        var paths = new List<object>();
        var selection = new SampleRange(13230,119070);
        var extent = new SampleRange(4410,127890);

        Voice[] keys = [new(60,160,940,4700),new(64,160,1060,3200),new(67,160,1180,2200),
            new(57,1480,2200,3700),new(60,1480,2200,3100),new(64,1480,2200,2400)];
        Voice[] strum = [new(52,180,1580,4400),new(55,255,1240,3400),new(59,330,1050,2300),
            new(62,405,1380,3100)];
        var piano = Instrument(false,11,keys);
        var strings = Instrument(true,7,strum);

        void Score(string name, Voice[] expected, IReadOnlyList<MapNote> found)
        {
            var ordered = found.OrderBy(n=>n.Key).ThenBy(n=>n.Start).ToArray();
            var truth = expected.OrderBy(n=>n.Key).ThenBy(n=>n.Start).ToArray();
            Require(ordered.Select(n=>n.Key).SequenceEqual(truth.Select(n=>n.Key)),
                name+" pitch mismatch "+string.Join(" ",found));
            int error = 0;
            for (int i=0;i<ordered.Length;i++)
            {
                error = Math.Max(error,Math.Abs(ordered[i].Start-truth[i].Start));
                error = Math.Max(error,Math.Abs(ordered[i].End-truth[i].End));
                Require(error<=tolerance,$"{name} boundary {error} ms: {ordered[i]}");
                for (int j=0;j<i;j++)
                    if (Math.Min(truth[i].End,truth[j].End)-Math.Max(truth[i].Start,truth[j].Start)>2*tolerance)
                        Require(Math.Min(ordered[i].End,ordered[j].End)>Math.Max(ordered[i].Start,ordered[j].Start),"Lost overlap");
            }
            results.Add(new {name, expected, found, maxErrorMs=error});
        }
        void Probe(string name,bool guitar,int seed,params Voice[] voices)
        {
            var map = NoteMap.Analyze(new(Instrument(guitar,seed,voices),selection));
            Score(name,voices,map.Chords);
            if (voices.Length<=1) Score(name+" single",voices,map.Notes);
        }
        Probe("silence",true,1);
        Probe("octave-rich single",false,4,new Voice(53,200,1160,5100));
        foreach (var name in new[]{"raw-keys","raw-strum","Other-strum"})
        {
            bool lane = name == "Other-strum", guitar = name != "raw-keys";
            // Compare the same strum through both paths. The cached lane has a piano parent.
            var parent = lane ? piano : guitar ? strings : piano;
            LoadSample(parent,parent.GetEnvelope(120),SampleCaptureSource.Mix);
            var group = new StemTakeSet(extent,StemOrder.Select(stem => {
                var clip = CopySelection(stem==SamplerStem.Other ? strings : piano,extent);
                return new StemTrack(clip,clip.GetEnvelope(120));
            }).ToArray());
            if (lane) { CacheStemTake(piano,group); SetStemMixerActive(true); }
            SetSelectionFrames(parent,selection.StartFrame,selection.EndFrame);
            UpdateButtons();
            Require(!lane || CurrentStemSet==group,"Missing cached lane");
            bool passed = false;
            inspectMap = (editor,data) =>
            {
                Require(editor.Mode.SelectedIndex==0 && data.Duration==2400,"Wrong default or range");
                editor.Mode.SelectedIndex = 1;
                var detected = editor.VisibleNotes.ToArray();
                Score(name,guitar ? strum : keys,detected);
                Require(detected[0].Velocity>detected[2].Velocity,"Dynamics lost");
                if (guitar) Require(detected.Zip(detected.Skip(1)).All(pair=>pair.First.Start<pair.Second.Start),"Strum flattened");
                editor.UpdateLayout();
                var bitmap = new System.Windows.Media.Imaging.RenderTargetBitmap((int)editor.ActualWidth,(int)editor.ActualHeight,
                    96,96,System.Windows.Media.PixelFormats.Pbgra32);
                bitmap.Render((UIElement)editor.Content);
                var encoder = new System.Windows.Media.Imaging.PngBitmapEncoder();
                encoder.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(bitmap));
                using (var capture = File.Create(Path.Combine(folder,name+".png"))) encoder.Save(capture);
                foreach (var note in detected) editor.Toggle(note);
                editor.Save(Path.Combine(folder,name+"-all.mid"));
                foreach (var note in detected) editor.Toggle(note);
                editor.Toggle(detected[0]);
                editor.Shift(1);
                editor.Move(1,false);
                editor.Toggle(detected[1]);
                editor.Toggle(detected[2]);
                var file = Path.Combine(folder,name+".mid");
                editor.Save(file);
                string? drag = null;
                Require(SamplerFileDropCheck.MatchesFile(editor.MidiDrop(),".mid",p => {
                    drag = Path.GetRelativePath(folder,p);
                    return
                        File.ReadAllBytes(p).SequenceEqual(File.ReadAllBytes(file));
                }),"Native MIDI mismatch");
                var midi = new MidiFile(file,true);
                var parsed = midi.Events[0].OfType<NoteOnEvent>().Where(n=>n.Velocity>0).OrderBy(n=>n.NoteNumber).ToArray();
                Require(parsed.Length==3 && midi.DeltaTicksPerQuarterNote==480,"Selection or resolution");
                for (int i=0;i<3;i++)
                {
                    var n = detected[i];
                    int shift = i==0 ? 10 : 0;
                    Require(parsed[i].NoteNumber==n.Key+(i==0 ? 1 : 0) && parsed[i].Velocity==n.Velocity &&
                        parsed[i].AbsoluteTime==Math.Round((n.Start+shift)*.96) &&
                        parsed[i].OffEvent.AbsoluteTime==Math.Round((n.End+shift)*.96),"MIDI changed timing, pitch or velocity");
                }
                Require(parsed.Max(n=>n.AbsoluteTime)<parsed.Min(n=>n.OffEvent.AbsoluteTime),"MIDI flattened");
                paths.Add(new {name, drag, midi=parsed.Select(n=>new {n.NoteNumber,n.AbsoluteTime,n.NoteLength,n.Velocity}).ToArray()});
                editor.Mode.SelectedIndex = 0;
                Require(ReferenceEquals(editor.VisibleNotes,data.Notes),"Single notes replaced");
                editor.Mode.SelectedIndex = 1;
                Require(editor.VisibleNotes[0].Key==detected[0].Key+1,"Mode switch lost edit");
                passed = true;
            };
            var button = lane ? noteButtons[SamplerStem.Other] : MapButton;
            Require(button.IsEnabled,"Map disabled");
            button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await WaitForCondition(()=>!mapping);
            inspectMap = null;
            Require(passed,SamplerStatus.Text);
            Require(sample==parent && Selection(parent)==selection && stemSplit==null &&
                (lane ? CurrentStemSet==group && group.Solo==null : !StemMixerActive),"Changed source");
        }
        bool heldOut = Environment.GetCommandLineArgs().Contains("--held-out");
        if (heldOut)
        {
            Probe("inverted F major",false,197,new(57,130,910,3000),new(60,130,1120,4400),new(65,130,880,3600));
            Probe("inverted D minor",true,341,new(53,250,1160,3800),new(57,312,970,2800),new(62,382,1310,4100));
            Probe("sustained transition",false,915,new(55,80,1210,3600),new(59,80,830,2900),new(62,80,920,3800),
                new(60,1020,2040,3100),new(64,1020,1990,4000),new(67,1020,1980,3300));
        }
        // Deliberately ambiguous octave doubling, scored separately from the acceptance set.
        Voice[] doublet = [new(48,100,920,5200),new(60,100,920,1200)];
        var ambiguous = NoteMap.Analyze(new(Instrument(true,73,doublet),selection));
        diagnostics.Add(new {name="quiet octave double", expected=doublet, found=ambiguous.Chords});
        Require(!Directory.EnumerateFiles(folder,"*.wav",SearchOption.AllDirectories).Any(),"Unexpected WAV");
        return new {passed=true,heldOut,tolerance,results,paths,diagnostics};
    }
}
