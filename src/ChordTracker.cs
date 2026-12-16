namespace WindowMix;

// Track local maxima on the same Hann spectrum as Single Notes. Each pitch
// owns its envelope and release. There is no chord vocabulary or common gate.
internal sealed class ChordTracker(double binHz)
{
    private readonly double[] levels = new double[128];
    private readonly double[] frequencies = new double[128];
    private readonly double[] peak = new double[128];
    private readonly int[] onset = new int[128];
    private readonly int[] last = new int[128];
    private readonly List<MapNote> notes = [];

    internal void Observe(int ms, double[] magnitude, double strongest, double rms)
    {
        Array.Clear(levels);
        if (rms > .002)
        {
            // Search low to high so a fundamental can explain several overtones.
            for (int i = 2; i < magnitude.Length - 1; i++)
            {
                double m = magnitude[i], left = magnitude[i-1], right = magnitude[i+1];
                if (m < .00024 || m < strongest*.07 || m <= left || m < right) continue;
                double hz = (i + .5*(right-left)/(2*m-left-right))*binHz;
                double pitch = 69 + 12*Math.Log2(hz/440);
                int key = (int)Math.Round(pitch);
                if (key > NoteMap.High) break;
                if (key < NoteMap.Low || Math.Abs(pitch-key) > .43 || m <= levels[key]) continue;
                if (peak[key] == 0 && m < strongest*.145) continue;
                if (Overtone(key,hz,m)) continue;
                levels[key] = m;
                frequencies[key] = hz;
            }
        }
        for (int k = NoteMap.Low; k <= NoteMap.High; k++)
        {
            if (levels[k] > 0)
            {
                if (peak[k] == 0) onset[k] = ms;
                peak[k] = Math.Max(peak[k],levels[k]);
                last[k] = ms;
            }
            else if (peak[k] > 0 && ms-last[k] >= 60) Release(k,ms);
        }
    }

    private bool Overtone(int key,double hz,double amplitude)
    {
        for (int lower = NoteMap.Low; lower < key; lower++)
        {
            if (levels[lower] == 0) continue;
            double ratio = hz/frequencies[lower];
            double harmonic = Math.Round(ratio);
            if (harmonic is < 2 or > 12 || Math.Abs(ratio/harmonic-1) > .019) continue;
            // Keep a stronger independently excited upper voice. Very soft
            // octave doubles remain ambiguous on a single magnitude spectrum.
            if (amplitude <= levels[lower]*(harmonic == 2 ? 1.15 : .85)) return true;
        }
        return false;
    }

    private void Release(int key,int duration)
    {
        int start = onset[key], end = Math.Min(duration,last[key]+NoteMap.Hop);
        if (end-start >= 100)
        {
            // NAudio forward FFT divides by 4096. Recover approximate
            // sinusoid amplitude from the 1152-sample Hann coherent gain.
            double amplitude = peak[key]*4096*4/1151;
            int velocity = (int)Math.Clamp(Math.Round(127*Math.Sqrt(amplitude)),1,127);
            notes.Add(new(key,start,end,velocity));
        }
        peak[key] = 0;
    }

    internal List<MapNote> Finish(int duration)
    {
        for (int key = NoteMap.Low; key <= NoteMap.High; key++)
            if (peak[key] > 0) Release(key,duration);
        return notes.OrderBy(n => n.Start).ThenBy(n => n.Key).ToList();
    }
}
