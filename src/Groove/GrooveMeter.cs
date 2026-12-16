using System.Globalization;
using System.Windows;
using System.Windows.Media;
using static WindowMix.GrooveParts;

namespace WindowMix;

internal sealed class GrooveMeter(string channel) : FrameworkElement
{
    private int angle = -44;
    private bool available;
    private static readonly Brush warm = new RadialGradientBrush(Ink("#FFE4A1").Color,Ink("#DF963F").Color);
    private static readonly Brush dark = Ink("#311B0B"), red = Ink("#A62D12");
    internal void Update(double? rms)
    {
        // Relative VU scale, 0 at -14 dBFS RMS. No device input or invented motion.
        var next = rms is > 0 ? (int)Math.Clamp(30 + 3.6 * (20 * Math.Log10(rms.Value) + 14), -44, 44) : -44;
        if (angle == next && available == rms.HasValue) return;
        angle = next; available = rms.HasValue;
        InvalidateVisual();
    }

    protected override void OnRender(DrawingContext dc)
    {
        if (ActualHeight < 1 || ActualWidth < 1) return;
        dc.PushTransform(new ScaleTransform(ActualWidth / 160,ActualHeight / 82));
        dc.DrawRoundedRectangle(warm,new Pen(Brushes.Black,3),new Rect(2,2,156,78),6,6);
        void Label(string value,double x,double y,double size) => dc.DrawText(
            new FormattedText(value,CultureInfo.InvariantCulture,FlowDirection.LeftToRight,
                new Typeface("Segoe UI Semibold"),size,dark,VisualTreeHelper.GetDpi(this).PixelsPerDip),new(x,y));
        Point At(double degrees,double radius) => new(80+radius*Math.Sin(degrees*Math.PI/180),94-radius*Math.Cos(degrees*Math.PI/180));
        for (int i=0;i<24;i++)
        {
            double a = -42 + i*3.5;
            var ink = a >= 28 ? red : dark;
            dc.DrawLine(new Pen(ink,a >= 28 ? 4 : 1.5),At(a,66),At(a+3.5,66));
            dc.DrawLine(new Pen(ink,1),At(a,66),At(a,i%4==0 ? 73 : 69));
        }
        Label(channel,77,3,12);
        Label("−20",10,28,10); Label("−10",34,17,10); Label("−5",56,12,10);
        Label("0",115,16,10); Label("+3",132,27,10);
        Label(available ? "VU" : "N/A",69,53,14);
        dc.DrawLine(new Pen(dark,2),At(angle,20),At(angle,74));
        dc.Pop();
    }
}
