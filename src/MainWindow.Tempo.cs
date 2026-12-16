using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace WindowMix;

public partial class MainWindow
{
    private sealed class TempoDeck : IDisposable
    {
        public readonly BrowserDeck Browser;
        public readonly RecordDisplay Record;
        public BpmScan? Scan;
        public readonly Button CheckBpm = new() { Content = "Check BPM" };
        public readonly CheckBox ShowBpm = new() { Content = "Show BPM on record", IsChecked = true, Foreground = Brushes.White };
        public readonly Slider Speed = new() { Minimum = .5, Maximum = 2, Value = 1, SmallChange = .001, LargeChange = .01 };
        public readonly TextBox Bpm = new() { ToolTip = "Original track BPM (30-300). Press Enter to apply. Tap follows the beat you hear." };
        public readonly CheckBox Pitch = new() { Content = "Keep pitch", IsChecked = true, Foreground = Brushes.White };
        public readonly CheckBox Follow = new() { Content = "Follow other tempo", Foreground = Brushes.White };
        public readonly TextBlock Info = new() { Text = "Play a track, then click Check BPM or tap the beat.", Foreground = Brushes.LightSlateGray, TextWrapping = TextWrapping.Wrap, FontSize = 12 };
        public readonly TapTempo Taps = new();
        public readonly DeckLoopControls Loop = new();
        public TransportState State = new();
        public double? BaseBpm, BeatAnchor;
        public bool Manual, SettingSpeed, AnalysisBlocked;
        public double AppliedRate = 1;
        public string Track = "";
        public long RateRevision;
        public bool RateBusy, Aligning;
        public TempoDeck(BrowserDeck browser, RecordDisplay record) { Browser = browser; Record = record; record.AttachJog(browser); }
        public void Dispose() => Scan?.Cancel.Cancel();
    }
    private sealed class BpmScan : IDisposable
    {
        public readonly DeckTempoCapture Capture = new();
        public readonly CancellationTokenSource Cancel = new();
        public string Progress = "Checking...";
        public void Dispose() { Capture.Dispose(); Cancel.Dispose(); }
    }

