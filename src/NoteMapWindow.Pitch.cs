using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace WindowMix;

internal sealed partial class NoteMapWindow
{
    private readonly MapNote[] detected;
    private readonly NoteMap pitchMap;
    private readonly List<MapNote[]> pitchUndo = new();
    private readonly WrapPanel pitchTools = new();
    private readonly List<UIElement> midiTools = [];
    private readonly Button corrected, undoPitch, commit;
    private bool PitchMode => Mode.SelectedIndex==2;
    internal Action<SampleWave>? KeepTake { get; init; }

    private void RefreshPitch()
    {
        pitchTools.Visibility=PitchMode ? Visibility.Visible : Visibility.Collapsed;
        foreach (var tool in midiTools) tool.Visibility=PitchMode ? Visibility.Collapsed : Visibility.Visible;
        snap.Visibility=PitchMode ? Visibility.Collapsed : Visibility.Visible;
        undoPitch.IsEnabled=pitchUndo.Count>0;
        corrected.IsEnabled=commit.IsEnabled=!pitchMap.Notes.SequenceEqual(detected);
    }

    internal void UndoPitch()
    {
        if (!PitchMode || pitchUndo.Count==0) return;
        var previous=pitchUndo[^1];
        pitchUndo.RemoveAt(pitchUndo.Count-1);
        Stop();
        selected.Clear();
        pitchMap.Notes.Clear();
        pitchMap.Notes.AddRange(previous);
        Refresh();
    }

    private void AttachPitchDrag(Border block,MapNote note)
    {
        double start=0;
        var move = new TranslateTransform();
        block.RenderTransform=move;
        block.Cursor=Cursors.SizeNS;
        int Step(MouseEventArgs e) => (int)Math.Round((start-e.GetPosition(roll).Y)/Row);
        block.MouseLeftButtonDown += (_,e) => {
            e.Handled=true;
            start=e.GetPosition(roll).Y;
            block.CaptureMouse();
        };
        block.MouseMove += (_,e) => {
            if (!block.IsMouseCaptured) return;
            int step=Step(e);
            move.Y=-step*Row;
            status.Text=$"{MapNote.Name(note.Key)}   {step:+0;-0;0} semitones";
        };
        block.LostMouseCapture += (_,_) => move.Y=0;
        block.MouseLeftButtonUp += (_,e) => {
            if (!block.IsMouseCaptured) return;
            e.Handled=true;
            int step=Step(e);
            block.ReleaseMouseCapture();
            if (step==0) { Toggle(note); return; }
            selected.Clear();
            Toggle(note);
            Try(()=>Shift(step));
        };
    }

    internal async Task RenderPitch(bool asTake)
    {
        if (!PitchMode || !commit.IsEnabled || !IsEnabled) return;
        Stop();
        var edits=pitchMap.Notes.ToArray();
        IsEnabled=false;
        status.Text="Rendering pitch edits…";
        try
        {
            var wave=await Task.Run(()=>NotePitch.Render(audio,detected,edits));
            if (!IsVisible) return;
            if (asTake)
            {
                if (KeepTake==null) throw new InvalidOperationException("Sampler unavailable.");
                KeepTake(wave);
                Close();
            }
            else
            {
                Play(new(wave,wave.FullRange),0,"Corrected");
                status.Text="Compare with Source or keep the corrected range as a new take.";
            }
        }
        catch (Exception ex) { status.Text=ex.Message; }
        finally { IsEnabled=true; }
    }
}
