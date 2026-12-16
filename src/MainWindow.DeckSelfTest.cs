using System.Globalization;
using System.IO;
using System.Reflection;
using System.Text.Json;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Threading;
using Microsoft.Web.WebView2.Core;

namespace WindowMix;

public partial class MainWindow
{
    private async Task RunDeckSelfTest()
    {
        var folder = Path.Combine(AppContext.BaseDirectory, "test-profiles", "deck-fixtures");
        Directory.CreateDirectory(folder);
        object report;
        try
        {
            if (SilentDeckTest && Environment.GetCommandLineArgs().Contains("--drop-test"))
            {
                var verified = await CheckExplorerDrops(folder);
                File.WriteAllText(Path.Combine(AppContext.BaseDirectory, "deck-self-test.json"),
                    JsonSerializer.Serialize(new { passed = true, verified }));
                Close();
                return;
            }
            var checkProfiles = SilentDeckTest && Environment.GetCommandLineArgs().Contains("--check-deck-profiles");
            if (checkProfiles) await CheckAccountProfile();
            var searches = await CheckDeckSearch();
            await CheckLocalAudioDrops(folder);
            if (checkProfiles)
            {
                var before = (a.NavigationGeneration, b.NavigationGeneration);
                await CheckExclusiveDeckProfiles();
                RequireDeckCheck(a.Ready && b.Ready && before == (a.NavigationGeneration, b.NavigationGeneration)
                    && DeckTestNear(await ReadDeckAudioNumber(a, "currentTime"), .5)
                    && DeckTestNear(await ReadDeckAudioNumber(b, "currentTime"), .5), "Contender disturbed the first mixer.");
            }
            await CheckLocalJog();
            await CheckIntegratedDecks(folder);
            RequireDeckCheck(await a.ApplyDeckEqAsync(-4, 2, 1) &&
                await a.Browser.ExecuteScriptAsync("JSON.stringify(window.WindowMixDeckEq.getState().gains)==='[-4,2,1]'") == "true" &&
                await b.Browser.ExecuteScriptAsync("JSON.stringify(window.WindowMixDeckEq.getState().gains)==='[0,0,0]'") == "true" &&
                await a.ApplyDeckEqAsync(0, 0, 0), "Local EQ settings did not stay independent.");
            if (SilentDeckTest) await CheckControlViews();
            var changes = await CheckIndependentDeckFaders();
            var layouts = await CheckDeckTempoLayouts();
            await CheckInvalidDeckDrop(folder);
            report = new { passed = true, checkProfiles, controlViews = SilentDeckTest, searches, localAudioFiles = 2, jogAndWaveform = true, libraryAndFold = true, syntheticJogLearn = true, independentEqSettings = true, unsupportedAndCorruptFiles = true, changes, layouts };
        }
        catch (Exception ex) { report = new { passed = false, error = ex.ToString() }; }
        File.WriteAllText(Path.Combine(AppContext.BaseDirectory, "deck-self-test.json"),
            JsonSerializer.Serialize(report, new JsonSerializerOptions { WriteIndented = true }));
        Close();
    }

    private async Task CheckAccountProfile()
    {
        var left = a.Browser.CoreWebView2;
        var right = b.Browser.CoreWebView2;
        RequireDeckCheck(left.BrowserProcessId != right.BrowserProcessId && TestAccountViews(), "Deck or account isolation failed.");
        var window = new AccountsWindow(a.Environment!, left, right, accounts!, _ => {}, () => {})
        {
            Owner = this, ShowActivated = false, ShowInTaskbar = false, Opacity = 0
        };
        // Choose the empty custom form before Loaded, so no provider site opens.
        window.SelectAccountPlatform("other");
        try
        {
            window.Show();
            await WaitForDeckCheck(() => Task.FromResult(window.AccountBrowserProcess == left.BrowserProcessId),
                "Accounts failed to reuse the Deck A environment.");
            window.SelectAccountPlatform("youtube");
            RequireDeckCheck(window.AccountView == (false,true,false), "External sign-in instructions missing.");
        }
        finally { window.Close(); }
        RequireDeckCheck(await AccountSessionSelfTest.RunAsync(left, right, _ => {}), "Synthetic account session failed.");
    }