    private const int BpmScanSeconds = 6;
    private TempoDeck tempoA = null!, tempoB = null!;
    private readonly DispatcherTimer tempoTimer = new(DispatcherPriority.Normal) { Interval = TimeSpan.FromMilliseconds(700) };
    private bool tempoBusy;
    private void BuildTempoControls()
    {
        tempoA = new(a,recordA); tempoB = new(b,recordB);
        AddTempoDeck(tempoA,tempoB,"a",0); AddTempoDeck(tempoB,tempoA,"b",680);
        BuildDeckFaders();
        tempoTimer.Tick += async (_, _) => {
            if (tempoBusy || closed) return;
            tempoBusy = true;
            try
            {
                await Task.WhenAll(RefreshTempo(tempoA),RefreshTempo(tempoB));
                await FollowTempo(tempoA,tempoB); await FollowTempo(tempoB,tempoA);
            }
            catch (Exception ex) { if (!closed) Status.Text = "Tempo controls: " + ex.Message; }
            finally { tempoBusy = false; }
        };
    }
    private void AddTempoDeck(TempoDeck deck, TempoDeck other, string id, double x)
    {
        var name = id.ToUpperInvariant();
        board.Add("speed-"+id,"Deck "+name+" speed: 50-200%",deck.Speed,new(x,776,320,84),160,64);
        AddButton("reset-speed-"+id,"Normal speed "+name,"100%",(_,_) => SetSpeed(deck,1),new(x+336,776,144,84));
        board.Add("pitch-"+id,"Pitch preservation "+name,deck.Pitch,new(x+496,776,164,84));
        board.Add("bpm-"+id,"Original BPM "+name+" (Enter)",deck.Bpm,new(x,876,152,64),100);
        AddButton("tap-"+id,"Tap along to deck "+name,"Tap BPM",(_,_) => Tap(deck),new(x+168,876,152,64));
        board.Add("detect-"+id,"Measure Deck "+name+" BPM",deck.CheckBpm,new(x+336,876,144,64));
        deck.CheckBpm.Click += async (_,_) =>
        {
            if (deck.Scan != null)
            {
                CancelScan(deck,"BPM check canceled.");
                return;
            }
            await CheckTempo(deck);
        };
        board.Add("show-bpm-"+id,"Deck "+name+" BPM display",deck.ShowBpm,new(x,1128,246,64),158);
        deck.ShowBpm.Click += (_,_) => deck.Record.BpmVisible = deck.ShowBpm.IsChecked == true;
        AddButton("align-"+id,"Align "+name+" to other deck","Align beats",async (_,_) => await AlignBeats(deck,other),new(x+262,1128,218,64));
        AddButton("sync-"+id,"Match "+name+" to other deck","Match BPM",async (_,_) => await SyncTempo(deck,other),new(x+496,876,164,64));
        AddButton("nudge-back-"+id,"Nudge "+name+" back 20 ms","Nudge -",async (_,_) => await Nudge(deck,-.02),new(x,956,152,64));
        AddButton("nudge-forward-"+id,"Nudge "+name+" forward 20 ms","Nudge +",async (_,_) => await Nudge(deck,.02),new(x+168,956,152,64));
        board.Add("follow-"+id,"Automatic tempo sync "+name,deck.Follow,new(x+336,956,324,64));
        board.Add("tempo-status-"+id,"Tempo / playback "+name,deck.Info,new(x,1036,660,76),200,64);
        AddDeckLoopControls(deck, id, x);
        deck.Speed.ValueChanged += (_, change) =>
        {
            if (deck.SettingSpeed) return;
            deck.Follow.IsChecked = false;
            RecordMixerTempo(deck, change.OldValue, change.NewValue, deck.Speed);
            _ = ApplySpeed(deck);
        };
        deck.Pitch.Click += (_,_) => _ = ApplySpeed(deck);
        deck.Speed.MouseDoubleClick += (_,_) => SetSpeed(deck,1);
        deck.Bpm.KeyDown += (_,e) => { if (e.Key == Key.Enter) { ApplyManualBpm(deck); e.Handled = true; } };
        deck.Follow.Checked += async (_,_) => { other.Follow.IsChecked = false; await SyncTempo(deck,other,recordEdit: false); };
        deck.Browser.NavigationChanged += () => {
            ClearTempoTrack(deck);
            ++deck.RateRevision;
            deck.AppliedRate = 1;
            deck.SettingSpeed = true; deck.Speed.Value = 1; deck.SettingSpeed = false;
            RefreshDeckFaderFeedback(deck);
        };
    }
    private void ClearTempoTrack(TempoDeck deck)
    {
        CancelScan(deck, "Track changed. Click Check BPM to measure the new track.");
        deck.BaseBpm = null;
        deck.BeatAnchor = null;
        deck.Manual = false;
        deck.Track = "";
        deck.Bpm.Text = "";
        deck.Taps.Reset();
        deck.Follow.IsChecked = false;
        deck.State = new();
        deck.AnalysisBlocked = false;
        deck.Loop.Displayed = false;
        deck.Loop.Info.Text = DeckLoopControls.ReadyMessage;
        deck.Record.SetTempo(null,"Check BPM",1);
        RefreshDeckFaderFeedback(deck);
    }
    private void UpdateTempoProcessIds()
    {
        tempoA.Scan?.Capture.SetProcessIds(mixer.DeckProcessIds[0]);
        tempoB.Scan?.Capture.SetProcessIds(mixer.DeckProcessIds[1]);
    }

    private void CancelScan(TempoDeck deck, string message)
    {
        if (deck.Scan is not { } scan) return;
        deck.Scan = null;
        scan.Cancel.Cancel();
        deck.CheckBpm.Content = "Check BPM";
        deck.Info.Text = message;
        UpdateBpmBadge(deck);
    }

