using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace WindowMix;

public partial class CassetteFace : UserControl
{
    private static readonly Brush IdleLamp = Lamp(Color.FromRgb(68, 48, 52));
    private static readonly Brush LitLamp = Lamp(Color.FromRgb(255, 115, 78));

    public CassetteFace() => InitializeComponent();

    internal bool IsRecording { get; private set; }
    internal double ReelAngle => LeftReel.Angle;

    internal void SetRecording(bool recording)
    {
        if (IsRecording == recording) return;
        IsRecording = recording;
        RecordLight.Fill = recording ? LitLamp : IdleLamp;
        RecordGlow.Opacity = recording ? 1 : 0;
    }

    internal void SetTransportPosition(double seconds)
    {
        if (!IsVisible || !SystemParameters.ClientAreaAnimation) return;
        // Different spool diameters make each reel advance by a different angle.
        LeftReel.Angle = (seconds * 213) % 360;
        RightReel.Angle = (22 + seconds * 258) % 360;
    }

    private static Brush Lamp(Color color)
    {
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        return brush;
    }
}
