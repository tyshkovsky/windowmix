using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;

namespace WindowMix;

public partial class MainWindow
{
    private bool mixerHistoryAttached;
    private bool mixerHistorySuppressed;
    private bool MayTrackMixerEdit => mixerHistoryAttached && !mixerHistorySuppressed && !history.IsReplaying && !closed;

    private void AttachMixerHistory()
    {
        TrackMixerSlider(Crossfader, "Crossfader", SetCrossfaderFromHistory, () => !fade.IsRunning);
        TrackMixerSlider(Master, "Master volume");
        TrackMixerSlider(a.Trim, "Deck A level");
        TrackMixerSlider(b.Trim, "Deck B level");
        TrackMixerToggle(a.Muted, "Deck A mute");
        TrackMixerToggle(b.Muted, "Deck B mute");
        TrackMixerToggle(Linear, "Crossfade curve");
        AttachDeckMixerHistory(tempoA, "Deck A");
        AttachDeckMixerHistory(tempoB, "Deck B");
        mixerHistoryAttached = true;
    }

    private void AttachDeckMixerHistory(TempoDeck deck, string name)
    {
        var strip = deck.Browser.TempoStrip;
        history.Watch(deck.Speed);
        history.Watch(strip.Fader);
        TrackMixerToggle(deck.Pitch, name + " pitch preservation", () => _ = ApplySpeed(deck));

        TrackMixerSlider(strip.EqLow, name + " low EQ", filter: () => !strip.ResettingEq);
        TrackMixerSlider(strip.EqMid, name + " mid EQ", filter: () => !strip.ResettingEq);
        TrackMixerSlider(strip.EqHigh, name + " high EQ", filter: () => !strip.ResettingEq);
        strip.EqResetPerformed += before => RecordMixerEdit("Reset " + name + " EQ", before,
            ReadMixerEq(strip), values => SetMixerEq(strip, values));
    }

    private void TrackMixerSlider(Slider slider, string name, Action<double>? apply = null, Func<bool>? filter = null)
    {
        history.Watch(slider);
        apply ??= value => slider.SetCurrentValue(RangeBase.ValueProperty, value);
        slider.ValueChanged += (_, change) =>
        {
            if (MayTrackMixerEdit && (filter?.Invoke() ?? true))
                RecordMixerEdit(name, change.OldValue, change.NewValue, apply, slider);
        };
    }

    private void TrackMixerToggle(ToggleButton toggle, string name, Action? afterReplay = null)
    {
        var previous = toggle.IsChecked;
        RoutedEventHandler changed = (_, _) =>
        {
            var before = previous;
            previous = toggle.IsChecked;
            RecordMixerEdit(name, before, previous, value =>
            {
                toggle.SetCurrentValue(ToggleButton.IsCheckedProperty, value);
                afterReplay?.Invoke();
            });
        };
        toggle.Checked += changed;
        toggle.Unchecked += changed;
        toggle.Indeterminate += changed;
    }

    private void RecordMixerTempo(TempoDeck deck, double before, double after, object gestureKey)
    {
        if (!MayTrackMixerEdit || Math.Abs(before - after) <= 1e-8) return;
        var name = ReferenceEquals(deck, tempoA) ? "Deck A tempo" : "Deck B tempo";
        RecordMixerEdit(name, before, after, rate => SetSpeed(deck, rate), gestureKey);
    }

    private void FinishMixerAutoFade()
    {
        if (fade.IsRunning)
            RecordMixerEdit("Auto fade", fadeStart, Crossfader.Value, SetCrossfaderFromHistory);
    }

    private void SetCrossfaderFromHistory(double value)
    {
        StopFade();
        Crossfader.SetCurrentValue(RangeBase.ValueProperty, value);
    }

    private void RecordMixerEdit<T>(string name, T before, T after, Action<T> apply, object? key = null)
    {
        if (!MayTrackMixerEdit || EqualityComparer<T>.Default.Equals(before, after)) return;
        history.Push(name, () => apply(before), () => apply(after), key);
    }

    private static (double Low, double Mid, double High) ReadMixerEq(DeckTempoStrip strip) =>
        (strip.EqLow.Value, strip.EqMid.Value, strip.EqHigh.Value);

    private static void SetMixerEq(DeckTempoStrip strip, (double Low, double Mid, double High) values)
    {
        strip.EqLow.Value = values.Low;
        strip.EqMid.Value = values.Mid;
        strip.EqHigh.Value = values.High;
    }

