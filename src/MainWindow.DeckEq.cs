using System.Windows.Threading;

namespace WindowMix;

public partial class MainWindow
{
    private void LinkDeckEq(BrowserDeck deck)
    {
        var strip = deck.TempoStrip;
        var revision = 0L;
        var sending = false;
        var pageReady = false;
        strip.SetEqAvailable(false);
        foreach (var band in new[] { strip.EqLow, strip.EqMid, strip.EqHigh })
            band.ValueChanged += (_, _) => QueueUpdate();
        deck.NavigationChanged += InvalidatePage;
        deck.BrowserProcessFailed += InvalidatePage;
        deck.DeckEqPageReady += () =>
        {
            pageReady = true;
            QueueUpdate();
        };

        void InvalidatePage()
        {
            pageReady = false;
            revision++;
            strip.SetEqAvailable(false);
        }

        void QueueUpdate()
        {
            revision++;
            if (sending || closed || !pageReady) return;
            sending = true;
            // Read the latest three values together. The dispatcher can finish a
            // pointer event or a three-band reset without queuing a write per value.
            _ = Dispatcher.InvokeAsync(Flush, DispatcherPriority.Input).Task.Unwrap();
        }

        async Task Flush()
        {
            try
            {
                while (!closed && pageReady)
                {
                    var sent = revision;
                    var available = await deck.ApplyDeckEqAsync(strip.EqLow.Value, strip.EqMid.Value, strip.EqHigh.Value);
                    if (sent != revision) continue;
                    if (available && !closed && pageReady) strip.SetEqAvailable(true);
                    break;
                }
            }
            finally { sending = false; }
        }
    }
}
