using System.Windows;
using System.Windows.Input;
using System.Windows.Media;

namespace WindowMix;

internal sealed class DeckWaveform : FrameworkElement
{
    private readonly ILocalDeckTransport deck;
    private WaveformBands[] bands = [];
    private DrawingGroup? bars;
    private Size drawnSize;
    private static readonly Brush Played = new SolidColorBrush(Color.FromArgb(78,0,0,0));
    private static readonly Pen Outline = new(Brushes.Black,4);
    private static readonly Pen Needle = new(Brushes.White,2);

    internal void SetBands(WaveformBands[] values)
    {
        bands = values;
        bars = null;
        InvalidateVisual();
    }

    internal DeckWaveform(ILocalDeckTransport deck)
    {
        this.deck = deck;
        Height = 52;
        Cursor = Cursors.Hand;
        ToolTip = "Drag to seek. Turn the record to jog.";
        MouseLeftButtonDown += (_, e) =>
        {
            if (!deck.Grab(JogSource.Waveform)) return;
            if (CaptureMouse()) Seek(e);
            else deck.Release(JogSource.Waveform);
        };
        MouseMove += (_, e) => { if (IsMouseCaptured) Seek(e); };
        MouseLeftButtonUp += (_, e) =>
        {
            if (!IsMouseCaptured) return;
            Seek(e);
            ReleaseMouseCapture();
        };
        LostMouseCapture += (_, _) => deck.Release(JogSource.Waveform);
    }

    private void Seek(MouseEventArgs e)
    {
        if (ActualWidth > 0 && deck.Position.Held == JogSource.Waveform)
            deck.Seek(e.GetPosition(this).X / ActualWidth * deck.Position.Duration);
        InvalidateVisual();
        e.Handled = true;
    }

    protected override void OnRender(DrawingContext dc)
    {
        dc.DrawRectangle(Brushes.Transparent, null, new Rect(RenderSize));
        if (ActualWidth < 1 || ActualHeight < 4) return;
        // Transport updates repaint only the progress overlays over retained bars.
        if (bars == null || drawnSize != RenderSize)
        {
            bars = new DrawingGroup();
            using (var context = bars.Open()) DrawBars(context);
            bars.Freeze();
            drawnSize = RenderSize;
        }
        dc.DrawDrawing(bars);
        var x = deck.Position.Fraction * ActualWidth;
        dc.DrawRectangle(Played,null,new Rect(0,0,x,ActualHeight));
        dc.DrawRectangle(Brushes.White,null,new Rect(0,ActualHeight-2,x,2));
        dc.DrawLine(Outline,new(x,0),new(x,ActualHeight));
        dc.DrawLine(Needle,new(x,0),new(x,ActualHeight));
    }

    private void DrawBars(DrawingContext dc)
    {
        var width = ActualWidth;
        var middle = ActualHeight / 2;
        var peaks = deck.Peaks.Span;
        for (int x = 0; x < width; x += 2)
        {
            var height = .6;
            WaveformBands energy = default;
            for (int i = (int)(x / width * peaks.Length); i < peaks.Length && i < (x + 2) / width * peaks.Length; i++)
            {
                height = Math.Max(height, peaks[i] * (middle - 2));
                if (i < bands.Length) energy += bands[i];
            }
            dc.DrawRectangle(WaveformPalette.Ink(energy),null,new Rect(x-.75,middle-height,1.5,height*2));
        }
    }
}
