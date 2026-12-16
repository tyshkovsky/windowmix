using System.IO;
using System.Windows;
using System.Windows.Input;

namespace WindowMix;

public partial class MainWindow
{
    private async Task<List<string>> CheckExplorerDrops(string folder)
    {
        List<string> verified = [];
        string FileAt(string file) => Path.Combine(folder, file);
        await SettleDeckLayout();
        RequireDeckCheck(a.Browser.CoreWebView2.IsMuted && b.Browser.CoreWebView2.IsMuted, "Mute required");
        async Task Load(BrowserDeck deck, UIElement target, string file)
        {
            var other = deck == a ? b : a;
            var old = other.NavigationGeneration;
            var previous = deck.NavigationGeneration;
            string[] paths = [FileAt(file)];
            await SettleDeckLayout();
            // Exercise the real child WPF would hit, including text and WebView composition surfaces.
            if (target.InputHitTest(new Point(target.RenderSize.Width / 2, target.RenderSize.Height / 2)) is UIElement hit)
                target = hit;
            RequireDeckCheck(target.IsVisible && target.IsHitTestVisible && target.AllowDrop && !deck.Browser.AllowExternalDrop,
                $"Invalid WPF target for {file} {target.GetType().Name}");
            foreach (var action in new[] { DragDrop.PreviewDragEnterEvent, DragDrop.PreviewDragOverEvent, DragDrop.PreviewDropEvent })
                RequireDeckCheck(RouteDrop(target, paths, action) == DragDropEffects.Copy, $"Drop refused {file}");
            for (int i = 0; i < 450; i++)
            {
                if (deck.NavigationGeneration > previous && deck.LocalAudioStatus.Contains("ready")) break;
                if (deck.LocalAudioStatus.Contains("Could not decode")) break;
                await Task.Delay(50);
            }
            RequireDeckCheck(other.NavigationGeneration == old && deck.NavigationGeneration == previous + 1 &&
                await deck.Browser.ExecuteScriptAsync($"document.querySelector('h1')?.textContent === '{file}' && !document.querySelector('video') && document.querySelector('audio').paused && document.querySelector('audio').duration > 1.8") == "true",
                $"Failed {file} on {target.GetType().Name} after {string.Join(',',verified)}. {deck.LocalAudioStatus}");
            RequireDeckCheck(deck.Address.Text == "" && !deck.Browser.Source.AbsoluteUri.Contains(file), "Path escaped");
            verified.Add(file);
        }

        FocusManager.SetFocusedElement(this, b.Address);
        RequireDeckCheck(FocusManager.GetFocusedElement(this) == b.Address, "B focus");
        await Load(a, a.Browser, "silent.wav");
        b.Folded = true;
        await SettleDeckLayout();
        await Load(b, b.Summary, "silent.mp3");
        await Load(a, recordA, "silent.flac");
        FocusManager.SetFocusedElement(this, a.Address);
        RequireDeckCheck(FocusManager.GetFocusedElement(this) == a.Address, "A focus");
        await Load(b, b.Address, "silent.m4a");
        b.Folded = false;
        SetGroove(true, false);
        await SettleDeckLayout();
        foreach (var width in new[] {860, 1180, 1440})
        {
            Width = width;
            await SettleDeckLayout();
            RequireDeckCheck(a.Folded && b.Folded, "Expected folded decks");
            await Load(a, recordA, "movie.mp4");
            await Load(b, recordB, "sound.mp4");
            verified.Add($"folded-{width}");
        }
        a.Folded = false;
        b.Folded = false;
        await SettleDeckLayout();
        await Load(a, a.Browser, "silent.ogg");
        await Load(b, b.Wave, "silent.opus");
        await Load(a, a.Address, "silent.aac");
        await a.Browser.ExecuteScriptAsync("document.querySelector('audio').currentTime = .75");
        await WaitForDeckCheck(async () => DeckTestNear(await ReadDeckAudioNumber(a,"currentTime"),.75), "Seek before failure");
        var before = (a.NavigationGeneration, b.NavigationGeneration);
        File.WriteAllBytes(FileAt("short.wav"), File.ReadAllBytes(FileAt("silent.wav"))[..2000]);
        var drop = DragDrop.PreviewDropEvent;
        RequireDeckCheck(RouteDrop(a.Browser, [FileAt("silent.wav"),FileAt("silent.mp3")], drop) == DragDropEffects.None &&
            RouteDrop(b.Address, [FileAt("bad.txt")], drop) == DragDropEffects.None &&
            RouteDrop(b.Browser, [FileAt("silent.wav")], drop, DragDropEffects.Move) == DragDropEffects.None,
            "Unsupported, multi-file or move-only drop accepted");
        foreach (var file in new[] { "bad.wav", "short.wav", "bad.mp3", "bad.flac", "bad.mp4", "video.mp4", "missing.wav" })
        {
            if (file.StartsWith("bad")) File.WriteAllText(FileAt(file), "Invalid bytes");
            RouteDrop(a.Browser, [FileAt(file)], drop);
            for (int i = 0; i < 400 && !a.LocalAudioStatus.StartsWith("Could not decode") &&
                !a.LocalAudioStatus.StartsWith("Cannot read"); i++) await Task.Delay(50);
            RequireDeckCheck(before == (a.NavigationGeneration,b.NavigationGeneration) &&
                DeckTestNear(await ReadDeckAudioNumber(a,"currentTime"),.75) &&
                a.LocalAudioStatus.StartsWith(file == "missing.wav" ? "Cannot read" : "Could not decode") &&
                await a.Browser.ExecuteScriptAsync("document.querySelector('h1').textContent === 'silent.aac' && document.querySelector('audio').paused") == "true",
                "Rejected file replaced live track or error missing " + file);
            verified.Add("reject " + file);
        }
        RouteDrop(b.Browser, [FileAt("movie.mp4")], drop);
        await Load(b, b.Browser, "silent.flac");
        await Task.Delay(500);
        RequireDeckCheck(b.NavigationGeneration == before.Item2 + 1, "Late drop took over");
        SetGroove(false, false);
        await SettleDeckLayout();
        await Task.WhenAll(LoadConcurrent(a, "silent.wav"), LoadConcurrent(b, "silent.mp3"));
        verified.Add("simultaneous A/B after layout restore");

        async Task LoadConcurrent(BrowserDeck deck, string file)
        {
            var start = deck.NavigationGeneration;
            RequireDeckCheck(DropFileOnDeck(deck, FileAt(file)) == DragDropEffects.Copy, "Concurrent drop refused");
            await WaitForDeckCheck(async () => deck.NavigationGeneration == start + 1 &&
                await deck.Browser.ExecuteScriptAsync($"document.querySelector('h1')?.textContent === '{file}' && document.querySelector('audio').paused") == "true",
                "Concurrent load failed " + file);
        }
        return verified;
    }
}