    private async Task CheckTempo(TempoDeck deck)
    {
        if (closed || !deck.Browser.Ready || deck.Scan != null) return;
        if (deck.AnalysisBlocked)
        {
            deck.Info.Text = "Wait for the song to play on its own, then check BPM.";
            return;
        }
        using var scan = new BpmScan();
        deck.Scan = scan;
        deck.CheckBpm.Content = "Cancel check";
        UpdateBpmBadge(deck);
        var token = scan.Cancel.Token;
        var deadline = DeckTempoCapture.ClockSeconds + BpmScanSeconds;
        try
        {
            var pid = deck.Browser.Browser.CoreWebView2.BrowserProcessId;
            scan.Capture.SetProcessIds(mixer.DeckProcessIds[deck == tempoA ? 0 : 1]);
            if (!await scan.Capture.StartAsync(pid).WaitAsync(TimeSpan.FromSeconds(2.5),token))
            {
                deck.Info.Text = "Audio analysis could not start. Tap or enter BPM.";
                return;
            }

            TempoEstimate? recent = null, previous = null, stableResult = null;
            var stableAt = double.NegativeInfinity;
            while (!closed && DeckTempoCapture.ClockSeconds < deadline)
            {
                var remaining = Math.Max(1, (int)Math.Ceiling(deadline - DeckTempoCapture.ClockSeconds));
                scan.Progress = $"{remaining}s left";
                deck.Info.Text = $"Checking BPM ({remaining}s left). Keep the track playing.";
                UpdateBpmBadge(deck);
                await Task.Delay(120,token);
                var estimate = scan.Capture.Snapshot;
                if (ReferenceEquals(estimate,recent)) continue;
                previous = recent;
                recent = estimate;
                if (!AgreesWithPrevious(estimate,previous)) continue;
                stableResult = estimate;
                stableAt = DeckTempoCapture.ClockSeconds;
                break;
            }

            token.ThrowIfCancellationRequested();
            if (closed || deck.Scan != scan) return;
            var result = stableResult != null && DeckTempoCapture.ClockSeconds - stableAt < 1
                ? stableResult : scan.Capture.Snapshot;
            var original = result.Bpm / deck.AppliedRate;
            if (result.HasTempo && result.Confidence >= .4 && TempoMath.ValidBpm(original))
            {
                double? anchor = null;
                if (StableMeterBeat(result,previous))
                {
                    try
                    {
                        var (sample, sampledAt) = await SampleClock(deck).WaitAsync(TimeSpan.FromMilliseconds(160),token);
                        var age = sampledAt - result.LastBeatSeconds;
                        if (sample is { Playing: true, SeekSupported: true } && age is >= -.08 and <= 1.65
                            && sample.ScanTrackKey == deck.Track && Math.Abs(sample.Rate-deck.AppliedRate) < .001)
                            anchor = sample.CurrentTime - age * sample.Rate;
                    }
                    catch (TimeoutException) { /* BPM is useful even without a fresh player clock. */ }
                }
                token.ThrowIfCancellationRequested();
                if (closed || deck.Scan != scan) return;
                deck.Manual = false;
                deck.BeatAnchor = anchor;
                deck.BaseBpm = original;
                deck.Bpm.Text = original.ToString("0.0",CultureInfo.CurrentCulture);
                deck.Info.Text = $"Estimated {result.Bpm:0.0} BPM. Tap BPM or enter the original tempo if it reads half or double.";
            }
            else
            {
                deck.Info.Text = scan.Capture.SawAudio
                    ? "Heard the deck, but couldn't confirm a BPM. Try another part of the track or Tap BPM."
                    : scan.Capture.HasSessionMeter
                        ? "The deck's audio meter is silent. Check the website volume, then try again."
                        : "No audio session found for this deck. Wait for Audio connected, then check BPM.";
            }
        }
        catch (OperationCanceledException) { }
        catch (Exception) { if (!closed && deck.Scan == scan) deck.Info.Text = "Could not check BPM. Tap or enter BPM."; }
        finally
        {
            if (!closed && deck.Scan == scan)
            {
                deck.Scan = null;
                deck.CheckBpm.Content = "Check BPM";
                UpdateBpmBadge(deck);
            }
        }
    }

