namespace WindowMix;

internal readonly record struct WaveformBands(float Bass, float Mid, float Treble)
{
    public static WaveformBands operator +(WaveformBands left, WaveformBands right) =>
        new(left.Bass + right.Bass, left.Mid + right.Mid, left.Treble + right.Treble);
}

internal sealed class WaveformSpectrum
{
    private readonly Filter bass;
    private readonly Filter midBottom;
    private readonly Filter midTop;
    private readonly Filter treble;
    private ChannelFilters left;
    private ChannelFilters right;
    private double bassEnergy, midEnergy, trebleEnergy;

    internal WaveformSpectrum(int sampleRate)
    {
        bass = CreateFilter(240, sampleRate, highPass: false);
        midBottom = CreateFilter(240, sampleRate, highPass: true);
        midTop = CreateFilter(2600, sampleRate, highPass: false);
        treble = CreateFilter(2600, sampleRate, highPass: true);
    }

    internal void AddFrame(double first, double second)
    {
        AddChannel(first, ref left);
        AddChannel(second, ref right);
    }

    private void AddChannel(double sample, ref ChannelFilters filters)
    {
        var low = filters.Bass.Apply(bass, sample);
        var mid = filters.MidTop.Apply(midTop, filters.MidBottom.Apply(midBottom, sample));
        var high = filters.Treble.Apply(treble, sample);
        bassEnergy += low * low;
        midEnergy += mid * mid;
        trebleEnergy += high * high;
    }

    internal WaveformBands TakeEnergy()
    {
        var measured = new WaveformBands((float)bassEnergy, (float)midEnergy, (float)trebleEnergy);
        bassEnergy = midEnergy = trebleEnergy = 0;
        return measured;
    }

    internal void Reset()
    {
        left = right = default;
        bassEnergy = midEnergy = trebleEnergy = 0;
    }

    private static Filter CreateFilter(int cutoff, int sampleRate, bool highPass)
    {
        // Second-order Butterworth crossover, with cutoff below Nyquist.
        var angle = 2 * Math.PI * Math.Min(cutoff / (double)sampleRate, .45);
        var cos = Math.Cos(angle);
        var alpha = Math.Sin(angle) / Math.Sqrt(2);
        var scale = 1 / (1 + alpha);
        var edge = (highPass ? 1 + cos : 1 - cos) * .5 * scale;
        return new(edge, (highPass ? -2 : 2) * edge, -2 * cos * scale, (1 - alpha) * scale);
    }

    private readonly record struct Filter(double B0, double B1, double A1, double A2);

    private struct Biquad
    {
        private double z1, z2;

        internal double Apply(Filter filter, double sample)
        {
            var value = filter.B0 * sample + z1;
            z1 = filter.B1 * sample - filter.A1 * value + z2;
            z2 = filter.B0 * sample - filter.A2 * value;
            return value;
        }
    }

    private struct ChannelFilters
    {
        internal Biquad Bass, MidBottom, MidTop, Treble;
    }
}
