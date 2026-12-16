using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;

namespace WindowMix;

public sealed partial class BrowserDeck : Border, IDisposable
{
    public const double CompactZoom = .75;
    public const string MusicHome = "https://music.youtube.com/";
    public WebView2CompositionControl Browser { get; } = new DeckWebView { ZoomFactor = CompactZoom };
    public double PageZoom => Browser.ZoomFactor;
    public Slider Trim { get; } = new() { Minimum = 0, Maximum = 1, Value = 1, Width = 125 };
    public CheckBox Muted { get; } = new() { Content = "Mute", VerticalAlignment = VerticalAlignment.Center };
    public CoreWebView2Environment? Environment { get; private set; }
    public TextBlock AudioStatus { get; } = new() { Text = "Start a track to connect audio", FontSize = 11, Foreground = Brushes.LightSlateGray };
    private readonly TextBox address = new() { Text = MusicHome, ToolTip = "Search for a song or paste an HTTP(S) link, then press Enter." };
    private readonly TextBlock pageStatus = new() { Text = "Starting…", Foreground = Brushes.LightSlateGray, FontSize = 11 };
    private readonly string name;
    private bool loadingDemo;
    public bool Ready { get; private set; } public long NavigationGeneration { get; private set; } public event Action? NavigationChanged;
    public event Action? AudioStarted;
    internal event Action? BrowserProcessFailed;
    internal event Action? DeckEqPageReady;
    public TextBox Address => address;
    public Button Back { get; }
    public Button ReloadButton { get; }
    public Button Go { get; }
    public Button Music { get; }
    public Button Youtube { get; }
    public Button Tone { get; }
    internal DeckTempoStrip TempoStrip { get; }
    public TextBlock LayoutPlaceholder { get; } = new() { Text = "Browser preview hidden while editing layout", Foreground = Brushes.LightSlateGray, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap, Visibility = Visibility.Collapsed };
    internal DeckSummary Summary { get; }
    internal Button ToggleBrowser { get; } = new() { Padding = new Thickness(4,2,4,2), Margin = new Thickness(0) };
    private bool folded;
    internal event Action? FoldChanged;
    internal bool Folded { get => folded; set { folded = value; UpdateBrowserVisibility(false); } }
    internal DeckWaveform Wave => overview;
    internal FrameworkElement Footer { get; private set; } = null!;
    internal void UpdateBrowserVisibility(bool editing)
    {
        Browser.Visibility = editing || folded ? Visibility.Hidden : Visibility.Visible;
        LayoutPlaceholder.Visibility = editing ? Visibility.Visible : Visibility.Collapsed;
        Summary.Visibility = folded && !editing ? Visibility.Visible : Visibility.Collapsed;
        ToggleBrowser.IsEnabled = !editing;
        FoldChanged?.Invoke();
        ToggleBrowser.Content = folded ? "Show Browser" : "Hide Browser";
        System.Windows.Automation.AutomationProperties.SetName(ToggleBrowser, $"{ToggleBrowser.Content} {name}");
    }

    public BrowserDeck(string name, string color)
    {
        this.name = name;
        Background = new SolidColorBrush(Color.FromRgb(16, 22, 32));
        Muted.SetResourceReference(Control.ForegroundProperty, "Wm.Text");
        Padding = new Thickness(0);
        Back = Button("Back", () => { if (Ready && Browser.CanGoBack) Browser.GoBack(); });
        ReloadButton = Button("Reload", () => { if (Ready) Browser.Reload(); });
        Go = Button("Search", SubmitSearch);
        Music = Button("YouTube Music", () => Navigate(MusicHome));
        Youtube = Button("YouTube", () => Navigate("https://www.youtube.com"));
        Tone = Button("Test tone", ShowDemo);
        System.Windows.Automation.AutomationProperties.SetName(address, $"Deck {name} Search");
        address.KeyDown += (_, e) => { if (e.Key == Key.Enter) { e.Handled = true; SubmitSearch(); } };
        var root = new DockPanel();
        TempoStrip = new DeckTempoStrip(name, color);
        DockPanel.SetDock(TempoStrip, Dock.Right);
        root.Children.Add(TempoStrip);
        var player = new DockPanel();
        var footer = new StackPanel();
        SetupJog(footer, color);
        footer.Children.Add(AudioStatus); footer.Children.Add(pageStatus);
        pageStatus.TextTrimming = TextTrimming.CharacterEllipsis;
        var statusPanel = new Grid();
        Footer = statusPanel;
        statusPanel.Children.Add(footer);
        var edge = new Border { Height = 1, VerticalAlignment = VerticalAlignment.Top, IsHitTestVisible = false };
        edge.SetResourceReference(Border.BackgroundProperty, "Wm.PanelRim");
        statusPanel.Children.Add(edge);
        DockPanel.SetDock(statusPanel, Dock.Bottom); player.Children.Add(statusPanel);
        var screen = new Grid(); screen.Children.Add(Browser); screen.Children.Add(LayoutPlaceholder);
        Summary = new DeckSummary(name);
        screen.Children.Add(Summary);
        NavigationChanged += () => { Summary.ShowTrack("", ""); Summary.ShowTransport(null, null, null, null); };
        ToggleBrowser.Click += (_, _) => { folded = !folded; UpdateBrowserVisibility(false); };
        var header = new DockPanel();
        header.SetBinding(VisibilityProperty, new System.Windows.Data.Binding("Visibility") { Source = ToggleBrowser });
        DockPanel.SetDock(ToggleBrowser, Dock.Right);
        header.Children.Add(ToggleBrowser);
        header.Children.Add(DropLabel());
        DockPanel.SetDock(header, Dock.Top);
        player.Children.Add(header);
        UpdateBrowserVisibility(false);
        player.Children.Add(screen); root.Children.Add(player); Child = root;
        EnableLocalAudioDrop();
    }

