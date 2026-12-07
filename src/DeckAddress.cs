namespace WindowMix;

internal static class DeckAddress
{
    internal static string? Resolve(string input)
    {
        var text = input.Trim();
        if (text.Length == 0) return null;
        if (text.Contains("://", StringComparison.Ordinal) || text.StartsWith("https:", StringComparison.OrdinalIgnoreCase)
            || text.StartsWith("http:", StringComparison.OrdinalIgnoreCase))
            return WebUri(text)?.AbsoluteUri;
        if (!text.Any(char.IsWhiteSpace) && WebUri("https://" + text) is { } host
            && (host.Host.Contains('.') || host.IsLoopback || host.HostNameType is UriHostNameType.IPv4 or UriHostNameType.IPv6))
            return host.AbsoluteUri;
        return "https://music.youtube.com/search?q=" + Uri.EscapeDataString(text);
    }

    private static Uri? WebUri(string text) => Uri.TryCreate(text, UriKind.Absolute, out var uri)
        && uri.Scheme is "http" or "https" && uri.Host.Length > 0 && uri.UserInfo.Length == 0 ? uri : null;

    internal static bool IsGoogleSignIn(string text) =>
        WebUri(text)?.IdnHost.Equals("accounts.google.com", StringComparison.OrdinalIgnoreCase) == true;
}