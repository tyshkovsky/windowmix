using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace WindowMix;

public partial class MainWindow
{
    private async Task RunGrooveTest(string root)
    {
        bool restored = grooveActive;
        if (Environment.GetCommandLineArgs().Contains("--require-groove"))
            RequireDeckCheck(restored,"Layout selection did not survive restart.");
        if (restored) SetGroove(false);
        await SettleDeckLayout();
        await CheckExclusiveDeckProfiles();
        var tiles = board.Snapshot();
        var pages = (a.Browser.CoreWebView2,b.Browser.CoreWebView2);
        var fileA = Path.Combine(root,"Sunset Drive.wav");
        var fileB = Path.Combine(root,"Nightwalk.wav");
        SamplerView.WriteGrooveFixture(fileA,fileB);
        AccountsButton.IsEnabled = EditLayoutButton.IsEnabled = true;
        SetGroove(true);
        await SettleDeckLayout();
        var library = new TrackLibrary(Path.Combine(root,"tracks.local.json"));
        library.Add([fileA,fileB]);
        RequireDeckCheck(LibraryToolbarButton.IsVisible && LibraryToolbarButton.IsEnabled, "Library unavailable in Groove.");
        LibraryToolbarButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        var window = OwnedWindows.OfType<TrackLibraryWindow>().Single();
        try
        {
            foreach (var (file,load) in new[] { (fileA,window.LoadA), (fileB,window.LoadB) })
            {
                window.Query.Text = Path.GetFileName(file);
                window.Tracks.SelectedIndex = 0;
                RequireDeckCheck(load.IsEnabled, "Library selection failed.");
                load.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            }
        }
        finally { window.Close(); }
        await WaitForDeckCheck(() => Task.FromResult(a.LocalTransport.CanScratch && b.LocalTransport.CanScratch &&
            a.LocalTransport.Position.Duration > 0 && b.LocalTransport.Position.Duration > 0),"Waveform analysis failed.");
        var ids = (a.NavigationGeneration,b.NavigationGeneration);
        a.LocalTransport.Seek(2); b.LocalTransport.Seek(4);
        await WaitForDeckCheck(async () => DeckTestNear(await ReadDeckAudioNumber(a,"currentTime"),2) &&
            DeckTestNear(await ReadDeckAudioNumber(b,"currentTime"),4),"Seek failed.");
        await RefreshArtwork(a,recordA); await RefreshArtwork(b,recordB);
        tempoA.BaseBpm = 124; tempoB.BaseBpm = 126;
        UpdateBpmBadge(tempoA); UpdateBpmBadge(tempoB);
        double now = 0;
        using var delivered = new CountdownEvent(2);
        recentDeckCapture = new SamplerRollingCapture(1,2,(id,stop,started,packet) =>
        {
            started();
            var data = new short[4410 * 2];
            for (int i=0;i<4410;i++) data[i*2+id-1] = (short)((id==1 ? 2700 : 3600)*Math.Sin(i*.07));
            packet(data,4410,0,false);
            delivered.Signal();
            stop.WaitOne();
        },() => now);
        RequireDeckCheck(delivered.Wait(2000),"Meter input");
        now = .1;
        RequireDeckCheck(recentDeckCapture.Meter() is { L: > .05 and < .07,R: > .07 and < .09 },"Stereo metering");
        var view = samplerHost!.View;
        view.LoadGrooveFixture();
        var state = view.ReadAppearanceState();
        ApplyMidi(new(MidiTarget.LevelA,.72,false));
        ApplyMidi(new(MidiTarget.LevelB,.58,false));
        ApplyMidi(new(MidiTarget.Crossfader,.5,false));
        RequireDeckCheck(a.Trim.Value == .72 && b.Trim.Value == .58 && Crossfader.Value == .5,"MIDI routing");
        // Exercise the existing gain calculation without starting the Windows mixer.
        mixingStarted = true;
        try
        {
            foreach (var (target,deck) in new[] { (MidiTarget.MuteA,a),(MidiTarget.MuteB,b) })
            {
                ApplyMidi(new(target,1,false));
                RequireDeckCheck(deck.Muted.IsVisible && deck.Muted.IsChecked == true &&
                    (deck == a ? currentA == 0 && currentB > 0 : currentA > 0 && currentB == 0), "MIDI mute isolation");
                ApplyMidi(new(target,1,false));
                RequireDeckCheck(currentA > 0 && currentB > 0, "MIDI unmute");
            }
        }
        finally { mixingStarted = false; }
        Status.Text = "In the Groove   ·   Local audio   /   Silent fixture";
        foreach (var (w,h) in new[]{ (1440,980),(1180,770),(860,620) })
        {
            Width = w; Height = h;
            await SettleDeckLayout();
            await Task.Delay(180);
            UpdateLayout();
            foreach (var element in new FrameworkElement[]{recordA,recordB,Master,a.Trim,b.Trim,a.TempoStrip.EqLow,
                b.TempoStrip.EqHigh,Crossfader,a.TempoStrip.Fader,b.TempoStrip.Fader,AppMenu,
                view.RecordButton,view.ContinueButton,view.Cassette,view.StemLanesFrame})
                RequireDeckCheck(element.IsVisible && element.ActualWidth > 0 && element.ActualHeight > 0 &&
                    new Rect(RenderSize).Contains(BoundsIn(element,this)), $"Clipped {element.Name} {element.GetType().Name} at {w}.");
            RequireDeckCheck(BoundsIn(SamplerToolbarButton,this).Top < 25,"Toolbar wrapped");
            RequireDeckCheck(a.Trim.ActualWidth >= 28 && b.Trim.ActualWidth >= 28,"Narrow channel fader");
            var shot = new RenderTargetBitmap((int)Shell.ActualWidth+12,(int)Shell.ActualHeight+12,96,96,PixelFormats.Pbgra32);
            shot.Render(Shell);
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(shot));
            using var png = File.Create(Path.Combine(AppContext.BaseDirectory,$"groove-{w}.png"));
            encoder.Save(png);
        }
        view.CheckGrooveRouting();
        await view.CheckGrooveExport(root);
        await SettleDeckLayout();
        var eq = a.TempoStrip.EqLow;
        var initial = eq.Value;
        Slider.IncreaseSmall.Execute(null,eq);
        RequireDeckCheck(eq.Value == initial + eq.SmallChange && history.Undo() && eq.Value == initial,"EQ keyboard and undo");
        var jog = a.LocalTransport;
        RequireDeckCheck(jog.Grab(JogSource.Mouse),"Platter grab");
        jog.Turn(JogSource.Mouse,.25);
        jog.Release(JogSource.Mouse);
        await WaitForDeckCheck(async () => DeckTestNear(await ReadDeckAudioNumber(a,"currentTime"),2.45) &&
            DeckTestNear(recordA.Angle,130),"Platter does not follow transport");
        jog.Seek(2);
        await WaitForDeckCheck(async () => DeckTestNear(await ReadDeckAudioNumber(a,"currentTime"),2),"Return to cue");
        a.Folded = false;
        await SettleDeckLayout();
        RequireDeckCheck(a.Browser.IsVisible && a.Browser.IsHitTestVisible && !b.Browser.IsHitTestVisible && !b.Browser.Focusable && recordB.IsVisible,"Fold isolation");
        a.Folded = true;
        RequireDeckCheck(AutomationProperties.GetName(a.TempoStrip.EqLow).Length>0,"EQ accessibility");
        RequireDeckCheck(a.Trim.Value == .72 && b.Trim.Value == .58,"Starting levels");
        foreach (var group in Enum.GetValues<ParameterGroup>())
        {
            var before = controlViews.Current.Rotary(group);
            foreach (var chosen in new[]{!before,before})
            {
                controlViews.Choices[(group,chosen)].RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
                await SettleDeckLayout();
                var slider = group == ParameterGroup.Master ? Master : group == ParameterGroup.DeckLevels ? a.Trim : eq;
                var rotary = slider.Template.FindName("Pointer",slider) != null;
                RequireDeckCheck(controlViews.Current.Rotary(group)==chosen && rotary == chosen &&
                    a.Trim.Value == .72 && b.Trim.Value == .58 && Crossfader.Value == .5,"View switch");
            }
        }
        foreach (var style in Enum.GetValues<MixerTheme>())
        {
            SetAppearance(style,false);
            await SettleDeckLayout();
            RequireDeckCheck(!grooveActive && board.Snapshot().SequenceEqual(tiles) && a.TempoStrip.Fader.IsVisible &&
                a.TempoStrip.EqMid.Parent == a.TempoStrip.EqCells && view.ReadAppearanceState()==state,"Restore "+style);
            SetGroove(true);
            await SettleDeckLayout();
        }
        Width = 860; Height = 770;
        SetLayoutEditing(true);
        await SettleDeckLayout();
        foreach (var key in new FrameworkElement[]{AppearancePicker,EditLayoutButton,SamplerToolbarButton,BeatmatchToolbarButton})
            RequireDeckCheck(key.IsVisible && new Rect(RenderSize).Contains(BoundsIn(key,this)),"Edit toolbar "+key.Name);
        RequireDeckCheck(board.Editing && !grooveActive && !GrooveMenu.IsEnabled && LayoutSelection.Items.Count==tiles.Count,"Editing");
        SetLayoutEditing(false);
        GrooveMenu.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        await SettleDeckLayout();
        RequireDeckCheck(grooveActive && GrooveMenu.IsChecked,"View menu");
        RequireDeckCheck(pages == (a.Browser.CoreWebView2,b.Browser.CoreWebView2) && ids == (a.NavigationGeneration,b.NavigationGeneration)
            && DeckTestNear(await ReadDeckAudioNumber(a,"currentTime"),2) && DeckTestNear(await ReadDeckAudioNumber(b,"currentTime"),4),
            "Browser session changed.");
        await CheckGroovePlayback(root);
        File.WriteAllText(Path.Combine(AppContext.BaseDirectory,"deck-self-test.json"),JsonSerializer.Serialize(new
            { passed=true,restored,profileGuard=true,zeroPcmFold=true,pausedOnly=Environment.GetCommandLineArgs().Contains("--paused-only"),
              library=true, midiMute=true, cassetteWav=true,widths=new[]{1440,1180,860},silent=true,profiles="fixture",themes=4 }));
        Close();
    }

    private async Task CheckGroovePlayback(string root)
    {
        var silent = Path.Combine(root,"Zero PCM.wav");
        WriteSilentWav(silent,12);
        RequireDeckCheck(a.Browser.CoreWebView2.IsMuted && a.TryOpenLocalAudio(silent),"Silent input");
        try { await WaitForDeckCheck(() => Task.FromResult(DeckTestNear(a.LocalTransport.Position.Duration,12)),"Silent deck load"); }
        catch (TimeoutException)
        {
            throw new InvalidOperationException($"Local load: {a.LocalAudioStatus}, model {a.LocalTransport.Position.Duration}, player {await ReadDeckAudioNumber(a,"duration")}");
        }
        static IEnumerable<Button> Buttons(DependencyObject node)
        {
            if (node is Button key) yield return key;
            for (int i=0;i<VisualTreeHelper.GetChildrenCount(node);i++)
                foreach (var item in Buttons(VisualTreeHelper.GetChild(node,i))) yield return item;
        }
        void Press(string caption)
        {
            var key = Buttons(GrooveHost).Single(b => AutomationProperties.GetName(b)==caption);
            RequireDeckCheck(key.IsEnabled && key.IsVisible && key.ActualWidth >= 28,caption);
            key.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        }
        RequireDeckCheck(Buttons(GrooveHost).Count(x => AutomationProperties.GetName(x).StartsWith("Sound Check") && x.ToolTip != null)==2,"Headphones labels");
        var pausedOnly = Environment.GetCommandLineArgs().Contains("--paused-only");
        if (pausedOnly)
        {
            a.LocalTransport.Seek(1);
            await WaitForDeckCheck(async () => DeckTestNear(await ReadDeckAudioNumber(a,"currentTime"),1), "Paused seek");
        }
        else
        {
            Press("Play local track A");
            await WaitForDeckCheck(async () => await ReadDeckAudioNumber(a,"currentTime")>.04,"Silent play");
        }
        var generation = a.NavigationGeneration;
        Press("Show browser A");
        await SettleDeckLayout();
        var position = await ReadDeckAudioNumber(a,"currentTime");
        Press("Hide browser A");
        if (pausedOnly)
            RequireDeckCheck(!a.LocalTransport.Position.Playing && DeckTestNear(await ReadDeckAudioNumber(a,"currentTime"),1),"Paused fold changed position");
        else
            await WaitForDeckCheck(async () => await ReadDeckAudioNumber(a,"currentTime") > position+.06,"Silent fold continuity");
        Press("Pause and cue to start · A");
        await WaitForDeckCheck(async () => DeckTestNear(await ReadDeckAudioNumber(a,"currentTime"),0) &&
            !a.LocalTransport.Position.Playing,"Cue to start");
        RequireDeckCheck(generation==a.NavigationGeneration && b.Folded,"Fold navigation");
        SetGroove(false);
        await SettleDeckLayout();
        await CheckDeckTempoLayouts();
        Width = 1180; Height = 770;
        if (SamplerDock.Visibility != Visibility.Visible) OpenSampler(this,new RoutedEventArgs());
        foreach (var theme in Enum.GetValues<MixerTheme>())
        {
            SetAppearance(theme,false);
            await SettleDeckLayout();
            CheckAppearanceViewport(theme);
        }
        SetGroove(true);
    }
}

