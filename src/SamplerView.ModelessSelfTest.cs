using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Input;

namespace WindowMix;

internal sealed partial class NoteMapWindow
{
    internal SamplerView.SilentPreview SilentMapPlay()
    {
        testPreview=r=>new SamplerView.SilentPreview(r);
        Play(audio,0,"Source");
        return (SamplerView.SilentPreview)preview!;
    }

    internal bool WritebackBlocked => status.Text.Contains("source changed") && IsVisible;
}

public partial class SamplerView
{
    [DllImport("user32.dll")]
    private static extern bool IsWindowEnabled(IntPtr hwnd);

    private async Task<object> CheckModeless(SamplerHost host,TextBox deckInput,Button toolbar)
    {
        static void Check(bool state,string text)
        {
            if (!state) throw new InvalidOperationException(text);
        }
        var owner=Window.GetWindow(this);
        owner.Width=1150;
        owner.Height=730;
        ActivateFixture(owner);
        await WaitForCondition(()=>owner.IsActive);
        var bytes=new byte[44100*4];
        for (int i=0;i<44100;i++)
            WriteStemFixtureFrame(bytes,i,.25*Math.Sin(Math.Tau*220*i/44100),.15*Math.Sin(Math.Tau*220*i/44100));
        var take=new SampleWave(bytes);
        CommitCompletedTake(take,take.GetEnvelope(120),SampleCaptureSource.DeckA,false);
        UpdateButtons();
        async Task<NoteMapWindow> Open()
        {
            ClickStemButton(MapButton);
            await WaitForCondition(()=>!mapping);
            Check(noteEditor is { IsVisible:true, Topmost:false, ShowActivated:false },SamplerStatus.Text);
            return noteEditor!;
        }
        var editor=await Open();
        var handle=new WindowInteropHelper(owner).Handle;
        Check(owner.IsActive && IsWindowEnabled(handle),"Opening Map Notes blocked or activated over the mixer");
        ActivateFixture(editor);
        await WaitForCondition(()=>editor.IsActive);
        editor.Mode.Focus();
        Check(!PressSpace(editor.Mode) && output==null,"Editor Space reached sampler");
        editor.Toggle(editor.VisibleNotes.First());
        editor.Shift(1);
        var edit=editor.VisibleNotes.First();
        var preview=editor.SilentMapPlay();
        ActivateFixture(owner);
        await WaitForCondition(()=>owner.IsActive);
        owner.UpdateLayout();
        // Hit-test inside the fixture and route WPF input without moving a system pointer.
        int clicks=0;
        deckInput.AddHandler(Mouse.PreviewMouseDownEvent,new MouseButtonEventHandler((_,_)=>clicks++),true);
        var point=deckInput.TranslatePoint(new Point(14,deckInput.ActualHeight/2),owner);
        var target=owner.InputHitTest(point);
        Check(target!=null && target.IsEnabled,"No enabled mixer target");
        target!.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice,Environment.TickCount,MouseButton.Left)
            { RoutedEvent=Mouse.PreviewMouseDownEvent });
        Check(clicks==1 && deckInput.Focus(),"Mixer pointer routing");
        Check(editor.IsVisible && preview.IsPlaying && editor.VisibleNotes[0]==edit,"Pointer lost edits");
        Check(ReferenceEquals(await Open(),editor),"Duplicate editor");
        Check(SamplerFileDropCheck.MatchesFile(editor.MidiDrop(),".mid",file=>
            new NAudio.Midi.MidiFile(file,true).Events[0].OfType<NAudio.Midi.NoteOnEvent>().Single().NoteNumber==edit.Key),"MIDI drop");
        await CheckSamplerSpace(host,deckInput);
        Check(preview.Disposed && editor.IsVisible && editor.VisibleNotes[0]==edit,"Dock or audio handoff");
        ClickStemButton(toolbar);
        ClickStemButton(toolbar);
        Check(editor.IsVisible && sample==take,"Toolbar toggle");
        editor.Mode.SelectedIndex=2;
        editor.Toggle(editor.VisibleNotes[0]);
        editor.Shift(-1);
        var render=editor.RenderPitch(true);
        SetSelectionFrames(take,4410,39690);
        await render;
        Check(editor.WritebackBlocked && sample==take && Selection(take)==new SampleRange(4410,39690),"Changed selection accepted");
        var replacement=new SampleWave((byte[])bytes.Clone());
        CommitCompletedTake(replacement,replacement.GetEnvelope(120),SampleCaptureSource.DeckB,false);
        await editor.RenderPitch(true);
        Check(editor.WritebackBlocked && sample==replacement,"Wrong take");
        preview=editor.SilentMapPlay();
        editor.Close();
        Check(noteEditor==null && preview.Disposed,"Close leaked editor");
        host.PopOut();
        var second=await Open();
        Check(second!=editor && IsWindowEnabled(new WindowInteropHelper(Window.GetWindow(this)).Handle),"Floating sampler blocked");
        host.Dock();
        Check(second.IsVisible,"Redock closed editor");
        outputInput=new GeneratedOutput();
        EnableCaptureControls();
        CaptureSource.SelectedIndex=(int)SampleCaptureSource.WindowsOutput;
        OutputPermission.IsChecked=true;
        preview=second.SilentMapPlay();
        ArmRecent.IsChecked=true;
        await StartRolling();
        Check(preview.Disposed && rollingStop!=null,"Output capture retained note preview");
        bool blocked=false;
        try { second.SilentMapPlay(); } catch (InvalidOperationException) { blocked=true; }
        Check(blocked,"Output capture allowed audition");
        StopRolling();
        preview=second.SilentMapPlay();
        host.Dispose();
        Check(noteEditor==null && !second.IsVisible && preview.Disposed,"Shutdown leaked editor");
        return new {passed=true,clicks,keyboard=true,repeat=true,staleRange=true,staleTake=true,shutdown=true,outputGuard=true};
    }
}
