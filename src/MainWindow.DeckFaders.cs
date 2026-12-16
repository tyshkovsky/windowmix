namespace WindowMix;

public partial class MainWindow
{
    private void BuildDeckFaders()
    {
        LinkDeckFader(tempoA);
        LinkDeckFader(tempoB);
    }

    private void LinkDeckFader(TempoDeck deck)
    {
        var strip = deck.Browser.TempoStrip;
        var fader = strip.Fader;
        fader.ValueChanged += (_, e) =>
        {
            var rate = 1 + e.NewValue * (e.NewValue < 0 ? .5 : 1);
            if (Math.Abs(deck.Speed.Value - rate) > 1e-8) SetSpeed(deck, rate, fader);
        };
        deck.Speed.ValueChanged += (_, e) =>
        {
            var change = e.NewValue - 1;
            fader.Value = change < 0 ? 2 * change : change;
        };
        strip.Reset.Click += (_, _) => SetSpeed(deck, 1);
        RefreshDeckFaderFeedback(deck);
    }

    private void RefreshDeckFaderFeedback(TempoDeck deck)
    {
        var strip = deck.Browser.TempoStrip;
        var state = deck.State;
        if (state.Supported && state.Ok)
            deck.Browser.Summary.ShowTransport(state.Playing ? true : state.Paused ? false : null,
                state.ReportedTime, deck.BaseBpm * state.ReportedRate, state.ReportedRate);
        else deck.Browser.Summary.ShowTransport(null, null, null, null);
        var rateChange = Math.Round(100 * (deck.AppliedRate - 1), 1);
        strip.RateReadout.Text = $"{rateChange:+0.#;-0.#;0}%";
        strip.RateReadout.ToolTip = deck.Info.Text;
        strip.BpmReadout.Text = deck.BaseBpm is { } bpm ? $"{bpm * deck.AppliedRate:0.#} BPM" : "— BPM";
    }
}
