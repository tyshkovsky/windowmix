namespace WindowMix;

/// <summary>Audible tempo, not the recording's original tempo. Beat timestamps use the caller's monotonic clock.</summary>
public sealed record TempoEstimate(double Bpm, double Confidence, double LastBeatSeconds, double AnalyzedSeconds)
{
    public bool HasTempo => Bpm is >= 60 and <= 220 && Confidence >= .35;
    public static TempoEstimate Empty { get; } = new(0, 0, 0, 0);
}

/// <summary>
/// Bounded, streaming energy-onset estimator. It deliberately reports no tempo for silence or
/// unstructured audio. Dance music can have half/double-time ambiguity; this is not a beat grid.
/// Keeps only a short history of 100 Hz level envelopes, onset strengths and timestamps.
/// </summary>
public sealed class TempoDetector
{
    private const int FramesPerSecond = 100, Capacity = 2000;
    private readonly double[] onset = new double[Capacity], times = new double[Capacity], envelope = new double[Capacity];
    private readonly int sampleRate, hop;
    private int count, write, pending, sinceEstimate;
    private double energy, previousEnergy, baseline, lastSignal;
    private double nextPeakTime = double.NaN, previousPeakTime, previousPeak;
    public TempoEstimate Snapshot { get; private set; } = TempoEstimate.Empty;
    public double Peak { get; private set; }
    public TempoDetector(int sampleRate = 44100)
    {
        if (sampleRate < 8000 || sampleRate % FramesPerSecond != 0) throw new ArgumentOutOfRangeException(nameof(sampleRate));
        this.sampleRate = sampleRate; hop = sampleRate / FramesPerSecond;
    }
    public void Reset()
    {
        Array.Clear(onset); Array.Clear(times); Array.Clear(envelope); count = write = pending = sinceEstimate = 0;
        energy = previousEnergy = baseline = lastSignal = Peak = 0; Snapshot = TempoEstimate.Empty;
        nextPeakTime = double.NaN; previousPeakTime = previousPeak = 0;
    }
    public void AddPcm16(ReadOnlySpan<short> samples, int channels, double firstSampleSeconds)
    {
        if (channels < 1 || samples.Length % channels != 0) throw new ArgumentException("Whole interleaved frames are required.");
        for (var i = 0; i < samples.Length; i += channels)
        {
            // Energy across channels avoids cancelling opposite-polarity stereo signals.
            double square = 0;
            for (var c = 0; c < channels; c++) { var v = samples[i + c] / 32768d; square += v * v; }
            AddEnergy(square / channels, firstSampleSeconds + (double)(i / channels) / sampleRate);
        }
    }
    public void AddSilence(int frames, double firstSampleSeconds)
    {
        for (var i = 0; i < frames; i++) AddEnergy(0, firstSampleSeconds + (double)i / sampleRate);
    }
    /// <summary>Resamples irregular session-meter polls onto the same 100 Hz onset time grid.</summary>
    public void AddPeak(double peak, double seconds)
    {
        peak = Math.Clamp(double.IsFinite(peak) ? peak : 0, 0, 1);
        if (!double.IsFinite(seconds)) return;
        if (double.IsNaN(nextPeakTime)) StartMeter(peak, seconds);
        if (seconds < previousPeakTime) return;
        // Brief scheduling stalls shouldn't discard several good seconds of a scan.
        // An extended discontinuity still represents a new listening window.
        if (seconds - previousPeakTime > .65) { Reset(); StartMeter(peak, seconds); }
        while (nextPeakTime <= seconds)
        {
            var proportion = seconds == previousPeakTime ? 1 : Math.Clamp((nextPeakTime - previousPeakTime) / (seconds - previousPeakTime), 0, 1);
            AddEnvelope(previousPeak + (peak - previousPeak) * proportion, nextPeakTime, gateByBaseline: false);
            nextPeakTime += .01;
        }
        previousPeak = peak; previousPeakTime = seconds;
    }
    private void StartMeter(double peak, double seconds)
    {
        nextPeakTime = previousPeakTime = seconds;
        previousPeak = previousEnergy = baseline = peak;
    }
    private void AddEnergy(double square, double seconds)
    {
        energy += square; pending++;
        if (pending < hop) return;
        var rms = Math.Sqrt(energy / pending);
        energy = 0; pending = 0; AddEnvelope(rms, seconds - .005, gateByBaseline: true);
    }
    private void AddEnvelope(double level, double seconds, bool gateByBaseline)
    {
        // The small floor prevents numerical noise and dither from becoming a beat.
        var strength = Math.Max(0, level - previousEnergy);
        baseline = baseline * .9 + level * .1;
        // Limited tracks can still have rhythmic rises without peaks reaching
        // 120% of their average level. Use periodicity to reject meter noise.
        if (level < .00004 || (gateByBaseline && level < baseline * 1.2)) strength = 0;
        previousEnergy = level; Peak = level;
        onset[write] = strength; times[write] = seconds; envelope[write] = level;
        if (strength > (gateByBaseline ? .00008 : .000003)) lastSignal = seconds;
        write = (write + 1) % Capacity; count = Math.Min(Capacity, count + 1);
        if (++sinceEstimate >= (gateByBaseline ? FramesPerSecond : FramesPerSecond / 2))
        {
            sinceEstimate = 0;
            Snapshot = seconds - lastSignal > 2 ? TempoEstimate.Empty
                : gateByBaseline ? EstimatePcm() : EstimateMeter();
        }
    }
    private TempoEstimate EstimateMeter()
    {
        const int minimumFrames = 300;
        var frames = Math.Min(count, 800);
        if (frames < minimumFrames) return TempoEstimate.Empty;

        var levels = new double[frames];
        var rises = new double[frames];
        var first = (write - frames + Capacity) % Capacity;
        var reference = envelope[first];
        for (var i = 0; i < frames; i++)
        {
            var at = (first + i) % Capacity;
            reference += .02 * (envelope[at] - reference);
            levels[i] = envelope[at] - reference;
            rises[i] = onset[at];
        }

        // Beat patterns appear both as sharp attacks and as gentler changes in
        // loudness. A limiter can almost completely erase the first of these.
        levels = SmoothCentered(levels, [1, 2, 3, 2, 1]);
        rises = SmoothCentered(rises, [1, 2, 3, 4, 3, 2, 1]);
        var riseEnergy = rises.Sum(v => v * v);
        if (riseEnergy + levels.Sum(v => v * v) < 1e-9) return TempoEstimate.Empty;

        var correlations = new double[303];
        var maxLag = Math.Min(302, frames * 2 / 3);
        for (var lag = 25; lag <= maxLag; lag++)
        {
            var levelMatch = Correlate(levels, lag);
            var attackMatch = Correlate(rises, lag);
            correlations[lag] = Math.Max(.72 * levelMatch + .28 * attackMatch, .9 * attackMatch + .1 * levelMatch);
        }

        double Score(int lag)
        {
            var score = .6 * correlations[lag];
            var weight = .6;
            for (var multiple = 2; multiple <= 3; multiple++)
            {
                var at = multiple * lag;
                var tolerance = multiple - 1;
                if (at + tolerance > maxLag) break;
                var match = double.NegativeInfinity;
                for (var i = at - tolerance; i <= at + tolerance; i++)
                    match = Math.Max(match, correlations[i]);
                var harmonicWeight = multiple == 2 ? .27 : .13;
                score += harmonicWeight * match;
                weight += harmonicWeight;
            }
            return score / weight;
        }

        var candidates = new List<(int Lag, double Score)>();
        for (var lag = 27; lag <= 101; lag++)
            if (correlations[lag] >= correlations[lag - 1] && correlations[lag] > correlations[lag + 1])
                candidates.Add((lag, Score(lag)));
        if (candidates.Count == 0) return TempoEstimate.Empty;
        var strongest = candidates.MaxBy(candidate => candidate.Score);
        if (strongest.Score < .29) return TempoEstimate.Empty;
        var best = candidates.First(candidate => candidate.Score >= strongest.Score * .89
            && correlations[candidate.Lag] >= Math.Min(correlations[strongest.Lag], Math.Max(.23, correlations[strongest.Lag] * .72)));
        // Compare octave-related peaks directly. Long lags sometimes score
        // higher just because they compare fewer attacks in a short scan.
        var faster = candidates.FirstOrDefault(candidate => Math.Abs(2 * candidate.Lag - best.Lag) <= 2
            && candidate.Score >= best.Score * .82 && correlations[candidate.Lag] >= .48);
        if (faster.Lag > 0) best = faster;
        if (best.Lag < 41 && best.Score < .78)
        {
            var slower = candidates.FirstOrDefault(candidate => Math.Abs(2 * best.Lag - candidate.Lag) <= 3
                && candidate.Score >= best.Score * .95
                && correlations[candidate.Lag] > correlations[best.Lag] + .14);
            if (slower.Lag > 0) best = slower;
        }

        var center = correlations[best.Lag];
        if (center < .23 || best.Score < .29) return TempoEstimate.Empty;
        var left = correlations[best.Lag - 1];
        var right = correlations[best.Lag + 1];
        var curve = left - 2 * center + right;
        var adjustment = Math.Abs(curve) < 1e-10 ? 0 : .5 * (left - right) / curve;
        var period = (best.Lag + Math.Clamp(adjustment, -.5, .5)) / FramesPerSecond;
        var origin = times[(write - 1 + Capacity) % Capacity];
        var floor = .1 * Math.Sqrt(riseEnergy / frames);
        double x = 0, y = 0, total = 0;
        for (var i = 0; i < frames; i++)
        {
            var v = Math.Max(0, rises[i] - floor);
            var weight = v * v;
            var angle = 2 * Math.PI * (times[(first + i) % Capacity] - origin) / period;
            x += weight * Math.Cos(angle);
            y += weight * Math.Sin(angle);
            total += weight;
        }
        var concentration = Math.Sqrt(x * x + y * y) / Math.Max(1e-20, total);
        var confidence = .48 * center + .32 * best.Score + .20 * concentration;
        if (confidence < .44 || (concentration < .2 && best.Score < .5)) return TempoEstimate.Empty;
        var phase = Math.Atan2(y, x) / (2 * Math.PI) * period;
        if (phase > 0) phase -= period;

        // A pair of isolated hits can produce a strong correlation at their
        // spacing. Verify the phase returns on at least three distinct beats.
        var cycles = new double[(int)Math.Ceiling(frames / (period * FramesPerSecond)) + 3];
        for (var i = 0; i < frames; i++)
        {
            var relative = (times[(first + i) % Capacity] - origin - phase) / period;
            var beat = Math.Round(relative);
            if (Math.Abs(relative - beat) > .22) continue;
            var slot = 1 - (int)beat;
            if (slot < 0 || slot >= cycles.Length) continue;
            var v = Math.Max(0, rises[i] - floor);
            cycles[slot] += v * v;
        }
        var strongestBeat = cycles.Max();
        if (strongestBeat <= 0 || cycles.Count(v => v >= strongestBeat * .12) < 3) return TempoEstimate.Empty;
        return new(Math.Clamp(60 / period, 60, 220), Math.Clamp(confidence, 0, 1), origin + phase, frames / (double)FramesPerSecond);
    }

