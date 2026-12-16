using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;

namespace WindowMix;

public partial class SamplerView
{
    private static void RollingAssert(bool ok, string detail)
    {
        if (!ok) throw new InvalidOperationException(detail);
    }

    private static void CheckRingFrames()
    {
        const int cap = 30 * 44100;
        long frame = 0;
        using var ring = new SamplerRollingCapture(SampleCaptureSource.DeckA, () => frame / 44100d);
        short[] sequence = [100, 200, 300, 400, 100, 200, 700, 800];
        ring.Push(true, [999, 999], 0);
        ring.Push(false, sequence, 0);
        frame = 4;
        RollingAssert(Read(ring).SequenceEqual(sequence), "Short capture or repeated/seeked frames changed.");
        var pattern = new short[(cap + 7) * 2];
        for (var i = 0; i < pattern.Length; i++) pattern[i] = (short)(i % 30001);
        ring.Push(false, pattern, frame);
        frame += pattern.Length / 2;
        RollingAssert(Read(ring).SequenceEqual(pattern.AsSpan(14)), "Wrapped stereo frames out of order.");
        frame += cap + 2;
        ring.Push(false, [90, 99], frame++);
        var gap = Read(ring);
        RollingAssert(!gap[..^2].ContainsAnyExcept((short)0) && gap[^1] == 99, "Dropout exposed old audio.");
        ring.Dispose();
        try { ring.Snapshot(SampleCaptureSource.DeckA); throw new Exception("Grab after disarm."); }
        catch (ObjectDisposedException) { }
        using var mix = new SamplerRollingCapture(SampleCaptureSource.Mix, () => frame / 44100d);
        mix.Push(false, [200, 400, 31000, -31000], 0);
        mix.Push(true, [600, 800, 8000, -8000], 0, .5f);
        frame += 2;
        RollingAssert(Read(mix, SampleCaptureSource.Mix).SequenceEqual(new short[] {500,800,32767,-32768}), "Mix gain or clipping.");
        RollingAssert(!SamplerLocalTap.LocalAddress(new Uri("https://example.com/index.html")), "External URL accepted.");

        static ReadOnlySpan<short> Read(SamplerRollingCapture buffer, SampleCaptureSource source = SampleCaptureSource.DeckA)
        {
            var wave = buffer.Snapshot(source);
            var bytes = new byte[wave.FrameCount * 4];
            using var stream = wave.OpenPcmStream(wave.FullRange);
            stream.ReadExactly(bytes);
            return MemoryMarshal.Cast<byte, short>(bytes);
        }
    }

