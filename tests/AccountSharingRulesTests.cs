using WindowMix;

internal static class AccountSharingRulesTests
{
    public static void Run()
    {
        var count = 0;
        void Check(bool success, string name) { if (!success) throw new Exception(name); count++; }
        void Invalid(string json)
        {
            try { AccountSharingSettings.Parse(json); }
            catch (Exception ex) when (ex is FormatException or ArgumentException or System.Text.Json.JsonException) { count++; return; }
            throw new Exception("Invalid sharing settings accepted.");
        }
        var youtube = AccountService.YouTube;
        Check(youtube.IncludesCookieDomain(".youtube.com"), "YouTube domain cookies");
        Check(youtube.IncludesCookieDomain("accounts.google.com"), "Google sign-in cookies");
        Check(youtube.IncludesCookieDomain("MUSIC.YOUTUBE.COM"), "Domain case normalization");
        Check(!youtube.IncludesCookieDomain("fakeyoutube.com"), "Suffix boundary");
        Check(!youtube.IncludesCookieDomain("youtube.com.evil.example"), "Suffix spoof");
        Check(!youtube.IncludesCookieDomain("deezer.com"), "Provider isolation");
        Check(AccountService.Deezer.IncludesCookieDomain(".deezer.com"), "Deezer scope");
        Check(!AccountService.Deezer.IncludesCookieDomain("google.com"), "Deezer excludes identity provider");
        var custom = AccountService.Custom("https://music.example.com/login?token=secret#sensitive");
        Check(custom.Url == "https://music.example.com/", "Do not save URL tokens");
        Check(custom.IncludesCookieDomain(".music.example.com"), "Custom exact domain");
        Check(!custom.IncludesCookieDomain("example.com") && !custom.IncludesCookieDomain("other.music.example.com"), "Custom scope does not expand");
        Check(AccountSharingSettings.CookieIdentity("session", ".example.com", "/") != AccountSharingSettings.CookieIdentity("session", "example.com", "/"), "Host and domain cookies remain distinct");
        var saved = AccountSharingSettings.Serialize(new[] { youtube, AccountService.Deezer, custom });
        Check(!saved.Contains("secret") && !saved.Contains("sensitive"), "Config contains no URL credentials");
        var parsed = AccountSharingSettings.Parse(saved);
        Check(parsed.Count == 3 && parsed[0] == youtube && parsed[2] == custom, "Settings round trip");
        Invalid("{\"Version\":2,\"Services\":[]}");
        Invalid("{\"Version\":1,\"Services\":[null]}");
        Invalid("{\"Version\":1,\"Services\":[{\"Id\":\"unknown\",\"Url\":\"https://example.com\"}]}");
        Invalid("{\"Version\":1,\"Services\":[{\"Id\":\"custom\",\"Url\":\"http://example.com\"}]}");
        Invalid("{\"Version\":1,\"Services\":[{\"Id\":\"custom\",\"Url\":\"https://user:password@example.com\"}]}");
        Invalid("{\"Version\":1,\"Services\":[{\"Id\":\"custom\",\"Url\":null}]}");
        Console.WriteLine($"PASS: {count} account sharing scope and settings checks.");
    }
}
