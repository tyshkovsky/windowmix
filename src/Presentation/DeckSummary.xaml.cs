using System.Windows.Controls;

namespace WindowMix;

internal interface IDeckPresenter
{
    void ShowTrack(string title, string artist);
    void ShowTransport(bool? playing, double? seconds, double? bpm, double? rate);
}

internal partial class DeckSummary : UserControl, IDeckPresenter
{
    internal DeckSummary(string deck)
    {
        InitializeComponent();
        Letter.Text = deck;
        foreach (var label in new[] { Letter, State, Tempo })
            label.SetResourceReference(TextBlock.ForegroundProperty, "Wm.Deck" + deck);
        ShowTrack("", "");
        ShowTransport(null, null, null, null);
    }

    public void ShowTrack(string title, string artist)
    {
        Track.Text = string.IsNullOrWhiteSpace(title) ? "No track metadata" : title;
        Artist.Text = artist;
        Track.ToolTip = Track.Text;
        Artist.ToolTip = artist;
    }

    public void ShowTransport(bool? playing, double? seconds, double? bpm, double? rate)
    {
        State.Text = playing switch { true => "Playing", false => "Paused", null => "Unknown" };
        Position.Text = seconds is >= 0 and < int.MaxValue
            ? $"{(int)seconds / 60:00}:{(int)seconds % 60:00}" : "--:--";
        Tempo.Text = bpm is > 0 ? $"{bpm:0.#} BPM" : "— BPM";
        Rate.Text = rate is > 0 ? $"{rate:0.00}×" : "—";
    }
}