    private static double[] SmoothCentered(double[] value, int[] kernel)
    {
        var smoothed = new double[value.Length];
        var weight = kernel.Sum();
        for (var index = 0; index < value.Length; index++)
            for (var tap = 0; tap < kernel.Length; tap++)
                smoothed[index] += value[Math.Clamp(index + tap - kernel.Length / 2, 0, value.Length - 1)] * kernel[tap] / weight;
        var mean = smoothed.Average();
        for (var index = 0; index < smoothed.Length; index++) smoothed[index] -= mean;
        return smoothed;
    }

    private static double Correlate(double[] values, int lag)
    {
        double sum = 0, left = 0, right = 0;
        for (var i = lag; i < values.Length; i++)
        {
            var current = values[i];
            var earlier = values[i - lag];
            sum += current * earlier;
            left += current * current;
            right += earlier * earlier;
        }
        return sum / Math.Sqrt(Math.Max(1e-20, left * right));
    }

    private TempoEstimate EstimatePcm()
    {
        if (count < 600) return TempoEstimate.Empty;
        var values = new double[count]; var stamps = new double[count];
        for (var i = 0; i < count; i++) { var at = (write - count + i + Capacity) % Capacity; values[i] = onset[at]; stamps[i] = times[at]; }
        var mean = values.Average();
        for (var i = 0; i < count; i++) values[i] = Math.Max(0, values[i] - mean * .6);
        // A 20 ms symmetric kernel avoids preferring an exact integer-lag octave when the
        // true beat lands between two 10 ms bins (for example 160 BPM = 37.5 bins).
        var sharp = (double[])values.Clone();
        for (var i = 1; i < count - 1; i++) values[i] = .25 * sharp[i - 1] + .5 * sharp[i] + .25 * sharp[i + 1];
        if (values.Sum(v => v * v) < 1e-8) return TempoEstimate.Empty;
        // Compare periodic onsets over several beats. Search 60-220 BPM, keeping the shortest
        // strong period instead of always choosing a multiple of the beat interval.
        var correlations = new double[302];
        for (var lag = 25; lag < correlations.Length; lag++) correlations[lag] = Correlate(values, lag);
        double Nearby(int lag, int radius) => Enumerable.Range(lag - radius, radius * 2 + 1).Max(i => correlations[Math.Clamp(i, 1, correlations.Length - 1)]);
        double Strength(int lag) => correlations[lag] + .5 * Nearby(lag * 2, 1) + .25 * Nearby(lag * 3, 2);
        var candidates = Enumerable.Range(27, 74).Where(i => correlations[i] >= correlations[i - 1] && correlations[i] > correlations[i + 1]).ToArray();
        if (candidates.Length == 0) return TempoEstimate.Empty;
        var maximum = candidates.Max(Strength);
        var best = candidates.First(i => Strength(i) >= maximum * .88);
        var center = correlations[best];
        if (center < .22 || maximum < .48) return TempoEstimate.Empty;
        var denominator = correlations[best - 1] - 2 * center + correlations[best + 1];
        var adjustment = Math.Abs(denominator) < 1e-10 ? 0 : .5 * (correlations[best - 1] - correlations[best + 1]) / denominator;
        var period = (best + Math.Clamp(adjustment, -.5, .5)) / FramesPerSecond;
        // Weighted circular mean locates the strongest repeated onset within a beat cycle.
        // Use the last 8 seconds for phase, reducing accumulated phase error from BPM rounding.
        var origin = stamps[^1]; double x = 0, y = 0, weight = 0;
        for (var i = Math.Max(0, count - 800); i < count; i++)
        {
            var w = values[i] * values[i]; var angle = 2 * Math.PI * (stamps[i] - origin) / period;
            x += w * Math.Cos(angle); y += w * Math.Sin(angle); weight += w;
        }
        var concentration = Math.Sqrt(x * x + y * y) / Math.Max(1e-20, weight);
        var phase = Math.Atan2(y, x) / (2 * Math.PI) * period;
        if (phase > 0) phase -= period;
        var confidence = Math.Clamp(center * .7 + concentration * .3, 0, 1);
        return new(60 / period, confidence, origin + phase, count / (double)FramesPerSecond);
    }
}
