using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Threading;

namespace WindowMix;

public partial class MainWindow : Window
{
    private readonly BrowserDeck a = new("A", "#68DCCD");
    private readonly BrowserDeck b = new("B", "#B2A2FF");
    private readonly AudioMixer mixer = new();
    private readonly DispatcherTimer timer = new(DispatcherPriority.Normal) { Interval = TimeSpan.FromMilliseconds(16) };
    private readonly Stopwatch discovery = Stopwatch.StartNew();
    private readonly Stopwatch audioStatusClock = Stopwatch.StartNew();
    private readonly Stopwatch fade = new();
    private double fadeStart, fadeEnd;
    private float currentA, currentB;
    private bool closed, discoveryRequested, mixingStarted;
    private string? displayedAudioError;
    private readonly MidiController midi;
    private MidiSetupWindow? midiWindow;
    private AccountsWindow? accountsWindow;
    private AccountSession? accounts;
    private readonly bool selfTest = Environment.GetCommandLineArgs().Contains("--self-test");
    private readonly bool deckSelfTest = Environment.GetCommandLineArgs().Contains("--deck-self-test");
    private readonly bool appearanceSelfTest = Environment.GetCommandLineArgs().Contains("--appearance-self-test");
    private readonly bool appearancePreview = Environment.GetCommandLineArgs().Contains("--appearance-preview");
    private readonly bool eqSelfTest = Environment.GetCommandLineArgs().Contains("--eq-self-test");
    private readonly EditHistory history = new();
    private readonly bool historySelfTest = Environment.GetCommandLineArgs().Contains("--history-self-test");
    private readonly bool studioSelfTest = Environment.GetCommandLineArgs().Contains("--studio-self-test");
    private bool FixtureMode => studioSelfTest || historySelfTest || selfTest || deckSelfTest || appearanceSelfTest || appearancePreview || eqSelfTest;
    public MainWindow()
    {
        var layoutFolder = FixtureMode ? Path.Combine(AppContext.BaseDirectory, "test-profiles")
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "WindowMix");
        layoutPath = Path.Combine(layoutFolder, "layout.json");
        appearancePath = Path.Combine(layoutFolder, "appearance.json");
        InitializeComponent();
        Title = $"WindowMix {typeof(MainWindow).Assembly.GetName().Version!.ToString(3)} - customizable mixer";
        SetAppearance(MixerAppearance.Load(appearancePath), persist: false);
        BuildLayout();
        SetupControlViews(layoutFolder);
        if (!FixtureMode) LoadSoundSettings();
        if (SilentDeckTest) { ShowActivated = false; ShowInTaskbar = false; Opacity = 0; Left = Top = -30000; }
        UpdateFadeButton();
        midi = new MidiController(Dispatcher, Path.Combine(layoutFolder, "midi-mappings.json"));
        midi.ActionReceived += ApplyMidi;
        timer.Tick += (_, _) => Tick();
        foreach (var slider in new[] { Crossfader, Master, a.Trim, b.Trim })
            slider.ValueChanged += (_, _) => PublishMixTargets();
        foreach (var toggle in new[] { a.Muted, b.Muted, Linear })
        {
            toggle.Checked += (_, _) => PublishMixTargets();
            toggle.Unchecked += (_, _) => PublishMixTargets();
        }
        a.NavigationChanged += () => { _ = recordA.UpdateAsync(NowPlayingSnapshot.Empty); };
        b.NavigationChanged += () => { _ = recordB.UpdateAsync(NowPlayingSnapshot.Empty); };
        a.AudioStarted += () => RequestAudioConnection(0);
        b.AudioStarted += () => RequestAudioConnection(1);
        a.BrowserProcessFailed += DisconnectRecentSampler;
        b.BrowserProcessFailed += DisconnectRecentSampler;
        Crossfader.PreviewMouseDown += (_, _) => StopFade();
        Crossfader.PreviewKeyDown += (_, _) => StopFade();
        AttachMixerHistory();
        AttachHistoryUI();
        InitializeGroove(layoutFolder);
    }
    private void OpenLibrary(object sender, RoutedEventArgs e) =>
        TrackLibraryWindow.Open(this, a, b, Path.GetDirectoryName(layoutPath)!);

    private void OpenMidi(object sender, RoutedEventArgs e)
    {
        if (midiWindow != null) { midiWindow.Activate(); return; }
        midiWindow = new MidiSetupWindow(midi) { Owner = this };
        midiWindow.Closed += (_, _) => midiWindow = null;
        midiWindow.Show();
    }
    private void ApplyMidi(MidiAction action)
    {
        if (closed) return;
        static double Level(double current, MidiAction action) => Math.Clamp(action.IsRelative ? current + action.Value : action.Value, 0, 1);
        switch (action.Target)
        {
            case MidiTarget.Crossfader: StopFade(); Crossfader.Value = Level(Crossfader.Value, action); break;
            case MidiTarget.LevelA: a.Trim.Value = Level(a.Trim.Value, action); break;
            case MidiTarget.LevelB: b.Trim.Value = Level(b.Trim.Value, action); break;
            case MidiTarget.Master: Master.Value = Level(Master.Value, action); break;
            case MidiTarget.MuteA: a.Muted.IsChecked = a.Muted.IsChecked != true; break;
            case MidiTarget.MuteB: b.Muted.IsChecked = b.Muted.IsChecked != true; break;
            case MidiTarget.FadeToA: StopFade(); Crossfader.Value = 0; break;
            case MidiTarget.FadeToB: StopFade(); Crossfader.Value = 1; break;
            case MidiTarget.AutoFade: AutoFade(this, new RoutedEventArgs()); break;
            case MidiTarget.SpeedA: SetSpeed(tempoA,.5 + 1.5 * Level((tempoA.Speed.Value-.5)/1.5,action)); break;
            case MidiTarget.SpeedB: SetSpeed(tempoB,.5 + 1.5 * Level((tempoB.Speed.Value-.5)/1.5,action)); break;
            case MidiTarget.TapA: Tap(tempoA); break;
            case MidiTarget.TapB: Tap(tempoB); break;
            case MidiTarget.SyncA: _ = SyncTempo(tempoA,tempoB); break;
            case MidiTarget.SyncB: _ = SyncTempo(tempoB,tempoA); break;
            case MidiTarget.NudgeBackA: _ = Nudge(tempoA,-.02); break;
            case MidiTarget.NudgeForwardA: _ = Nudge(tempoA,.02); break;
            case MidiTarget.NudgeBackB: _ = Nudge(tempoB,-.02); break;
            case MidiTarget.NudgeForwardB: _ = Nudge(tempoB,.02); break;
            case MidiTarget.ResetSpeedA: SetSpeed(tempoA,1); break;
            case MidiTarget.ResetSpeedB: SetSpeed(tempoB,1); break;
        }
    }
    private void RequestAudioConnection(int deck)
    {
        // Short drum hits can repeatedly trigger Chromium's playing-audio event.
        // Discover a newly opened session promptly without doing a COM scan for every beat.
        if (mixer.SessionCounts[deck] == 0) discoveryRequested = true;
    }
    // WebView2 can return E_UNEXPECTED for contention, or ERROR_INVALID_STATE
    // for incompatible environment options. Neither uniquely identifies a lock.
    private static bool ProfileStartupError(int hr) =>
        hr is unchecked((int)0x8000FFFF) or unchecked((int)0x8007139F);
    private bool SilentDeckTest => deckSelfTest && Environment.GetCommandLineArgs().Contains("--no-audio-device");
    private void ConnectAudio()
    {
        if (closed) return;
        if (SilentDeckTest) return;
        mixer.Discover(a.Ready ? a.Environment : null, b.Ready ? b.Environment : null);
        UpdateTempoProcessIds();
        ConnectRecentSampler();
        discovery.Restart();
    }
    private void SelfTestTrace(string stage)
    {
        if (selfTest) File.AppendAllText(Path.Combine(AppContext.BaseDirectory,"self-test-progress.txt"),$"{DateTime.Now:HH:mm:ss} {stage}{Environment.NewLine}");
    }
    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        if (Environment.GetCommandLineArgs().Contains("--midi-self-test")) { RunMidiSelfTest(); return; }
        var initializingDecks = false;
        var profileProbe = SilentDeckTest && Environment.GetCommandLineArgs().Contains("--probe-deck-profile");
        try
        {
            SelfTestTrace("Initializing browsers");
            var testing = FixtureMode;
            var root = testing ? Path.Combine(AppContext.BaseDirectory, "test-profiles") : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "WindowMix", "Profiles");
            if (profileProbe && Environment.GetCommandLineArgs().Contains("--independent-fixture"))
                root = Path.Combine(root, "independent");
            initializingDecks = true;
            // Always acquire A first. Racing launches must not each claim half the pair.
            var demo = testing && !profileProbe;
            await a.Initialize(root, demo, true);
            if (closed) return;
            await b.Initialize(root, demo, true);
            initializingDecks = false;
            if (closed) return;
            if (SilentDeckTest) a.Browser.CoreWebView2.IsMuted = b.Browser.CoreWebView2.IsMuted = true;
            if (profileProbe) { Application.Current.Shutdown(0); return; }
            var grooveTest = SilentDeckTest && Environment.GetCommandLineArgs().Contains("--groove-test");
            if (!FixtureMode || grooveTest) RestoreGroove();
            if (grooveTest)
            {
                await RunGrooveTest(root);
                return;
            }
            SelfTestTrace("Browsers ready");
            if (historySelfTest) { await CheckHistorySession(); return; }
            accounts = new AccountSession(Path.Combine(Path.GetDirectoryName(root)!,testing ? "test-shared-accounts.json" : "shared-accounts.json"));
            string? accountsWarning = accounts.LoadWarning;
            if (!testing)
            {
                try { await accounts.SynchronizeEnabledAsync(a.Browser.CoreWebView2,b.Browser.CoreWebView2); }
                catch { accountsWarning = "Shared session could not be refreshed. Open Accounts to apply it again."; }
                if (closed) return;
                a.Navigate("https://music.youtube.com"); b.Navigate("https://music.youtube.com");
            }
            AccountsButton.IsEnabled = AccountsMenuItem.IsEnabled = true;
            mixingStarted = true;
            PublishMixTargets();
            ConnectAudio();
            timer.Start();
            StartArtwork();
            EditLayoutButton.IsEnabled = EditLayoutMenuItem.IsEnabled = true;
            if (!grooveActive || accountsWarning != null)
                Status.Text = accountsWarning ?? "Play a track, then open Beatmatch and click Check BPM. Use Accounts for platform sign-in options.";
            tempoTimer.Start();
            SelfTestTrace("Tempo initialized");
            if (layoutLoadError != null) Status.Text = layoutLoadError;
            if (controlViews.Warning is { } warning) Status.Text = warning + " " + Status.Text;
            if (selfTest) await Dispatcher.InvokeAsync(RunSelfTest, DispatcherPriority.Normal).Task.Unwrap();
            if (studioSelfTest) { await CheckStudioRack(); return; }
            if (deckSelfTest) await RunDeckSelfTest();
            if (appearanceSelfTest) await RunAppearanceSelfTest();
            if (appearancePreview) await ShowAppearancePreview();
            if (eqSelfTest) await RunEqSelfTest();
        }
        catch (Exception ex)
        {
            if (closed) return;
            if (initializingDecks) { a.Dispose(); b.Dispose(); }
            EditLayoutButton.IsEnabled = EditLayoutMenuItem.IsEnabled = true;
            Status.Text = initializingDecks && ProfileStartupError(ex.GetBaseException().HResult)
                ? "Deck startup failed. If another WindowMix mixer is open, close it and retry. Otherwise check WebView2."
                : "Could not start: " + ex.Message + " · Check that Microsoft Edge WebView2 Runtime is installed, then restart.";
            if (profileProbe)
            {
                File.WriteAllText(Path.Combine(AppContext.BaseDirectory, $"probe-{Environment.ProcessId}.txt"), Status.Text);
                Application.Current.Shutdown(ex.GetBaseException().HResult);
                return;
            }
            if (selfTest) { File.WriteAllText(Path.Combine(AppContext.BaseDirectory, "self-test.json"), JsonSerializer.Serialize(new { passed = false, error = ex.ToString() })); Close(); }
            if (studioSelfTest || historySelfTest)
            {
                File.WriteAllText(Path.Combine(AppContext.BaseDirectory, studioSelfTest ? "studio-self-test.json" : "history-self-test.json"),
                    JsonSerializer.Serialize(new { passed = false, error = ex.ToString() }));
                System.Windows.Application.Current.Shutdown(1);
            }
            if (deckSelfTest)
            {
                File.WriteAllText(Path.Combine(AppContext.BaseDirectory, "deck-self-test.json"), JsonSerializer.Serialize(new { passed = false, error = ex.ToString() }));
                System.Windows.Application.Current.Shutdown(1);
            }
            if (appearanceSelfTest || appearancePreview)
            {
                File.WriteAllText(Path.Combine(AppContext.BaseDirectory, "appearance-self-test.json"), JsonSerializer.Serialize(new { passed = false, error = ex.ToString() }));
                System.Windows.Application.Current.Shutdown(1);
            }
            if (eqSelfTest)
            {
                File.WriteAllText(Path.Combine(AppContext.BaseDirectory, "eq-self-test.json"), JsonSerializer.Serialize(new { passed = false, error = ex.ToString() }));
                System.Windows.Application.Current.Shutdown(1);
            }
        }
    }
    private void OpenAccounts(object sender, RoutedEventArgs e)
    {
        if (accountsWindow != null) { accountsWindow.Activate(); return; }
        if (accounts == null || !a.Ready || !b.Ready) return;
        accountsWindow = new AccountsWindow(a.Environment!,a.Browser.CoreWebView2,b.Browser.CoreWebView2,accounts,url => {
            if (!closed) { a.Navigate(url); b.Navigate(url); }
        }, ShowSignedInTabs) { Owner = this };
        accountsWindow.Closed += (_,_) => accountsWindow = null;
        accountsWindow.Show();
    }
    private bool TestAccountViews()
    {
        var choose = new AccountsWindow(a.Environment!,a.Browser.CoreWebView2,b.Browser.CoreWebView2,accounts!,_ => {},() => {});
        try
        {
            var embedded = choose.AccountView == (true,false,true);
            choose.SelectAccountPlatform("youtube");
            var external = choose.AccountView == (false,true,false);
            choose.SelectAccountPlatform("other");
            return embedded && external && choose.AccountView == (true,false,true);
        }
        finally { choose.Close(); }
    }

    private void RunMidiSelfTest()
    {
        var checks = new List<string>();
        try
        {
            var engine = new MidiMapEngine();
            void Check(bool success, string name) { if (!success) throw new InvalidOperationException(name); checks.Add(name); }
            void Send(int status, int number, int value)
            {
                var signal = MidiSignal.Parse("test controller", status | (number << 8) | (value << 16))!;
                foreach (var action in engine.Process(signal)) ApplyMidi(action);
            }
            engine.LearnTarget = MidiTarget.Crossfader;
            Send(0xB0, 7, 64);
            Check(Crossfader.Value == 0, "Learning leaves the fader unchanged");
            Send(0xB0, 7, 127); Check(Crossfader.Value == 1, "CC reaches deck B");
            Send(0xB0, 7, 0); Check(Crossfader.Value == 0, "CC reaches deck A");
            foreach (var target in new[] { MidiTarget.LevelA, MidiTarget.LevelB, MidiTarget.Master })
            {
                engine.LearnTarget = target; Send(0xB0, (int)target + 10, 64); Send(0xB0, (int)target + 10, 0);
            }
            Check(a.Trim.Value == 0 && b.Trim.Value == 0 && Master.Value == 0, "MIDI levels reach all three sliders");
            engine.LearnTarget = MidiTarget.MuteA; Send(0x90, 60, 127); Send(0x80, 60, 0); Send(0x90, 60, 127);
            Check(a.Muted.IsChecked == true, "Note press toggles deck mute");
            Send(0x80, 60, 127); Check(a.Muted.IsChecked == true, "Note release does not toggle mute");
            engine.LearnTarget = MidiTarget.AutoFade; Send(0x90, 61, 127); Send(0x80, 61, 0); Send(0x90, 61, 127);
            Check(fade.IsRunning, "MIDI starts automatic fade");
            Send(0xB0, 7, 64); Check(!fade.IsRunning, "Hardware crossfader cancels automatic fade");
            engine.LearnTarget = MidiTarget.Crossfader; engine.LearnMode = MidiValueMode.RelativeTwosComplement;
            Send(0xB0, 8, 1); Crossfader.Value = 1; Send(0xB0, 8, 1);
            Check(Crossfader.Value == 1, "Relative MIDI clamps at full scale");
            Send(0xB0, 8, 127); Check(Crossfader.Value < 1, "Relative encoder moves backward");
            var ports = MidiDevices.Enumerate();
            File.WriteAllText(Path.Combine(AppContext.BaseDirectory, "midi-self-test.json"), JsonSerializer.Serialize(new { passed = true, checks, midiInputCount = ports.Count, physicalHardwareTested = false }, new JsonSerializerOptions { WriteIndented = true }));
        }
        catch (Exception ex)
        {
            File.WriteAllText(Path.Combine(AppContext.BaseDirectory, "midi-self-test.json"), JsonSerializer.Serialize(new { passed = false, checks, error = ex.ToString() }));
        }
        Close();
    }
    private void Tick()
    {
        if (fade.IsRunning)
        {
            var progress = Math.Min(1, fade.Elapsed.TotalSeconds / activeFadeSeconds);
            Crossfader.Value = fadeStart + (fadeEnd - fadeStart) * progress;
            if (progress >= 1) StopFade();
        }
        var sinceDiscovery = discovery.ElapsedMilliseconds;
        if (discoveryRequested && sinceDiscovery >= 150)
        {
            discoveryRequested = false;
            ConnectAudio();
        }
        else if (sinceDiscovery >= 850) ConnectAudio();

        // Status labels don't need to invalidate layout whenever a fader moves.
        if (audioStatusClock.ElapsedMilliseconds < 150) return;
        audioStatusClock.Restart();
        UpdateDeck(a, 0, currentA);
        UpdateDeck(b, 1, currentB);
        var error = mixer.Error;
        if (error != null && error != displayedAudioError) Status.Text = error;
        displayedAudioError = error;
    }
    private void PublishMixTargets()
    {
        if (closed || !mixingStarted) return;
        var mutedA = a.Muted.IsChecked == true;
        var mutedB = b.Muted.IsChecked == true;
        (currentA,currentB) = MixMath.Gains(Crossfader.Value, a.Trim.Value, b.Trim.Value, Master.Value, mutedA, mutedB, Linear.IsChecked == true);
        if (!SilentDeckTest) mixer.SetTargets(currentA,currentB,mutedA,mutedB);
    }
    private void UpdateDeck(BrowserDeck deck, int index, float gain)
    {
        var count = mixer.SessionCounts[index];
        // Muting Chromium before a session exists prevents its creation entirely.
        // Session volume supplies silence without closing Chromium's audio stream.
        deck.AudioStatus.Text = count > 0 ? $"Audio connected · output {gain:P0}" : "Waiting for audio · press play on a track";
    }
    private void StopFade() { FinishMixerAutoFade(); fade.Reset(); UpdateFadeButton(); }
    private void UpdateFadeButton() => FadeButton.Content = fade.IsRunning ? "Stop fade" : $"Auto fade - {fadeDurationSeconds}s";
    private void CutA(object sender, RoutedEventArgs e) { StopFade(); Crossfader.Value = 0; }
    private void CutB(object sender, RoutedEventArgs e) { StopFade(); Crossfader.Value = 1; }
    private void Center(object sender, RoutedEventArgs e) { StopFade(); Crossfader.Value = .5; }
    private void AutoFade(object sender, RoutedEventArgs e)
    {
        if (fade.IsRunning) { StopFade(); return; }
        fadeStart = Crossfader.Value;
        fadeEnd = fadeStart < .5 ? 1 : 0;
        activeFadeSeconds = fadeDurationSeconds;
        fade.Restart();
        UpdateFadeButton();
    }
    private void OnClosed(object? sender, EventArgs e)
    {
        closed = true; timer.Stop(); artworkTimer.Stop(); tempoTimer.Stop(); tempoA.Dispose(); tempoB.Dispose(); recordA.Dispose(); recordB.Dispose(); accountsWindow?.Close(); soundSettingsWindow?.Close(); midiWindow?.Close(); samplerHost?.Dispose(); DisconnectRecentSampler(); midi.Dispose(); mixer.Dispose(); a.Dispose(); b.Dispose();
    }
    private async Task RunSelfTest()
    {
        // Exercise real Chromium Web Audio sessions, including a zero-volume deck.
        var settingsOk = RunSoundSettingsSelfTest();
        var zoomOk = await TestPageZoom();
        SelfTestTrace("Testing crossfader and layout");
        await Task.Delay(1800);
        await a.Browser.ExecuteScriptAsync("start()"); await b.Browser.ExecuteScriptAsync("start()");
        await Task.Delay(2500);
        var browserA = await a.Browser.ExecuteScriptAsync("JSON.stringify({url:location.href,state:typeof ctx==='undefined'?'missing':ctx?.state,status:document.querySelector('#status')?.textContent})");
        var browserB = await b.Browser.ExecuteScriptAsync("JSON.stringify({url:location.href,state:typeof ctx==='undefined'?'missing':ctx?.state,status:document.querySelector('#status')?.textContent})");
        var rows = new List<object>(); var passed = settingsOk && zoomOk;
        foreach (var position in new[] { 0d, .5, 1d })
        {
            Crossfader.Value = position; await Task.Delay(900);
            var expected = MixMath.Gains(position, 1, 1, Master.Value, false, false, false);
            var actualA = mixer.ReadVolumes(0); var actualB = mixer.ReadVolumes(1);
            var ok = actualA.Length > 0 && actualB.Length > 0 && actualA.All(v => Math.Abs(v - expected.A) < .005) && actualB.All(v => Math.Abs(v - expected.B) < .005);
            passed &= ok; rows.Add(new { position, expectedA = expected.A, expectedB = expected.B, actualA, actualB, ok });
        }
        // Check real session response without waiting for the UI status timer.
        var response = Stopwatch.StartNew();
        Crossfader.Value = 0;
        while (response.ElapsedMilliseconds < 250)
        {
            var aLevels = mixer.ReadVolumes(0);
            var bLevels = mixer.ReadVolumes(1);
            if (aLevels.Length > 0 && bLevels.Length > 0
                && aLevels.All(v => Math.Abs(v - Master.Value) < .02) && bLevels.All(v => v < .02)) break;
            await Task.Delay(8);
        }
        var crossfadeResponseMs = response.ElapsedMilliseconds;
        passed &= crossfadeResponseMs < 250;
        var originalLayout = board.Snapshot();
        var originalFader = Crossfader.Value;
        var originalSnap = board.Snap;
        EditLayoutButton.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
        var faderTile = board.Tiles.Single(t => t.Id == "crossfader");
        faderTile.Place(new LayoutRect(48, 32, 900, 180, 2), true);
        await Task.Delay(350);
        var layoutOk = Crossfader.Value == originalFader && !Crossfader.IsEnabled
            && faderTile.Rectangle.Width == 904
            && await a.Browser.ExecuteScriptAsync("ctx.state") == "\"running\""
            && await b.Browser.ExecuteScriptAsync("ctx.state") == "\"running\"";
        var savedFader = faderTile.Rectangle;
        board.Snap = !originalSnap;
        SaveLayoutButton.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
        layoutOk &= board.Editing && LayoutFileButtons.Visibility == Visibility.Visible && Status.Text == "Layout saved.";
        board.Restore(originalLayout);
        board.Snap = originalSnap;
        LoadLayout();
        var layoutSaveOk = faderTile.Rectangle == savedFader && board.Snap != originalSnap;

        board.Restore(originalLayout);
        board.Snap = originalSnap;
        EditLayoutButton.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
        layoutOk &= !board.Editing && Crossfader.IsEnabled && LayoutFileButtons.Visibility == Visibility.Collapsed;
        faderTile.Place(savedFader, false);
        LoadLayout();
        layoutSaveOk &= faderTile.Rectangle == originalLayout["crossfader"] && board.Snap == originalSnap;
        var layoutShareOk = RunLayoutSharingSelfTest(faderTile, savedFader);
        passed &= layoutOk && layoutSaveOk && layoutShareOk;

        await RefreshArtwork(a,recordA); await RefreshArtwork(b,recordB);
        var artworkOk = recordA.HasArtwork && recordB.HasArtwork && recordA.IsSpinning && recordB.IsSpinning;
        await a.Browser.ExecuteScriptAsync("stop(); 'requested'");
        await Task.Delay(250); await RefreshArtwork(a,recordA);
        var pausedAngle = recordA.Angle;
        await Task.Delay(180);
        artworkOk &= !recordA.IsSpinning && Math.Abs(recordA.Angle - pausedAngle) < 1;
        await a.Browser.ExecuteScriptAsync("start(); 'requested'");
        await Task.Delay(250); await RefreshArtwork(a,recordA);
        artworkOk &= recordA.IsSpinning;
        passed &= artworkOk;

        bool? samplerOk = null;
        if (Environment.GetCommandLineArgs().Contains("--check-sampler"))
        {
            SelfTestTrace("Testing deck and mix sampling");
            samplerOk = await RunSamplerSelfTest();
            passed &= samplerOk == true;
        }

        SelfTestTrace("Testing account views and copy");
        var accountViewsOk = TestAccountViews();
        var accountOk = await AccountSessionSelfTest.RunAsync(a.Browser.CoreWebView2,b.Browser.CoreWebView2,SelfTestTrace).WaitAsync(TimeSpan.FromSeconds(20));
        SelfTestTrace("Testing tempo and sync");
        var tempoCheck = await RunTempoSelfTest();
        passed &= accountViewsOk && accountOk && tempoCheck.Passed;
        SelfTestTrace("Tests complete");
        a.Muted.IsChecked = true; Crossfader.Value = .5; await Task.Delay(900);
        var muteOk = mixer.ReadVolumes(0).Length > 0 && mixer.ReadVolumes(0).All(v => v == 0);
        passed &= muteOk;
        var wheelCheck = await TestDeckWheel();
        passed &= wheelCheck.Passed;
        File.WriteAllText(Path.Combine(AppContext.BaseDirectory, "self-test.json"), JsonSerializer.Serialize(new { passed, settingsOk, zoomOk, wheelCheck, crossfadeResponseMs, layoutOk, layoutSaveOk, layoutShareOk, artworkOk, samplerOk, accountViewsOk, accountOk, tempoCheck, muteOk, rows, browserA, browserB, diagnostics = mixer.Diagnostics, error = mixer.Error }, new JsonSerializerOptions { WriteIndented = true }));
        Close();
    }
}
