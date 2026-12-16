using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Windows;
using System.Windows.Controls;

namespace WindowMix;

public partial class MainWindow
{
    private async Task RunEqSelfTest()
    {
        var folder = Directory.CreateDirectory(Path.Combine(AppContext.BaseDirectory, "test-profiles", "eq-fixtures")).FullName;
        var passed = false;
        object report;
        try
        {
            report = await CheckDeckEqualizers(folder);
            passed = true;
        }
        catch (Exception ex) { report = new { passed, error = ex.ToString() }; }
        File.WriteAllText(Path.Combine(AppContext.BaseDirectory, "eq-self-test.json"),
            JsonSerializer.Serialize(report, new JsonSerializerOptions { WriteIndented = true }));
        Application.Current.Shutdown(passed ? 0 : 1);
    }

    private async Task PrepareEqFixtureDecks(string folder)
    {
        var localWav = Path.Combine(folder, "EQ fixture silence.wav");
        WriteSilentWav(localWav, 22);
        RequireDeckCheck(DropFileOnDeck(a, localWav) == DragDropEffects.Copy,
            "The local EQ fixture did not load from the deck drop route.");
        await WaitForDeckCheck(async () => DeckTestNear(await ReadDeckAudioNumber(a, "duration"), 22),
            "The local EQ fixture did not decode.");
        await WaitForDeckCheck(async () =>
            await b.Browser.ExecuteScriptAsync("typeof window.playSilentEqFixture === 'function'") == "true",
            "The silent fixture in the built-in offline demo did not load.");
    }