    private void UpdateBpmBadge(TempoDeck deck)
    {
        var source = deck.Manual ? "Manual / tap" : deck.BaseBpm.HasValue ? "Estimated" : "Check BPM";
        deck.Record.SetTempo(deck.BaseBpm * deck.AppliedRate,$"{source}  |  {deck.AppliedRate:P0}",deck.AppliedRate,deck.Scan?.Progress);
        RefreshDeckFaderFeedback(deck);
    }
    private void SetSpeed(TempoDeck deck, double rate, object? gestureKey = null)
    {
        var previous = deck.Speed.Value;
        deck.Follow.IsChecked = false;
        deck.SettingSpeed = true; deck.Speed.Value = Math.Clamp(rate,.5,2); deck.SettingSpeed = false;
        RecordMixerTempo(deck, previous, deck.Speed.Value, gestureKey ?? deck.Speed);
        _ = ApplySpeed(deck);
    }
    private async Task ApplySpeed(TempoDeck deck)
    {
        ++deck.RateRevision;
        if (deck.RateBusy || closed) return;
        deck.RateBusy = true;
        try
        {
            long revision;
            do
            {
                revision = deck.RateRevision;
                var rate = deck.Speed.Value;
                var page = deck.Browser.NavigationGeneration;
                var state = await DeckTransport.SendAsync(deck.Browser,new { op = "rate", rate, preservesPitch = deck.Pitch.IsChecked == true });
                if (closed || page != deck.Browser.NavigationGeneration) return;
                deck.State = state;
                if (state.Ok && state.Supported)
                {
                    if (Math.Abs(deck.AppliedRate-state.Rate) > .0001) CancelScan(deck,"Speed changed. Check BPM again.");
                    var checking = deck.Scan != null;
                    deck.AppliedRate = state.Rate;
                    if (!checking) deck.Info.Text = $"Speed {state.Rate:P1}." + (deck.Pitch.IsChecked == true && !state.PitchSupported ? " Pitch preservation unavailable." : "");
                    UpdateBpmBadge(deck);
                }
                else
                {
                    deck.Info.Text = "Speed unavailable: " + ExplainTransport(state.Reason);
                    RefreshDeckFaderFeedback(deck);
                }
            } while (revision != deck.RateRevision && !closed);
        }
        finally { deck.RateBusy = false; }
    }
    private static string ExplainTransport(string reason) => reason switch {
        "no-media" => "this page has no accessible audio/video player.",
        "advertisement" => "wait until the advert finishes.",
        "multiple-media" => "more than one player is running.",
        _ => reason.Replace('-',' ')
    };
    private async Task RefreshTempo(TempoDeck deck)
    {
        if (deck.RateBusy || !deck.Browser.Ready) return;
        var revision = deck.RateRevision; var page = deck.Browser.NavigationGeneration;
        var state = await DeckTransport.SendAsync(deck.Browser,new { op = "sample" });
        if (closed || revision != deck.RateRevision || page != deck.Browser.NavigationGeneration) return;
        deck.State = state;
        // Transport may not be able to pick a single player. The audio meter
        // still measures the deck's output in that case.
        var blocked = state.Reason == "advertisement";
        deck.AnalysisBlocked = blocked;
        if (blocked)
        {
            RefreshLoopStatus(deck, state);
            CancelScan(deck,"Playback changed. Check BPM when the song is playing on its own.");
            return;
        }
        var trackKey = state.ScanTrackKey;
        if (trackKey.Length > 0)
        {
            if (deck.Track != trackKey)
            {
                if (deck.Track.Length > 0) ClearTempoTrack(deck);
                deck.Track = trackKey; deck.State = state;
            }
        }
        if (state.Supported)
        {
            if (Math.Abs(deck.AppliedRate-state.Rate) > .0001)
            {
                CancelScan(deck,"Speed changed. Check BPM again.");
                deck.AppliedRate = state.Rate;
                UpdateBpmBadge(deck);
                deck.SettingSpeed = true; deck.Speed.Value = Math.Clamp(state.Rate,.5,2); deck.SettingSpeed = false;
            }
            if (!state.RateMatches)
            {
                deck.Follow.IsChecked = false;
                deck.Info.Text = $"Website changed speed to {state.Rate:P1}. Move the speed control to apply again.";
            }
        }
        RefreshLoopStatus(deck, state);
        UpdateBpmBadge(deck);
    }
    private void ApplyManualBpm(TempoDeck deck)
    {
        if (!double.TryParse(deck.Bpm.Text,NumberStyles.Float,CultureInfo.CurrentCulture,out var bpm) || !TempoMath.ValidBpm(bpm))
        { deck.Info.Text = "Enter original track BPM from 30 to 300, then press Enter."; return; }
        CancelScan(deck,"");
        deck.BeatAnchor = null;
        deck.BaseBpm = bpm; deck.Manual = true; deck.Info.Text = "Manual original BPM applied. Sync uses this value.";
        UpdateBpmBadge(deck);
    }
    private void Tap(TempoDeck deck)
    {
        var bpm = deck.Taps.Tap(DeckTempoCapture.ClockSeconds);
        if (bpm == null) { deck.Info.Text = "Keep tapping on the beat (at least three taps)."; return; }
        var original = bpm.Value / deck.AppliedRate;
        if (!TempoMath.ValidBpm(original)) return;
        CancelScan(deck,"");
        deck.BeatAnchor = null;
        deck.Manual = true; deck.BaseBpm = original; deck.Bpm.Text = original.ToString("0.00",CultureInfo.CurrentCulture);
        UpdateBpmBadge(deck);
        deck.Info.Text = $"Tapped {bpm:0.0} BPM at {deck.AppliedRate:P0} speed.";
    }
    private async Task<bool> SyncTempo(TempoDeck follower, TempoDeck leader, bool recordEdit = true)
    {
        if (follower.BaseBpm is not { } target || leader.BaseBpm is not { } source)
        { follower.Info.Text = "Sync needs a BPM on both decks. Play steady music, tap, or enter it."; return false; }
        if (!follower.State.Supported || !leader.State.Supported || !leader.State.RateMatches || leader.RateBusy || follower.RateBusy)
        { follower.Info.Text = "Sync needs supported players at a confirmed speed in both decks."; return false; }
        var rate = TempoMath.MatchRate(target,source,leader.AppliedRate);
        if (rate == null) { follower.Info.Text = "Sync speed is outside 50-200%. Check half/double BPM."; return false; }
        var previous = follower.Speed.Value;
        follower.SettingSpeed = true; follower.Speed.Value = rate.Value; follower.SettingSpeed = false;
        if (recordEdit) RecordMixerTempo(follower, previous, follower.Speed.Value, follower.Speed);
        var revision = follower.RateRevision + 1;
        var leaderRevision = leader.RateRevision;
        var followerTrack = follower.Track; var leaderTrack = leader.Track;
        await ApplySpeed(follower);
        if (closed || follower.RateRevision != revision || leader.RateRevision != leaderRevision
            || follower.Track != followerTrack || leader.Track != leaderTrack || !follower.State.Ok || !follower.State.RateMatches
            || Math.Abs(follower.AppliedRate-rate.Value) > .001) return false;
        follower.Info.Text = $"Tempo matched to {source * leader.AppliedRate:0.0} BPM. Use Nudge to line up beats.";
        return true;
    }
    private async Task FollowTempo(TempoDeck follower, TempoDeck leader)
    {
        if (follower.Follow.IsChecked != true || follower.BaseBpm == null || leader.BaseBpm == null) return;
        var target = TempoMath.MatchRate(follower.BaseBpm.Value,leader.BaseBpm.Value,leader.AppliedRate);
        // Avoid chasing tiny detector fluctuations and repeatedly disrupting playback.
        if (target.HasValue && Math.Abs(target.Value-follower.AppliedRate) > .003) await SyncTempo(follower,leader,recordEdit: false);
    }
    private static bool AgreesWithPrevious(TempoEstimate latest, TempoEstimate? previous) =>
        latest is { HasTempo: true, Confidence: >= .48, AnalyzedSeconds: >= 3 }
        && previous is { HasTempo: true, Confidence: >= .48 }
        && Math.Abs(latest.Bpm - previous.Bpm) <= latest.Bpm * .018;

