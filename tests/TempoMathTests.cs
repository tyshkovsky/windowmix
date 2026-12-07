using WindowMix;
internal static class TempoMathTests
{
    public static void Run()
    {
        static void Check(bool yes,string label) { if (!yes) throw new Exception(label); }
        static bool Near(double? a,double b) => a.HasValue && Math.Abs(a.Value-b)<.00001;
        Check(Near(TempoMath.MatchRate(128,120,1),.9375),"Match follower to master BPM");
        Check(Near(TempoMath.MatchRate(120,128,1.05),1.12),"Include master playback rate");
        Check(TempoMath.MatchRate(30,300,1)==null,"Do not clamp and falsely claim sync");
        Check(TempoMath.MatchRate(double.NaN,120,1)==null,"Reject invalid BPM");
        Check(Near(TempoMath.BeatCorrection(10,9.5,120,9.6,120,1),.1),"Advance a late follower");
        Check(Near(TempoMath.BeatCorrection(10,9.5,120,9.4,120,1),-.1),"Retard an early follower");
        Check(Near(TempoMath.BeatCorrection(10,9.5,120,9.9,120,1),-.1),"Choose shortest beat correction");
        var tap = new TapTempo();
        Check(tap.Tap(0)==null && tap.Tap(.5)==null && Near(tap.Tap(1),120),"Require three taps");
        Check(tap.Tap(5)==null && tap.Tap(5.5)==null && Near(tap.Tap(6),120),"Reset after a pause");
        Check(tap.Tap(6.01)==null && Near(tap.Tap(6.5),120),"Ignore accidental duplicate tap");
        Check(MidiMapEngine.IsContinuous(MidiTarget.SpeedA) && !MidiMapEngine.IsContinuous(MidiTarget.SyncB),"MIDI tempo target kinds");
        Check((int)MidiTarget.AutoFade==8,"Existing saved MIDI IDs preserved");
        var first = TransportState.Parse("{\"ok\":true,\"supported\":true,\"rate\":1,\"rateMatches\":null,\"currentTime\":5}");
        Check(first.Supported && first.RateMatches && first.Rate==1 && first.CurrentTime==5,"Initial browser sample with no requested speed");
        var missing = TransportState.Parse("{\"ok\":false,\"supported\":false,\"rate\":null,\"currentTime\":null,\"rateMatches\":null,\"reason\":\"no-media\"}");
        Check(!missing.Supported && missing.Reason=="no-media","Preserve unsupported player reason with nullable properties");
        Check(!TransportState.Parse("{\"rateMatches\":false}").RateMatches,"Preserve platform override result");
        Console.WriteLine("PASS: 15 tempo math, tap, browser DTO and MIDI compatibility checks.");
    }
}