    private async Task<object> CheckDeckEqualizers(string folder)
    {
        await PrepareEqFixtureDecks(folder);
        await a.Browser.ExecuteScriptAsync("document.querySelector('audio').play(); void 0");
        await b.Browser.ExecuteScriptAsync("window.playSilentEqFixture(); void 0");
        try
        {
            await WaitForDeckCheck(async () => await ReadDeckAudioNumber(a, "currentTime") > .04 &&
                await ReadDeckAudioNumber(b, "currentTime") > .04, "The zero-valued local and demo sources did not both play.");
            await Task.WhenAll(RefreshTempo(tempoA), RefreshTempo(tempoB));
            a.TempoStrip.Fader.Value = .06;
            b.TempoStrip.Fader.Value = -.2;
            Crossfader.Value = .41;
            await WaitForDeckCheck(async () => DeckTestNear(await ReadDeckAudioNumber(a, "playbackRate"), 1.06) &&
                DeckTestNear(await ReadDeckAudioNumber(b, "playbackRate"), .9), "The two fixture tempos did not apply.");
            var navigation = (a.NavigationGeneration, b.NavigationGeneration);
            var coreA = a.Browser.CoreWebView2;
            var coreB = b.Browser.CoreWebView2;
            var timeA = await ReadDeckAudioNumber(a, "currentTime");
            var timeB = await ReadDeckAudioNumber(b, "currentTime");

            RequireDeckCheck(GainsMatch(ReadEqKnobs(a), 0, 0, 0) && GainsMatch(ReadEqKnobs(b), 0, 0, 0),
                "Both decks should start with neutral EQ knobs.");
            await WaitForDeckCheck(() => Task.FromResult(a.TempoStrip.EqStatus.Visibility == Visibility.Collapsed &&
                b.TempoStrip.EqStatus.Visibility == Visibility.Collapsed), "The local and offline demo decks should both support EQ.");
            await WaitForLiveDeckEq(a, 0, 0, 0);
            await WaitForLiveDeckEq(b, 0, 0, 0);
            var neutralA = await MeasureDeckEq(a);
            var neutralB = await MeasureDeckEq(b);
            RequireDeckCheck(IsNeutralEq(neutralA) && IsNeutralEq(neutralB),
                "Zero dB on every band should yield a flat response.");

            var cuts = new List<double[]>();
            for (var band = 0; band < 3; band++)
            {
                var values = new double[3];
                values[band] = -12;
                SetEqKnobs(a, values[0], values[1], values[2]);
                await WaitForLiveDeckEq(a, values[0], values[1], values[2]);
                cuts.Add(await WaitForDeckEq(a, response => CutsOnlyBand(response, band),
                    $"The local player did not isolate EQ band {band + 1}."));
                RequireDeckCheck(IsNeutralEq(await MeasureDeckEq(b)) && GainsMatch(ReadEqKnobs(b), 0, 0, 0),
                    "Changing the local deck EQ altered the demo deck.");
            }

            SetEqKnobs(b, 0, -12, 0);
            await WaitForLiveDeckEq(b, 0, -12, 0);
            var demoMid = await WaitForDeckEq(b, response => CutsOnlyBand(response, 1),
                "The built-in demo did not apply its mid-band cut.");
            RequireDeckCheck(CutsOnlyBand(await MeasureDeckEq(a), 2), "The demo deck's mid adjustment altered the local deck EQ.");

            // Make many changes within one UI turn, on both decks. The final commands
            // must reach both browser graphs without any stale commands replaying later.
            for (var change = 0; change < 60; change++)
            {
                var value = change % 25 - 12;
                SetEqKnobs(a, value, -value, value);
                SetEqKnobs(b, -value, value, -value);
            }
            SetEqKnobs(a, 0, 0, 9);
            SetEqKnobs(b, -12, 0, 0);
            var liveA = await WaitForLiveDeckEq(a, 0, 0, 9);
            var liveB = await WaitForLiveDeckEq(b, -12, 0, 0);
            var latestA = await WaitForDeckEq(a, IsTrebleBoost, "Deck A did not apply the last rapid edit.");
            var latestB = await WaitForDeckEq(b, response => CutsOnlyBand(response, 0), "Deck B did not apply the last rapid edit.");
            await Task.Delay(150);
            RequireDeckCheck(IsTrebleBoost(await MeasureDeckEq(a)) && CutsOnlyBand(await MeasureDeckEq(b), 0),
                "A queued EQ edit replaced the last pair of settings.");
            var latency = await MeasureDeckEqLatency(a);

            ResetEqKnobs(a);
            await WaitForLiveDeckEq(a, 0, 0, 0);
            var resetA = await WaitForDeckEq(a, IsNeutralEq, "Deck A Reset did not restore a flat response.");
            RequireDeckCheck(CutsOnlyBand(await MeasureDeckEq(b), 0) && GainsMatch(ReadEqKnobs(b), -12, 0, 0),
                "Deck A Reset should leave the other deck's EQ unchanged.");
            ResetEqKnobs(b);
            await WaitForLiveDeckEq(b, 0, 0, 0);
            var resetB = await WaitForDeckEq(b, IsNeutralEq, "Deck B Reset did not restore a flat response.");
            var continuity = await MeasureRapidEqRamp(b);
            await WaitForLiveDeckEq(b, 0, 0, 0);
            RequireDeckCheck(GainsMatch(ReadEqKnobs(a), 0, 0, 0) && GainsMatch(ReadEqKnobs(b), 0, 0, 0) &&
                ReferenceEquals(coreA, a.Browser.CoreWebView2) && ReferenceEquals(coreB, b.Browser.CoreWebView2) &&
                navigation == (a.NavigationGeneration, b.NavigationGeneration) && DeckTestNear(Crossfader.Value, .41) &&
                DeckTestNear(await ReadDeckAudioNumber(a, "playbackRate"), 1.06) &&
                DeckTestNear(await ReadDeckAudioNumber(b, "playbackRate"), .9) &&
                await ReadDeckAudioNumber(a, "currentTime") > timeA &&
                await ReadDeckAudioNumber(b, "currentTime") > timeB,
                "EQ changes should preserve the players, transport rates, clocks, and crossfader.");
            return new
            {
                passed = true, outputWasSilent = true, offlineProbeFrequencies = new[] { 60, 1100, 10000 },
                neutralA, neutralB, cutResponses = cuts, demoMid, latestA, latestB, liveA, liveB, resetA, resetB,
                latency, continuity, deckStatePreserved = true
            };
        }
        finally
        {
            foreach (var deck in new[] { a, b })
                await deck.Browser.ExecuteScriptAsync("document.querySelector('audio')?.pause(); void 0");
        }
    }

    private static bool IsNeutralEq(double[] response) => response.All(gain => Math.Abs(gain) < .3);

    private static bool CutsOnlyBand(double[] response, int target) =>
        response[target] < -7 && response.Where((gain, index) => index != target).All(gain => Math.Abs(gain) < 1.5);

