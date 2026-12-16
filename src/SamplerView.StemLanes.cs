using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;

namespace WindowMix;

public partial class SamplerView
{
    private readonly Dictionary<SamplerStem, StemLane> stemLanes = [];
    private bool syncingStemRows;

    private sealed record StemLane(Grid Row, SampleWaveform Waveform, StemClipStrip Strip, Button Mute, Button Solo, CheckBox Gate,
        Slider Threshold, TextBlock ThresholdValue, Button Save, TextBlock Reduction, GainControl Gain);

    private void AddStemLane(SamplerStem stem)
    {
        var row = new Grid { Height = 42, Margin = new Thickness(0, 0, 0, 3) };
        row.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        row.RowDefinitions.Add(new RowDefinition { Height = new GridLength(42) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(65) });
        row.ColumnDefinitions.Add(new ColumnDefinition());
        var band = StemLabel(stem.ToString());
        band.VerticalAlignment = VerticalAlignment.Center;
        band.FontWeight = FontWeights.SemiBold;
        Grid.SetRowSpan(band, 2);
        row.Children.Add(band);
        var strip = new StemClipStrip { Height = 27, Visibility = Visibility.Collapsed, ClipToBounds = true };
        AutomationProperties.SetName(strip, $"{stem} clip strip");
        Grid.SetColumn(strip, 1);
        row.Children.Add(strip);
        strip.Picked += (id, frame) => PickClip(stem, id, frame);
        strip.Moved += (id, start) => MoveClip(stem, id, start);

        var waveform = new SampleWaveform { ClipToBounds = true, History = History };
        AutomationProperties.SetName(waveform, $"{stem} stem waveform");
        Grid.SetColumn(waveform, 1);
        Grid.SetRow(waveform, 1);
        row.Children.Add(waveform);
        StemLaneRows.Children.Add(row);

        waveform.SelectionChanged += (start, end) =>
        {
            if (!StemMixerActive || CurrentStemSet is not { } set || sample is not { } take) return;
            var split = set.OriginalRange;
            ApplyWaveformSelection((split.StartFrame + start * split.FrameCount) / take.FrameCount,
                (split.StartFrame + end * split.FrameCount) / take.FrameCount);
        };
        waveform.CueRequested += position =>
        {
            if (StemMixerActive && CurrentStemSet is { } set && sample is { } take)
            {
                if (EditClips.IsChecked == true) SelectClipAt(stem, (int)Math.Round(position * set.OriginalRange.FrameCount));
                PlaceCue((set.OriginalRange.StartFrame + position * set.OriginalRange.FrameCount) / take.FrameCount);
            }
        };
        waveform.ExportRequested += () => DragStemLane(stem, waveform);

        var actions = new WrapPanel();
        var heading = StemLabel(stem.ToString());
        heading.Width = 58;
        heading.FontWeight = FontWeights.SemiBold;
        heading.VerticalAlignment = VerticalAlignment.Center;
        actions.Children.Add(heading);
        var mute = StemButton("Mute", $"Mute {stem}");
        mute.Click += (_, _) =>
        {
            if (CurrentStemSet is { } set)
            {
                var muted = !set.Items[Array.IndexOf(StemOrder, stem)].Muted;
                TrackRouting((muted ? "Mute " : "Unmute ") + stem, () => SetStemMuted(stem, muted));
            }
        };
        mute.Width = 69;
        actions.Children.Add(mute);
        var solo = StemButton("Solo", $"Solo {stem}");
        solo.ToolTip = "Audition only this stem. Turning Solo off restores your mute choices.";
        solo.Click += (_, _) => TrackRouting(CurrentStemSet?.Solo == stem ? "Clear solo" : $"Solo {stem}",
            () => SetStemSolo(stem, CurrentStemSet?.Solo != stem));
        solo.Width = 65;
        actions.Children.Add(solo);
        var gain = new GainControl(stem.ToString(),(ControlTemplate)gainResources["Knob"]);
        History?.Watch(gain.Knob);
        gain.Knob.ValueChanged += (_,e) =>
        {
            if (syncingStemRows || CurrentStemSet is not { } group) return;
            TrackRouting($"{stem} gain", () => {
                group.Items[Array.IndexOf(StemOrder,stem)].GainDb=e.NewValue;
                ApplyStemRouting(group);
            },gain.Knob);
        };
        actions.Children.Add(gain);
        var save = StemButton("Save WAV…", $"Save {stem} stem as WAV");
        save.Click += (_, _) => SaveStemLane(stem);
        actions.Children.Add(save);
        if (stem != SamplerStem.Drums)
        {
            var notes = StemButton("Map Notes", $"Map {stem} selection to MIDI");
            notes.Click += async (_, _) => await OpenNotes(stem);
            actions.Children.Add(notes);
            noteButtons[stem] = notes;
        }

        var gateRow = new DockPanel { Margin = new Thickness(0, 4, 0, 0) };
        var gate = new CheckBox { Content = "Gate", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 5, 0) };
        gate.SetResourceReference(Control.ForegroundProperty, "Wm.Text");
        gate.ToolTip = "Reduce quiet bleed in preview and export. The source stem is kept.";
        AutomationProperties.SetName(gate, $"{stem} gentle noise gate");
        gateRow.Children.Add(gate);
        var value = StemLabel("");
        value.Width = 53;
        value.VerticalAlignment = VerticalAlignment.Center;
        value.TextAlignment = TextAlignment.Right;
        DockPanel.SetDock(value, Dock.Right);
        gateRow.Children.Add(value);
        var reduction = StemLabel("Off");
        reduction.Width = 71;
        reduction.VerticalAlignment = VerticalAlignment.Center;
        reduction.TextAlignment = TextAlignment.Right;
        reduction.ToolTip = "Live gate attenuation. Open means the detector is letting audio through. Quiet gaps fade down by up to 12 dB.";
        AutomationProperties.SetName(reduction, $"{stem} gate reduction");
        DockPanel.SetDock(reduction, Dock.Right);
        gateRow.Children.Add(reduction);
        var threshold = new Slider
        {
            Minimum = StemGateSettings.MinimumThresholdDb,
            Maximum = StemGateSettings.MaximumThresholdDb,
            Value = StemGateSettings.DefaultThresholdDb,
            Height = 25,
            FontSize = 12,
            SmallChange = 1,
            LargeChange = 3,
            TickFrequency = 1,
            IsSnapToTickEnabled = true
        };
        AutomationProperties.SetName(threshold, $"{stem} gate threshold in decibels");
        threshold.ToolTip = "Higher thresholds reduce more quiet bleed.";
        History?.Watch(threshold);
        gateRow.Children.Add(threshold);
        gate.Checked += (_, _) => OnGateChange();
        gate.Unchecked += (_, _) => OnGateChange();
        threshold.ValueChanged += (_, _) => OnGateChange();

