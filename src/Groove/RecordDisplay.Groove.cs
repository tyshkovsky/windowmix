using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;

namespace WindowMix;

public sealed partial class RecordDisplay
{
    private readonly Grid grooveDetails = new() { IsHitTestVisible = false };
    private readonly Grid grooveLabel = new() { IsHitTestVisible = false };
    // SLAVA UKRAINI, clockwise from twelve on groove 19. The long blank
    // sector before the first dot distinguishes the start from the word gap.
    private static readonly Geometry Inscription = EtchGroove();

    private static Geometry EtchGroove()
    {
        const string message = "... .-.. .- ...- .- / ..- -.- .-. .- .. -. ..";
        const double radius = (102 + 19 * 5.45) / 2;
        const double unit = 2.9 * Math.PI / 180;
        static Point At(int tick) => new(120 + radius * Math.Sin(tick * unit),
                                        120 - radius * Math.Cos(tick * unit));
        var arcs = new StreamGeometry();
        using (var pen = arcs.Open())
        {
            int tick = 0;
            foreach (var symbol in message)
            {
                // Each mark already adds one unit. A space brings it to three,
                // and the two spaces plus slash in the word break bring it to seven.
                if (symbol is ' ' or '/') { tick += 2; continue; }
                pen.BeginFigure(At(tick), false, false);
                tick += symbol == '.' ? 1 : 3;
                pen.ArcTo(At(tick), new Size(radius, radius), 0, false, SweepDirection.Clockwise, true, false);
                tick++;
            }
        }
        arcs.Freeze();
        return arcs;
    }

    internal void GrooveFace(Brush? ring)
    {
        labels.Visibility = ring == null ? Visibility.Visible : Visibility.Collapsed;
        tempoBadge.Opacity = ring == null ? 1 : 0;
        var platter = (Grid)cover.Parent;
        imprint.Visibility = ring == null ? Visibility.Visible : Visibility.Collapsed;
        if (ring == null)
        {
            platter.Children.Remove(grooveLabel);
            grooveLabel.Children.Clear();
            face.Children.Remove(grooveDetails);
            grooveDetails.Children.Clear();
            label.ClearValue(RenderTransformProperty);
            cover.ClearValue(RenderTransformProperty);
            return;
        }
        label.RenderTransform = cover.RenderTransform = new ScaleTransform(.57,.57,83,83);
        for (int i=0;i<24;i++)
        {
            double size = 102 + i*5.45;
            grooveDetails.Children.Add(new Ellipse { Width=size,Height=size,Stroke=Brushes.Silver,Opacity=.14,StrokeThickness=.6 });
        }
        var gloss = new LinearGradientBrush { StartPoint=new(0,0), EndPoint=new(1,1) };
        foreach (var (position,alpha) in new (double,byte)[]{(0,0),(.21,0),(.32,43),(.46,0),(.58,0),(.72,27),(.86,0)})
            gloss.GradientStops.Add(new GradientStop(Color.FromArgb(alpha,255,255,255),position));
        grooveDetails.Children.Add(new Ellipse { Fill=gloss });
        grooveDetails.Children.Add(new Path { Data=Inscription, Stroke=Brushes.Silver, StrokeThickness=1.65, Opacity=.32 });
        grooveDetails.Children.Add(new Ellipse { Stroke=ring,StrokeThickness=2,Margin=new Thickness(1) });
        grooveDetails.Children.Add(new Ellipse { Stroke=ring,StrokeThickness=1,Width=98,Height=98 });
        var stamp = new TextBlock { Text="WINDOWMIX", FontFamily=new FontFamily("Segoe UI Semibold"),FontSize=8,
            HorizontalAlignment=HorizontalAlignment.Center, VerticalAlignment=VerticalAlignment.Top, Margin=new Thickness(0,89,0,0),Foreground=Brushes.Black };
        var mark = new TextBlock { Text="IN THE GROOVE", FontSize=6, HorizontalAlignment=HorizontalAlignment.Center, VerticalAlignment=VerticalAlignment.Top,
            Margin=new Thickness(0,139,0,0),Foreground=Brushes.Black };
        grooveLabel.Children.Add(stamp);
        grooveLabel.Children.Add(mark);
        platter.Children.Insert(platter.Children.IndexOf(cover),grooveLabel);
        face.Children.Add(grooveDetails);
    }
}
