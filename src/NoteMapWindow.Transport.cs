using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;

namespace WindowMix;

internal sealed partial class NoteMapWindow
{
    private readonly Rectangle cursor = new() { Width=2, Fill=Brushes.White, IsHitTestVisible=false, Visibility=Visibility.Hidden };
    private readonly TextBlock position = new() { Foreground=Brushes.PaleTurquoise, Margin=new Thickness(5), FontSize=14 };
    private readonly DispatcherTimer clock = new() { Interval=TimeSpan.FromMilliseconds(16) };
    private ScrollViewer viewport = null!;
    private double originMs, msPerFrame, endMs;
    private string transport = "";
    private Func<SamplerRender,ISamplerPreview>? testPreview;

    private void InstallPlayhead(ScrollViewer scroll,TextBlock heading)
    {
        viewport = scroll;
        heading.Inlines.Add(position);
        cursor.Height = roll.Height;
        Panel.SetZIndex(cursor,10);
        roll.Children.Add(cursor);
        clock.Tick += (_,_) => UpdateCursor();
    }

    private void PlaySelected() => Play(Synthesize(),selected.Min(n=>n.Start),"MIDI");

    internal Action? BeforeAudition { get; init; }
    internal void Stop()
    {
        clock.Stop();
        cursor.Visibility = Visibility.Hidden;
        Canvas.SetLeft(cursor,0);
        position.Text = "";
        var previous = preview;
        preview = null;
        previous?.Dispose();
    }

    private void Play(SamplerRender render,int start,string label)
    {
        Stop();
        BeforeAudition?.Invoke();
        if (testPreview == null && Environment.GetCommandLineArgs().Contains("--no-audio-device")) return;
        var player = preview = testPreview?.Invoke(render) ?? new SamplerPreview(render);
        originMs = start;
        transport = label;
        msPerFrame = 1000d/render.Wave.SampleRate;
        endMs = Math.Min(map.Duration,start+render.Range.FrameCount*msPerFrame);
        player.PlaybackStopped += (_,e) => Dispatcher.InvokeAsync(() => {
            if (preview != player) return;
            Stop();
            if (e.Exception != null) status.Text = e.Exception.Message;
        });
        try
        {
            player.Play();
            clock.Start();
            UpdateCursor();
        }
        catch { Stop(); throw; }
    }

    private void UpdateCursor()
    {
        if (preview == null) return;
        try
        {
            // MIDI audition trims leading silence. BPM changes grid and MIDI tick units only.
            double time = Math.Clamp(originMs+preview.PositionFrames*msPerFrame,originMs,endMs);
            double x = time*Scale;
            cursor.Visibility = Visibility.Visible;
            Canvas.SetLeft(cursor,x);
            position.Text = $"    {transport}   {time/1000:0.000} s";
            if (x < viewport.HorizontalOffset || x >= viewport.HorizontalOffset+viewport.ViewportWidth-4)
                viewport.ScrollToHorizontalOffset(Math.Max(0,x-viewport.ViewportWidth*.15));
        }
        catch (Exception ex) { Stop(); status.Text = ex.Message; }
    }

    internal void CheckTransport()
    {
        SamplerView.SilentPreview? device = null;
        testPreview = rendered => device = new(rendered);
        void At(int time)
        {
            UpdateCursor();
            if (!clock.IsEnabled || cursor.Visibility!=Visibility.Visible || Math.Abs(Canvas.GetLeft(cursor)/Scale-time)>.01)
                throw new InvalidOperationException("Map Notes playhead offset");
        }
        try
        {
            foreach (int mode in new[]{0,1})
            {
                Mode.SelectedIndex=mode;
                Play(audio,0,"Source");
                At(0);
                device!.PositionFrames=audio.Wave.SampleRate*.35;
                At(350);
                if (!roll.Children.Contains(cursor) || !cursor.IsVisible || cursor.IsHitTestVisible)
                    throw new InvalidOperationException("Cursor missing from roll");
                device.PositionFrames=audio.Wave.SampleRate*.4;
                At(400); // Between the two repeated notes.
                var note = map.Notes.Last();
                Toggle(note);
                PlaySelected();
                At(note.Start);
                tempo.Text="83";
                device!.PositionFrames=2205;
                At(note.Start+50);
                Stop();
                if (!device.Disposed || clock.IsEnabled || cursor.Visibility==Visibility.Visible || Canvas.GetLeft(cursor)!=0)
                    throw new InvalidOperationException("Map Notes transport reset");
                Toggle(note);
                tempo.Text="120";
                Play(audio,0,"Source");
                Mode.SelectedIndex=1-mode;
                if (!device!.Disposed || clock.IsEnabled || cursor.IsVisible)
                    throw new InvalidOperationException("Mode change retained playback");
            }
        }
        finally { Stop(); Mode.SelectedIndex=0; testPreview=null; }
    }
}