        var controls = new StackPanel();
        controls.Children.Add(actions);
        controls.Children.Add(gateRow);
        var edge = new Border
        {
            Child = controls, CornerRadius = new CornerRadius(5), BorderThickness = new Thickness(1),
            Padding = new Thickness(6), Margin = new Thickness(0, 0, 0, 5)
        };
        edge.SetResourceReference(Border.BackgroundProperty, "Wm.Panel");
        edge.SetResourceReference(Border.BorderBrushProperty, "Wm.Border");
        StemControlRows.Children.Add(edge);
        stemLanes.Add(stem, new StemLane(row, waveform, strip, mute, solo, gate, threshold, value, save, reduction, gain));

        void OnGateChange()
        {
            if (!syncingStemRows && CurrentStemSet is { } group)
            {
                var next = new StemGateSettings(gate.IsChecked == true, threshold.Value);
                var toggle = group.Items[Array.IndexOf(StemOrder, stem)].Gate.Enabled != next.Enabled;
                TrackRouting(toggle ? $"{stem} gate {(next.Enabled ? "on" : "off")}" : $"{stem} threshold",
                    () => SetStemGate(stem, next), toggle ? null : threshold);
            }
        }
    }

    private void RefreshStemRows(StemTakeSet set)
    {
        if (stemLanes.Count == 0)
            foreach (var stem in StemOrder) AddStemLane(stem);

        var newTake = !ReferenceEquals(displayedStems, set);
        displayedStems = set;
        syncingStemRows = true;
        try
        {
            for (var index = 0; index < StemOrder.Length; index++)
            {
                var name = StemOrder[index];
                var track = set.Items[index];
                var lane = stemLanes[name];
                if (newTake) lane.Waveform.SetPeaks(track.Peaks);
                var isSolo = set.Solo == name;
                // Retain every row, label and hit target on the common time axis.
                lane.Waveform.Opacity = track.Muted ? .36 : set.Solo.HasValue && !isSolo ? .52 : 1;
                lane.Waveform.SetSelectionEnabled(StemMixerActive && TrimStart.IsEnabled);
                lane.Mute.Content = track.Muted ? "Unmute" : "Mute";
                AutomationProperties.SetName(lane.Mute, $"{lane.Mute.Content} {name}");
                lane.Solo.Content = isSolo ? "Unsolo" : "Solo";
                AutomationProperties.SetName(lane.Solo, $"{lane.Solo.Content} {name}");
                lane.Gain.Knob.Value = track.GainDb;
                lane.Gate.IsChecked = track.Gate.Enabled;
                lane.Threshold.Value = track.Gate.ThresholdDb;
                lane.Threshold.IsEnabled = track.Gate.Enabled;
                lane.ThresholdValue.Text = $"{track.Gate.ThresholdDb:0} dB";
            }
        }
        finally { syncingStemRows = false; }

        var allMuted = set.Solo is null && set.Items.All(track => track.Muted);
        AllStemsMutedPanel.Visibility = allMuted ? Visibility.Visible : Visibility.Hidden;
        if (sample is { } take) SyncStemSelection(take);
        RefreshClipTools(set);
        SetStemPreviewPosition(Waveform.PreviewPosition);
    }

    private void SyncStemSelection(SampleWave take)
    {
        if (!StemMixerActive || !ReferenceEquals(sample, take) || CurrentStemSet is not { } set) return;
        var selection = Selection(take);
        var range = set.OriginalRange;
        var start = (selection.StartFrame - range.StartFrame) / (double)range.FrameCount;
        var end = (selection.EndFrame - range.StartFrame) / (double)range.FrameCount;
        foreach (var lane in stemLanes.Values)
            lane.Waveform.SetSelection(start, end, 1d / range.FrameCount);
    }

    private void SetStemPreviewPosition(double? normalizedOriginal)
    {
        if (!StemMixerActive || CurrentStemSet is not { } set || sample is not { } take) return;
        var range = set.OriginalRange;
        double? relative = normalizedOriginal is { } position
            ? (position * take.FrameCount - range.StartFrame) / range.FrameCount
            : null;
        for (var index = 0; index < StemOrder.Length; index++)
        {
            if (!stemLanes.TryGetValue(StemOrder[index], out var lane)) continue;
            lane.Waveform.SetPreviewPosition(relative);
            if (lane.Strip.IsVisible) lane.Strip.SetHead(relative);
            var reduction = CurrentGateReductionDb(index);
            var label = !set.Items[index].Gate.Enabled ? "Off" :
                output == null ? "Ready" : reduction < .05 ? "Open" : $"−{reduction:0.0} dB";
            if (lane.Reduction.Text != label) lane.Reduction.Text = label;
        }
    }

    private static Button StemButton(string label, string description)
    {
        var button = new Button { Content = label, Padding = new Thickness(8, 4, 8, 4) };
        AutomationProperties.SetName(button, description);
        return button;
    }

    private static TextBlock StemLabel(string label)
    {
        var text = new TextBlock { Text = label };
        text.SetResourceReference(TextBlock.ForegroundProperty, "Wm.Text");
        return text;
    }
}
