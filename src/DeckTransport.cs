using System.IO;
using System.Reflection;
using System.Text.Json;
namespace WindowMix;

public static class DeckTransport
{
    private static readonly string script = ReadScript();
    private static string ReadScript()
    {
        using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("WindowMix.deck-transport.js")!;
        using var reader = new StreamReader(stream); return reader.ReadToEnd();
    }
    public static async Task<TransportState> SendAsync(BrowserDeck deck, object command)
    {
        if (!deck.Ready) return new() { Reason = "Browser is not ready" };
        var generation = deck.NavigationGeneration;
        try
        {
            var json = await deck.Browser.ExecuteScriptAsync(script.Replace("/*WINDOWMIX_COMMAND*/{}", JsonSerializer.Serialize(command))).WaitAsync(TimeSpan.FromSeconds(5));
            if (generation != deck.NavigationGeneration) return new() { Reason = "Page changed" };
            return TransportState.Parse(json);
        }
        catch (Exception) { return new() { Reason = "Player unavailable; retry after loading" }; }
    }
}
