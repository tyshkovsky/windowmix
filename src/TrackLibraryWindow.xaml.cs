using System.IO;
using System.Text.Json;
using System.Windows;
using Microsoft.Win32;

namespace WindowMix;

internal sealed class LibraryDeckAdapter(BrowserDeck a, BrowserDeck b)
{
    internal string Load(LibraryTrack track, bool deckB)
    {
        if (!File.Exists(track.Path)) return "File unavailable. Choose Relink to locate it.";
        var deck = deckB ? b : a;
        return deck.TryOpenLocalAudio(track.Path)
            ? $"Loading {track.Title} on deck {(deckB ? "B" : "A")}. Check the deck for decode status."
            : deck.LocalAudioStatus;
    }
}

public partial class TrackLibraryWindow : Window
{
    private readonly TrackLibrary library;
    private readonly LibraryDeckAdapter decks;
    private LibraryPlaylist? Current => Lists.SelectedItem as LibraryPlaylist;
    private LibraryTrack? Selected => Tracks.SelectedItem as LibraryTrack;
    private bool refreshing;

    internal static void Open(Window owner, BrowserDeck a, BrowserDeck b, string folder)
    {
        if (owner.OwnedWindows.OfType<TrackLibraryWindow>().FirstOrDefault() is { } existing)
        {
            if (existing.WindowState == WindowState.Minimized) existing.WindowState = WindowState.Normal;
            existing.Activate();
            return;
        }
        try
        {
            var library = new TrackLibrary(Path.Combine(folder, "tracks.local.json"));
            var window = new TrackLibraryWindow(library, new(a, b)) { Owner = owner };
            if (owner.Opacity == 0)
            {
                window.ShowActivated = false;
                window.ShowInTaskbar = false;
                window.Opacity = 0;
            }
            window.Show();
        }
        catch (Exception ex) when (Expected(ex))
        {
            MessageBox.Show(owner, ex.Message, "Cannot open track library");
        }
    }

    private static bool Expected(Exception ex) => ex is IOException or InvalidDataException or
        UnauthorizedAccessException or ArgumentException or JsonException or NotSupportedException;

    internal TrackLibraryWindow(TrackLibrary library, LibraryDeckAdapter decks)
    {
        this.library = library;
        this.decks = decks;
        InitializeComponent();
        Lists.SelectionChanged += (_, _) => { if (!refreshing) ShowList(Current); };
        Query.TextChanged += (_, _) => { if (!refreshing) RefreshTracks(Selected?.Id); };
        Tracks.SelectionChanged += (_, _) => Selection();
        Target.SelectionChanged += (_, _) => UpdateAppend();
        ShowList(null);
        if (Tracks.Items.Count == 0) Status.Text = "Add files or a folder to begin. Folder imports skip subfolders. Audio stays in place.";
    }

    private void ShowList(LibraryPlaylist? list, string query = "", Guid? selectedId = null)
    {
        refreshing = true;
        var destination = (Target.SelectedItem as LibraryPlaylist)?.Name;
        Lists.ItemsSource = Target.ItemsSource = library.Playlists;
        Lists.SelectedItem = library.Playlists.FirstOrDefault(p => p.Name == list?.Name);
        Target.SelectedItem = library.Playlists.FirstOrDefault(p => p.Name == destination) ?? library.Playlists.FirstOrDefault();
        Query.Text = query;
        refreshing = false;
        RefreshTracks(selectedId);
    }

    private void RefreshTracks(Guid? id)
    {
        var rows = library.Search(Current, Query.Text);
        Heading.Text = $"{Current?.Name ?? "All tracks"}  ·  {rows.Count}";
        DeleteList.IsEnabled = Current != null;
        Tracks.ItemsSource = rows;
        Tracks.SelectedItem = rows.FirstOrDefault(t => t.Id == id);
        if (Tracks.SelectedItem != null) Tracks.ScrollIntoView(Tracks.SelectedItem);
        Selection();
    }

    private void UpdateAppend() => Append.IsEnabled = Selected != null && Target.SelectedItem != null;

