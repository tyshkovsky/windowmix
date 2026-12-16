using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;

namespace WindowMix;

public sealed partial class RecordDisplay
{
    private readonly Grid grooveDetails = new() { IsHitTestVisible = false };
    private readonly Grid grooveLabel = new() { IsHitTestVisible = false };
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
