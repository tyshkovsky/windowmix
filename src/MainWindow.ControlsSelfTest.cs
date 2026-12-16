using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;

namespace WindowMix;

public partial class MainWindow
{
    private async Task CheckControlViews()
    {
        static void Click(MenuItem item)
        {
            RequireDeckCheck(item.IsEnabled, $"Disabled menu item {item.Header}");
            item.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        }
        void Choose(ParameterGroup group, bool knob) => Click(controlViews.Choices[(group, knob)]);
        static bool Rotary(Slider s) => s.Template.FindName("Pointer", s) != null;
        static IRangeValueProvider Range(Slider s)
        {
            var peer = new SliderAutomationPeer(s);
            RequireDeckCheck(!string.IsNullOrEmpty(peer.GetName()), "Missing slider name.");
            return (IRangeValueProvider)peer.GetPattern(PatternInterface.RangeValue)!;
        }
        var path = Path.Combine(Path.GetDirectoryName(layoutPath)!, "control-views.json");
        var eq = a.TempoStrip.EqLow;
        Slider[] bands = [eq, a.TempoStrip.EqMid, a.TempoStrip.EqHigh, b.TempoStrip.EqLow, b.TempoStrip.EqMid, b.TempoStrip.EqHigh];
        Slider[] linear = [Crossfader, a.TempoStrip.Fader, b.TempoStrip.Fader];
        Slider[] controls = [..bands, a.Trim, b.Trim, Master, ..linear];
        var initial = controls.Select(s => s.Value).ToArray();
        var layout = board.Snapshot();
        var size = (Width,Height);
        RequireDeckCheck(AppMenu.Items.Cast<MenuItem>().Select(m => m.Header.ToString()).SequenceEqual(
            new[] { "_File", "_Edit", "_View", "_Settings", "_Help" }), "Menu headings.");
        Click(ResetViews);
        await SettleDeckLayout();
        RequireDeckCheck(bands.All(Rotary) && !Rotary(a.Trim) && !Rotary(b.Trim) && !Rotary(Master), "Control defaults.");
        Choose(ParameterGroup.DeckEq,false);
        await SettleDeckLayout();
        var templates = controls.Select(s => s.Template).ToArray();
        ApplyMidi(new(MidiTarget.LevelA,.75,false));
        ApplyMidi(new(MidiTarget.LevelB,.38,false));
        ApplyMidi(new(MidiTarget.Master,.67,false));
        eq.Value = 4;
        var count = history.Count;
        var identity = controls.Select(s => (s.Value,s.Minimum,s.Maximum,s.SmallChange,s.LargeChange,
            AutomationProperties.GetName(s),s.GetBindingExpression(RangeBase.ValueProperty))).ToArray();
        Choose(ParameterGroup.DeckEq,true);
        Choose(ParameterGroup.DeckLevels,true);
        Click(SaveViews);
        Choose(ParameterGroup.Master,true);
        await SettleDeckLayout();
        RequireDeckCheck(((TextBlock)Master.Template.FindName("Percent",Master)).Text == .67.ToString("0%"),
            "Master readout.");
        RequireDeckCheck(controls.Take(9).All(Rotary) && linear.Select(s => s.Template).SequenceEqual(templates.Skip(9))
            && controls.Select(s => (s.Value,s.Minimum,s.Maximum,s.SmallChange,s.LargeChange,
                AutomationProperties.GetName(s),s.GetBindingExpression(RangeBase.ValueProperty))).SequenceEqual(identity)
            && history.Count == count, "Value, binding, range or history changed.");
        foreach (var s in controls.Take(9))
        {
            var range = Range(s);
            var angle = ((RotateTransform)((Grid)s.Template.FindName("Pointer",s)).RenderTransform).Angle;
            RequireDeckCheck(range.Minimum == s.Minimum && range.Maximum == s.Maximum && range.Value == s.Value
                && DeckTestNear(angle,270*((s.Value-s.Minimum)/(s.Maximum-s.Minimum)-.5)), "Range or pointer mismatch.");
        }
        Click(RecallViews);
        RequireDeckCheck(!Rotary(Master) && Rotary(a.Trim) && Rotary(b.Trim) &&
            Presentation.Read(path) == new Presentation(true,true,false), "Preset recall.");
        var reopened = new MainWindow();
        try
        {
            RequireDeckCheck(reopened.controlViews.Current == new Presentation(true,true,false)
                && reopened.controlViews.Choices[(ParameterGroup.DeckLevels,true)].IsChecked, "Preference reload.");
        }
        finally { reopened.Close(); }
        File.WriteAllText(path + ".preset", "{}");
        Click(RecallViews);
        RequireDeckCheck(Status.Text.Contains("unavailable") && controlViews.Current == new Presentation(true,true,false),
            "Malformed preset changed the active controls.");
        Click(SaveViews);
        using (File.Open(path, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            Choose(ParameterGroup.Master,true);
            RequireDeckCheck(Status.Text.Contains("unavailable") && controlViews.Choices[(ParameterGroup.Master,false)].IsChecked
                && !Rotary(Master), "Failed save changed the view.");
        }
        Click(LibraryMenu);
        OwnedWindows.OfType<TrackLibraryWindow>().Single().Close();
        var theme = Appearance;
        Click((MenuItem)AppearanceMenu.Items[((int)theme+1)%4]);
        RequireDeckCheck(Appearance != theme && AppearancePicker.SelectedIndex == (int)Appearance, "Appearance menu.");
        Click((MenuItem)AppearanceMenu.Items[(int)theme]);
        Click((MenuItem)ZoomA.Items[3]);
        RequireDeckCheck(a.PageZoom == 1 && b.PageZoom == BrowserDeck.CompactZoom, "Zoom menu.");
        Click((MenuItem)ZoomA.Items[2]);
        history.Clear();
        history.BeginGesture(eq);
        Dial.Adjust(eq,4,12);
        Dial.Adjust(eq,4,48);
        history.EndGesture(eq);
        RequireDeckCheck(eq.Value == 11 && history.Count == 1, "Rotary gesture history.");
        ((RoutedCommand)UndoMenu.Command).Execute(null,eq);
        RequireDeckCheck(eq.Value == 4, "Edit undo.");
        ((RoutedCommand)RedoMenu.Command).Execute(null,eq);
        RequireDeckCheck(eq.Value == 11, "Edit redo.");
        Slider.DecreaseSmall.Execute(null,eq);
        RequireDeckCheck(eq.Value == 10, "Keyboard small step.");
        Slider.MinimizeValue.Execute(null,eq);
        RequireDeckCheck(eq.Value == -12, "Home range.");
        Slider.MaximizeValue.Execute(null,eq);
        RequireDeckCheck(eq.Value == 12, "End range.");
        eq.IsEnabled = false;
        Dial.Adjust(eq,12,-160);
        RequireDeckCheck(eq.Value == 12, "Disabled dial.");
        eq.IsEnabled = true;
        ApplyMidi(new(MidiTarget.LevelB,.56,false));
        RequireDeckCheck(b.Trim.Value == .56 && a.Trim.Value == .75 && Master.Value == .67, "MIDI routing.");
        Click(ControlHelp);
        RequireDeckCheck(Status.Text.Contains("Home"), "Help action.");
        foreach (var width in new[] {1180d,860d})
        {
            Width = width; Height = 770;
            foreach (var edit in new[]{false,true})
            {
                SetLayoutEditing(edit);
                await SettleDeckLayout();
                foreach (var element in AppMenu.Items.Cast<FrameworkElement>().Concat(
                    new FrameworkElement[]{ LibraryToolbarButton,BeatmatchToolbarButton,SamplerToolbarButton,AppearancePicker }))
                    RequireDeckCheck(element.IsVisible && element.ActualWidth > 0 && new Rect(RenderSize).Contains(BoundsIn(element,this)),
                        $"Toolbar clipped at {width}.");
            }
        }
        SetLayoutEditing(false);
        var tile = board.Tiles.Single(t => t.Id == "a-browser");
        tile.Place(tile.Rectangle with { Width = 320 },false);
        await SettleDeckLayout();
        RequireDeckCheck(Grid.GetRow(eq)==1 && Grid.GetColumn(a.TempoStrip.EqMid)==1 && eq.ActualHeight > 0, "Compact EQ.");
        board.Restore(layout);
        (Width,Height) = size;
        await SettleDeckLayout();
        RequireDeckCheck(Grid.GetRow(eq)==0 && Grid.GetColumn(eq)==1 && board.Snapshot().SequenceEqual(layout), "Wide EQ or layout.");
        Choose(ParameterGroup.DeckLevels,false);
        Choose(ParameterGroup.DeckEq,false);
        await SettleDeckLayout();
        RequireDeckCheck(controls.Select(s => s.Template).SequenceEqual(templates), "Fader templates.");
        for(int i=0;i<controls.Length;i++) controls[i].SetCurrentValue(RangeBase.ValueProperty,initial[i]);
        Click(ResetViews);
        File.WriteAllText(path, "{");
        var damaged = new MainWindow();
        try { RequireDeckCheck(damaged.controlViews.Warning != null && damaged.controlViews.Current == new Presentation(),
            "Corrupt settings did not fall back to defaults."); }
        finally { damaged.Close(); }
        Click(ResetViews);
        history.Clear();
        await SettleDeckLayout();
    }
}
