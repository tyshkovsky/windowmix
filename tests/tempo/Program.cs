using System.Diagnostics;
using NAudio.CoreAudioApi;
using NAudio.Wave;
using WindowMix;

static void Require(bool ok, string detail) { if (!ok) throw new Exception(detail); }
static short[] Clicks(double bpm, double seconds, double gain = .3, bool antiPhase = false)
{
    var frames = (int)(seconds * 44100); var pcm = new short[frames * 2];
    for (var i = 0; i < frames; i++)
    {
        var cycle = i / 44100d % (60 / bpm);
        var sample = cycle < .03 ? Math.Sin(cycle * Math.PI * 2 * 1800) * Math.Exp(-cycle * 150) * gain : 0;
        pcm[i * 2] = (short)(sample * short.MaxValue); pcm[i * 2 + 1] = (short)(pcm[i * 2] * (antiPhase ? -1 : 1));
    }
    return pcm;
}
static void Feed(TempoDetector detector, short[] samples, double origin = 100)
{
    const int chunk = 882;
    for (var i = 0; i < samples.Length; i += chunk) detector.AddPcm16(samples.AsSpan(i, Math.Min(chunk, samples.Length - i)), 2, origin + i / 88200d);
}
foreach (var bpm in new[] { 72d, 90, 100, 120, 128, 150, 160, 180, 200 })
{
    var detector = new TempoDetector(); Feed(detector, Clicks(bpm, 20));
    var got = detector.Snapshot;
    Console.WriteLine($"{bpm} BPM -> {got.Bpm:F2}, confidence {got.Confidence:F2}");
    Require(got.HasTempo && Math.Abs(got.Bpm - bpm) < 1.1, $"Tempo detection failed for {bpm} BPM");
    var error = Math.Abs((got.LastBeatSeconds - 100) % (60 / bpm)); error = Math.Min(error, 60 / bpm - error);
    Require(error < .04, $"Beat timestamp inaccurate for {bpm}: {error:F3}s");
}
var silent = new TempoDetector(); silent.AddSilence(44100 * 20, 100); Require(!silent.Snapshot.HasTempo, "Silence must not have a tempo");
var tone = new TempoDetector();
var constantTone = Enumerable.Range(0, 44100 * 8).SelectMany(i => Enumerable.Repeat((short)(Math.Sin(i * Math.PI * 2 * 220 / 44100) * 4000), 2)).ToArray();
Feed(tone, constantTone); Require(!tone.Snapshot.HasTempo, "A steady tone must not have a tempo");
var stereo = new TempoDetector(); Feed(stereo, Clicks(128, 15, .02, true)); Require(Math.Abs(stereo.Snapshot.Bpm - 128) < 1.1, "Opposite stereo polarity/quiet source failed");
stereo.AddSilence(44100 * 4, 115); Require(!stereo.Snapshot.HasTempo, "Stale tempo must clear after silence");
stereo.Reset(); Require(!stereo.Snapshot.HasTempo, "Reset must clear old tempo"); Feed(stereo, Clicks(150, 15)); Require(Math.Abs(stereo.Snapshot.Bpm - 150) < 1.1, "New tempo after reset failed");
Console.WriteLine("PASS: BPM, phase, silence, steady tone, stereo polarity, quiet signals, reset and tempo change.");

// Reproduce real meter inputs with an almost flat limiter ceiling, gentler
// pulsing dynamics, and syncopation. None depend on quiet gaps between beats.
static void TestMeter(string name, double bpm, double seconds, Func<double,int,double,double> volume,
    bool interrupt = false, double tolerance = 2)
{
    var detector = new TempoDetector();
    var random = new Random(217);
    var period = 60 / bpm;
    for (var index = 0; index <= seconds * 100; index++)
    {
        var time = index * .01;
        if (interrupt && time is >= 1.19 and < 1.57) continue;
        var phase = (time + .16) % period / period;
        var beat = (int)Math.Floor((time + .16) / period);
        var level = volume(phase, beat, random.NextDouble() - .5);
        detector.AddPeak(level, 100 + time + random.NextDouble() * .004);
    }
    var result = detector.Snapshot;
    Console.WriteLine($"{name}, {seconds:F1}s: {result.Bpm:F2} BPM / {result.Confidence:F2}");
    Require(result.HasTempo && result.Confidence >= .46 && Math.Abs(result.Bpm - bpm) < tolerance,
        $"{name} tempo failed in {seconds:F1}s: got {result.Bpm:F2} BPM");
}

TestMeter("limited dance track", 126, 3.2,
    (phase, _, noise) => .94 + .005 * noise + .035 * Math.Exp(-phase * 16));
TestMeter("gentle level pulse", 123, 3.7,
    (phase, _, noise) => .975 + .002 * noise + .006 * Math.Sin(phase * 2 * Math.PI)
        + .001 * Math.Exp(-phase * 20), tolerance: 2.4);
