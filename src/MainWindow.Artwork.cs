using System.Windows.Threading;
namespace WindowMix;
public partial class MainWindow
{
    private readonly RecordDisplay recordA = new("#68DCCD");
    private readonly RecordDisplay recordB = new("#B2A2FF");
    private readonly DispatcherTimer artworkTimer = new(DispatcherPriority.Normal) { Interval = TimeSpan.FromSeconds(1) };
    private bool artworkBusy;
    private void StartArtwork()
    {
        artworkTimer.Tick += async (_, _) => {
            if (artworkBusy || closed) return;
            artworkBusy = true;
            try { await Task.WhenAll(RefreshArtwork(a,recordA,false),RefreshArtwork(b,recordB,false)); }
            finally { artworkBusy = false; }
        };
        artworkTimer.Start();
    }
    private async Task RefreshArtwork(BrowserDeck deck, RecordDisplay record, bool waitForCover = true)
    {
        if (!deck.Ready || closed) return;
        var generation = deck.NavigationGeneration;
        try
        {
            var value = NowPlayingProbe.Parse(await deck.Browser.ExecuteScriptAsync(NowPlayingProbe.Script).WaitAsync(TimeSpan.FromSeconds(4)));
            if (!closed && generation == deck.NavigationGeneration)
            {
                deck.Summary.ShowTrack(value.Title, value.Artist);
                var updating = record.UpdateAsync(value);
                if (waitForCover) await updating;
            }
        }
        catch
        {
            if (closed || generation != deck.NavigationGeneration) return;
            deck.Summary.ShowTrack("", "");
            await record.UpdateAsync(NowPlayingSnapshot.Empty);
        }
    }
}
