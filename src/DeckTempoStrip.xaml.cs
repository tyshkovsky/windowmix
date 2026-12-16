using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Data;

namespace WindowMix;

internal partial class DeckTempoStrip : UserControl
{
    internal bool ResettingEq { get; private set; }
    internal event Action<(double Low, double Mid, double High)>? EqResetPerformed;

    internal DeckTempoStrip(string deck, string color)
    {
        InitializeComponent();
        var accent = deck == "A" ? "Wm.DeckA" : "Wm.DeckB";
        Fader.SetResourceReference(Control.BackgroundProperty, accent);
        BpmReadout.SetResourceReference(TextBlock.ForegroundProperty, accent);
        Fader.ToolTip = $"Adjust Deck {deck} speed. The center is the original speed.";
        Reset.ToolTip = $"Restore Deck {deck} to its original speed.";
        AutomationProperties.SetName(Fader, $"Deck {deck} tempo fader");
        AutomationProperties.SetName(Reset, $"Reset Deck {deck} tempo to 0 percent");
        foreach (var (slider, band) in new[] { (EqLow, "Low"), (EqMid, "Mid"), (EqHigh, "High") })
        {
            slider.SetResourceReference(Control.BackgroundProperty, accent);
            slider.ToolTip = $"{band} EQ (−12 to +12 dB). Double-click to reset this band to 0 dB.";
            slider.PreviewMouseDoubleClick += (_,e) =>
            {
                if (e.ChangedButton != System.Windows.Input.MouseButton.Left) return;
                slider.SetCurrentValue(Slider.ValueProperty,0d);
                e.Handled=true;
            };
            AutomationProperties.SetName(slider, $"Deck {deck} {band} EQ gain in decibels");
        }
        EqReset.ToolTip = $"Reset all Deck {deck} EQ bands to 0 dB.";
        AutomationProperties.SetName(EqReset, $"Reset Deck {deck} EQ to 0 decibels");
        EqReset.Click += (_, _) =>
        {
            var before = (EqLow.Value, EqMid.Value, EqHigh.Value);
            ResettingEq = true;
            try { EqLow.Value = EqMid.Value = EqHigh.Value = 0; }
            finally { ResettingEq = false; }
            EqResetPerformed?.Invoke(before);
        };
        SetEqAvailable(false);
    }

    internal void SetEqAvailable(bool available)
    {
        EqLow.IsEnabled = EqMid.IsEnabled = EqHigh.IsEnabled = EqReset.IsEnabled = available;
        EqStatus.Visibility = available ? Visibility.Collapsed : Visibility.Visible;
        EqReset.Visibility = available ? Visibility.Visible : Visibility.Collapsed;
    }
}

internal sealed class NarrowDeckStripConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) => value is double width && width < 360;

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}