    private static double NearestBeat(double beats) => beats - Math.Round(beats);
    private static bool StableMeterBeat(TempoEstimate latest, TempoEstimate? previous)
    {
        if (!AgreesWithPrevious(latest,previous) || latest.Confidence < .75 || previous!.Confidence < .75
            || Math.Abs(latest.Bpm - previous.Bpm) > latest.Bpm * .012) return false;
        var period = 60 / latest.Bpm;
        return Math.Abs(NearestBeat((latest.LastBeatSeconds - previous.LastBeatSeconds) / period) * period) <= .045;
    }

    private static async Task<(TransportState? State, double Clock)> SampleClock(TempoDeck deck)
    {
        var before = DeckTempoCapture.ClockSeconds;
        var state = await DeckTransport.SendAsync(deck.Browser,new { op = "sample" });
        var after = DeckTempoCapture.ClockSeconds;
        return (after-before <= .1 && state.Supported && state.ReportedTime.HasValue ? state : null,(before+after)/2);
    }

    private async Task<bool> AlignBeats(TempoDeck follower, TempoDeck leader)
    {
        if (closed || follower.Aligning) return false;
        if (follower.BeatAnchor is not { } targetBeat || leader.BeatAnchor is not { } sourceBeat
            || follower.BaseBpm is not { } target || leader.BaseBpm is not { } source)
        {
            follower.Info.Text = "Align beats needs a clear measured beat on both decks. Run Check BPM or align by ear with Nudge.";
            return false;
        }
        if (follower.Scan != null || leader.Scan != null || follower.RateBusy || leader.RateBusy) return false;
        follower.Aligning = true;
        var followerTrack = follower.Track;
        var leaderTrack = leader.Track;
        try
        {
            var targetRate = TempoMath.MatchRate(target,source,leader.AppliedRate);
            if (!targetRate.HasValue || Math.Abs(targetRate.Value-follower.AppliedRate) > .003)
            {
                follower.Info.Text = "Match BPM first, then click Align beats.";
                return false;
            }
            var aSample = SampleClock(follower);
            var bSample = SampleClock(leader);
            var (f,fClock) = await aSample;
            var (l,lClock) = await bSample;
            if (closed || follower.BeatAnchor != targetBeat || leader.BeatAnchor != sourceBeat
                || f is not { Playing: true, SeekSupported: true, Seeking: false } || l is not { Playing: true, Seeking: false }
                || f.ScanTrackKey != followerTrack || l.ScanTrackKey != leaderTrack
                || Math.Abs(f.Rate - follower.AppliedRate) > .001 || Math.Abs(l.Rate - leader.AppliedRate) > .001)
            {
                if (!closed) follower.Info.Text = "Play both tracks at their matched speed before aligning. Use Nudge if the player cannot seek.";
                return false;
            }
            var now = DeckTempoCapture.ClockSeconds;
            var leaderPhase = (l.CurrentTime + (now-lClock)*l.Rate-sourceBeat)*source/60;
            var followerPhase = (f.CurrentTime + (now-fClock)*f.Rate-targetBeat)*target/60;
            var correction = NearestBeat(leaderPhase-followerPhase)*60/target;
            if (Math.Abs(correction/f.Rate) < .012)
            {
                follower.Info.Text = "Beats are close. Use Nudge to fine-tune by ear.";
                return true;
            }
            var state = await DeckTransport.SendAsync(follower.Browser,new { op = "nudge", seconds = correction });
            if (closed || follower.Track != followerTrack) return false;
            follower.Info.Text = state.Ok ? "Moved to the nearest estimated beat. Use Nudge to fine-tune by ear."
                : "This track could not seek to the beat. Try Nudge by ear.";
            return state.Ok;
        }
        finally { follower.Aligning = false; }
    }