    private void Selection()
    {
        TrackTitle.Text = Selected?.Title ?? "";
        LoadA.IsEnabled = LoadB.IsEnabled = Remove.IsEnabled = Relink.IsEnabled =
            TrackTitle.IsEnabled = Rename.IsEnabled = Selected != null;
        var move = Current != null && Selected != null && string.IsNullOrWhiteSpace(Query.Text);
        Up.IsEnabled = move && Tracks.SelectedIndex > 0;
        Down.IsEnabled = move && Tracks.SelectedIndex < Tracks.Items.Count - 1;
        UpdateAppend();
        Status.Text = Current != null && !string.IsNullOrWhiteSpace(Query.Text)
            ? "Clear search to reorder the playlist." : "";
    }

    private void Change(Action action, string message, bool all = false)
    {
        var id = Selected?.Id;
        var list = Current;
        var query = Query.Text;
        try
        {
            action();
            ShowList(all ? null : list, all ? "" : query, id);
            Status.Text = message;
        }
        catch (Exception ex) when (Expected(ex)) { Status.Text = ex.Message; }
    }

    private static OpenFileDialog Picker(bool multiple) => new() {
        Multiselect = multiple, CheckFileExists = true,
        Filter = "Local audio|" + string.Join(";", TrackLibrary.Formats.Select(f => "*" + f))
    };

    private async Task Import(IEnumerable<string> paths)
    {
        IsEnabled = false;
        Status.Text = "Adding local files…";
        try
        {
            var count = await Task.Run(() => library.Add(paths));
            ShowList(null);
            Status.Text = $"Added {count} new tracks. Duplicates and unavailable or unsupported files were skipped.";
        }
        catch (Exception ex) when (Expected(ex)) { Status.Text = ex.Message; }
        finally { IsEnabled = true; }
    }

    private async void AddFiles(object sender, RoutedEventArgs e)
    {
        var dialog = Picker(true);
        if (dialog.ShowDialog(this) == true) await Import(dialog.FileNames);
    }

    private async void AddFolder(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFolderDialog { Title = "Add audio files from this folder only" };
        if (dialog.ShowDialog(this) == true) await Import(TrackLibrary.FolderFiles(dialog.FolderName));
    }

    private void AllTracks(object sender, RoutedEventArgs e) => ShowList(null);

    private void CreateList(object sender, RoutedEventArgs e)
    {
        var before = library.Playlists.Count;
        Change(() => library.Create(ListName.Text), "Select a track and choose Add to playlist.");
        if (library.Playlists.Count > before)
        {
            Target.SelectedItem = library.Playlists.Last();
            ListName.Clear();
        }
    }

    private void DeletePlaylist(object sender, RoutedEventArgs e)
    {
        if (Current is { } p && MessageBox.Show(this, $"Delete playlist “{p.Name}”? Tracks will stay in the library.",
            "Track Library", MessageBoxButton.YesNo) == MessageBoxResult.Yes)
            Change(() => library.Delete(p), "Playlist deleted.", true);
    }

    private void RemoveTrack(object sender, RoutedEventArgs e)
    {
        if (Selected is not { } track) return;
        if (Current is { } list) Change(() => library.Edit(list, track.Id, 0), "Removed from playlist.");
        else if (MessageBox.Show(this, $"Remove “{track.Title}” from the library and all playlists? The file will stay on disk.",
            "Track Library", MessageBoxButton.YesNo) == MessageBoxResult.Yes)
            Change(() => library.Forget(track.Id), "Removed from library.");
    }

    private void AppendTrack(object sender, RoutedEventArgs e)
    {
        if (Target.SelectedItem is LibraryPlaylist p && Selected is { } t)
            Change(() => library.Edit(p, t.Id, null), $"Added to {p.Name}.");
    }

    private void MoveUp(object sender, RoutedEventArgs e) => Change(() => library.Edit(Current!, Selected!.Id, -1), "Moved up.");
    private void MoveDown(object sender, RoutedEventArgs e) => Change(() => library.Edit(Current!, Selected!.Id, 1), "Moved down.");
    private void OnLoadA(object sender, RoutedEventArgs e) => Status.Text = decks.Load(Selected!, false);
    private void OnLoadB(object sender, RoutedEventArgs e) => Status.Text = decks.Load(Selected!, true);

    private void SaveTitle(object sender, RoutedEventArgs e) =>
        Change(() => library.Update(Selected!, TrackTitle.Text, Selected!.Path), "Library title saved.");

    private void RelinkTrack(object sender, RoutedEventArgs e)
    {
        var dialog = Picker(false);
        if (Selected is { } track && dialog.ShowDialog(this) == true)
            Change(() => library.Update(track, track.Title, dialog.FileName), "Relinked across all playlists.");
    }
}
