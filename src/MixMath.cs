namespace WindowMix;
public static class MixMath
{
    public static float Smooth(float value, float target, double seconds)
    {
        var next = value + (target - value) * (1 - Math.Exp(-Math.Max(0, seconds) / .04));
        return Math.Abs(next - target) < .0001 ? target : (float)next;
    }

    public static (float A, float B) Gains(double position, double trimA, double trimB, double master, bool muteA, bool muteB, bool linear)
    {
        var x = Math.Clamp(position, 0, 1);
        var a = x == 1 ? 0 : linear ? 1 - x : Math.Cos(x * Math.PI / 2);
        var b = x == 0 ? 0 : linear ? x : Math.Sin(x * Math.PI / 2);
        return ((float)(muteA ? 0 : a * Math.Clamp(trimA, 0, 1) * Math.Clamp(master, 0, 1)),
                (float)(muteB ? 0 : b * Math.Clamp(trimB, 0, 1) * Math.Clamp(master, 0, 1)));
    }
}
