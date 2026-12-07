using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace WindowMix;

public partial class MainWindow
{
    private SignedInTabsWindow? signedInTabsWindow;

    private void OpenSignedInTabs(object sender, RoutedEventArgs e) => ShowSignedInTabs();

    private void ShowSignedInTabs()
    {
        if (closed) return;
        if (signedInTabsWindow is { } existing) { existing.Activate(); return; }
        signedInTabsWindow = new SignedInTabsWindow { Owner = this };
        signedInTabsWindow.Closed += (_, _) => signedInTabsWindow = null;
        signedInTabsWindow.Show();
    }

    private void ShowPageZoom(object sender, RoutedEventArgs e)
    {
        ZoomA.Header = $"Deck A ({a.PageZoom:P0})";
        ZoomB.Header = $"Deck B ({b.PageZoom:P0})";
    }

    private void PageZoomClick(object sender, RoutedEventArgs e)
    {
        if (sender is not MenuItem { Tag: string command } || command.Length != 2) return;
        var deck = command[0] == 'A' ? a : b;
        var zoom = command[1] switch
        {
            '+' => Math.Round(deck.PageZoom + .1, 2),
            '-' => Math.Round(deck.PageZoom - .1, 2),
            'N' => 1,
            _ => BrowserDeck.CompactZoom
        };
        deck.SetPageZoom(zoom);
        Status.Text = $"Deck {command[0]} page zoom: {deck.PageZoom:P0}.";
    }

    private sealed record DeckWheelCheck(bool Passed, bool Handled, double DeckScroll, double LayoutScroll);

    private async Task<DeckWheelCheck> TestDeckWheel()
    {
        static async Task<double> ReadScroll(BrowserDeck deck) => JsonSerializer.Deserialize<double>(
            await deck.Browser.ExecuteScriptAsync("window.scrollY").WaitAsync(TimeSpan.FromSeconds(5)));
        a.ShowScrollDemo();
        await Task.Delay(750);
        var deckStart = await ReadScroll(a);
        var layoutStart = LayoutScroll.VerticalOffset;
        var wheel = new MouseWheelEventArgs(Mouse.PrimaryDevice, Environment.TickCount, -480)
        {
            RoutedEvent = MouseWheelEvent
        };
        a.Browser.RaiseEvent(wheel);
        await Task.Delay(500);
        var pageDelta = await ReadScroll(a) - deckStart;
        var layoutDelta = LayoutScroll.VerticalOffset - layoutStart;
        return new(wheel.Handled && pageDelta > 0 && Math.Abs(layoutDelta) < .01, wheel.Handled, pageDelta, layoutDelta);
    }

    private async Task<bool> TestPageZoom()
    {
        // A wider CSS viewport fits more of a site in the same WPF tile.
        static async Task<double> Width(BrowserDeck deck) => JsonSerializer.Deserialize<double>(
            await deck.Browser.ExecuteScriptAsync("window.innerWidth").WaitAsync(TimeSpan.FromSeconds(5)));
        await Task.Delay(350);
        a.SetPageZoom(1);
        await Task.Delay(300);
        var standard = await Width(a);
        var other = await Width(b);
        a.SetPageZoom(BrowserDeck.CompactZoom);
        await Task.Delay(300);
        return standard > 0 && await Width(a) > standard * 1.15 && Math.Abs(await Width(b) - other) < 1;
    }
}