TestMeter("swung rhythm and occasional missing kick", 108, 4.2,
    (phase, beat, noise) => .86 + .008 * noise
        + (beat % 7 == 5 ? .008 : beat % 4 == 0 ? .046 : .031) * Math.Exp(-phase * 18)
        + (phase >= .6 ? .016 * Math.Exp(-18 * (phase - .6)) : 0));
TestMeter("alternating accents", 128, 4.2,
    (phase, beat, noise) => .88 + .01 * noise + (beat % 2 == 0 ? .036 : .017) * Math.Exp(-phase * 16)
        + (phase >= .63 ? .014 * Math.Exp(-14 * (phase - .63)) : 0));
TestMeter("fast rhythm", 174, 3.2,
    (phase, _, noise) => .89 + .004 * noise + .045 * Math.Exp(-phase * 10));
TestMeter("limited dance track with a meter gap", 126, 4.2,
    (phase, _, noise) => .94 + .005 * noise + .035 * Math.Exp(-phase * 16), interrupt: true);

for (var seed = 0; seed < 12; seed++)
{
    var meter = new TempoDetector();
    var randomness = new Random(seed);
    var fluctuatingLevel = .78;
    for (var index = 0; index <= 425; index++)
    {
        fluctuatingLevel += .2 * (.78 + .02 * randomness.NextDouble() - fluctuatingLevel);
        meter.AddPeak(fluctuatingLevel, 100 + index * .01);
    }
    Require(!meter.Snapshot.HasTempo, $"Unstructured short meter trace {seed} invented a tempo.");
}
var twoHits = new TempoDetector();
for (var index = 0; index <= 350; index++)
    twoHits.AddPeak(index is >= 206 and < 210 or >= 256 and < 260 ? .9 : .7, 100 + index * .01);
Require(!twoHits.Snapshot.HasTempo, "Two spaced hits must not play the part of a steady beat.");
Console.WriteLine("PASS: fast meter estimate, compressed and syncopated rhythms, brief dropouts and unstructured levels.");

if (args.Contains("--capture") || args.Contains("--native") || args.Contains("--meter"))
{
    using var output = new WasapiOut(AudioClientShareMode.Shared, 50);
    output.Init(new ClickProvider()); output.Play();
    using var capture = new DeckTempoCapture();
    if (!args.Contains("--meter")) Require(await capture.StartAsync((uint)Environment.ProcessId, args.Contains("--native")), capture.Status);
    await Task.Delay(250);
    // Test the same Windows session mute used by WindowMix, while the source stream stays open.
    using var enumerator = new MMDeviceEnumerator();
    var muted = 0;
    foreach (var device in enumerator.EnumerateAudioEndPoints(DataFlow.Render, DeviceState.Active))
    {
        using (device)
        {
            var sessions = device.AudioSessionManager.Sessions;
            for (var i = 0; i < sessions.Count; i++)
            {
                using var session = sessions[i];
                if (session.GetProcessID == Environment.ProcessId)
                {
                    session.SimpleAudioVolume.Volume = 0; muted++;
                    if (args.Contains("--meter"))
                    {
                        float peak = 0;
                        for (var n = 0; n < 300; n++) { peak = Math.Max(peak, session.AudioMeterInformation.MasterPeakValue); await Task.Delay(10); }
                        Console.WriteLine($"Session meter with session volume=0: peak {peak:F7}");
                        Require(peak > .0001, "Muted session meter did not expose audio");
                    }
                }
            }
        }
    }
    Require(muted > 0, "Could not find synthetic audio session to mute"); capture.Reset();
    if (args.Contains("--meter")) { output.Stop(); Console.WriteLine("PASS: muted session meter remains active."); return; }
    await Task.Delay(13000);
    var actual = capture.Snapshot;
    Console.WriteLine($"{(capture.SupportsBeatPhase ? "Process loopback" : "Session meter")} while session volume=0: {actual.Bpm:F2} BPM / {actual.Confidence:F2}; {capture.Status}");
    Require(capture.IsRunning && actual.HasTempo && Math.Abs(actual.Bpm - 120) < 1, "Muted deck audio analysis failed");
    Require(Math.Abs(actual.LastBeatSeconds - DeckTempoCapture.ClockSeconds) < 2, "Analysis clock did not match Stopwatch");
    output.Stop();
    Console.WriteLine("PASS: per-process audio analysis, muted deck, monotonic timestamp.");
}

sealed class ClickProvider : IWaveProvider
{
    private long position;
    public WaveFormat WaveFormat { get; } = new(44100, 16, 2);
    public int Read(byte[] buffer, int offset, int count)
    {
        for (var i = 0; i < count; i += 4, position++)
        {
            var cycle = position / 44100d % .5;
            var sample = (short)((cycle < .03 ? Math.Sin(cycle * Math.PI * 2 * 1800) * Math.Exp(-cycle * 150) * .03 : 0) * short.MaxValue);
            buffer[offset + i] = buffer[offset + i + 2] = (byte)sample;
            buffer[offset + i + 1] = buffer[offset + i + 3] = (byte)(sample >> 8);
        }
        return count;
    }
}
