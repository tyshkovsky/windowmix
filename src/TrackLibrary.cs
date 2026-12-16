using System.IO;
using System.Text.Json;

namespace WindowMix;

internal sealed record LibraryTrack(Guid Id, string Path, string Title);
internal sealed record LibraryPlaylist(string Name, List<Guid> Order);

internal sealed class TrackLibrary
{
    private sealed record Catalog(int Version, List<LibraryTrack> Tracks, List<LibraryPlaylist> Playlists, Guid Revision = default);
    private readonly string file;
    private Catalog data;
    internal IReadOnlyList<LibraryPlaylist> Playlists => data.Playlists;

    internal TrackLibrary(string file)
    {
        this.file = file;
        try
        {
            using var stream = File.OpenRead(file);
            data = JsonSerializer.Deserialize<Catalog>(stream) ?? throw Invalid();
            Validate(data);
        }
        catch (FileNotFoundException) { data = new(1, [], []); }
        catch (DirectoryNotFoundException) { data = new(1, [], []); }
    }

    private static InvalidDataException Invalid() => new("Unrecognized track library. The saved file was left intact.");

    private static bool Supported(string path) => Path.IsPathFullyQualified(path) &&
        Path.GetPathRoot(path) is { Length: 3 } && Formats.Contains(Path.GetExtension(path), StringComparer.OrdinalIgnoreCase);

    // Keep aligned with BrowserDeck.LocalAudioMime until Deck exposes its supported formats.
    internal static readonly string[] Formats = [".wav", ".wave", ".mp3", ".flac", ".m4a", ".aac", ".ogg", ".oga", ".opus"];

    private static void Validate(Catalog catalog)
    {
        if (catalog.Version != 1 || catalog.Tracks == null || catalog.Playlists == null) throw Invalid();
        var ids = new HashSet<Guid>();
        var paths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var t in catalog.Tracks)
            if (t == null || t.Id == Guid.Empty || !ids.Add(t.Id) || string.IsNullOrWhiteSpace(t.Title) ||
                string.IsNullOrEmpty(t.Path) || !Supported(t.Path) || !paths.Add(Path.GetFullPath(t.Path))) throw Invalid();
        foreach (var p in catalog.Playlists)
            if (p == null || string.IsNullOrWhiteSpace(p.Name) || !names.Add(p.Name) || p.Order == null ||
                p.Order.Any(id => !ids.Contains(id)) || p.Order.Distinct().Count() != p.Order.Count) throw Invalid();
    }

    private void Save(Catalog next)
    {
        Validate(next);
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        // Serialize writers and reject an out-of-date window before replacing its snapshot.
        using var writer = new FileStream(file + ".lock", FileMode.OpenOrCreate, FileAccess.Write,
            FileShare.None, 1, FileOptions.DeleteOnClose);
        if (new TrackLibrary(file).data.Revision != data.Revision)
            throw new IOException("Library changed elsewhere. Close and reopen the library before editing.");
        next = next with { Revision = Guid.NewGuid() };
        var temp = file + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using (var stream = File.Create(temp)) JsonSerializer.Serialize(stream, next);
            File.Move(temp, file, overwrite: true);
            data = next;
        }
        finally { File.Delete(temp); }
    }

    internal static IEnumerable<string> FolderFiles(string folder)
    {
        if (!Path.IsPathFullyQualified(folder) || Path.GetPathRoot(folder) is not { Length: 3 } ||
            File.GetAttributes(folder).HasFlag(FileAttributes.ReparsePoint))
            throw new IOException("Choose a local folder without a shortcut or junction.");
        foreach (var file in Directory.EnumerateFiles(folder, "*", new EnumerationOptions {
            RecurseSubdirectories = false, IgnoreInaccessible = false,
            AttributesToSkip = FileAttributes.ReparsePoint | FileAttributes.System | FileAttributes.Hidden
        }).Where(Supported).Order(StringComparer.OrdinalIgnoreCase)) yield return file;
    }

    internal int Add(IEnumerable<string> files)
    {
        var known = data.Tracks.Select(t => t.Path).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var added = new List<LibraryTrack>();
        foreach (var path in files.Where(Supported).Select(Path.GetFullPath))
            if (known.Add(path) && File.Exists(path))
                added.Add(new(Guid.NewGuid(), path, Path.GetFileNameWithoutExtension(path)));
        if (added.Count > 0) Save(data with { Tracks = [.. data.Tracks, .. added] });
        return added.Count;
    }

    internal List<LibraryTrack> Search(LibraryPlaylist? list, string query)
    {
        IEnumerable<LibraryTrack> tracks = data.Tracks;
        if (list != null)
        {
            var index = tracks.ToDictionary(t => t.Id);
            tracks = list.Order.Select(id => index[id]);
        }
        query = query.Trim();
        return tracks.Where(t => t.Title.Contains(query, StringComparison.OrdinalIgnoreCase) ||
            Path.GetFileName(t.Path).Contains(query, StringComparison.OrdinalIgnoreCase)).ToList();
    }

    internal void Update(LibraryTrack track, string title, string path)
    {
        if (string.IsNullOrWhiteSpace(title)) throw new ArgumentException("Enter a track title.");
        if (path != track.Path)
        {
            if (!Supported(path) || !File.Exists(path)) throw new IOException("Choose an available local audio file.");
            path = Path.GetFullPath(path);
            if (data.Tracks.Any(t => t.Id != track.Id && StringComparer.OrdinalIgnoreCase.Equals(t.Path, path)))
                throw new ArgumentException("That file already belongs to another track.");
        }
        var replacement = track with { Title = title.Trim(), Path = path };
        Save(data with { Tracks = data.Tracks.Select(t => t.Id == track.Id ? replacement : t).ToList() });
    }

    internal void Forget(Guid id) => Save(data with {
        Tracks = data.Tracks.Where(t => t.Id != id).ToList(),
        Playlists = data.Playlists.Select(p => p with { Order = p.Order.Where(i => i != id).ToList() }).ToList()
    });

    internal void Create(string name)
    {
        name = name.Trim();
        if (name.Length == 0 || data.Playlists.Any(p => StringComparer.OrdinalIgnoreCase.Equals(p.Name, name)))
            throw new ArgumentException("Enter a unique playlist name.");
        Save(data with { Playlists = [.. data.Playlists, new(name, [])] });
    }

    internal void Delete(LibraryPlaylist list) =>
        Save(data with { Playlists = data.Playlists.Where(p => p != list).ToList() });

    // A null offset appends, zero removes, and +/-1 moves within the complete playlist.
    internal void Edit(LibraryPlaylist list, Guid id, int? offset)
    {
        var order = list.Order.ToList();
        var index = order.IndexOf(id);
        if (offset == null)
        {
            if (index >= 0) throw new ArgumentException("Already on this playlist.");
            order.Add(id);
        }
        else
        {
            if (index < 0 || index + offset.Value < 0 || index + offset.Value >= order.Count) return;
            order.RemoveAt(index);
            if (offset != 0) order.Insert(index + offset.Value, id);
        }
        Save(data with { Playlists = data.Playlists.Select(p => p == list ? p with { Order = order } : p).ToList() });
    }
}
