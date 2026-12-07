using System.IO;
using Microsoft.Web.WebView2.Core;

namespace WindowMix;

public sealed class AccountSession
{
    private readonly string settingsPath;
    private readonly List<AccountService> enabled = new();
    private readonly SemaphoreSlim operation = new(1, 1);
    public string? LoadWarning { get; }
    public IReadOnlyList<AccountService> EnabledServices => enabled.AsReadOnly();
    public AccountSession(string settingsPath)
    {
        this.settingsPath = settingsPath;
        try { if (File.Exists(settingsPath)) enabled.AddRange(AccountSharingSettings.Parse(File.ReadAllText(settingsPath))); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Text.Json.JsonException or FormatException or ArgumentException)
        { LoadWarning = "Shared account settings could not be loaded. Open Accounts to enable sharing again."; }
    }
    public async Task<int> SynchronizeEnabledAsync(CoreWebView2 source, CoreWebView2 destination)
    {
        await operation.WaitAsync();
        try
        {
            var copied = 0;
            foreach (var service in enabled) copied += await CopyServiceAsync(source.CookieManager, destination.CookieManager, service);
            return copied;
        }
        finally { operation.Release(); }
    }
    public async Task<int> ApplyAsync(CoreWebView2 source, CoreWebView2 destination, AccountService service)
    {
        await operation.WaitAsync();
        try
        {
            var copied = await CopyServiceAsync(source.CookieManager, destination.CookieManager, service);
            var updated = enabled.Where(s => s.Id != service.Id || s.Url != service.Url).Append(service).ToList();
            Save(updated); enabled.Clear(); enabled.AddRange(updated);
            return copied;
        }
        finally { operation.Release(); }
    }
    public void Forget(AccountService service)
    {
        var updated = enabled.Where(s => s.Id != service.Id || s.Url != service.Url).ToList();
        Save(updated); enabled.Clear(); enabled.AddRange(updated);
    }
    private void Save(IEnumerable<AccountService> services)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(settingsPath))!);
        var temporary = settingsPath + ".tmp";
        File.WriteAllText(temporary, AccountSharingSettings.Serialize(services));
        File.Move(temporary, settingsPath, true);
    }
    internal static async Task<int> CopyServiceAsync(CoreWebView2CookieManager source, CoreWebView2CookieManager destination, AccountService service)
    {
        var incoming = (await source.GetCookiesAsync(null)).Where(c => service.IncludesCookieDomain(c.Domain)).ToArray();
        var existing = (await destination.GetCookiesAsync(null)).Where(c => service.IncludesCookieDomain(c.Domain)).ToArray();
        var identities = incoming.Select(c => AccountSharingSettings.CookieIdentity(c.Name, c.Domain, c.Path)).ToHashSet();
        // Native CopyCookie retains HttpOnly, SameSite, Secure and session/expiry fields.
        // Prepare everything first, and never delete another platform's cookies.
        var copies = incoming.Select(destination.CopyCookie).ToArray();
        foreach (var cookie in copies) destination.AddOrUpdateCookie(cookie);
        foreach (var cookie in existing)
            if (!identities.Contains(AccountSharingSettings.CookieIdentity(cookie.Name, cookie.Domain, cookie.Path)))
                destination.DeleteCookiesWithDomainAndPath(cookie.Name,cookie.Domain,cookie.Path);
        // Wait for the browser to process writes before the caller opens the platform.
        await destination.GetCookiesAsync(service.Url);
        return copies.Length;
    }
}
