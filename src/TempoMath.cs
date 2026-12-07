namespace WindowMix;

public static class TempoMath
{
    public static bool ValidBpm(double bpm) => double.IsFinite(bpm) && bpm is >= 30 and <= 300;
    public static double? MatchRate(double sourceBpm, double leaderBpm, double leaderRate)
    {
        if (!ValidBpm(sourceBpm) || !ValidBpm(leaderBpm) || !double.IsFinite(leaderRate)) return null;
        var result = leaderBpm * leaderRate / sourceBpm;
        return result is >= .5 and <= 2 ? result : null;
    }
    // Phase difference wraps to the nearest beat, never a whole-track position jump.
    public static double BeatCorrection(double now, double leaderBeat, double leaderBpm, double followerBeat, double followerBpm, double followerRate)
    {
        if (!new[] { now, leaderBeat, leaderBpm, followerBeat, followerBpm, followerRate }.All(double.IsFinite)
            || leaderBpm <= 0 || followerBpm <= 0 || followerRate <= 0) return 0;
        var leaderPhase = (now - leaderBeat) * leaderBpm / 60;
        var followerPhase = (now - followerBeat) * followerBpm / 60;
        var difference = leaderPhase - followerPhase;
        difference -= Math.Floor(difference + .5);
        return difference * 60 / followerBpm * followerRate;
    }
}

public sealed class TapTempo
{
    private readonly List<double> taps = [];
    public void Reset() => taps.Clear();
    public double? Tap(double now)
    {
        if (!double.IsFinite(now)) return null;
        if (taps.Count > 0 && (now - taps[^1] > 2.2 || now <= taps[^1])) taps.Clear();
        if (taps.Count > 0 && now - taps[^1] < .15) return null;
        taps.Add(now); if (taps.Count > 9) taps.RemoveAt(0);
        if (taps.Count < 3) return null;
        var intervals = taps.Zip(taps.Skip(1), (a,b) => b-a).Order().ToArray();
        var middle = intervals.Length / 2;
        var median = intervals.Length % 2 == 0 ? (intervals[middle-1]+intervals[middle])/2 : intervals[middle];
        var bpm = 60/median;
        return TempoMath.ValidBpm(bpm) ? bpm : null;
    }
}
