using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace WindowMix;

public sealed partial class RecordDisplay
{
    private readonly Grid face = new() { Width = 240, Height = 240 };
    internal void AttachJog(BrowserDeck browser)
    {
        var deck = browser.LocalTransport;
        double? previous = null;
        bool tracking = false;
        browser.LocalPositionChanged += () =>
        {
            var active = deck.Position.Duration > 0;
            if (active != tracking)
            {
                tracking = active;
                rotation.ApplyAnimationClock(RotateTransform.AngleProperty, active ? null : clock);
                face.Cursor = active ? Cursors.Hand : null;
                face.ToolTip = null;
                if (!active && face.IsMouseCaptured) face.ReleaseMouseCapture();
            }
            if (active)
            {
                rotation.Angle = deck.Position.Angle;
                face.ToolTip = deck.CanScratch ? "Drag clockwise or counterclockwise to scratch" :
                    "Drag to cue · scratch preview unavailable";
            }
        };
        static double? AngleAt(Point point)
        {
            var vector = point - new Point(120, 120);
            return vector.Length < 18 ? null : Math.Atan2(vector.Y, vector.X);
        }
        face.MouseLeftButtonDown += (_, e) =>
        {
            if (!deck.Grab(JogSource.Mouse)) return;
            previous = AngleAt(e.GetPosition(face));
            if (!face.CaptureMouse()) deck.Release(JogSource.Mouse);
            e.Handled = true;
        };
        face.MouseMove += (_, e) =>
        {
            if (!face.IsMouseCaptured) return;
            if (e.LeftButton != MouseButtonState.Pressed) { face.ReleaseMouseCapture(); return; }
            var angle = AngleAt(e.GetPosition(face));
            if (angle.HasValue && previous.HasValue)
                deck.Turn(JogSource.Mouse, LocalDeckTransport.Revolutions(previous.Value, angle.Value));
            previous = angle;
            rotation.Angle = deck.Position.Angle;
            e.Handled = true;
        };
        face.MouseLeftButtonUp += (_, _) => { if (face.IsMouseCaptured) face.ReleaseMouseCapture(); };
        face.LostMouseCapture += (_, _) => deck.Release(JogSource.Mouse);
    }
}
