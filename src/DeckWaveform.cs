using System.Windows;
using System.Windows.Input;
using System.Windows.Media;

namespace WindowMix;

internal sealed class DeckWaveform : FrameworkElement
{
    private readonly ILocalDeckTransport deck;
    private readonly Pen wave;
    private Pen? groovePen;
    internal Brush? GrooveInk
    {
        set { groovePen = value == null ? null : new Pen(value,1.5); InvalidateVisual(); }
    }
    private static readonly Pen elapsed = new(Brushes.Orange,1.5);
    private static readonly Pen needle = new(Brushes.White, 2);

    internal DeckWaveform(ILocalDeckTransport deck, string color)
    {
        this.deck = deck;
        Height = 52;
        Cursor = Cursors.Hand;
        wave = new Pen(new SolidColorBrush((Color)ColorConverter.ConvertFromString(color)), 1.5);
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
        var width = ActualWidth;
        var middle = ActualHeight / 2;
        var peaks = deck.Peaks.Span;
        var color = groovePen ?? wave;
        var playhead = deck.Position.Fraction * width;
        for (int x = 0; x < width; x += 2)
        {
            var height = .6;
            for (int i = (int)(x / width * peaks.Length); i < peaks.Length && i < (x + 2) / width * peaks.Length; i++)
                height = Math.Max(height, peaks[i] * (middle - 2));
            dc.DrawLine(groovePen != null && x < playhead ? elapsed : color, new(x, middle - height), new(x, middle + height));
        }
        dc.DrawLine(needle, new(playhead, 0), new(playhead, ActualHeight));
    }
}
