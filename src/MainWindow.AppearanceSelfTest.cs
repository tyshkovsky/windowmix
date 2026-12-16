using System.Buffers.Binary;
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Media;

namespace WindowMix;

public partial class MainWindow
{
    private async Task RunAppearanceSelfTest()
    {
        var folder = CreateAppearanceFixtureFolder();
        object report;
        try { report = await CheckAppearanceStyles(folder); }
        catch (Exception ex) { report = new { passed = false, error = ex.ToString() }; }
        File.WriteAllText(Path.Combine(AppContext.BaseDirectory, "appearance-self-test.json"),
            JsonSerializer.Serialize(report, new JsonSerializerOptions { WriteIndented = true }));
        Close();
    }

    private async Task ShowAppearancePreview()
    {
        var folder = CreateAppearanceFixtureFolder();
        var workArea = SystemParameters.WorkArea;
        Width = Math.Min(1440, workArea.Width - 16);
        Height = Math.Min(940, workArea.Height - 16);
        Left = workArea.Left + (workArea.Width - Width) / 2;
        Top = workArea.Top + (workArea.Height - Height) / 2;
        await LoadAppearanceDecks(folder);
        await SetAppearanceDeckRates();
        SetAppearance(MixerTheme.Classic, persist: false);
        await LoadAppearanceSampler(folder);
        await SettleDeckLayout();
        File.WriteAllText(Path.Combine(AppContext.BaseDirectory, "appearance-preview.json"),
            JsonSerializer.Serialize(new { ready = true, playing = false, theme = Appearance.ToString() }));
    }