    private static async Task CheckExclusiveDeckProfiles()
    {
        // Only the disposable deck fixture may spawn a second hidden app. It
        // exits at initialization before account sync, playback or mixer startup.
        var start = new System.Diagnostics.ProcessStartInfo(Path.Combine(AppContext.BaseDirectory, "WindowMix.exe"))
        {
            UseShellExecute = false,
            WindowStyle = System.Diagnostics.ProcessWindowStyle.Hidden,
            ArgumentList = { "--deck-self-test", "--no-audio-device", "--probe-deck-profile" }
        };
        async Task<int> Probe()
        {
            using var probe = System.Diagnostics.Process.Start(start) ?? throw new IOException("Could not start profile check.");
            await probe.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(90));
            return probe.ExitCode;
        }
        var shared = await Probe();
        RequireDeckCheck(ProfileStartupError(shared),
            $"Second mixer should be denied access to live fixture profiles. Result 0x{shared:X8}.");
        start.ArgumentList.Add("--independent-fixture");
        var independent = await Probe();
        RequireDeckCheck(independent == 0,
            $"Independent fixture should still initialize. Result 0x{independent:X8}.");
    }

    private async Task<string[]> CheckDeckSearch()
    {
        const string queryA = "WindowMix A track & artist";
        const string queryB = "WindowMix B song + mix";
        const string urlA = "https://example.invalid/windowmix-deck-a";
        const string urlB = "http://example.invalid/windowmix-deck-b";
        var requests = new List<(BrowserDeck Deck, string Address)>();
        void Observe(BrowserDeck deck, CoreWebView2NavigationStartingEventArgs e)
        {
            if (!Uri.TryCreate(e.Uri, UriKind.Absolute, out var address) || address.Scheme is not ("http" or "https")) return;
            e.Cancel = true;
            requests.Add((deck, address.AbsoluteUri));
        }
        var browserA = a.Browser.CoreWebView2;
        var browserB = b.Browser.CoreWebView2;
        EventHandler<CoreWebView2NavigationStartingEventArgs> observeA = (_, e) => Observe(a, e);
        EventHandler<CoreWebView2NavigationStartingEventArgs> observeB = (_, e) => Observe(b, e);
        browserA.NavigationStarting += observeA;
        browserB.NavigationStarting += observeB;
        try
        {
            RequireDeckCheck(AutomationProperties.GetName(a.Address).Contains("Search", StringComparison.OrdinalIgnoreCase) &&
                AutomationProperties.GetName(b.Address).Contains("Search", StringComparison.OrdinalIgnoreCase),
                "Both deck fields should be labelled Search.");
            await VerifyRequest(a, queryA, "https://music.youtube.com/search?q=" + Uri.EscapeDataString(queryA));
            await VerifyRequest(a, urlA, urlA);
            await VerifyRequest(b, queryB, "https://music.youtube.com/search?q=" + Uri.EscapeDataString(queryB));
            await VerifyRequest(b, urlB, urlB);
            a.Address.Text = "file:///invalid-windowmix-test";
            a.SubmitSearch();
            await Task.Delay(100);
            RequireDeckCheck(requests.Count == 4, "A local file URL should not navigate through Search.");
            return requests.Select(request => request.Address).ToArray();
        }
        finally
        {
            browserA.NavigationStarting -= observeA;
            browserB.NavigationStarting -= observeB;
        }

        async Task VerifyRequest(BrowserDeck deck, string text, string expected)
        {
            var count = requests.Count;
            deck.Address.Text = text;
            deck.SubmitSearch();
            await WaitForDeckCheck(() => Task.FromResult(requests.Count > count), "No search navigation arrived.");
            RequireDeckCheck(requests.Count == count + 1 && requests[^1] == (deck, expected),
                "Search should issue exactly one navigation from the intended deck.");
        }
    }

    private async Task CheckLocalAudioDrops(string folder)
    {
        var pathA = Path.Combine(folder, "Deck A silence.wav");
        var pathB = Path.Combine(folder, "Deck B silêncio.wav");
        WriteSilentWav(pathA, 2);
        WriteSilentWav(pathB, 3);
        RequireDeckCheck(DropFileOnDeck(a, pathA) == DragDropEffects.Copy &&
            DropFileOnDeck(b, pathB) == DragDropEffects.Copy, "Both local-audio drops should be accepted.");
        await WaitForDeckCheck(async () => DeckTestNear(await ReadDeckAudioNumber(a, "duration"), 2) &&
            DeckTestNear(await ReadDeckAudioNumber(b, "duration"), 3), "The dropped WAVs did not decode independently.");
        RequireDeckCheck(await a.Browser.ExecuteScriptAsync("document.querySelector('audio').paused") == "true" &&
            await b.Browser.ExecuteScriptAsync("document.querySelector('audio').paused") == "true",
            "Dropped files should start paused.");

        // These files contain only zero-valued PCM. The real deck players
        // exercise playback and seeking without outputting audible audio.
        foreach (var deck in new[] { a, b })
        {
            if (!Environment.GetCommandLineArgs().Contains("--no-audio-device"))
            {
                await deck.Browser.ExecuteScriptAsync("document.querySelector('audio').play(); void 0");
                try
                {
                    await WaitForDeckCheck(async () => await ReadDeckAudioNumber(deck, "currentTime") > .04,
                        "The local player did not play its silent fixture.");
                }
                finally { await deck.Browser.ExecuteScriptAsync("document.querySelector('audio').pause(); void 0"); }
            }
            await deck.Browser.ExecuteScriptAsync("document.querySelector('audio').currentTime = .5; void 0");
            await WaitForDeckCheck(async () => DeckTestNear(await ReadDeckAudioNumber(deck, "currentTime"), .5),
                "The local player did not seek.");
        }
    }

    private async Task CheckIntegratedDecks(string folder)
    {
        var catalog = new TrackLibrary(Path.Combine(Path.GetDirectoryName(layoutPath)!, "tracks.local.json"));
        catalog.Add([Path.Combine(folder, "Deck A silence.wav"), Path.Combine(folder, "Deck B silêncio.wav")]);
        LibraryToolbarButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        var library = OwnedWindows.OfType<TrackLibraryWindow>().Single();
        var oldPage = a.Browser.Source;
        library.Tracks.SelectedIndex = 1;
        library.LoadA.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        library.Tracks.SelectedIndex = 0;
        library.LoadA.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        library.Close();
        await WaitForDeckCheck(async () => a.Browser.Source != oldPage && a.TempoStrip.EqLow.IsEnabled &&
            DeckTestNear(await ReadDeckAudioNumber(a, "duration"), 2)
            && a.LocalTransport.CanScratch && a.LocalAudioStatus.Contains("ready"), "Library reload failed.");
        var ids = (a.NavigationGeneration, b.NavigationGeneration);
        var pages = (a.Browser.CoreWebView2, b.Browser.CoreWebView2);
        foreach (var (deck, other) in new[] { (a,b), (b,a) })
        {
            deck.ToggleBrowser.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await SettleDeckLayout();
            RequireDeckCheck(!deck.Browser.IsVisible && deck.Summary.IsVisible && other.Browser.IsVisible &&
                new[] { deck.TempoStrip.EqLow, deck.TempoStrip.EqMid, deck.TempoStrip.EqHigh, deck.TempoStrip.Fader }
                .All(s => s.IsVisible && s.IsEnabled && s.IsHitTestVisible && s.ActualHeight > 0),
                "Independent fold or EQ/tempo access failed.");
            SetLayoutEditing(true); SetLayoutEditing(false);
            RequireDeckCheck(!deck.Browser.IsVisible && other.Browser.IsVisible, "Edit lost fold state.");
            deck.ToggleBrowser.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        }
        Crossfader.Value = 1;
        RequireDeckCheck(currentA == 0 && currentB > 0, "Crossfade B");
        Crossfader.Value = 0;
        RequireDeckCheck(currentB == 0 && currentA > 0, "Crossfade A");
        RequireDeckCheck(ids == (a.NavigationGeneration, b.NavigationGeneration) &&
            pages == (a.Browser.CoreWebView2, b.Browser.CoreWebView2) && a.Ready && b.Ready &&
            DeckTestNear(await ReadDeckAudioNumber(a, "duration"), 2) &&
            DeckTestNear(await ReadDeckAudioNumber(b, "currentTime"), 1.5), "Load or fold lost source state.");
    }

    private async Task CheckLocalJog()
    {
        var left = a.LocalTransport;
        var right = b.LocalTransport;
        await WaitForDeckCheck(() => Task.FromResult(left.Peaks.Length > 0 && right.Peaks.Length > 0 &&
            DeckTestNear(left.Position.Seconds, .5) && DeckTestNear(right.Position.Seconds, .5)),
            "Waveforms and source times did not settle on both decks.");
        RequireDeckCheck(!ReferenceEquals(left, right) && left.Grab(JogSource.Mouse), "Could not hold A.");
        left.Turn(JogSource.Mouse, .25);
        await WaitForDeckCheck(async () => DeckTestNear(await ReadDeckAudioNumber(a, "currentTime"), .95) &&
            DeckTestNear(recordA.Angle, 190), "Forward platter motion did not reach the player and record.");
        left.Turn(JogSource.Mouse, -.125);
        left.Release(JogSource.Mouse);
        await WaitForDeckCheck(async () => DeckTestNear(await ReadDeckAudioNumber(a, "currentTime"), .725) &&
            DeckTestNear(recordA.Angle, 145), "Reverse motion or release lost the new position.");
        RequireDeckCheck(!left.Position.Playing && DeckTestNear(right.Position.Seconds, .5), "Pause or B changed.");
        right.Seek(1.5);
        await WaitForDeckCheck(async () => DeckTestNear(await ReadDeckAudioNumber(b, "currentTime"), 1.5) &&
            DeckTestNear(right.Position.Fraction, .5), "B waveform and player disagree.");

        var model = new LocalDeckTransport();
        model.Observe(0, .8, 2, true);
        model.Grab(JogSource.Mouse);
        model.Turn(JogSource.Mouse, -1);
        model.Observe(0, 1, 2, true);
        RequireDeckCheck(model.Position.Seconds == 0 && !model.Position.Playing && !model.Grab(JogSource.Midi),
            "Stale sample or competing gesture overrode hold.");
        model.Release(JogSource.Mouse);
        RequireDeckCheck(model.Position.Playing && DeckTestNear(LocalDeckTransport.Revolutions(Math.PI-.1, -Math.PI+.1), .2/Math.Tau),
            "Playing release or angle wrap failed.");
        model.Grab(JogSource.Midi);
        model.Turn(JogSource.Midi, 2);
        model.Release(JogSource.Midi);
        RequireDeckCheck(!model.Position.Playing && model.Position.Seconds == 2, "End release restarted playback.");

        model.Observe(model.Revision, .8, 2, true);
        var learn = new JogMidiLearn(model);
        bool Send(int status, int number, int value) =>
            learn.Process(MidiSignal.Parse("synthetic", status | number << 8 | value << 16)!, 180);
        learn.Begin(JogMidiLearn.Control.Wheel);
        RequireDeckCheck(Send(0xB0, 3, 1) && model.Position.Seconds == .8, "Wheel learn moved the deck.");
        learn.Begin(JogMidiLearn.Control.Touch);
        Send(0x90, 4, 127);
        Send(0x80, 4, 64);
        Send(0x90, 4, 127);
        Send(0xB0, 3, 10);
        RequireDeckCheck(model.Position.Held == JogSource.Midi && DeckTestNear(model.Position.Seconds, .9),
            "Touch and relative encoder did not move held position.");
        Send(0xB0, 3, 118);
        Send(0x90, 4, 0);
        RequireDeckCheck(model.Position.Playing && DeckTestNear(model.Position.Seconds, .8),
            "Negative ticks or touch release failed.");
        learn.Begin(JogMidiLearn.Control.Wheel, MidiValueMode.RelativeBinaryOffset, true);
        Send(0xB0, 3, 65);
        Send(0x90, 4, 127);
        Send(0xB0, 3, 74);
        learn.ResetInput();
        RequireDeckCheck(model.Position.Playing && DeckTestNear(model.Position.Seconds, .7),
            "Offset encoder, inversion or disconnect failed.");

        // Non-silent samples stay in memory and never enter an audio output.
        using var wav = new MemoryStream();
        using (var writer = new NAudio.Wave.WaveFileWriter(new NAudio.Utils.IgnoreDisposeStream(wav), new NAudio.Wave.WaveFormat(48000, 16, 1)))
            for (var i = 0; i < 48000; i++) writer.WriteSample(i < 24000 ? -.25f : .75f);
        wav.Position = 0;
        var (pcm, peaks) = DeckAnalysis.Read(wav, default);
        var forward = Convert.FromBase64String(pcm.Grain(.45, .55, .025));
        var reverse = Convert.FromBase64String(pcm.Grain(.55, .45, .025));
        RequireDeckCheck(DeckTestNear(peaks[0], .25) && DeckTestNear(peaks[^1], .75) &&
            BitConverter.ToInt16(forward, 400) < 0 && BitConverter.ToInt16(reverse, 400) > 0,
            "PCM peaks or signed scratch samples are incorrect.");

        // Render the production decoder and EQ route to memory, never a device.
        await a.Browser.ExecuteScriptAsync($$"""
            window.jogCheck = false;
            (async () => {
                const offline = new OfflineAudioContext(1,1200,48000);
                scratchFragment(offline, '{{Convert.ToBase64String(reverse)}}', .5);
                const result = await offline.startRendering();
                const samples = result.getChannelData(0);
                window.jogCheck = Math.abs(samples[200] - .375) < .001 &&
                    Math.abs(samples[1000] + .125) < .001;
            })(); void 0
            """);
        await WaitForDeckCheck(async () => await a.Browser.ExecuteScriptAsync("window.jogCheck") == "true",
            "The offline scratch renderer did not preserve direction and gain.");
    }

    private async Task<object> CheckIndependentDeckFaders()
    {
        var (stripA, stripB) = (a.TempoStrip, b.TempoStrip);
        RequireDeckCheck(stripA.Fader.Orientation == Orientation.Vertical && stripB.Fader.Orientation == Orientation.Vertical,
            "Both deck tempo faders should be vertical.");
        RequireDeckCheck(stripA.Fader.Value == 0 && stripB.Fader.Value == 0,
            "Both faders should start centered at original speed.");
        await Task.WhenAll(RefreshTempo(tempoA), RefreshTempo(tempoB));
        tempoA.Bpm.Text = "120";
        tempoB.Bpm.Text = "128";
        ApplyManualBpm(tempoA);
        ApplyManualBpm(tempoB);

        stripA.Fader.Value = .12;
        await WaitForDeckCheck(async () => DeckTestNear(await ReadDeckAudioNumber(a, "playbackRate"), 1.12) &&
            DeckTestNear(tempoA.AppliedRate, 1.12), "Deck A did not apply its fader rate.");
        RequireDeckCheck(stripB.Fader.Value == 0 && DeckTestNear(await ReadDeckAudioNumber(b, "playbackRate"), 1),
            "Changing Deck A should keep Deck B at its original speed.");

        stripB.Fader.Value = -.20;
        await WaitForDeckCheck(async () => DeckTestNear(await ReadDeckAudioNumber(b, "playbackRate"), .9) &&
            DeckTestNear(tempoB.AppliedRate, .9), "Deck B did not apply its fader rate.");
        RequireDeckCheck(DeckTestNear(stripA.Fader.Value, .12) && DeckTestNear(await ReadDeckAudioNumber(a, "playbackRate"), 1.12),
            "Changing Deck B should keep Deck A's fader and playback rate.");
        var deckA = new { rate = stripA.RateReadout.Text, bpm = stripA.BpmReadout.Text };
        var deckB = new { rate = stripB.RateReadout.Text, bpm = stripB.BpmReadout.Text };
        RequireDeckCheck(deckA.rate == "+12%" && deckB.rate == "-10%" &&
            deckA.bpm == (134.4).ToString("0.#", CultureInfo.CurrentCulture) + " BPM" &&
            deckB.bpm == (115.2).ToString("0.#", CultureInfo.CurrentCulture) + " BPM",
            $"The fader readouts did not match each deck rate and effective BPM ({deckA}, {deckB}).");

        stripA.Reset.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        await WaitForDeckCheck(async () => DeckTestNear(await ReadDeckAudioNumber(a, "playbackRate"), 1) &&
            stripA.Fader.Value == 0, "Resetting Deck A did not center it or restore its original speed.");
        RequireDeckCheck(DeckTestNear(await ReadDeckAudioNumber(b, "playbackRate"), .9) && DeckTestNear(stripB.Fader.Value, -.2),
            "Resetting Deck A should preserve Deck B speed.");
        stripB.Reset.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        await WaitForDeckCheck(async () => DeckTestNear(await ReadDeckAudioNumber(b, "playbackRate"), 1) &&
            stripB.Fader.Value == 0, "Resetting Deck B did not center it or restore its original speed.");
        tempoA.Speed.Value = 1.05;
        await WaitForDeckCheck(async () => DeckTestNear(await ReadDeckAudioNumber(a, "playbackRate"), 1.05) &&
            DeckTestNear(stripA.Fader.Value, .05) && stripA.RateReadout.Text == "+5%",
            "A Beatmatch change should update the corresponding vertical fader and its readout.");
        RequireDeckCheck(stripB.Fader.Value == 0 && DeckTestNear(await ReadDeckAudioNumber(b, "playbackRate"), 1),
            "The Deck A Beatmatch slider should not modify Deck B.");
        return new { deckA, deckB, bothReset = true, syncedWithBeatmatch = true };
    }

    private async Task<object[]> CheckDeckTempoLayouts()
    {
        var originalSize = (Width, Height);
        var wasDocked = SamplerDock.Visibility == Visibility.Visible;
        var savedOffset = (LayoutScroll.HorizontalOffset, LayoutScroll.VerticalOffset);
        var layouts = new List<object>();
        try
        {
            foreach (var (label, width, height, docked, compact) in new[]
            {
                ("normal", 1440d, 900d, false, false),
                ("normal with Sampler", 1440d, 900d, true, false),
                ("1180 with Sampler", 1180d, 770d, true, false),
                ("compact with Sampler", 900d, 680d, true, true),
                ("compact", 900d, 680d, false, true)
            })
            {
                Width = width;
                Height = height;
                if ((SamplerDock.Visibility == Visibility.Visible) != docked) OpenSampler(this, new RoutedEventArgs());
                await SettleDeckLayout();
                LayoutScroll.ApplyTemplate();
                var viewport = LayoutScroll.Template.FindName("PART_ScrollContentPresenter", LayoutScroll) as FrameworkElement
                    ?? throw new InvalidOperationException("The deck scroll viewport was not available.");
                var deckA = await CheckDeckTempoPlacement(a, "Deck A", label, viewport, compact);
                var deckB = await CheckDeckTempoPlacement(b, "Deck B", label, viewport, compact);
                layouts.Add(new
                {
                    label, docked, window = new { width = ActualWidth, height = ActualHeight },
                    viewport = new { width = viewport.ActualWidth, height = viewport.ActualHeight },
                    deckA, deckB
                });
            }
        }
        finally
        {
            (Width, Height) = originalSize;
            if ((SamplerDock.Visibility == Visibility.Visible) != wasDocked) OpenSampler(this, new RoutedEventArgs());
            LayoutScroll.ScrollToHorizontalOffset(savedOffset.HorizontalOffset);
            LayoutScroll.ScrollToVerticalOffset(savedOffset.VerticalOffset);
            UpdateLayout();
        }
        return layouts.ToArray();
    }

    private async Task<object> CheckDeckTempoPlacement(BrowserDeck deck, string name, string layout,
        FrameworkElement viewport, bool allowScroll)
    {
        LayoutScroll.ScrollToHorizontalOffset(0);
        LayoutScroll.ScrollToVerticalOffset(0);
        await SettleDeckLayout();

        var strip = deck.TempoStrip;
        FrameworkElement[] controls = [strip.Fader, strip.BpmReadout, strip.RateReadout, strip.Reset];
        RequireDeckCheck(deck.IsAncestorOf(strip) && controls.All(control => strip.IsAncestorOf(control) && control.IsVisible) &&
            strip.Fader.IsEnabled && strip.Fader.IsHitTestVisible && strip.Reset.IsEnabled && strip.Reset.IsHitTestVisible,
            $"{name}'s fader, tempo readouts, and Reset should live inside its browser deck ({layout}).");
        var inside = new Rect(deck.RenderSize);
        inside.Inflate(1, 1);
        var browser = BoundsIn(deck.Browser, deck);
        var bounds = controls.Select(control => BoundsIn(control, deck)).ToArray();
        RequireDeckCheck(bounds.All(bound => bound.Width > 0 && bound.Height > 0 && inside.Contains(bound) &&
            bound.Left >= browser.Right - 1) && bounds[0].Height > 30 && bounds[0].Height > bounds[0].Width,
            $"{name}'s tempo controls should render to the right of its browser, inside the deck ({layout}). " +
            $"Deck {inside}, browser {browser}, controls {string.Join(" | ", bounds.Select(bound => bound.ToString()))}.");

        bool IsInViewport()
        {
            var clip = new Rect(viewport.RenderSize);
            clip.Inflate(1, 1);
            return controls.All(control => clip.Contains(BoundsIn(control, viewport)));
        }

        var initiallyVisible = IsInViewport();
        if (!initiallyVisible && allowScroll)
        {
            deck.BringIntoView(bounds.Aggregate(Rect.Union));
            await SettleDeckLayout();
        }
        RequireDeckCheck(IsInViewport(), $"{name}'s tempo controls are clipped in the {layout} viewport.");
        return new
        {
            deck = RectMeasurements(new Rect(deck.RenderSize)),
            browser = RectMeasurements(browser),
            fader = RectMeasurements(bounds[0]),
            bpm = RectMeasurements(bounds[1]),
            rate = RectMeasurements(bounds[2]),
            reset = RectMeasurements(bounds[3]),
            initiallyVisible,
            finalOffset = new { horizontal = LayoutScroll.HorizontalOffset, vertical = LayoutScroll.VerticalOffset }
        };
    }

    private async Task SettleDeckLayout()
    {
        UpdateLayout();
        await Dispatcher.InvokeAsync(() => { }, DispatcherPriority.Loaded);
        UpdateLayout();
    }

    private static Rect BoundsIn(FrameworkElement element, FrameworkElement ancestor) =>
        element.TransformToAncestor(ancestor).TransformBounds(new Rect(element.RenderSize));

    private static object RectMeasurements(Rect bounds) => new
    {
        x = Math.Round(bounds.X, 2), y = Math.Round(bounds.Y, 2),
        width = Math.Round(bounds.Width, 2), height = Math.Round(bounds.Height, 2)
    };

    private async Task CheckInvalidDeckDrop(string folder)
    {
        var unsupported = Path.Combine(folder, "unsupported.txt");
        File.WriteAllText(unsupported, "Not audio");
        RequireDeckCheck(DropFileOnDeck(a, unsupported) == DragDropEffects.None &&
            DeckTestNear(await ReadDeckAudioNumber(a, "duration"), 2) &&
            DeckTestNear(await ReadDeckAudioNumber(b, "duration"), 3),
            "An unsupported extension should be rejected without replacing the active files.");
        var corrupt = Path.Combine(folder, "corrupt.wav");
        File.WriteAllText(corrupt, "Not a WAV header");
        DropFileOnDeck(a, corrupt);
        await WaitForDeckCheck(() => Task.FromResult(a.LocalAudioStatus.Contains("Could not decode", StringComparison.OrdinalIgnoreCase)),
            "A corrupt audio file did not produce the decoder error.");
        RequireDeckCheck(DeckTestNear(await ReadDeckAudioNumber(b, "duration"), 3),
            "Deck A's decoder error should preserve Deck B's media.");
    }

    private static void WriteSilentWav(string path, int seconds)
    {
        var silence = new SampleWave(new byte[44100 * 2 * sizeof(short) * seconds]);
        silence.WriteWav(path, silence.FullRange, overwrite: true);
    }

    private static DragDropEffects DropFileOnDeck(BrowserDeck deck, string path) =>
        RouteDrop(deck.Browser, [path], DragDrop.PreviewDropEvent);

    private static DragDropEffects RouteDrop(UIElement target, string[] paths, RoutedEvent action,
        DragDropEffects allowed = DragDropEffects.Copy)
    {
        // WPF constructs these arguments internally from OLE. Raising the same
        // routed event from the WebView exercises the child-to-deck drop route.
        var type = typeof(DragEventArgs);
        var constructor = type.GetConstructor(BindingFlags.Instance | BindingFlags.NonPublic, binder: null,
            [typeof(IDataObject), typeof(DragDropKeyStates), typeof(DragDropEffects), typeof(DependencyObject), typeof(Point)],
            modifiers: null) ?? throw new InvalidOperationException("The WPF drag event constructor is unavailable.");
        var data = new DataObject(DataFormats.FileDrop, paths);
        var drop = (DragEventArgs)constructor.Invoke([data, DragDropKeyStates.None, allowed, target, new Point(20, 20)]);
        drop.RoutedEvent = action;
        target.RaiseEvent(drop);
        RequireDeckCheck(drop.Handled, "The browser-to-deck route did not handle the file drop.");
        return drop.Effects;
    }

    private static bool DeckTestNear(double actual, double expected) => Math.Abs(actual - expected) < .02;

    private static async Task<double> ReadDeckAudioNumber(BrowserDeck deck, string property)
    {
        var result = await deck.Browser.ExecuteScriptAsync($"document.querySelector('audio')?.{property}");
        return double.TryParse(result, NumberStyles.Float, CultureInfo.InvariantCulture, out var value) ? value : double.NaN;
    }

    private static async Task WaitForDeckCheck(Func<Task<bool>> condition, string failure)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(6));
        try
        {
            while (!await condition().WaitAsync(timeout.Token)) await Task.Delay(40, timeout.Token);
        }
        catch (OperationCanceledException) when (timeout.IsCancellationRequested)
        {
            throw new TimeoutException(failure);
        }
    }

    private static void RequireDeckCheck(bool condition, string failure)
    {
        if (!condition) throw new InvalidOperationException(failure);
    }
}