    private sealed record TempoSelfTestResult(bool Passed, double A, double B, bool ScanOnDemand, bool HideWorks, long ScanMs, bool FadedOutDetected, bool Synced, bool AlignmentAccepted, double Rate, bool Followed, bool Reset, bool NudgeAccepted, bool LoopPassed);
    private async Task<TempoSelfTestResult> RunTempoSelfTest()
    {
        Crossfader.Value = 0;
        SelfTestTrace("Starting beat loop A");
        await a.Browser.ExecuteScriptAsync("rhythm().catch(showError); 'requested'").WaitAsync(TimeSpan.FromSeconds(8));
        SelfTestTrace("Starting beat loop B");
        await b.Browser.ExecuteScriptAsync("rhythm(128,true).catch(showError); 'requested'").WaitAsync(TimeSpan.FromSeconds(8));
        await Task.Delay(1000);
        var idleBefore = tempoA.Scan == null && tempoB.Scan == null && tempoA.BaseBpm == null && tempoB.BaseBpm == null;
        SelfTestTrace("Checking BPM on both decks");
        var scanTime = System.Diagnostics.Stopwatch.StartNew();
        await Task.WhenAll(CheckTempo(tempoA),CheckTempo(tempoB));
        var scanMs = scanTime.ElapsedMilliseconds;
        var stopped = tempoA.Scan == null && tempoB.Scan == null;
        tempoA.ShowBpm.IsChecked = false;
        tempoA.ShowBpm.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
        var hideWorks = !recordA.BpmVisible && recordB.BpmVisible && tempoA.BaseBpm.HasValue;
        tempoA.ShowBpm.IsChecked = true;
        tempoA.ShowBpm.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
        var bpmA = tempoA.BaseBpm.GetValueOrDefault(); var bpmB = tempoB.BaseBpm.GetValueOrDefault();
        var silent = mixer.ReadVolumes(1);
        var faded = bpmB > 0 && silent.Length > 0 && silent.All(v => v == 0);
        SelfTestTrace($"BPM estimates A {bpmA:F2}, B {bpmB:F2}; testing Sync B");
        var sync = await SyncTempo(tempoB,tempoA);
        var rate = (await DeckTransport.SendAsync(b,new { op = "sample" })).Rate;
        var synced = sync && Math.Abs(rate-.9375)<.018;
        SelfTestTrace($"Measured beat anchors: A {tempoA.BeatAnchor.HasValue}, B {tempoB.BeatAnchor.HasValue}");
        await DeckTransport.SendAsync(b,new { op = "nudge", seconds = .12 });
        await Task.Delay(150);
        var alignment = await AlignBeats(tempoB,tempoA);
        SelfTestTrace("Testing tempo follow");
        tempoB.Follow.IsChecked = true;
        await Task.Delay(400);
        SetSpeed(tempoA,1.05);
        var followDeadline = DeckTempoCapture.ClockSeconds + 3;
        while (DeckTempoCapture.ClockSeconds < followDeadline && Math.Abs(tempoB.AppliedRate-rate*1.05)>.006)
            await Task.Delay(100);
        var followed = Math.Abs(tempoB.AppliedRate-rate*1.05)<.006;
        SetSpeed(tempoB,1); await Task.Delay(400);
        var reset = tempoB.Follow.IsChecked != true && Math.Abs((await DeckTransport.SendAsync(b,new { op = "sample" })).Rate-1)<.001;
        SelfTestTrace("Testing nudge");
        var nudge = await DeckTransport.SendAsync(b,new { op = "nudge", seconds = .02 });
        SelfTestTrace("Testing deck looping");
        var loop = await RunDeckLoopSelfTest(tempoA);
        return new(idleBefore && stopped && hideWorks && scanMs < 6500 && Math.Abs(bpmA-120)<2 && Math.Abs(bpmB-128)<2 && faded && synced && alignment && followed && reset && nudge.Ok && loop,
            bpmA,bpmB,idleBefore && stopped,hideWorks,scanMs,faded,synced,alignment,rate,followed,reset,nudge.Ok,loop);
    }
    private async Task Nudge(TempoDeck deck, double seconds)
    {
        CancelScan(deck,"Playback moved. Check BPM again.");
        var state = await DeckTransport.SendAsync(deck.Browser,new { op = "nudge", seconds = seconds * deck.AppliedRate });
        if (closed) return;
        if (state.Ok) { deck.Info.Text = seconds < 0 ? "Nudged back 20 ms." : "Nudged forward 20 ms."; }
        else deck.Info.Text = "Nudge unavailable: " + ExplainTransport(state.Reason);
    }
}
