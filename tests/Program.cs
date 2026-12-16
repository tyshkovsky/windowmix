using WindowMix;
static void Near(double a, double b) { if (Math.Abs(a - b) > .00001) throw new Exception($"Expected {b}, got {a}"); }
foreach (var x in Enumerable.Range(0, 101).Select(i => i / 100d))
{
    var (a, b) = MixMath.Gains(x, 1, 1, 1, false, false, false);
    Near(a * a + b * b, 1);
    var linear = MixMath.Gains(x, 1, 1, 1, false, false, true);
    Near(linear.A + linear.B, 1);
}
Near(MixMath.Gains(0, 1, 1, 1, false, false, false).B, 0);
Near(MixMath.Gains(1, 1, 1, 1, false, false, false).A, 0);
Near(MixMath.Gains(.5, 1, 1, 1, true, true, false).A, 0);
Near(MixMath.Gains(.5, 1, 1, 1, true, true, false).B, 0);
Near(MixMath.Gains(0, .5, 1, .8, false, false, false).A, .4);
Near(MixMath.Gains(-1, 2, 1, 2, false, false, false).A, 1);
Near(MixMath.Gains(2, 1, 1, 1, false, false, false).B, 1);
Console.WriteLine("PASS: equal power, linear, endpoints, mute, trim/master, and clamping.");
MidiTests.Run();

LayoutTests.Run();
SampleWaveTests.Run();
var oneStep = MixMath.Smooth(.8f, .4f, .9);
var manySteps = .8f;
for (var index = 0; index < 36; index++) manySteps = MixMath.Smooth(manySteps,.4f,.025);
Near(oneStep,.4); Near(manySteps,.4); Near(oneStep,manySteps);
Near(MixMath.Smooth(.8f,0,.9),0);
Console.WriteLine("PASS: elapsed-time smoothing and exact silent endpoint.");
AccountSharingRulesTests.Run();
TempoMathTests.Run();
DeckAddressTests.Run();
await ArtworkDownloadTests.Run();