    private void CheckMixerHistory()
    {
        var sliders = new[] { Crossfader, Master, a.Trim, b.Trim };
        var toggles = new[] { a.Muted, b.Muted, Linear, tempoA.Pitch, tempoB.Pitch };
        var savedSliders = sliders.Select(slider => slider.Value).ToArray();
        var savedToggles = toggles.Select(toggle => toggle.IsChecked).ToArray();
        var savedTempo = (tempoA.Speed.Value, tempoB.Speed.Value);
        var savedEq = (A: ReadMixerEq(a.TempoStrip), B: ReadMixerEq(b.TempoStrip));
        var savedFollow = (tempoA.Follow.IsChecked, tempoB.Follow.IsChecked);
        history.Clear();
        try
        {
            foreach (var slider in sliders)
            {
                var previous = slider.Value;
                var target = OtherValue(previous, .34, .68);
                CheckEdit(() =>
                {
                    history.BeginGesture(slider);
                    slider.Value = (previous + target) / 2;
                    slider.Value = target;
                    history.EndGesture(slider);
                }, () => Near(slider.Value, target), () => Near(slider.Value, previous), "a mixer slider gesture");
            }

            foreach (var toggle in toggles)
            {
                var previous = toggle.IsChecked;
                var target = previous != true;
                CheckEdit(() => toggle.IsChecked = target, () => toggle.IsChecked == target,
                    () => toggle.IsChecked == previous, "a mixer toggle");
            }

            foreach (var deck in new[] { tempoA, tempoB })
            {
                var strip = deck.Browser.TempoStrip;
                var previous = deck.Speed.Value;
                var target = OtherValue(previous, 1.22, 1.42);
                CheckEdit(() =>
                {
                    history.BeginGesture(strip.Fader);
                    strip.Fader.Value = .1;
                    strip.Fader.Value = target - 1;
                    history.EndGesture(strip.Fader);
                }, () => Near(deck.Speed.Value, target) && Near(strip.Fader.Value, target - 1),
                    () => Near(deck.Speed.Value, previous) && Near(strip.Fader.Value, TempoFaderValue(previous)),
                    "a linked deck tempo fader gesture");

                var speedTarget = OtherValue(target, .82, .76);
                CheckEdit(() => deck.Speed.Value = speedTarget,
                    () => Near(deck.Speed.Value, speedTarget) && Near(strip.Fader.Value, TempoFaderValue(speedTarget)),
                    () => Near(deck.Speed.Value, target) && Near(strip.Fader.Value, TempoFaderValue(target)),
                    "a tempo slider edit");

                foreach (var band in new[] { strip.EqLow, strip.EqMid, strip.EqHigh })
                {
                    var original = band.Value;
                    var adjusted = OtherValue(original, 4, -4);
                    CheckEdit(() => band.Value = adjusted, () => Near(band.Value, adjusted),
                        () => Near(band.Value, original), "an EQ band edit");
                }

                var bands = ReadMixerEq(strip);
                CheckEdit(() => strip.EqReset.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent)),
                    () => ReadMixerEq(strip) == (0d, 0d, 0d), () => ReadMixerEq(strip) == bands, "one three-band EQ reset");

                var beforeEcho = history.Count;
                deck.SettingSpeed = true;
                try { deck.Speed.Value = .96; }
                finally { deck.SettingSpeed = false; }
                RequireMixerHistory(history.Count == beforeEcho && Near(strip.Fader.Value, -.08),
                    "a browser tempo update should synchronize the fader without making an edit");
            }

            var previousFade = Crossfader.Value;
            var destination = OtherValue(previousFade, .87, .15);
            var beforeFade = history.Count;
            CheckEdit(() =>
            {
                AutoFade(this, new RoutedEventArgs());
                Crossfader.Value = (previousFade + destination) / 2;
                Crossfader.Value = destination;
                RequireMixerHistory(history.Count == beforeFade, "automatic fade frames should stay out of the history");
                StopFade();
            }, () => Near(Crossfader.Value, destination) && !fade.IsRunning,
                () => Near(Crossfader.Value, previousFade) && !fade.IsRunning, "one automatic fade");
        }
        finally
        {
            mixerHistorySuppressed = true;
            try
            {
                StopFade();
                for (var index = 0; index < sliders.Length; index++) sliders[index].Value = savedSliders[index];
                for (var index = 0; index < toggles.Length; index++) toggles[index].IsChecked = savedToggles[index];
                SetSpeed(tempoA, savedTempo.Item1);
                SetSpeed(tempoB, savedTempo.Item2);
                tempoA.Follow.IsChecked = savedFollow.Item1;
                tempoB.Follow.IsChecked = savedFollow.Item2;
                SetMixerEq(a.TempoStrip, savedEq.A);
                SetMixerEq(b.TempoStrip, savedEq.B);
                history.Clear();
            }
            finally { mixerHistorySuppressed = false; }
        }

        void CheckEdit(Action edit, Func<bool> after, Func<bool> before, string description)
        {
            var count = history.Count;
            edit();
            RequireMixerHistory(history.Count == count + 1 && after(), "recording " + description);
            RequireMixerHistory(history.Undo() && before(), "undoing " + description);
            RequireMixerHistory(history.Redo() && after(), "redoing " + description);
        }

        static double OtherValue(double value, double first, double second) => Near(value, first) ? second : first;
        static double TempoFaderValue(double rate) => (rate - 1) * (rate < 1 ? 2 : 1);
        static bool Near(double left, double right) => Math.Abs(left - right) < 1e-8;
    }

    private static void RequireMixerHistory(bool condition, string detail)
    {
        if (!condition) throw new InvalidOperationException("Mixer history check failed while " + detail + ".");
    }
}
