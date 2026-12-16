using System.Globalization;
using System.Windows;
using System.Windows.Media;
using static WindowMix.GrooveParts;

namespace WindowMix;

internal sealed class GrooveMeter : FrameworkElement
{
    private double angle = -44, velocity;
    private int target = -44;
    private bool available;
    internal bool Available => available;
    private long last;
    private readonly System.Windows.Threading.DispatcherTimer motion =
        new(System.Windows.Threading.DispatcherPriority.Render) { Interval=TimeSpan.FromMilliseconds(16) };

    internal GrooveMeter(string channel)
    {
        this.channel=channel;
        motion.Tick += (_,_) => Advance(System.Diagnostics.Stopwatch.GetTimestamp());
        Unloaded += (_,_) =>
        {
            motion.Stop();
            angle=target=-44;
            velocity=0;
            available=false;
            InvalidateVisual();
        };
    }

    private readonly string channel;

    // Exact critically damped step. Keep velocity across readings and use elapsed
    // seconds, so delayed paints or repeated samples don't restart the swing.
    internal static (double Angle,double Speed) Step(double position,double speed,int goal,double seconds)
    {
        double offset=position-goal;
        double rate=offset<0 ? 21 : 10.5;
        double decay=Math.Exp(-rate*seconds);
        double slope=speed+rate*offset;
        double remaining=(offset+slope*seconds)*decay;
        if (offset*remaining<=0 || Math.Abs(remaining)<.025) return (goal,0);
        double next=goal+remaining;
        if (next is < -44 or > 44) return (Math.Clamp(next,-44,44),0);
        return (next,(speed-rate*slope*seconds)*decay);
    }

    private void Advance(long now)
    {
        (angle,velocity)=Step(angle,velocity,target,System.Diagnostics.Stopwatch.GetElapsedTime(last,now).TotalSeconds);
        last=now;
        if (angle==target) motion.Stop();
        InvalidateVisual();
    }

    private static readonly Brush warm = new RadialGradientBrush(Ink("#FFE4A1").Color,Ink("#DF963F").Color);
    private static readonly Brush dark = Ink("#311B0B"), red = Ink("#A62D12");
    internal void Update(double? rms)
    {
        // Relative VU scale, 0 at -14 dBFS RMS. No device input or invented motion.
        var next = rms is > 0 ? (int)Math.Clamp(30 + 3.6 * (20 * Math.Log10(rms.Value) + 14), -44, 44) : -44;
        if (target==next && available==rms.HasValue) return;
        long now=System.Diagnostics.Stopwatch.GetTimestamp();
        if (motion.IsEnabled) Advance(now);
        target=next;
        available=rms.HasValue;
        last=now;
        if (angle!=target) motion.Start();
        else { velocity=0; motion.Stop(); }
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
