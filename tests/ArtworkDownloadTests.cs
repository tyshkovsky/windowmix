using System.Net;
using WindowMix;

internal static class ArtworkDownloadTests
{
    internal static async Task Run()
    {
        string[] unavailableAddresses =
        [
            "0.0.0.0", "127.0.0.1", "10.1.2.3", "100.64.0.1", "169.254.1.2", "172.16.0.1",
            "192.168.1.2", "192.0.2.1", "198.18.0.1", "198.51.100.1", "203.0.113.1", "224.1.2.3",
            "255.255.255.255", "::", "::1", "::ffff:192.168.1.2", "fe80::1", "fc00::1", "ff02::1",
            "64:ff9b::a00:1", "2001:10::1", "2001:db8::1", "2002::1", "3fff::1"
        ];
        foreach (var address in unavailableAddresses)
            ExpectAddress(address, false);

        foreach (var address in new[] { "8.8.8.8", "1.1.1.1", "::ffff:8.8.8.8", "2606:4700::1111", "2001:4860:4860::8888" })
            ExpectAddress(address, true);

        var image = await ArtworkDownload.LoadBytesAsync("data:image/png;base64,iVBORw0KGgo=", CancellationToken.None);
        if (!image.SequenceEqual(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 }))
            throw new Exception("Embedded demo artwork no longer decodes.");

        Console.WriteLine("PASS: artwork destination policy and embedded demo artwork.");
    }

    private static void ExpectAddress(string text, bool expected)
    {
        if (ArtworkDownload.IsPublicAddress(IPAddress.Parse(text)) != expected)
            throw new Exception($"Artwork address classification failed for {text}.");
    }
}
