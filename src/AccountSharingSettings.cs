using System.Text.Json;

namespace WindowMix;

// Only service descriptions are persisted. Browser cookies stay in WebView2 profiles.
public sealed record AccountService(string Id, string Name, string Url)
{
    public static AccountService YouTube { get; } = new("youtube", "YouTube / YouTube Music", "https://music.youtube.com");
    public static AccountService Deezer { get; } = new("deezer", "Deezer", "https://www.deezer.com");
    public static AccountService Custom(string url)
    {
        if (string.IsNullOrWhiteSpace(url) || !Uri.TryCreate(url.Trim(), UriKind.Absolute, out var uri) || uri.Scheme != "https" ||
            !string.IsNullOrEmpty(uri.UserInfo) || uri.HostNameType != UriHostNameType.Dns || !uri.IdnHost.Contains('.'))
            throw new ArgumentException("Enter a full HTTPS address for the platform, for example https://www.example.com.");
        // Store only its origin: query strings or paths can contain sign-in tokens.
        return new AccountService("custom", uri.IdnHost, uri.GetLeftPart(UriPartial.Authority) + "/");
    }
    public bool IncludesCookieDomain(string domain)
    {
        var host = domain.TrimStart('.').ToLowerInvariant();
        static bool Within(string host, string root) => host == root || host.EndsWith("." + root, StringComparison.Ordinal);
        return Id switch
        {
            "youtube" => Within(host, "youtube.com") || Within(host, "google.com"),
            "deezer" => Within(host, "deezer.com"),
            // An arbitrary origin has no known registrable domain; never expand its scope.
            "custom" => host == new Uri(Url).IdnHost.ToLowerInvariant(),
            _ => false
        };
    }
    public string ScopeDescription => Id switch
    {
        "youtube" => "youtube.com and google.com (including their subdomains)",
        "deezer" => "deezer.com (including its subdomains)",
        _ => new Uri(Url).IdnHost + " only; other login domains are not copied"
    };
    public override string ToString() => Name;
}

public static class AccountSharingSettings
{
    private sealed record SavedService(string Id, string Url);
    private sealed record Settings(int Version, SavedService[] Services);
    public static string Serialize(IEnumerable<AccountService> services) => JsonSerializer.Serialize(
        new Settings(1, services.Select(s => new SavedService(s.Id, s.Id == "custom" ? AccountService.Custom(s.Url).Url : "")).ToArray()),
        new JsonSerializerOptions { WriteIndented = true });

    public static IReadOnlyList<AccountService> Parse(string json)
    {
        var settings = JsonSerializer.Deserialize<Settings>(json) ?? throw new FormatException("Missing shared account settings.");
        if (settings.Version != 1 || settings.Services == null || settings.Services.Length > 30)
            throw new FormatException("Unsupported shared account settings.");
        var services = new List<AccountService>();
        foreach (var item in settings.Services)
        {
            if (item == null) throw new FormatException("Missing account service.");
            var service = item.Id switch
            {
                "youtube" => AccountService.YouTube,
                "deezer" => AccountService.Deezer,
                "custom" => AccountService.Custom(item.Url),
                _ => throw new FormatException("Unknown account service.")
            };
            if (!services.Any(s => s.Id == service.Id && s.Url == service.Url)) services.Add(service);
        }
        return services;
    }
    // Domain is intentionally not normalized: host cookies and domain cookies differ.
    public static (string Name, string Domain, string Path) CookieIdentity(string name, string domain, string path) => (name, domain, path);
}