    private async Task<object> CheckAppearanceStyles(string folder)
    {
        RequireDeckCheck(Icon is not null && ShowInTaskbar, "The mixer taskbar window did not load the application icon.");
        Width = 1440;
        Height = 900;
        await LoadAppearanceDecks(folder);
        await SetAppearanceDeckRates();
        var browserA = a.Browser.CoreWebView2;
        var browserB = b.Browser.CoreWebView2;
        var navigation = (A: a.NavigationGeneration, B: b.NavigationGeneration);
        await Task.WhenAll(new[] { a, b }.Select(deck =>
            deck.Browser.ExecuteScriptAsync("document.querySelector('audio').play(); void 0")));

        try
        {
            await WaitForDeckCheck(async () => await ReadDeckAudioNumber(a, "currentTime") > .04 &&
                await ReadDeckAudioNumber(b, "currentTime") > .04, "Both silent decks should be playing.");
            var sampler = await LoadAppearanceSampler(folder);
            var host = samplerHost ?? throw new InvalidOperationException("The Sampler host was not opened.");
            var initial = sampler.ReadAppearanceState();
            await sampler.CheckSamplerSpace(host, a.Address);
            RequireDeckCheck(sampler.ReadAppearanceState() == initial, "Sampler shortcuts changed the take or trim.");
            await sampler.BeginAppearanceRecording();
            await WaitForDeckCheck(() => Task.FromResult(sampler.AppearanceRecordingHasSignal),
                "The Sampler did not begin its synthetic recording.");
            var capture = sampler.ReadAppearanceState().Capture;
            RequireDeckCheck(capture is not null, "The Sampler did not hold an active recording.");
            SetAppearance(MixerTheme.ModernMixer, persist: false);
            var palettes = new HashSet<object>(ReferenceEqualityComparer.Instance);
            var styles = new List<object>();
            foreach (var style in Enum.GetValues<MixerTheme>())
            {
                if (style == MixerTheme.PortableTape) host.PopOut();
                await SettleDeckLayout();
                var floatingBefore = host.IsPoppedOut ? Window.GetWindow(sampler) : null;
                var beforeA = await ReadDeckAudioNumber(a, "currentTime");
                var beforeB = await ReadDeckAudioNumber(b, "currentTime");
                AppearancePicker.SelectedIndex = (int)style;
                await SettleDeckLayout();
                RequireDeckCheck(Appearance == style && MixerAppearance.Load(appearancePath) == style &&
                    TryFindResource("Wm.Window") is Brush brush && palettes.Add(brush),
                    $"{style} did not apply and persist a distinct visual palette.");
                var themed = style != MixerTheme.Classic;
                RequireDeckCheck(sampler.Cassette.Visibility == (themed ? Visibility.Visible : Visibility.Collapsed),
                    $"Cassette visibility was incorrect for {style}.");
                if (floatingBefore is not null)
                {
                    RequireDeckCheck(ReferenceEquals(Window.GetWindow(sampler), floatingBefore) &&
                        ReferenceEquals(floatingBefore.Background, TryFindResource("Wm.Window")),
                        $"Switching to {style} replaced the pop-out or left its old palette.");
                }
                double? firstAngle = null;
                double? lastAngle = null;
                if (themed)
                {
                    await WaitForDeckCheck(() => Task.FromResult(sampler.Cassette.IsRecording),
                        $"The {style} cassette did not show its recording indicator.");
                    if (SystemParameters.ClientAreaAnimation)
                    {
                        var angle = sampler.Cassette.ReelAngle;
                        firstAngle = angle;
                        await WaitForDeckCheck(() => Task.FromResult(Math.Abs(sampler.Cassette.ReelAngle - angle) > 1),
                            $"The {style} cassette did not move during recording.");
                        lastAngle = sampler.Cassette.ReelAngle;
                    }
                }

                if (style == MixerTheme.ModernMixer)
                {
                    RequireDeckCheck(host.IsPoppedOut && ReferenceEquals(host.View, sampler) &&
                        ReferenceEquals(sampler.ReadAppearanceState().Capture, capture) && sampler.Cassette.IsRecording,
                        "Popping out while themed interrupted the Sampler recording.");
                    host.Dock();
                }
                await WaitForDeckCheck(async () => await ReadDeckAudioNumber(a, "currentTime") > beforeA + .02 &&
                    await ReadDeckAudioNumber(b, "currentTime") > beforeB + .02,
                    $"Playback did not continue when switching to {style}.");

                var state = sampler.ReadAppearanceState();
                RequireDeckCheck(state == (initial.Take, initial.Trim, initial.Name, initial.Speed, capture) &&
                    ReferenceEquals(browserA, a.Browser.CoreWebView2) && ReferenceEquals(browserB, b.Browser.CoreWebView2) &&
                    navigation == (a.NavigationGeneration, b.NavigationGeneration) && DeckTestNear(Crossfader.Value, .42) &&
                    DeckTestNear(tempoA.AppliedRate, 1.08) && DeckTestNear(tempoB.AppliedRate, .92) &&
                    DeckTestNear(await ReadDeckAudioNumber(a, "playbackRate"), 1.08) &&
                    DeckTestNear(await ReadDeckAudioNumber(b, "playbackRate"), .92),
                    $"{style} should retain the sampler, browsers, and independent mixer state.");
                styles.Add(new { style = style.ToString(), cassette = themed, firstAngle, lastAngle });
            }

            await sampler.StopAppearanceRecording();
            var completed = sampler.ReadAppearanceState();
            RequireDeckCheck(completed.Take is { } take && !ReferenceEquals(take, initial.Take) &&
                completed.Trim == take.FullRange && completed.Capture is null && !sampler.Cassette.IsRecording,
                "The themed recording did not finish and settle on the shared Sampler.");
            var stoppedAngle = sampler.Cassette.ReelAngle;
            await Task.Delay(80);
            RequireDeckCheck(sampler.Cassette.ReelAngle == stoppedAngle, "The cassette reels moved after Stop.");
            RequireDeckCheck(SamplerDock.Visibility == Visibility.Visible, "The Sampler should still be docked.");
            Width = 1180;
            Height = 770;
            foreach (var style in Enum.GetValues<MixerTheme>())
            {
                AppearancePicker.SelectedIndex = (int)style;
                await SettleDeckLayout();
                CheckAppearanceViewport(style);
                RequireDeckCheck(sampler.ReadAppearanceState() == completed,
                    $"Changing to {style} lost the finished Sampler take.");
            }
            AppearancePicker.SelectedIndex = (int)MixerTheme.Classic;
            RequireDeckCheck(Appearance == MixerTheme.Classic && MixerAppearance.Load(appearancePath) == MixerTheme.Classic &&
                sampler.ReadAppearanceState() == completed, "Returning to Classic lost the preference or Sampler state.");
            var compactWidth = ActualWidth;
            var compactHeight = ActualHeight;
            Width = MinWidth;
            SetLayoutEditing(true);
            await SettleDeckLayout();
            var client = new Rect(RenderSize);
            foreach (var control in new FrameworkElement[] { BeatmatchToolbarButton, SamplerToolbarButton, AppearancePicker })
                RequireDeckCheck(control.IsVisible && client.Contains(BoundsIn(control, this)),
                    "The editing toolbar clipped a main control at minimum width.");
            SetLayoutEditing(false);
            return new
            {
                passed = true, styles,
                browsersAndPlaybackPreserved = true, samplerPreserved = true, samplerSpaceInMixerAndPopOut = true,
                mainWindowIconLoaded = true,
                compact = new { width = compactWidth, height = compactHeight, samplerDocked = true, bothTempoStripsVisible = true },
                compactEditToolbar = true,
                returnedToClassic = true,
                animationEnabled = SystemParameters.ClientAreaAnimation
            };
        }
        finally
        {
            foreach (var deck in new[] { a, b })
                await deck.Browser.ExecuteScriptAsync("document.querySelector('audio')?.pause(); void 0");
        }
    }

