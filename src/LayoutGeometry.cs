namespace WindowMix;
public sealed record LayoutRect(double X, double Y, double Width, double Height, int Z = 0);
public static class LayoutGeometry
{
    public static LayoutRect Normalize(LayoutRect c, LayoutRect fallback, double minWidth, double minHeight, bool snap)
    {
        minWidth = double.IsFinite(minWidth) ? Math.Clamp(minWidth, 1, 4000) : 1;
        minHeight = double.IsFinite(minHeight) ? Math.Clamp(minHeight, 1, 4000) : 1;
        double Bound(double value, double other, double min, double max)
        {
            value = double.IsFinite(value) ? value : double.IsFinite(other) ? other : min;
            value = Math.Clamp(value, min, max);
            if (snap) value = Math.Round(value / 8, MidpointRounding.AwayFromZero) * 8;
            return Math.Clamp(value, min, max);
        }
        return new(Bound(c.X, fallback.X, 0, 8000), Bound(c.Y, fallback.Y, 0, 8000),
            Bound(c.Width, fallback.Width, minWidth, 4000), Bound(c.Height, fallback.Height, minHeight, 4000), Math.Clamp(c.Z, 0, 10000));
    }
}