    private async Task<object> CheckRolling(string folder, DockPanel layout)
    {
        CheckRingFrames();
        // Keep both composition surfaces at a stable, nonzero size during arming and teardown.
        var fixture = Window.GetWindow(layout);
        fixture.Width = 1100;
        fixture.Height = 1050;
        var root = Directory.CreateDirectory(Path.Combine(folder, Guid.NewGuid().ToString("N"))).FullName;
        using var left = new BrowserDeck("A", "#68dccd") { Height = 240, Width = 900 };
        using var right = new BrowserDeck("B", "#b2a2ff") { Height = 240, Width = 900 };
        try
        {
        foreach (var deck in new[] { left, right })
        {
            DockPanel.SetDock(deck, Dock.Top);
            layout.Children.Insert(0, deck);
            layout.UpdateLayout();
            await deck.Initialize(root, true).WaitAsync(TimeSpan.FromSeconds(30));
            deck.Browser.CoreWebView2.IsMuted = true;
        }
        float gainA = 1;
        EnableRolling(left, right, () => gainA, () => .5f);
        RollingAssert(ring == null && !GrabRecentButton.IsEnabled && ArmRecent.IsChecked == false, "Unexpected automatic arm.");
        await Arm();
        RollingAssert(ring == null && !GrabRecentButton.IsEnabled, "Demo accepted.");
        static SampleWave Tone(int hz)
        {
            var raw = new byte[44100 * 4];
            for (int i = 0; i < 44100; i++)
                for (int c = 0; c < 2; c++)
                    BitConverter.TryWriteBytes(raw.AsSpan(i * 4 + 2 * c), (short)(12000 * Math.Sin(i * 2 * Math.PI * hz / 44100)));
            return new SampleWave(raw);
        }

        static double Level(SampleWave wave, int hz, int start = 0, int end = int.MaxValue)
        {
            double peak = 0;
            // 50 ms covers exactly 11 cycles of the difference between our probes.
            const int window = 2205;
            for (var i = start; i + window <= Math.Min(end, wave.FrameCount); i += window)
                peak = Math.Max(peak, ToneAmplitude(new(wave, new(i, i + window)), hz));
            return peak;
        }

        var original = Tone(330);
        CommitCompletedTake(original, original.GetEnvelope(640), SampleCaptureSource.DeckA, false);
        SetSelectionFrames(original, 110, 11000);
        foreach (var deck in new[] { left, right })
        {
            var path = Path.Combine(root, deck == left ? "A.wav" : "B.wav");
            var track = deck == left ? original : Tone(550);
            track.WriteWav(path, track.FullRange);
            RollingAssert(deck.TryOpenLocalAudio(path), "Local fixture rejected.");
            await WaitForCondition(() => deck.LocalTransport.Position.Duration > 0);
            RollingAssert(deck.Browser.CoreWebView2.IsMuted, "Lost fixture mute.");
        }
        await Arm();
        RollingAssert(ring != null && GrabRecentButton.IsEnabled, SamplerStatus.Text);
        await left.Browser.ExecuteScriptAsync("audio.loop=true; void audio.play()");
        await Task.Delay(1300);
        await left.Browser.ExecuteScriptAsync("audio.currentTime=.5");
        await Task.Delay(600);
        await Grab();
        RollingAssert(showingGrab && sample != original && sample!.DurationSeconds is > 1 and < 8,
            SamplerStatus.Text + await left.Browser.ExecuteScriptAsync("[audio.paused,audio.currentTime,window.wmRecent?.read()[0]]"));
        var length = sample!.FrameCount;
        var before = Level(sample, 330, 0, 44100);
        var after = Level(sample, 330, length - 21000);
        RollingAssert(before > .25 && after > .25, $"Seek or loop lost A: {before}, {after}.");
        RollingAssert(RestorePreviousTake() && sample == original && Selection(original) == new SampleRange(110,11000),
            "Grab changed previous trim.");
        CaptureSource.SelectedIndex = 1;
        RollingAssert(ring == null && !GrabRecentButton.IsEnabled, "Changing inputs retained audio.");
        await Arm();
        await Task.Delay(300);
        await Grab();
        RollingAssert(sample == original && !showingGrab, "Rearm leaked the previous deck.");
        await right.Browser.ExecuteScriptAsync("audio.loop=true; void audio.play()");
        await Task.Delay(1300);
        await Grab();
        RollingAssert(showingGrab && takeSource == SampleCaptureSource.DeckB, SamplerStatus.Text);
        var deckB = Level(sample!, 550);
        RollingAssert(deckB is > .13 and < .22 && Level(sample!, 330) < .02, $"Incorrect B: {deckB}.");
        ArmRecent.IsChecked = false;
        ArmRecent.RaiseEvent(new RoutedEventArgs(CheckBox.ClickEvent));
        RollingAssert(ring == null && !GrabRecentButton.IsEnabled, "Disarm failed.");
        CaptureSource.SelectedIndex = 2;
        await Arm();
        await Task.Delay(1300);
        await Grab();
        RollingAssert(showingGrab && takeSource == SampleCaptureSource.Mix, SamplerStatus.Text);
        var mixA = Level(sample!, 330);
        var mixB = Level(sample!, 550);
        RollingAssert(mixA > .25 && mixB is > .13 and < .22, $"Missing mix: {mixA}, {mixB}.");
        await Task.Delay(TimeSpan.FromSeconds(30));
        await Grab();
        RollingAssert(sample!.FrameCount == 30 * 44100, "Live wrap lost duration.");
        var weakestA = double.MaxValue;
        var weakestB = double.MaxValue;
        for (int i = 0; i < 30; i++)
        {
            weakestA = Math.Min(weakestA, Level(sample, 330, i*44100, (i+1)*44100));
            weakestB = Math.Min(weakestB, Level(sample, 550, i*44100, (i+1)*44100));
        }
        RollingAssert(weakestA > .2 && weakestB > .1, $"Live gap: {weakestA}, {weakestB}.");
        gainA = 0;
        await Task.Delay(900);
        await Grab();
        var tail = sample!.FrameCount - 22050;
        RollingAssert(Level(sample, 330, tail) < .02 && Level(sample, 550, tail) > .12, "Mix mute did not isolate B.");
        var grabbed = sample;
        await right.Browser.ExecuteScriptAsync("audio.pause()");
        await Task.Delay(1100);
        await DrainRolling();
        var paused = ring!.Snapshot(SampleCaptureSource.Mix);
        RollingAssert(Level(paused, 550, paused.FrameCount - 22050) < .02, "Paused source leaked.");
        RollingAssert(left.TryOpenLocalAudio(Path.Combine(root, "B.wav")), "Replacement failed.");
        CheckRollingSource();
        RollingAssert(ring == null && !GrabRecentButton.IsEnabled && sample == grabbed, "Replacement retained ring.");
        await WaitForCondition(() => left.LocalTransport.Position.Duration > 0 && left.IsLocalAudioPage(left.Browser.Source));
        await Arm();
        RollingAssert(ring != null, SamplerStatus.Text);
        await Task.Delay(450);
        await Grab();
        RollingAssert(sample == grabbed, "Paused replacement exposed old PCM.");
        left.ShowDemo();
        await WaitForCondition(() => ring == null);
        RollingAssert(!GrabRecentButton.IsEnabled && ArmRecent.IsChecked == false, "Navigation failed to clear mix.");
        await Arm();
        RollingAssert(ring == null && sample == grabbed, "Mix armed with a nonlocal deck or changed the take.");
        return new { passed = true, length, before, after, deckB, mixA, mixB, weakestA, weakestB, shortAndWrap = true, dropout = true, localOnly = true,
            selectedDeckAndMix = true, mixMute = true, paused = true, replacement = true, muted = true, trimRestored = true, rearm = true, navigation = true };

        }
        finally
        {
            StopRolling();
            layout.Children.Remove(left);
            layout.Children.Remove(right);
            layout.UpdateLayout();
        }

        async Task Grab()
        {
            RollingAssert(GrabRecentButton.IsEnabled, SamplerStatus.Text);
            GrabRecentButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await WaitForCondition(() => !grabbing);
        }

        async Task Arm()
        {
            ArmRecent.IsChecked = true;
            ArmRecent.RaiseEvent(new RoutedEventArgs(CheckBox.ClickEvent));
            await WaitForCondition(() => ring == null || GrabRecentButton.IsEnabled);
        }
    }
}