    private void CheckAppearanceViewport(MixerTheme style)
    {
        LayoutScroll.ScrollToHorizontalOffset(0);
        LayoutScroll.ScrollToVerticalOffset(0);
        UpdateLayout();
        var viewport = LayoutScroll.Template.FindName("PART_ScrollContentPresenter", LayoutScroll) as FrameworkElement
            ?? throw new InvalidOperationException("The compact deck viewport was unavailable.");
        var clip = new Rect(viewport.RenderSize);
        clip.Inflate(1, 1);
        foreach (var deck in new[] { a, b })
        {
            var strip = deck.TempoStrip;
            FrameworkElement[] controls = [strip.Fader, strip.BpmReadout, strip.RateReadout, strip.Reset];
            RequireDeckCheck(controls.All(control => control.IsVisible && clip.Contains(BoundsIn(control, viewport))),
                $"The {style} compact layout clipped a tempo control before scrolling.");
        }
    }

    private async Task LoadAppearanceDecks(string folder)
    {
        var first = Path.Combine(folder, "Night drive - Side A.wav");
        var second = Path.Combine(folder, "City lights - Side B.wav");
        WriteSilentWav(first, 22);
        WriteSilentWav(second, 24);
        // A pending startup navigation supersedes an asynchronous file preflight.
        await WaitForDeckCheck(() => Task.FromResult(a.NavigationGeneration > 0 && b.NavigationGeneration > 0),
            "Fixture decks did not begin initial navigation.");
        RequireDeckCheck(DropFileOnDeck(a, first) == DragDropEffects.Copy && DropFileOnDeck(b, second) == DragDropEffects.Copy,
            "The two appearance fixtures could not be loaded.");
        await WaitForDeckCheck(async () => DeckTestNear(await ReadDeckAudioNumber(a, "duration"), 22) &&
            DeckTestNear(await ReadDeckAudioNumber(b, "duration"), 24), "The two silent appearance tracks did not decode.");
    }

    private async Task SetAppearanceDeckRates()
    {
        await Task.WhenAll(RefreshTempo(tempoA), RefreshTempo(tempoB));
        tempoA.Bpm.Text = "120";
        tempoB.Bpm.Text = "128";
        ApplyManualBpm(tempoA);
        ApplyManualBpm(tempoB);
        a.TempoStrip.Fader.Value = .08;
        b.TempoStrip.Fader.Value = -.16;
        Crossfader.Value = .42;
        await WaitForDeckCheck(async () => DeckTestNear(await ReadDeckAudioNumber(a, "playbackRate"), 1.08) &&
            DeckTestNear(await ReadDeckAudioNumber(b, "playbackRate"), .92), "The fixture deck speeds were not applied.");
    }

    private async Task<SamplerView> LoadAppearanceSampler(string folder)
    {
        var view = new SamplerView((_, token) => SampleCapture.StartSilentSelfTestAsync(token), folder,
            appearanceSelfTest ? rendered => new SamplerView.SilentPreview(rendered) : null);
        var (wave, peaks) = await Task.Run(() =>
        {
            var fixture = CreateAppearanceWave();
            return (fixture, fixture.GetEnvelope(640));
        });
        view.LoadAppearanceFixture(wave, peaks);
        view.SetHistorySource(_ => wave);
        samplerHost = new SamplerHost(this, SamplerDock, view);
        OpenSampler(this, new RoutedEventArgs());
        return view;
    }

    private static SampleWave CreateAppearanceWave()
    {
        const int rate = 44100;
        var frames = rate * 16;
        var pcm = new byte[frames * 2 * sizeof(short)];
        for (var index = 0; index < frames; index++)
        {
            var time = index / (double)rate;
            var part = (int)(time / 1.33) % 4;
            var bass = Math.Sin(Math.Tau * 78 * time) * Math.Exp(-10 * (time % .48)) * (part is 0 or 3 ? .8 : .25);
            var mid = Math.Sin(Math.Tau * 640 * time) * Math.Exp(-12 * ((time + .24) % .48)) * (part is 1 or 3 ? .65 : .16);
            var high = Math.Sin(Math.Tau * 4300 * time) * Math.Exp(-25 * ((time + .09) % .24)) * (part == 2 ? .85 : .21);
            var sampleValue = (short)(Math.Clamp(bass + mid + high, -1, 1) * short.MaxValue);
            BinaryPrimitives.WriteInt16LittleEndian(pcm.AsSpan(index * 4), sampleValue);
            BinaryPrimitives.WriteInt16LittleEndian(pcm.AsSpan(index * 4 + 2), sampleValue);
        }
        return new SampleWave(pcm, rate);
    }

    private static string CreateAppearanceFixtureFolder() =>
        Directory.CreateDirectory(Path.Combine(AppContext.BaseDirectory, "test-profiles", "appearance-fixtures")).FullName;
}
