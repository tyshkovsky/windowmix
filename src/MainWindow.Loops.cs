using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;

namespace WindowMix;

public partial class MainWindow
{
    private sealed class DeckLoopControls
    {
        public const string ReadyMessage = "Set BPM for bar loops, or mark Loop in and Loop out by ear.";
        public readonly ComboBox Bars = new() { ItemsSource = Enumerable.Range(1, 32), SelectedItem = 4 };
        public readonly TextBlock Info = new()
        {
            Text = ReadyMessage,
            Foreground = Brushes.LightSlateGray,
            TextWrapping = TextWrapping.Wrap,
            FontSize = 12
        };
        public bool Busy, Displayed;
    }

    private void AddDeckLoopControls(TempoDeck deck, string id, double x)
    {
        var name = id.ToUpperInvariant();
        AutomationProperties.SetName(deck.Loop.Bars, $"Deck {name} loop length in bars");
        board.Add($"loop-bars-{id}", $"Deck {name} loop bars", deck.Loop.Bars, new(x, 1208, 104, 64));
        AddButton($"loop-start-{id}", $"Deck {name} bar loop", "Loop bars",
            async (_, _) => await SendLoopCommand(deck, "loop-bars"), new(x + 120, 1208, 124, 64));
        AddButton($"loop-in-{id}", $"Deck {name} loop start", "Loop in",
            async (_, _) => await SendLoopCommand(deck, "loop-in"), new(x + 260, 1208, 120, 64));
        AddButton($"loop-out-{id}", $"Deck {name} loop end", "Loop out",
            async (_, _) => await SendLoopCommand(deck, "loop-out"), new(x + 396, 1208, 120, 64));
        AddButton($"loop-stop-{id}", $"Deck {name} loop exit", "Exit loop",
            async (_, _) => await SendLoopCommand(deck, "loop-clear"), new(x + 532, 1208, 128, 64));
        board.Add($"loop-status-{id}", $"Deck {name} loop status", deck.Loop.Info, new(x, 1288, 660, 66), 200);
    }

    private async Task<TransportState> SendLoopCommand(TempoDeck deck, string op)
    {
        if (closed || deck.Loop.Busy) return new();
        object command = new { op };
        if (op == "loop-bars")
        {
            if (deck.BaseBpm is not { } bpm || deck.Loop.Bars.SelectedItem is not int bars)
            {
                deck.Loop.Info.Text = "Check, tap, or enter the original BPM to start a bar loop.";
                return new();
            }
            command = new { op, bars, bpm, expectedTrack = deck.Track };
        }

        deck.Loop.Busy = true;
        var page = deck.Browser.NavigationGeneration;
        TransportState state;
        try { state = await DeckTransport.SendAsync(deck.Browser, command); }
        finally { deck.Loop.Busy = false; }
        if (closed || page != deck.Browser.NavigationGeneration) return new();
        if (state.Ok)
        {
            if (op is "loop-bars" or "loop-out")
                CancelScan(deck, "Loop started. Check BPM again if needed.");
            RefreshLoopStatus(deck, state, fromCommand: true);
        }
        else deck.Loop.Info.Text = DescribeLoopFailure(state.Reason);
        return state;
    }

    private static void RefreshLoopStatus(TempoDeck deck, TransportState state, bool fromCommand = false)
    {
        var loop = deck.Loop;
        if (loop.Busy) return;
        if (state.LoopStart is { } start && state.LoopEnd is { } end)
        {
            var title = state.LoopBars is { } bars ? $"{bars} {(bars == 1 ? "bar" : "bars")}" : "Manual loop";
            loop.Info.Text = $"{title} · {FormatLoopTime(start)} to {FormatLoopTime(end)}";
            loop.Displayed = true;
        }
        else if (state.LoopStart is { } mark)
        {
            loop.Info.Text = $"Loop in at {FormatLoopTime(mark)}. Click Loop out at the end of the section.";
            loop.Displayed = true;
        }
        else if (fromCommand || loop.Displayed)
        {
            loop.Info.Text = state.LoopReason.Length > 0 ? DescribeLoopFailure(state.LoopReason) : "Loop off.";
            loop.Displayed = false;
        }
    }

    private static string FormatLoopTime(double seconds)
    {
        var minutes = Math.Floor(seconds / 60);
        return $"{minutes:0}:{seconds % 60:00.00}";
    }

    private static string DescribeLoopFailure(string reason) => reason switch
    {
        "loop-no-in" => "Click Loop in at the start of the section first.",
        "loop-invalid-range" => "Set Loop out after Loop in.",
        "loop-invalid-bars" => "Choose 1 to 32 bars and check the original BPM.",
        "outside-seekable-range" => "That section extends outside the seekable audio. Try an earlier start or shorter loop.",
        "seek-unsupported" => "This player does not expose a seekable section.",
        "loop-track-changed" => "The track changed. Set the loop again on the current track.",
        "loop-seeked-outside" => "Loop ended when playback moved outside the section.",
        "loop-player-seeking" => "Wait for playback to settle, then set the loop.",
        "seek-rejected" or "loop-play-rejected" => "The player could not repeat the section.",
        _ => "Loop unavailable: " + ExplainTransport(reason)
    };

    private async Task<bool> RunDeckLoopSelfTest(TempoDeck deck)
    {
        var seek = await DeckTransport.SendAsync(deck.Browser, new { op = "seek", time = 2 });
        if (!seek.Ok) return false;
        await Task.Delay(250);
        deck.Loop.Bars.SelectedItem = 1;
        var started = await SendLoopCommand(deck, "loop-bars");
        if (!started.Ok || started.LoopBars != 1 || started.LoopStart is not { } start ||
            started.LoopEnd is not { } end || Math.Abs(end - start - 2) > .05) return false;

        var wrapped = false;
        var previousTime = start;
        var deadline = DeckTempoCapture.ClockSeconds + 4;
        while (DeckTempoCapture.ClockSeconds < deadline)
        {
            await Task.Delay(95);
            var state = await DeckTransport.SendAsync(deck.Browser, new { op = "sample" });
            if (state.LoopEnd == null) break;
            if (state.CurrentTime < previousTime - .5 && state.CurrentTime >= start - .04)
            {
                wrapped = true;
                break;
            }
            previousTime = state.CurrentTime;
        }
        var stopped = await SendLoopCommand(deck, "loop-clear");
        return wrapped && stopped.Ok && stopped.LoopStart == null;
    }
}
