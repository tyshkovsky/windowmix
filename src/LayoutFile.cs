using System.IO;
using System.Text.Json;

namespace WindowMix;

internal sealed record LayoutFile(int Version, bool Snap, Dictionary<string, LayoutRect> Controls)
{
    internal const int CurrentVersion = 1;
    internal const int MaximumSize = 256 * 1024;
    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        MaxDepth = 12,
        RespectRequiredConstructorParameters = true
    };

    internal static LayoutFile Read(string path)
    {
        using var input = File.OpenRead(path);
        if (input.Length > MaximumSize)
            throw new InvalidDataException("This layout file is too large.");

        var layout = JsonSerializer.Deserialize<LayoutFile>(input, Options);
        if (layout?.Version != CurrentVersion)
            throw new InvalidDataException("Unsupported layout version.");
        if (layout.Controls is not { Count: > 0 } || layout.Controls.Values.Any(rect => rect is null))
            throw new InvalidDataException("This layout file does not contain valid controls.");
        return layout;
    }

    internal void Write(string path)
    {
        var directory = Path.GetDirectoryName(Path.GetFullPath(path))!;
        Directory.CreateDirectory(directory);
        var temporary = Path.Combine(directory, $".windowmix-{Guid.NewGuid():N}.tmp");
        var temporaryCreated = false;
        try
        {
            using (var output = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write))
            {
                temporaryCreated = true;
                JsonSerializer.Serialize(output, this, Options);
            }
            File.Move(temporary, path, overwrite: true);
        }
        finally
        {
            if (temporaryCreated)
            {
                try { File.Delete(temporary); }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
        }
    }
}
