using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
namespace WindowMix;

public partial class MainWindow
{
    private readonly LayoutBoard board = new();
    private readonly Slider Crossfader = new() { Minimum = 0, Maximum = 1, Value = 0, SmallChange = .01, LargeChange = .1 };
    private readonly Slider Master = new() { Minimum = 0, Maximum = 1, Value = .8 };
    private readonly CheckBox Linear = new() { Content = "Linear fade", Foreground = Brushes.White };
    private readonly Button FadeButton = new() { Content = "Auto fade - 5s" };
    private readonly TextBlock MasterLabel = new();
    private bool updatingInspector;
    private string? layoutLoadError;
    private readonly string layoutPath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "WindowMix", "layout.json");
    private sealed record SavedLayout(int Version, bool Snap, Dictionary<string, LayoutRect> Controls);
    private void BuildLayout()
    {
        LayoutHost.Content = board;
        AddDeck(a, "A", 0); AddDeck(b, "B", 680); board.Add("record-a", "Deck A record", recordA, new(440,128,220,356),160,200); board.Add("record-b", "Deck B record", recordB, new(1120,128,220,356),160,200);
        board.Add("level-a", "Deck A level", a.Trim, new(0, 500, 320, 100));
        board.Add("mute-a", "Deck A mute", a.Muted, new(336, 500, 144, 100));
        board.Add("master", "Master output", Master, new(496, 500, 352, 100));
        board.Add("mute-b", "Deck B mute", b.Muted, new(864, 500, 144, 100));
        board.Add("level-b", "Deck B level", b.Trim, new(1024, 500, 316, 100));
        board.Add("crossfader", "Crossfader: A (left) / B (right)", Crossfader, new(0, 616, 760, 132), 160, 64);
        AddButton("cut-a", "Switch to A", "A", CutA, new(776, 616, 128, 60));
        AddButton("center", "Blend both decks", "Center", Center, new(920, 616, 128, 60));
        AddButton("cut-b", "Switch to B", "B", CutB, new(1064, 616, 128, 60));
        AddButton("midi", "Hardware setup", "MIDI", OpenMidi, new(1208, 616, 132, 60));
        FadeButton.Click += AutoFade;
        board.Add("auto-fade", "Automatic transition", FadeButton, new(776, 692, 272, 64));
        board.Add("curve", "Fade curve: equal-power by default", Linear, new(1064, 692, 276, 64));
        BuildTempoControls();
        LoadLayout();
        LayoutSelection.ItemsSource = board.Tiles;
        board.Changed += SyncInspector;
    }
    private void ShowTempoControls(object sender, RoutedEventArgs e)
    {
        if (board.Tiles.FirstOrDefault(tile => tile.Id == "speed-a") is { } tile)
        {
            tile.BringIntoView();
            LayoutScroll.ScrollToVerticalOffset(Math.Max(0,tile.Rectangle.Y-12));
        }
    }
    private void AddDeck(BrowserDeck deck, string id, double x)
    {
        var key = id.ToLowerInvariant();
        board.Add(key+"-back", id+" back", deck.Back, new(x,0,56,56), 48);
        board.Add(key+"-reload", id+" reload", deck.ReloadButton, new(x+64,0,80,56), 64);
        board.Add(key+"-address", id+" web link or song", deck.Address, new(x+152,0,420,56), 160);
        board.Add(key+"-go", id+" navigate", deck.Go, new(x+580,0,80,56), 56);
        board.Add(key+"-music", id+" music shortcut", deck.Music, new(x,64,212,56), 120);
        board.Add(key+"-youtube", id+" video shortcut", deck.Youtube, new(x+224,64,212,56), 100);
        board.Add(key+"-tone", id+" sound check", deck.Tone, new(x+448,64,212,56), 100);
        board.Add(key+"-browser", "Deck "+id+" browser", deck, new(x,128,424,356), 280, 180);
    }
    private void AddButton(string id, string title, string text, RoutedEventHandler action, LayoutRect rect)
    {
        var button = new Button { Content = text }; button.Click += action; board.Add(id,title,button,rect);
    }
    private void ToggleLayout(object sender, RoutedEventArgs e)
    {
        var editing = !board.Editing;
        // WebView2 owns a native window, so hide its pixels while positioning controls.
        // The same live browser instance and audio session are retained.
        a.Browser.Visibility = b.Browser.Visibility = editing ? Visibility.Hidden : Visibility.Visible;
        a.LayoutPlaceholder.Visibility = b.LayoutPlaceholder.Visibility = editing ? Visibility.Visible : Visibility.Collapsed;
        board.SetEditing(editing);
        LayoutInspector.Visibility = editing ? Visibility.Visible : Visibility.Collapsed;
        EditLayoutButton.Content = editing ? "Lock layout" : "Edit layout";
        EditLayoutMenuItem.Header = editing ? "_Lock layout" : "_Edit layout";
        if (!editing) SaveLayout();
        else Status.Text = "Mixer tiles are locked while editing. MIDI remains active.";
    }
    private void SelectLayoutControl(object sender, SelectionChangedEventArgs e)
    {
        if (!updatingInspector && LayoutSelection.SelectedItem is LayoutTile tile)
        {
            board.Select(tile); tile.BringIntoView();
        }
    }
    private void SyncInspector()
    {
        if (board.Selected == null) return;
        updatingInspector = true;
        LayoutSelection.SelectedItem = board.Selected;
        var rect = board.Selected.Rectangle;
        LayoutX.Text = rect.X.ToString("0.#"); LayoutY.Text = rect.Y.ToString("0.#");
        LayoutWidth.Text = rect.Width.ToString("0.#"); LayoutHeight.Text = rect.Height.ToString("0.#");
        updatingInspector = false;
    }
    private void ApplyLayoutValues(object sender, RoutedEventArgs e)
    {
        if (board.Selected == null) return;
        if (!double.TryParse(LayoutX.Text, out var x) || !double.TryParse(LayoutY.Text, out var y)
            || !double.TryParse(LayoutWidth.Text, out var width) || !double.TryParse(LayoutHeight.Text, out var height)
            || !new[] { x,y,width,height }.All(double.IsFinite))
        { Status.Text = "Enter finite numbers for position and size."; return; }
        board.Selected.Place(new(x,y,width,height,board.Selected.Rectangle.Z), board.Snap);
        board.Selected.BringIntoView();
    }
    private void BringLayoutFront(object sender, RoutedEventArgs e)
    {
        if (board.Selected is { } tile) tile.Place(tile.Rectangle with { Z = Math.Min(10000, board.Tiles.Max(t => t.Rectangle.Z) + 1) }, false);
    }
    private void UpdateSnap(object sender, RoutedEventArgs e) => board.Snap = SnapLayout.IsChecked == true;
    private void ResetLayout(object sender, RoutedEventArgs e) { board.Reset(); SaveLayout(); }
    private void SaveLayoutClick(object sender, RoutedEventArgs e) => SaveLayout();
    private void SaveLayout()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(layoutPath)!);
            File.WriteAllText(layoutPath+".tmp", JsonSerializer.Serialize(new SavedLayout(1,board.Snap,board.Snapshot()), new JsonSerializerOptions { WriteIndented = true }));
            File.Move(layoutPath+".tmp", layoutPath, true);
            Status.Text = "Layout saved. Your audio controls and MIDI mappings are unchanged.";
        }
        catch (Exception ex) { Status.Text = "Could not save layout: "+ex.Message; }
    }
    private void LoadLayout()
    {
        if (!File.Exists(layoutPath)) return;
        try
        {
            var saved = JsonSerializer.Deserialize<SavedLayout>(File.ReadAllText(layoutPath));
            if (saved?.Version != 1) throw new InvalidDataException("Unsupported layout version.");
            board.Restore(saved.Controls); board.Snap = saved.Snap; SnapLayout.IsChecked = board.Snap;
        }
        catch (Exception ex) { layoutLoadError = "Using default layout: "+ex.Message; }
    }
}
