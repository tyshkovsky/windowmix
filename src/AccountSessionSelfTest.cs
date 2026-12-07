using Microsoft.Web.WebView2.Core;
using System.IO;

namespace WindowMix;

internal static class AccountSessionSelfTest
{
    private static async Task<bool> WaitForScopedDeletion(CoreWebView2CookieManager manager,string prefix,int expected)
    {
        for (var attempt = 0; attempt < 15; attempt++)
        {
            if ((await manager.GetCookiesAsync(null)).Count(c => c.Name.StartsWith(prefix,StringComparison.Ordinal)) == expected) return true;
            await Task.Delay(100);
        }
        return false;
    }
    // Called only by --self-test with isolated test profiles. No real account data is logged.
    public static async Task<bool> RunAsync(CoreWebView2 a, CoreWebView2 b, Action<string> trace)
    {
        var prefix = "wm_test_" + Guid.NewGuid().ToString("N");
        const string host = "windowmix-session.example";
        var source = a.CookieManager; var destination = b.CookieManager;
        var settingsPath = Path.Combine(AppContext.BaseDirectory, "test-profiles", prefix + ".json");
        try
        {
            var session = source.CreateCookie(prefix + "session", "synthetic-session", "." + host, "/");
            session.IsHttpOnly = true; session.IsSecure = true; session.SameSite = CoreWebView2CookieSameSiteKind.Strict; session.Expires = DateTime.MinValue;
            source.AddOrUpdateCookie(session);
            var persistent = source.CreateCookie(prefix + "persistent", "synthetic-persistent", host, "/account");
            persistent.Expires = DateTime.UtcNow.AddDays(1); persistent.IsSecure = true;
            source.AddOrUpdateCookie(persistent);
            destination.AddOrUpdateCookie(destination.CreateCookie(prefix + "stale", "synthetic-old", host, "/"));
            destination.AddOrUpdateCookie(destination.CreateCookie(prefix + "unrelated", "synthetic-untouched", "other." + host, "/"));
            var service = AccountService.Custom("https://" + host);
            var sharing = new AccountSession(settingsPath);
            var count = await sharing.ApplyAsync(a, b, service);
            var saved = File.ReadAllText(settingsPath);
            var restored = new AccountSession(settingsPath);
            var incoming = (await source.GetCookiesAsync(null)).Where(c => c.Name.StartsWith(prefix, StringComparison.Ordinal)).ToArray();
            var copied = (await destination.GetCookiesAsync(null)).Where(c => c.Name.StartsWith(prefix, StringComparison.Ordinal)).ToArray();
            bool Matches(CoreWebView2Cookie left, CoreWebView2Cookie right) => left.Name == right.Name && left.Value == right.Value && left.Domain == right.Domain && left.Path == right.Path &&
                left.IsHttpOnly == right.IsHttpOnly && left.IsSecure == right.IsSecure && left.SameSite == right.SameSite && left.IsSession == right.IsSession &&
                (left.IsSession || Math.Abs((left.Expires - right.Expires).TotalSeconds) < 1);
            var passed = !saved.Contains("synthetic") && !saved.Contains(prefix) && restored.LoadWarning == null && restored.EnabledServices.Count == 1 &&
                count >= 2 && incoming.Length == 2 && incoming.All(c => copied.Any(other => Matches(c, other))) &&
                !copied.Any(c => c.Name == prefix + "stale") && copied.Any(c => c.Name == prefix + "unrelated" && c.Value == "synthetic-untouched");
            trace($"Test cookies: copied {count}, source {incoming.Length}, destination {copied.Length}, attributes matched {incoming.Count(c => copied.Any(other => Matches(c,other)))}, config loaded {restored.EnabledServices.Count}, stale removed {!copied.Any(c => c.Name == prefix + "stale")}, unrelated retained {copied.Any(c => c.Name == prefix + "unrelated")}");
            foreach (var cookie in copied.Where(c => c.Name != prefix + "unrelated")) destination.DeleteCookie(cookie);
            await restored.SynchronizeEnabledAsync(a, b);
            var afterStartup = await destination.GetCookiesAsync(null);
            var startupOk = incoming.All(c => afterStartup.Any(other => Matches(c, other)));
            trace($"Test cookie startup restored {startupOk}");
            passed &= startupOk;
            foreach (var cookie in incoming) source.DeleteCookiesWithDomainAndPath(cookie.Name,cookie.Domain,cookie.Path);
            var sourceCleared = await WaitForScopedDeletion(source,prefix,0);
            trace($"Test cookie source signed out {sourceCleared}");
            var recopied = await restored.SynchronizeEnabledAsync(a, b);
            var destinationCleared = await WaitForScopedDeletion(destination,prefix,1);
            passed &= sourceCleared && recopied == 0 && destinationCleared;
            var afterSignOut = (await destination.GetCookiesAsync(null)).Where(c => c.Name.StartsWith(prefix, StringComparison.Ordinal)).ToArray();
            trace($"Test cookie cleanup: unrelated count {afterSignOut.Count(c => c.Name == prefix + "unrelated")}, scoped remaining {afterSignOut.Count(c => c.Name != prefix + "unrelated")}");
            restored.Forget(service);
            return passed && new AccountSession(settingsPath).EnabledServices.Count == 0 && afterSignOut.Length == 1 && afterSignOut[0].Name == prefix + "unrelated";
        }
        finally
        {
            foreach (var manager in new[] { source, destination })
                foreach (var cookie in (await manager.GetCookiesAsync(null)).Where(c => c.Name.StartsWith(prefix, StringComparison.Ordinal))) manager.DeleteCookie(cookie);
            if (File.Exists(settingsPath)) File.Delete(settingsPath);
        }
    }
}
