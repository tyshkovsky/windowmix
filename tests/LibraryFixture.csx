using System.IO;
using System.Windows;
using System.Windows.Controls;

namespace WindowMix;

// Compiled only by Library.targets. No mixer initialization, audio device or normal profile.
internal sealed class LibraryFixture : App
{
    [STAThread]
    public static new int Main()
    {
        var app = new LibraryFixture();
        app.InitializeComponent();
        return app.Run();
    }

    protected override async void OnStartup(StartupEventArgs e)
    {
        ShutdownMode = ShutdownMode.OnExplicitShutdown;
        var report = Path.Combine(AppContext.BaseDirectory, "library-report.log");
        try
        {
            MixerAppearance.Apply(MixerTheme.Classic);
            await Check();
            File.WriteAllText(report, "PASS library, playlist, relink, paused A/B");
            Shutdown(0);
        }
        catch (Exception ex) { File.WriteAllText(report, ex.ToString()); Shutdown(1); }
    }

    private static void Require(bool ok, string step)
    {
        if (!ok) throw new InvalidOperationException(step);
    }

    private static void Click(Button b)
    {
        Require(b.IsEnabled, b.Name);
        b.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
    }

    private static async Task Check()
    {
        var root = Directory.CreateDirectory(Path.Combine(AppContext.BaseDirectory, "fixtures", Guid.NewGuid().ToString("N"))).FullName;
        var folder = Directory.CreateDirectory(Path.Combine(root, "songs")).FullName;
        var file = Path.Combine(root, "tracks.local.json");
        var first = Path.Combine(folder, "A silence.wav");
        var second = Path.Combine(folder, "B silêncio.wav");
        var moved = Path.Combine(root, "C relocated.wav");
        var wave = new SampleWave(new byte[44100 * 4]);
        wave.WriteWav(first, wave.FullRange, overwrite: false);
        File.Copy(first, second);
        File.Copy(first, Path.Combine(Directory.CreateDirectory(Path.Combine(folder, "nested")).FullName, "skip.wav"));
        File.WriteAllText(Path.Combine(folder, "skip.txt"), "");
        var db = new TrackLibrary(file);
        Require(db.Add([first, first]) == 1 && db.Add(TrackLibrary.FolderFiles(folder)) == 1, "folder scope and duplicates");
        var tracks = db.Search(null, "");
        var stale = new TrackLibrary(file);
        db.Create("Set one");
        try { stale.Create("Stale"); throw new Exception("stale writer"); }
        catch (IOException ex) when (ex.Message.Contains("changed elsewhere")) { }
        db.Create("Set two");
        foreach (var t in tracks) db.Edit(db.Playlists[0], t.Id, null);
        db.Edit(db.Playlists[1], tracks[0].Id, null);
        db.Update(tracks[0], "Intro", first);
        Require(db.Search(null, "INTRO").Single() == db.Search(null, "A silence.WAV").Single(), "search");
        using var a = new BrowserDeck("A", "#68DCCD");
        using var b = new BrowserDeck("B", "#B2A2FF");
        var window = new TrackLibraryWindow(db, new(a, b)) { ShowActivated = false, ShowInTaskbar = false, Opacity = 0 };
        window.Lists.SelectedIndex = 0;
        window.Tracks.SelectedIndex = 1;
        Click(window.Up);
        var reopened = new TrackLibrary(file);
        Require(reopened.Search(reopened.Playlists[0], "")[0].Id == tracks[1].Id, "restart order");
        Click(window.Down);
        window.Query.Text = "Intro";
        window.Tracks.SelectedIndex = 0;
        Require(!window.Down.IsEnabled, "filtered move");
        File.Move(first, moved);
        Click(window.LoadA);
        Require(window.Status.Text.Contains("Relink"), "missing file");
        db.Update(db.Search(null, "Intro").Single(), "Intro", moved);
        db = new TrackLibrary(file);
        Require(db.Playlists.All(p => db.Search(p, "Intro").Single().Path == moved), "relink persisted");
        File.WriteAllText(Path.Combine(root, "corrupt.json"), "{}");
        try { _ = new TrackLibrary(Path.Combine(root, "corrupt.json")); throw new Exception("bad schema"); }
        catch (InvalidDataException) { }
        var grid = new Grid();
        grid.Children.Add(a);
        grid.Children.Add(b);
        var host = new Window { Content = grid, ShowActivated = false, ShowInTaskbar = false, Opacity = 0,
            WindowStyle = WindowStyle.None, Left = -30000, Top = -30000, Width = 800, Height = 500 };
        host.Show();
        foreach (var deck in new[] { a, b })
        {
            await deck.Initialize(root, testing: false, deferNavigation: true).WaitAsync(TimeSpan.FromSeconds(25));
            deck.Browser.CoreWebView2.IsMuted = true;
        }
        window.Query.Clear();
        window.Tracks.SelectedIndex = 0;
        Click(window.LoadA);
        window.Tracks.SelectedIndex = 1;
        Click(window.LoadB);
        for (int i = 0; i < 150 && !(a.LocalAudioStatus.Contains("ready") && b.LocalAudioStatus.Contains("ready")); i++)
            await Task.Delay(100);
        foreach (var (deck, name) in new[] { (a, "C relocated.wav"), (b, "B silêncio.wav") })
        {
            var result = await deck.Browser.ExecuteScriptAsync(
                $"document.querySelector('audio').paused && document.querySelector('audio').duration === 1 && document.querySelector('h1').textContent === '{name}'");
            Require(result == "true", name + " " + deck.LocalAudioStatus + " " + window.Status.Text);
        }
        host.Close();
        window.Close();
    }
}
