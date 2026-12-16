using System.IO;
using System.Runtime.InteropServices;
using System.Text.Json;

namespace WindowMix;

internal readonly record struct StereoLevel(double L,double R);

public sealed partial class BrowserDeck
{
    private static readonly Lazy<string> DeckEqResource = new(() =>
    {
        using var stream = typeof(BrowserDeck).Assembly.GetManifestResourceStream("WindowMix.deck-eq.js")
            ?? throw new InvalidOperationException("The deck equalizer script is missing.");
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    });
    internal async Task<StereoLevel?> ReadEqLevels()
    {
        if (!Ready || Browser.Source is not { IsAbsoluteUri:true } source ||
            !(IsLocalAudioPage(source) || NavigationGeneration==deckEqDemoGeneration && source.Scheme is "about" or "data")) return null;
        var expected=JsonSerializer.Serialize(source.AbsoluteUri);
        var json=await Browser.ExecuteScriptAsync($"location.href === {expected} ? window.WindowMixDeckEq?.levels() : null");
        if (JsonSerializer.Deserialize<double[]>(json) is [var l,var r] && double.IsFinite(l) && double.IsFinite(r))
            return new(l,r);
        return null;
    }

    private long deckEqDemoGeneration = -1;

    internal static string DeckEqScript => DeckEqResource.Value;

    internal void MarkDeckEqDemo() => deckEqDemoGeneration = NavigationGeneration + 1;

    internal async Task<bool> ApplyDeckEqAsync(double lowDb, double midDb, double highDb)
    {
        if (!Ready || Browser.Source is not { IsAbsoluteUri: true } source ||
            !(IsLocalAudioPage(source) || NavigationGeneration == deckEqDemoGeneration && source.Scheme is "about" or "data") ||
            !double.IsFinite(lowDb) || !double.IsFinite(midDb) || !double.IsFinite(highDb)) return false;

        var navigation = NavigationGeneration;
        var expected = JsonSerializer.Serialize(source.AbsoluteUri);
        var values = FormattableString.Invariant($"{Math.Clamp(lowDb, -12, 12)},{Math.Clamp(midDb, -12, 12)},{Math.Clamp(highDb, -12, 12)}");
        try
        {
            // Check the document again inside Chromium in case a navigation started
            // while this asynchronous command was crossing the process boundary.
            var result = await Browser.ExecuteScriptAsync(
                $"location.href === {expected} && window.WindowMixDeckEq?.setGains({values}) === true");
            return navigation == NavigationGeneration && result == "true";
        }
        catch (Exception ex) when (ex is InvalidOperationException or COMException)
        {
            return false;
        }
    }
}
