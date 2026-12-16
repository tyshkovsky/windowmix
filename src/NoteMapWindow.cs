using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using Microsoft.Win32;

namespace WindowMix;

internal sealed partial class NoteMapWindow : Window
{
    private NoteMap map;
    internal readonly ComboBox Mode = new() { Width = 134, Margin = new Thickness(4), VerticalContentAlignment = VerticalAlignment.Center };
    internal IReadOnlyList<MapNote> VisibleNotes => map.Notes;
    private readonly SamplerRender audio;
    private readonly string folder;
    private readonly Canvas roll = new();
    private readonly Canvas labels = new();
    private readonly TextBlock status = new() { Margin = new Thickness(6) };
    private readonly TextBox tempo = new() { Text = "120", Width = 48, VerticalContentAlignment = VerticalAlignment.Center };
    private readonly CheckBox snap = new() { Content = "Snap 1/16", Foreground = Brushes.White, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10) };
    private readonly HashSet<MapNote> selected = new(ReferenceEqualityComparer.Instance);
    private readonly Button save, drag, listen;
    private ISamplerPreview? preview;
    private const int Row = 19, HeaderHeight = 0;
    private readonly double Scale;
    private static double Y(int key) => HeaderHeight + Row*(NoteMap.High-key);
    private int Bpm => int.TryParse(tempo.Text,out var bpm) && bpm is >= 30 and <= 300
        ? bpm : throw new InvalidOperationException("Enter a tempo from 30 to 300 BPM.");
    private int GridTime(int time) => snap.IsChecked == true
        ? (int)Math.Round(Math.Round(time*Bpm/15000d)*15000/Bpm) : time;

    internal NoteMapWindow(NoteMap data, SamplerRender source, string title, string directory)
    {
        map = data;
        detected = data.Notes.ToArray();
        pitchMap = data with { Notes = detected.ToList() };
        Scale = Math.Clamp(880d / map.Duration,.18,2);
        audio = source;
        folder = directory;
        Title = "WindowMix  /  Map Notes  ·  " + title;
        Width = 1020; Height = 670; MinWidth = 740; MinHeight = 490;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Background = new SolidColorBrush(Color.FromRgb(19,24,33));
        Foreground = Brushes.WhiteSmoke;
        var panel = new DockPanel { Margin = new Thickness(15) };
        Content = panel;
        void Docked(UIElement element, Dock side)
        {
            DockPanel.SetDock(element,side);
            panel.Children.Add(element);
        }
        var heading = new TextBlock { Text = $"Map Notes    /    {title}    ·    {map.Duration/1000d:0.000} s",
            FontSize = 21, FontWeight = FontWeights.SemiBold, Margin = new Thickness(4) };
        Docked(heading,Dock.Top);
        var hint = new TextBlock { Foreground=Brushes.LightSteelBlue, Margin=new Thickness(5,2,5,10), TextWrapping=TextWrapping.Wrap };
        const string midiHint = "Click a block to toggle it. Double-click empty space to add. Gold = selected for MIDI.";
        hint.Text = midiHint;
        Docked(hint,Dock.Top);
        var actions = new WrapPanel();
        Docked(actions,Dock.Top);
        Button Tool(string name, Action run)
        {
            var b = new Button { Content = name, Padding = new Thickness(9,5,9,5), Margin = new Thickness(2) };
            b.Click += (_,_) => Try(run);
            actions.Children.Add(b);
            return b;
        }
        Mode.Items.Add("Single Notes");
        Mode.Items.Add("Chords");
        Mode.Items.Add("Pitch Edit");
        Mode.SelectedIndex = 0;
        Mode.ToolTip = "Chords suggests overlapping notes for one instrument. Pitch Edit shifts the whole audio region of each detected single note. Each mode keeps its own edits.";
        System.Windows.Automation.AutomationProperties.SetName(Mode,"Detection mode");
        actions.Children.Add(Mode);
        Tool("▶ Source", () => Play(audio,0,"Source"));
        listen = Tool("▶ Selected MIDI", PlaySelected);
        Tool("Stop", Stop);
        Tool("All", () => { selected.UnionWith(map.Notes); Refresh(); });
        Tool("None", () => { selected.Clear(); Refresh(); });
        actions.Children.Add(new TextBlock { Text = " BPM ", VerticalAlignment = VerticalAlignment.Center });
        actions.Children.Add(tempo);
        actions.Children.Add(snap);
        midiTools.Add(Tool("Quantize", ApplyGrid));
        actions = pitchTools;
        Docked(actions,Dock.Top);
        corrected = Tool("▶ Corrected", () => _ = RenderPitch(false));
        undoPitch = Tool("Undo pitch", UndoPitch);
        commit = Tool("New take", () => _ = RenderPitch(true));
        actions.Children.Add(new TextBlock { Text="Solo lines only · drag vertically ±6 semitones. All sounds in each block shift together.",
            Foreground=Brushes.PaleTurquoise,VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(5) });
        Docked(status,Dock.Bottom);
        actions = new WrapPanel { Margin = new Thickness(0,8,0,0) };
        Docked(actions,Dock.Bottom);
        Tool("Pitch −", () => Shift(-1));
        Tool("Pitch +", () => Shift(1));
        int firstTiming = actions.Children.Count;
        Tool("← Earlier", () => Move(-1,false));
        Tool("Later →", () => Move(1,false));
        Tool("Shorter", () => Move(-1,true));
        Tool("Longer", () => Move(1,true));
        Tool("Delete", () => { map.Notes.RemoveAll(selected.Contains); selected.Clear(); Refresh(); });
        midiTools.AddRange(actions.Children.Cast<UIElement>().Skip(firstTiming));
        save = Tool("Save MIDI…", () => {
            var dialog = new SaveFileDialog { Filter = "MIDI file|*.mid", FileName = "WindowMix notes.mid", DefaultExt = ".mid" };
            if (dialog.ShowDialog(this) == true) Save(dialog.FileName);
        });
        drag = Tool("Drag MIDI ↗", () => status.Text = "Hold and drag this button to a DAW MIDI track.");
        Point? down = null;
        drag.PreviewMouseLeftButtonDown += (_,e) => down = e.GetPosition(drag);
        drag.PreviewMouseMove += (_,e) => {
            if (e.LeftButton != MouseButtonState.Pressed || down is not Point p ||
                (e.GetPosition(drag)-p).Length < SystemParameters.MinimumHorizontalDragDistance) return;
            down = null;
            drag.ReleaseMouseCapture();
            Try(() => DragDrop.DoDragDrop(drag, MidiDrop(), DragDropEffects.Copy));
        };
        var ruler = new Canvas { Height = 24, Width = map.Duration * Scale, HorizontalAlignment = HorizontalAlignment.Left };
        var rulerHost = new Grid { Margin = new Thickness(52,0,18,0), ClipToBounds = true };
        rulerHost.Children.Add(ruler);
        Docked(rulerHost,Dock.Top);
        var axis = new Grid { Width = 52, ClipToBounds = true };
        labels.VerticalAlignment = VerticalAlignment.Top;
        axis.Children.Add(labels);
        Docked(axis,Dock.Left);
        var scroll = new ScrollViewer { Content = roll, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, Margin = new Thickness(0,0,0,4) };
        panel.Children.Add(scroll);
        scroll.ScrollChanged += (_,e) => {
            // A shorter editor can leave every note above or below the viewport.
            // Keep the selected block in view without overriding deliberate scrolling.
            if (e.ViewportHeightChange < 0 && e.ViewportHeight >= Row && map.Notes.Count > 0)
            {
                var focus = selected.Count > 0 ? selected.First() : map.Notes[0];
                var top = Y(focus.Key);
                if (top < e.VerticalOffset || top + Row > e.VerticalOffset + e.ViewportHeight)
                    scroll.ScrollToVerticalOffset(top + (Row-e.ViewportHeight)/2);
            }
            labels.RenderTransform = new TranslateTransform(0,-scroll.VerticalOffset);
            ruler.RenderTransform = new TranslateTransform(-scroll.HorizontalOffset,0);
        };
        roll.Height = labels.Height = Y(NoteMap.Low)+Row;
        roll.Width = Math.Max(720,map.Duration*Scale);
        var cols = map.Energy.GetLength(0);
        var rows = map.Energy.GetLength(1);
        var pixels = new byte[rows*cols*4];
        for (int y=0;y<rows;y++)
        {
            int pitch = NoteMap.High-y;
            Label(labels, MapNote.Name(pitch), 6,Y(pitch),pitch%12 == 0 ? Brushes.Gold : Brushes.LightSteelBlue);
            for (int x=0;x<cols;x++)
            {
                int i = (y*cols+x)*4, v = map.Energy[x,rows-y-1];
                pixels[i] = (byte)(39 + v*.78);
                pixels[i+1] = (byte)(29 + v*.82);
                pixels[i+2] = (byte)(20 + v*.18);
            }
        }
        roll.Background = new SolidColorBrush(Color.FromRgb(20,29,39));
        var image = new Image { Width = map.Duration*Scale, Height = rows*Row, Stretch = Stretch.Fill,
            Source = BitmapSource.Create(cols,rows,96,96,PixelFormats.Bgr32,null,pixels,cols*4) };
        Canvas.SetTop(image,HeaderHeight);
        roll.Children.Add(image);
        for (int i=0;i<rows;i++) Line(0,HeaderHeight+i*Row,roll.Width,HeaderHeight+i*Row);
        for (int ms=0;ms<map.Duration;ms+=Scale >= .8 ? 100 : Scale >= .4 ? 200 : 500)
        {
            Line(ms*Scale,HeaderHeight,ms*Scale,roll.Height);
            Label(ruler,$"{ms/1000d:0.0}s",ms*Scale+4,3,Brushes.LightSteelBlue);
        }
        InstallPlayhead(scroll,heading);
        backgroundCount = roll.Children.Count;
        roll.MouseLeftButtonDown += (_,e) => {
            var p = e.GetPosition(roll);
            if (!PitchMode && e.ClickCount == 2 && p.Y >= HeaderHeight && p.X < map.Duration*Scale)
                Try(() => Add(NoteMap.High-(int)((p.Y-HeaderHeight)/Row),(int)(p.X/Scale)));
        };
        Loaded += (_,_) => scroll.ScrollToVerticalOffset(Y(map.Notes.FirstOrDefault()?.Key ?? 60)-scroll.ViewportHeight/2);
        Mode.SelectionChanged += (_,_) =>
        {
            Stop();
            selected.Clear();
            hint.Text = PitchMode ? "Compare Source and Corrected. New take keeps the whole mapped range and closes this editor. Export MIDI first." : midiHint;
            map = PitchMode ? pitchMap : Mode.SelectedIndex == 1 ? data with { Notes = data.Chords } : data;
            Refresh();
            var center = map.Notes.Take(6).Select(n => n.Key).DefaultIfEmpty(60).Average();
            scroll.ScrollToVerticalOffset(Y((int)center)-scroll.ViewportHeight/2);
        };
        Closed += (_,_) => Stop();

        Refresh();
    }

    private readonly int backgroundCount;
    private void Line(double x,double y,double x2,double y2) => roll.Children.Add(new Line {
        X1=x,Y1=y,X2=x2,Y2=y2,Stroke=Brushes.SlateGray,Opacity=.28,IsHitTestVisible=false });
    private static void Label(Canvas target,string text,double x,double y,Brush ink)
    {
        var label = new TextBlock { Text=text, Foreground=ink, FontSize=12, IsHitTestVisible=false };
        Canvas.SetLeft(label,x); Canvas.SetTop(label,y); target.Children.Add(label);
    }
    private void Try(Action action)
    {
        try { action(); } catch (Exception ex) { status.Text = ex.Message; }
    }
    private void Refresh()
    {
        if (roll.Children.Count > backgroundCount) roll.Children.RemoveRange(backgroundCount, roll.Children.Count-backgroundCount);
        foreach (var n in map.Notes)
        {
            var block = new Border { Width=Math.Max(3,(n.End-n.Start)*Scale-1), Height=Row-3,
                CornerRadius=new CornerRadius(3), BorderThickness=new Thickness(1), BorderBrush=Brushes.PaleTurquoise,
                Background=selected.Contains(n) ? Brushes.Gold : Brushes.DarkSlateBlue, Cursor=Cursors.Hand,
                ToolTip=$"{MapNote.Name(n.Key)}   {n.Start}–{n.End} ms   velocity {n.Velocity}" };
            if (block.Width >= 30) block.Child = new TextBlock { Text=MapNote.Name(n.Key), FontSize=11,
                Foreground=selected.Contains(n) ? Brushes.Black : Brushes.White, HorizontalAlignment=HorizontalAlignment.Center };
            Canvas.SetLeft(block,n.Start*Scale); Canvas.SetTop(block,Y(n.Key)+1);
            if (PitchMode) AttachPitchDrag(block,n);
            else block.MouseLeftButtonDown += (_,e) => { e.Handled = true; Toggle(n); };
            roll.Children.Add(block);
        }
        RefreshPitch();
        save.IsEnabled = drag.IsEnabled = listen.IsEnabled = selected.Count > 0;
        status.Text = $"{selected.Count} of {map.Notes.Count} selected    ·    " +
            (selected.Count == 1 ? $"{MapNote.Name(selected.First().Key)}   {selected.First().Start}–{selected.First().End} ms" :
             PitchMode ? "Source plays the original. New take renders the mapped range. Chords support MIDI edits only." :
             "Moves use 10 ms or a sixteenth with Snap. Export before closing.");
    }

    internal void Toggle(MapNote n) { if (!selected.Add(n)) selected.Remove(n); Refresh(); }
    internal void Add(int key,int time)
    {
        var start = Math.Clamp(GridTime(time),0,map.Duration-1);
        var end = Math.Min(map.Duration,start+(int)Math.Round(30000d/Bpm));
        var note = new MapNote(key,start,end,88);
        map.Notes.Add(note); selected.Add(note); Refresh();
    }
    internal void ApplyGrid() => Edit(n => n with { Start = Quantize(n.Start), End = Quantize(n.End) });
    private int Quantize(int time) => Math.Clamp((int)Math.Round(Math.Round(time*Bpm/15000d)*15000/Bpm),0,map.Duration);
    internal void Shift(int step)
    {
        if (PitchMode)
        {
            if (selected.Count==0 || step==0) return;
            if (map.Notes.Where((n,i)=>selected.Contains(n) && (Math.Abs(n.Key+step-detected[i].Key)>NotePitch.Limit ||
                n.Key+step is < NoteMap.Low or > NoteMap.High)).Any())
                throw new InvalidOperationException("Keep shifts inside the roll and within ±6 semitones.");
            if (pitchUndo.Count==50) pitchUndo.RemoveAt(0);
            pitchUndo.Add(map.Notes.ToArray());
        }
        Edit(n => n with { Key = n.Key+step });
    }
    internal void Move(int direction,bool resize)
    {
        int Step(int time) => snap.IsChecked == true ? Quantize(time) + direction*(int)Math.Round(15000d/Bpm) : time+direction*10;
        Edit(n => resize ? n with { End=Step(n.End) } :
            n with { Start=Step(n.Start), End=n.End+Step(n.Start)-n.Start });
    }
    private void Edit(Func<MapNote,MapNote> change)
    {
        Stop();
        var next = map.Notes.Select(n => selected.Contains(n) ? change(n) : n).ToList();
        if (next.Any(n => n.Key is < NoteMap.Low or > NoteMap.High || n.Start<0 || n.End>map.Duration || n.End<=n.Start))
            throw new InvalidOperationException("Keep notes inside the selection with positive duration.");
        for (int i=0;i<next.Count;i++)
            if (selected.Remove(map.Notes[i])) { map.Notes[i]=next[i]; selected.Add(next[i]); }
        Refresh();
    }
    internal void Save(string path) => File.WriteAllBytes(path, NoteMap.Midi(selected,Bpm));
    internal DataObject MidiDrop()
    {
        var path = System.IO.Path.Combine(folder,Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(path);
        var file = System.IO.Path.Combine(path,"WindowMix notes.mid");
        Save(file);
        return SamplerView.CreateFileDrop(file);
    }

    internal SamplerRender Synthesize()
    {
        var start = selected.Min(n => n.Start);
        var length = (selected.Max(n => n.End)-start)*44100L/1000;
        var pcm = new byte[length*4];
        var values = System.Runtime.InteropServices.MemoryMarshal.Cast<byte,short>(pcm.AsSpan());
        foreach (var n in selected)
        {
            int offset=(int)((n.Start-start)*44.1), count=(int)((n.End-n.Start)*44.1);
            for (int i=0;i<count && i+offset<length;i++)
            {
                var fade = Math.Min(1,Math.Min(i,count-i)/220d);
                var tone = fade*n.Velocity*32*Math.Sin(2*Math.PI*MapNote.Hz(n.Key)*i/44100);
                int pos = 2*(offset+i);
                values[pos]=values[pos+1]=(short)Math.Clamp(values[pos]+tone,-32768,32767);
            }
        }
        var wave = new SampleWave(pcm);
        return new(wave,wave.FullRange);
    }
}