    private static bool IsTrebleBoost(double[] response) => response[2] > 6 &&
        Math.Abs(response[0]) < 1.5 && Math.Abs(response[1]) < 1.5;

    private async Task<double[][]> WaitForLiveDeckEq(BrowserDeck deck, double low, double mid, double high)
    {
        DeckEqGraphState? state = null;
        await WaitForDeckCheck(async () =>
        {
            state = await ReadLiveDeckEq(deck);
            return state is { Active.Length: > 0 } && GainsMatch(state.Gains, low, mid, high) &&
                state.Active.All(values => GainsMatch(values, low, mid, high));
        }, $"An active EQ graph did not settle to [{low}, {mid}, {high}] dB.");
        return state!.Active;
    }

    private static async Task<DeckEqGraphState?> ReadLiveDeckEq(BrowserDeck deck)
    {
        var result = await deck.Browser.ExecuteScriptAsync("window.WindowMixDeckEq?.getState() ?? null");
        return JsonSerializer.Deserialize<DeckEqGraphState>(result);
    }

    private static async Task<object> MeasureDeckEqLatency(BrowserDeck deck)
    {
        var acknowledged = new double[12];
        var settled = new double[acknowledged.Length];
        for (var index = 0; index < acknowledged.Length; index++)
        {
            var treble = index % 2 == 0 ? 8 : 9;
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(4));
            double? firstAcknowledgment = null;
            var started = Stopwatch.GetTimestamp();
            deck.TempoStrip.EqHigh.Value = treble;
            while (true)
            {
                var state = await ReadLiveDeckEq(deck).WaitAsync(timeout.Token);
                var elapsed = Stopwatch.GetElapsedTime(started).TotalMilliseconds;
                if (state is not null && GainsMatch(state.Gains, 0, 0, treble))
                {
                    firstAcknowledgment ??= elapsed;
                    if (state.Active.Length > 0 && state.Active.All(values => GainsMatch(values, 0, 0, treble)))
                    {
                        acknowledged[index] = firstAcknowledgment.Value;
                        settled[index] = elapsed;
                        break;
                    }
                }
                await Task.Delay(8, timeout.Token);
            }
        }
        static double P95(double[] measured) => measured.Order().ElementAt((int)Math.Ceiling(measured.Length * .95) - 1);
        return new
        {
            sampleCount = settled.Length,
            commandP95Ms = P95(acknowledged),
            filterSettledP95Ms = P95(settled),
            commandMs = acknowledged,
            filterSettledMs = settled
        };
    }

    private async Task<double[]> WaitForDeckEq(BrowserDeck deck, Func<double[], bool> ready, string failure)
    {
        double[] response = [];
        await WaitForDeckCheck(async () =>
        {
            response = await MeasureDeckEq(deck);
            return ready(response);
        }, failure);
        return response;
    }

    private async Task<double[]> MeasureDeckEq(BrowserDeck deck)
    {
        // The same production factory processes these tones inside an offline
        // graph. OfflineAudioContext never writes test tones to an audio device.
        await deck.Browser.ExecuteScriptAsync("""
            window.__windowMixEqProbe = null;
            (async () => {
              const eq = window.WindowMixDeckEq;
              if (!eq) throw new Error('EQ not installed on this deck');
              const rate = 48000, frames = 14400, start = 4800, sourceGain = .05;
              const frequencies = [60, 1100, 10000];
              const context = new OfflineAudioContext(1, frames, rate);
              const input = eq.input(context);
              for (const frequency of frequencies) {
                const osc = context.createOscillator(), gain = context.createGain();
                osc.frequency.value = frequency;
                gain.gain.value = sourceGain;
                osc.connect(gain).connect(input);
                osc.start();
              }
              const data = (await context.startRendering()).getChannelData(0);
              window.__windowMixEqProbe = frequencies.map(frequency => {
                let i = 0, q = 0;
                const radians = 2 * Math.PI * frequency / rate;
                for (let frame = start; frame < data.length; frame++) {
                  i += data[frame] * Math.sin(frame * radians);
                  q += data[frame] * Math.cos(frame * radians);
                }
                return 20 * Math.log10(2 * Math.hypot(i, q) / ((frames - start) * sourceGain));
              });
            })().catch(error => { window.__windowMixEqProbe = { error: error.message }; });
            void 0;
            """);
        return await ReadEqProbe<double[]>(deck, result => result.Length == 3 && result.All(double.IsFinite),
            "The deck EQ spectrum did not render.");
    }

    private async Task<EqRampSummary> MeasureRapidEqRamp(BrowserDeck deck)
    {
        await deck.Browser.ExecuteScriptAsync("""
            window.__windowMixEqProbe = null;
            (async () => {
              const eq = window.WindowMixDeckEq;
              let original;
              try {
                original = eq.getState().gains;
                const rate = 48000, frames = 19200;
                const context = new OfflineAudioContext(1, frames, rate);
                const osc = context.createOscillator(), gain = context.createGain();
                osc.frequency.value = 60;
                gain.gain.value = .05;
                osc.connect(gain).connect(eq.input(context));
                osc.start();
                const edits = Array.from({length: 24}, (_, i) =>
                  context.suspend(.08 + i * .006).then(() => {
                    const value = i % 2 ? 12 : -12;
                    if (!eq.setGains(value, -value, value)) throw new Error('Rejected an offline EQ edit');
                    return context.resume();
                  }));
                const [rendered] = await Promise.all([context.startRendering(), ...edits]);
                const data = rendered.getChannelData(0);
                let maxStep = 0, quiet = 0, longestQuiet = 0;
                for (let frame = 2400; frame < data.length; frame++) {
                  maxStep = Math.max(maxStep, Math.abs(data[frame] - data[frame - 1]));
                  quiet = Math.abs(data[frame]) < .00001 ? quiet + 1 : 0;
                  longestQuiet = Math.max(longestQuiet, quiet);
                }
                window.__windowMixEqProbe = { edits: edits.length, maxStep, longestQuiet };
              } finally {
                if (original) eq.setGains(...original);
              }
            })().catch(error => { window.__windowMixEqProbe = { error: error.message }; });
            void 0;
            """);
        var result = await ReadEqProbe<EqRampSummary>(deck, result => double.IsFinite(result.MaxStep),
            "The rapidly adjusted offline EQ signal did not render.");
        RequireDeckCheck(result is { Edits: 24, MaxStep: < .012, LongestQuiet: < 64 },
            $"Rapid EQ changes produced a click or dropout in the offline signal ({result}).");
        return result;
    }

    private async Task<T> ReadEqProbe<T>(BrowserDeck deck, Func<T, bool> valid, string failure) where T : class
    {
        T? values = null;
        await WaitForDeckCheck(async () =>
        {
            var result = await deck.Browser.ExecuteScriptAsync("window.__windowMixEqProbe");
            if (result == "null") return false;
            using var json = JsonDocument.Parse(result);
            if (json.RootElement.ValueKind == JsonValueKind.Object && json.RootElement.TryGetProperty("error", out var error))
                throw new InvalidOperationException("The deck EQ probe failed: " + error.GetString());
            values = json.RootElement.Deserialize<T>();
            return values is not null && valid(values);
        }, failure);
        return values!;
    }

    private static double[] ReadEqKnobs(BrowserDeck deck) =>
        [deck.TempoStrip.EqLow.Value, deck.TempoStrip.EqMid.Value, deck.TempoStrip.EqHigh.Value];

    private static void SetEqKnobs(BrowserDeck deck, double low, double mid, double high)
    {
        deck.TempoStrip.EqLow.Value = low;
        deck.TempoStrip.EqMid.Value = mid;
        deck.TempoStrip.EqHigh.Value = high;
    }

    private static void ResetEqKnobs(BrowserDeck deck) =>
        deck.TempoStrip.EqReset.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

    private static bool GainsMatch(double[] values, double low, double mid, double high) =>
        values.Length == 3 && Math.Abs(values[0] - low) < .05 && Math.Abs(values[1] - mid) < .05 &&
        Math.Abs(values[2] - high) < .05;

    private sealed record DeckEqGraphState(
        [property: JsonPropertyName("gains")] double[] Gains,
        [property: JsonPropertyName("active")] double[][] Active);

    private sealed record EqRampSummary(
        [property: JsonPropertyName("edits")] int Edits,
        [property: JsonPropertyName("maxStep")] double MaxStep,
        [property: JsonPropertyName("longestQuiet")] int LongestQuiet);
}
