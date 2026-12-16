using System.IO;
using System.Reflection;
using System.Text.Json;
namespace WindowMix;
public sealed record NowPlayingSnapshot
{
    public string Title { get; init; } = "";
    public string Artist { get; init; } = "";
    public string Album { get; init; } = "";
    public string Artwork { get; init; } = "";
    public bool Playing { get; init; }
    public string Source { get; init; } = "none";
    public static NowPlayingSnapshot Empty { get; } = new();
}
public static class NowPlayingProbe
{
    public static string Script { get; } = ReadScript();
    private static string ReadScript()
    {
        using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("WindowMix.now-playing.js")
            ?? throw new InvalidOperationException("The now-playing probe is missing.");
        using var reader = new StreamReader(stream); return reader.ReadToEnd();
    }
    public static NowPlayingSnapshot Parse(string json) =>
        JsonSerializer.Deserialize<NowPlayingSnapshot>(json, new JsonSerializerOptions { PropertyNameCaseInsensitive = true }) ?? NowPlayingSnapshot.Empty;
}