public partial class SamplerView
{
    internal static void WriteGrooveFixture(string first,string second)
    {
        var fixture = BuildStemFixture();
        fixture.Mix.WriteWav(first,fixture.Mix.FullRange,overwrite:true);
        var drums = fixture.References[SamplerStem.Drums];
        drums.WriteWav(second,drums.FullRange,overwrite:true);
    }

    internal async Task CheckGrooveExport(string root)
    {
        const SamplerStem stem = SamplerStem.Drums;
        var rendered = await GetStemLaneRender(CaptureStemLaneExport(stem));
        var path = Path.Combine(root,"groove-test.wav");
        await WriteStemLaneWav(stem,path);
        var drag = await PrepareStemLaneDrag(stem,"groove-drag.wav");
        if (!SamplerFileDropCheck.Matches(CreateFileDrop(path),rendered.Wave,rendered.Range) ||
            !SamplerFileDropCheck.Matches(drag,rendered.Wave,rendered.Range))
            throw new InvalidOperationException("Cassette WAV save and native drag disagree.");
    }

    internal void CheckGrooveRouting()
    {
        var set = CurrentStemSet ?? throw new InvalidOperationException("Missing stem group");
        var keys = grooveRouting[SamplerStem.Drums];
        var track = set.Items[Array.IndexOf(StemOrder,SamplerStem.Drums)];
        static void Click(Button key) => key.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Click(keys.mute);
        if (!track.Muted || !stemLanes[SamplerStem.Drums].Waveform.IsVisible ||
            stemLanes[SamplerStem.Drums].Waveform.Opacity >= 1) throw new InvalidOperationException("Groove mute");
        Click(keys.mute);
        Click(keys.solo);
        if (set.Solo != SamplerStem.Drums) throw new InvalidOperationException("Groove solo");
        Click(keys.solo);
        ShowCassette(false);
        UpdateLayout();
        if (!StandardSampler.IsVisible || !TrimStart.IsVisible || !SaveButton.IsVisible) throw new InvalidOperationException($"Sampler tools: scroll={StandardSampler.IsVisible} trim={TrimStart.IsVisible} save={SaveButton.IsVisible}");
        ShowCassette(true);
        UpdateLayout();
        if (set.Solo != null || track.Muted || !StemLanesFrame.IsVisible) throw new InvalidOperationException("Stem restoration");
    }

    internal void LoadGrooveFixture()
    {
        var fixture = BuildStemFixture();
        LoadAppearanceFixture(fixture.Mix,fixture.Mix.GetEnvelope(640));
        CacheStemTake(fixture.Mix,CollectStems(fixture.Mix,fixture.Slice,fixture.References,CancellationToken.None));
        SetStemMixerActive(true);
        SetSelectionFrames(fixture.Mix,fixture.Mix.FrameCount/3,fixture.Mix.FrameCount*2/3);
        UpdateButtons();
    }
}
