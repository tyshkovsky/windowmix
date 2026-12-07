using WindowMix;

internal static class DeckAddressTests
{
    internal static void Run()
    {
        static void Expect(string? actual,string? expected)
        {
            if (actual != expected) throw new Exception($"Expected {expected}, got {actual}");
        }
        Expect(DeckAddress.Resolve("Daft Punk & Nile Rodgers"), "https://music.youtube.com/search?q=Daft%20Punk%20%26%20Nile%20Rodgers");
        Expect(DeckAddress.Resolve("Kraftwerk"), "https://music.youtube.com/search?q=Kraftwerk");
        Expect(DeckAddress.Resolve("  "), null);
        Expect(DeckAddress.Resolve("music.youtube.com/watch?v=abc"), "https://music.youtube.com/watch?v=abc");
        Expect(DeckAddress.Resolve("https://www.deezer.com/track/1"), "https://www.deezer.com/track/1");
        Expect(DeckAddress.Resolve("ftp://www.example.org"), null);
        if (!DeckAddress.IsGoogleSignIn("https://accounts.google.com/ServiceLogin")
            || DeckAddress.IsGoogleSignIn("https://accounts.google.com.example.org/")
            || DeckAddress.IsGoogleSignIn("https://music.youtube.com/"))
            throw new Exception("Google sign-in target detection failed.");
        Console.WriteLine("PASS: deck address, music search and Google sign-in routing.");
    }
}