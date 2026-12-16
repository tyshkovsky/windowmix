using System.Windows.Media;

namespace WindowMix;

internal static class WaveformPalette
{
    private static readonly Brush Neutral = FromRgb(165,173,183,1);
    private static readonly Brush Quiet = FromRgb(165,173,183,.60);
    private static readonly (Brush Selected, Brush Dimmed)[,] BandColors = CreateBandColors();
    private const int BlendSteps = 20;

    internal static Brush Ink(WaveformBands bands, bool selected = true)
    {
        var total = bands.Bass + bands.Mid + bands.Treble;
        if (!(total > 0) || !float.IsFinite(total)) return selected ? Neutral : Quiet;
        var bass = Math.Clamp((int)Math.Round(bands.Bass / total * BlendSteps), 0, BlendSteps);
        var mid = Math.Clamp((int)Math.Round(bands.Mid / total * BlendSteps), 0, BlendSteps - bass);
        var colors = BandColors[bass, mid];
        return selected ? colors.Selected : colors.Dimmed;
    }

    private static (Brush, Brush)[,] CreateBandColors()
    {
        var colors = new (Brush, Brush)[BlendSteps + 1, BlendSteps + 1];
        for (var bass = 0; bass <= BlendSteps; bass++)
        {
            for (var mid = 0; mid <= BlendSteps - bass; mid++)
            {
                var treble = BlendSteps - bass - mid;
                // Bass orange, mids green, treble blue. Cache blends for both selection states.
                var red = (255 * bass + 92 * mid + 99 * treble) / BlendSteps;
                var green = (132 * bass + 229 * mid + 174 * treble) / BlendSteps;
                var blue = (72 * bass + 139 * mid + 255 * treble) / BlendSteps;
                colors[bass, mid] = (FromRgb(red, green, blue, 1), FromRgb(red, green, blue, .66));
            }
        }
        return colors;
    }

    private static Brush FromRgb(int red, int green, int blue, double brightness)
    {
        var brush = new SolidColorBrush(Color.FromRgb((byte)(red * brightness), (byte)(green * brightness),
            (byte)(blue * brightness)));
        brush.Freeze();
        return brush;
    }
}