    private static Button Button(string text, Action action)
    {
        var button = new Button { Content = text, Padding = new Thickness(10, 6, 10, 6) };
        button.Click += (_, _) => action(); return button;
    }
    public async Task Initialize(string profileRoot, bool testing, bool deferNavigation = false)
    {
        // Two hosts sharing WebView2 processes would both write gain to the same
        // Windows audio sessions. Account windows reuse this environment in-process.
        var options = testing ? new CoreWebView2EnvironmentOptions("--autoplay-policy=no-user-gesture-required")
            : new CoreWebView2EnvironmentOptions();
        options.ExclusiveUserDataFolderAccess = true;
        Environment = await CoreWebView2Environment.CreateAsync(null, Path.Combine(profileRoot, name), options);
        await Browser.EnsureCoreWebView2Async(Environment);
        Browser.CoreWebView2.Settings.IsStatusBarEnabled = false;
        Browser.CoreWebView2.Settings.AreDevToolsEnabled = false;
        Browser.CoreWebView2.Settings.AreHostObjectsAllowed = false;
        Browser.CoreWebView2.Settings.IsWebMessageEnabled = false;
        ConfigureLocalAudioResources();
        Browser.CoreWebView2.IsDocumentPlayingAudioChanged += (_, _) => { if (Browser.CoreWebView2.IsDocumentPlayingAudio) AudioStarted?.Invoke(); };
        // Chromium must open an output stream before Windows exposes its session.
        Browser.CoreWebView2.IsMuted = false;
        Browser.CoreWebView2.NavigationStarting += (_, e) =>
        {
            if (!AllowEmbeddedNavigation(e.Uri)) { e.Cancel = true; return; }
            NavigationGeneration++; NavigationChanged?.Invoke();
            if (!IsWebAddress(e.Uri) && e.Uri != "about:blank" && !(loadingDemo && e.Uri.StartsWith("data:text/html", StringComparison.OrdinalIgnoreCase))) { e.Cancel = true; pageStatus.Text = "Only http and https addresses are supported."; }
            else pageStatus.Text = "Loading…";
        };
        Browser.CoreWebView2.SourceChanged += (_, _) =>
            address.Text = IsLocalAudioAddress(Browser.Source) ? "" : Browser.Source?.ToString() ?? "";
        Browser.CoreWebView2.NavigationCompleted += (_, e) =>
        {
            loadingDemo = false;
            if (e.WebErrorStatus == CoreWebView2WebErrorStatus.OperationCanceled) return;
            if (e.IsSuccess) DeckEqPageReady?.Invoke();
            if (e.IsSuccess && UpdateLocalAudioStatus()) return;
            pageStatus.Text = e.IsSuccess ? "Ready · choose a track, then press play" : $"Couldn't load this page: {e.WebErrorStatus}. Try Reload.";
        };
        Browser.CoreWebView2.NewWindowRequested += (_, e) =>
        {
            e.Handled = true;
            if (IsWebAddress(e.Uri) && AllowEmbeddedNavigation(e.Uri)) Navigate(e.Uri);
        };
        Browser.CoreWebView2.PermissionRequested += (_, e) => e.State = CoreWebView2PermissionState.Deny;
        Browser.CoreWebView2.DownloadStarting += (_, e) => { e.Cancel = true; pageStatus.Text = "Downloads are disabled in mixer decks."; };
        Browser.CoreWebView2.ProcessFailed += (_, _) =>
        {
            Ready = false;
            Summary.ShowTrack("", "");
            Summary.ShowTransport(null, null, null, null);
            ReleaseLocalAudio();
            pageStatus.Text = "Browser process stopped. Restart WindowMix to reconnect.";
            BrowserProcessFailed?.Invoke();
        };
        Ready = true;
        if (testing) ShowDemo(); else if (!deferNavigation) Navigate("https://music.youtube.com");
    }
    internal void SubmitSearch()
    {
        if (!Ready) return;
        var target = DeckAddress.Resolve(address.Text);
        if (target != null) Navigate(target);
        else pageStatus.Text = "Enter a song name or a valid web link.";
    }
    private bool AllowEmbeddedNavigation(string value)
    {
        if (!DeckAddress.IsGoogleSignIn(value)) return true;
        pageStatus.Text = "Google sign-in: use Settings > Mix signed-in tabs.";
        pageStatus.ToolTip = pageStatus.Text;
        return false;
    }
    public void SetPageZoom(double factor) => Browser.ZoomFactor = Math.Clamp(factor, .5, 1.5);
    private sealed class DeckWebView : WebView2CompositionControl
    {
        protected override void OnMouseWheel(MouseWheelEventArgs e)
        {
            // WebView2 forwards the wheel to Chromium and leaves the WPF event
            // unhandled. Consume it here so the layout does not scroll as well.
            base.OnMouseWheel(e);
            e.Handled = true;
        }
    }
    internal void ShowScrollDemo()
    {
        if (!Ready) return;
        loadingDemo = true;
        Browser.NavigateToString("""
            <!doctype html><meta charset="utf-8"><style>
            body{margin:0;background:#101622;color:#fff;font:20px Segoe UI,sans-serif}
            header{position:sticky;top:0;padding:16px;background:#1a6358;font-weight:bold}
            p{padding:10px 20px;margin:0}p:nth-child(odd){background:#233145}
            </style><header id="meter">Deck page scroll: 0</header><main></main>
            <script>
            for(let i=1;i<=60;i++){const p=document.createElement('p');p.textContent='Track '+i;document.querySelector('main').append(p)}
            addEventListener('scroll',()=>document.querySelector('#meter').textContent='Deck page scroll: '+Math.round(scrollY),{passive:true});
            </script>
            """);
    }
    private static bool IsWebAddress(string value) => Uri.TryCreate(value, UriKind.Absolute, out var u) && (u.Scheme == "https" || u.Scheme == "http");
    public void Navigate(string input)
    {
        if (!Ready) return;
        var value = input.Trim();
        if (!value.Contains("://")) value = "https://" + value;
        if (!IsWebAddress(value)) { pageStatus.Text = "Enter a valid http or https address."; return; }
        Browser.CoreWebView2.Navigate(value);
    }
    public void ShowDemo()
    {
        if (!Ready) return;
        loadingDemo = true;
        var frequency = name == "A" ? 220 : 330;
        var demoTempo = name == "A" ? 120 : 128;
        var silentEqFixture = System.Environment.GetCommandLineArgs().Contains("--eq-self-test", StringComparer.Ordinal)
            ? "window.playSilentEqFixture = () => rhythm(120, false, true);" : "";
        MarkDeckEqDemo();
        Browser.NavigateToString($$"""
        <!doctype html><html><meta charset="utf-8"><style>
        body{background:#101622;color:#e5eaf3;font:16px 'Segoe UI',sans-serif;padding:24px;line-height:1.6}h1{font-size:38px;letter-spacing:-1px;margin:12px 0}small{color:#97a9c5}button{background:#68dccd;border:0;border-radius:8px;padding:12px 16px;font:inherit;cursor:pointer;margin:0 6px 6px 0}p{max-width:380px}audio{display:block;width:100%;margin-top:12px}
        </style><small>WINDOW / MIX · SOUND CHECK</small><h1>Deck {{name}}</h1><p>A quiet {{frequency}} Hz tone for the crossfader, or a {{demoTempo}} BPM beat loop for tempo and speed controls.</p><button id="play" onclick="start()">Play test tone</button><button onclick="rhythm().catch(showError)">Play beat loop</button><button onclick="stop()">Pause</button><div id="rhythm-controls"></div><p id="status">Stopped</p>
        <script>
        {{DeckEqScript}}
        const art=document.createElement('canvas');art.width=256;art.height=256;const paint=art.getContext('2d');const colors=paint.createLinearGradient(0,0,256,256);colors.addColorStop(0,'{{(name == "A" ? "#68dccd" : "#b2a2ff")}}');colors.addColorStop(1,'#243346');paint.fillStyle=colors;paint.fillRect(0,0,256,256);paint.fillStyle='#101622';paint.font='bold 34px sans-serif';paint.fillText('DECK {{name}}',44,136);
        const artwork=[{src:art.toDataURL(),sizes:'256x256',type:'image/png'}];
        function setMetadata(title){navigator.mediaSession.metadata=new MediaMetadata({title,artist:'WindowMix',album:'Test signals',artwork})}
        function showError(error){document.querySelector('#status').textContent='Could not play: '+error.message}
        setMetadata('Deck {{name}} sound check');navigator.mediaSession.playbackState='paused';
        let ctx,osc,gain,rhythmUrl,rhythmTempo,rhythmLayered,rhythmSilent;
        async function start(){
          if(window.rhythmAudio){window.rhythmAudio.pause();window.rhythmAudio.remove()}
          if(!ctx){ctx=new AudioContext();osc=ctx.createOscillator();gain=ctx.createGain();osc.frequency.value={{frequency}};gain.gain.value=.035;osc.connect(gain);gain.connect(window.WindowMixDeckEq.input(ctx));osc.start()}
          await ctx.resume();setMetadata('Deck {{name}} sound check');navigator.mediaSession.playbackState='playing';document.querySelector('#status').textContent='Playing test tone';document.querySelector('#play').textContent='Pause tone';document.querySelector('#play').onclick=stop
        }
        async function stop(){
          if(window.rhythmAudio)window.rhythmAudio.pause();
          if(ctx)await ctx.suspend();
          navigator.mediaSession.playbackState='paused';document.querySelector('#status').textContent='Paused';document.querySelector('#play').textContent='Play test tone';document.querySelector('#play').onclick=start
        }
        async function rhythm(bpm={{demoTempo}},layered=false,silent=false){
          bpm=Number(bpm);if(!Number.isFinite(bpm)||bpm<40||bpm>240)throw new Error('Choose a tempo from 40 to 240 BPM');
          if(ctx)await ctx.suspend();
          if(!window.rhythmAudio){
            window.rhythmAudio=document.createElement('audio');window.rhythmAudio.controls=true;window.rhythmAudio.loop=true;
            window.rhythmAudio.addEventListener('play',()=>{setMetadata('Deck {{name}} / '+rhythmTempo+' BPM beat loop');navigator.mediaSession.playbackState='playing';document.querySelector('#status').textContent='Playing '+rhythmTempo+' BPM beat loop'});
            window.rhythmAudio.addEventListener('pause',()=>{navigator.mediaSession.playbackState='paused';document.querySelector('#status').textContent='Paused'})
          }
          const audio=window.rhythmAudio;
          if(rhythmTempo!==bpm || rhythmLayered!==layered || rhythmSilent!==silent){
            audio.pause();const rate=48000,beat=60/bpm,beats=Math.ceil(24/beat),frames=Math.round(beats*beat*rate);
            const buffer=new ArrayBuffer(44+frames*2),data=new DataView(buffer);
            function ascii(offset,value){for(let i=0;i<value.length;i++)data.setUint8(offset+i,value.charCodeAt(i))}
            ascii(0,'RIFF');data.setUint32(4,36+frames*2,true);ascii(8,'WAVE');ascii(12,'fmt ');data.setUint32(16,16,true);data.setUint16(20,1,true);data.setUint16(22,1,true);data.setUint32(24,rate,true);data.setUint32(28,rate*2,true);data.setUint16(32,2,true);data.setUint16(34,16,true);ascii(36,'data');data.setUint32(40,frames*2,true);
            for(let i=0;!silent&&i<frames;i++){
              const time=i/rate,t=time%beat;
              const kick=t<.12?.12*Math.exp(-t*40)*Math.sin(2*Math.PI*90*t):0;
              const off=(t+beat*.5)%beat;
              const hat=off<.035?.018*Math.exp(-off*115)*Math.sin(2*Math.PI*2180*off):0;
              const bass=.045*Math.sin(2*Math.PI*55*time)+.021*Math.sin(2*Math.PI*110*time);
              const sample=layered?.12*Math.tanh((kick*.77+bass+hat)/.09):kick;
              data.setInt16(44+i*2,Math.round(sample*32767),true)
            }
            if(rhythmUrl)URL.revokeObjectURL(rhythmUrl);rhythmUrl=URL.createObjectURL(new Blob([buffer],{type:'audio/wav'}));audio.src=rhythmUrl;rhythmTempo=bpm;rhythmLayered=layered;rhythmSilent=silent
          }
          document.querySelector('#rhythm-controls').appendChild(audio);
          document.querySelector('#play').textContent='Play test tone';document.querySelector('#play').onclick=start;
          void window.WindowMixDeckEq.connectMedia(audio);
          setMetadata('Deck {{name}} / '+bpm+' BPM beat loop');await audio.play();return bpm
        }
        {{silentEqFixture}}
        </script></html>
        """);
    }
    private bool disposed;
    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        Ready = false;
        try { Browser.Dispose(); }
        finally { ReleaseLocalAudio(); }
    }
}
