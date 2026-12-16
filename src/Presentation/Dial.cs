using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Input;

namespace WindowMix;

public sealed class DialAngle : IMultiValueConverter
{
    public object Convert(object[] values, Type targetType, object parameter, CultureInfo culture) =>
        new System.Windows.Media.RotateTransform(values is [double value, double min, double max] && max > min
            ? 270 * ((value - min) / (max - min) - .5) : 0d);

    public object[] ConvertBack(object value, Type[] types, object parameter, CultureInfo culture)
        => throw new NotSupportedException();
}

internal sealed class Dial
{
    private readonly Slider slider;
    private readonly ControlTemplate knob;
    private readonly object original;
    private double startY, startValue;
    private bool dragging;

    internal Dial(Slider slider, ControlTemplate knob)
    {
        this.slider = slider;
        this.knob = knob;
        original = slider.ReadLocalValue(Control.TemplateProperty);
        slider.PreviewMouseDown += Begin;
        slider.PreviewMouseMove += Move;
        slider.PreviewMouseUp += End;
        slider.LostMouseCapture += (_, _) => dragging = false;
    }

    internal void Present(bool rotary)
    {
        if (rotary == (slider.Template == knob)) return;
        if (dragging) slider.ReleaseMouseCapture();
        if (rotary) slider.Template = knob;
        else if (original == DependencyProperty.UnsetValue) slider.ClearValue(Control.TemplateProperty);
        else slider.SetValue(Control.TemplateProperty, original);
    }

    private void Begin(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton != MouseButton.Left || slider.Template != knob) return;
        slider.Focus();
        startY = e.GetPosition(slider).Y;
        startValue = slider.Value;
        dragging = slider.CaptureMouse();
        e.Handled = dragging;
    }

    private void Move(object sender, MouseEventArgs e)
    {
        if (!dragging || !slider.IsMouseCaptured) return;
        if (e.LeftButton != MouseButtonState.Pressed) { slider.ReleaseMouseCapture(); return; }
        Adjust(slider, startValue, startY - e.GetPosition(slider).Y);
        e.Handled = true;
    }

    private void End(object sender, MouseButtonEventArgs e)
    {
        if (!dragging || e.ChangedButton != MouseButton.Left) return;
        slider.ReleaseMouseCapture();
        e.Handled = true;
    }

    internal static void Adjust(Slider slider, double initial, double rise)
    {
        if (!slider.IsEnabled) return;
        double min = slider.Minimum, max = slider.Maximum;
        var value = initial + rise * (max - min) / 160;
        if (slider.IsSnapToTickEnabled && slider.TickFrequency > 0)
            value = min + Math.Round((value - min) / slider.TickFrequency) * slider.TickFrequency;
        slider.SetCurrentValue(RangeBase.ValueProperty, Math.Clamp(value, min, max));
    }
}
