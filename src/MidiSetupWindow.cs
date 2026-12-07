using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;

namespace WindowMix;

public sealed class MidiSetupWindow : Window
{
    private readonly MidiController controller;
    private readonly ComboBox ports = new() { MinWidth = 290, DisplayMemberPath = "Name", Margin = new Thickness(0, 0, 8, 0) };
    private readonly ComboBox modes = new() { Width = 235, Margin = new Thickness(0, 0, 16, 0) };
    private readonly CheckBox invert = new() { Content = "Reverse direction", Foreground = Brushes.White, VerticalAlignment = VerticalAlignment.Center };
    private readonly TextBlock status = Text("", 13);
    private readonly TextBlock monitor = Text("", 12);
    private readonly TextBlock connected = Text("", 12);
    private readonly Dictionary<MidiTarget, (TextBlock Label, Button Learn)> rows = [];
    private readonly DispatcherTimer refreshTimer = new() { Interval = TimeSpan.FromMilliseconds(100) };
    private bool dirty = true;
    public MidiSetupWindow(MidiController controller)
    {
        this.controller = controller;
        Title = "WindowMix — MIDI controllers"; Width = 920; Height = 820; MinWidth = 740; MinHeight = 560;
        Background = new SolidColorBrush(Color.FromRgb(12, 16, 24)); Foreground = Brushes.White; FontFamily = new FontFamily("Segoe UI");
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        var stack = new StackPanel { Margin = new Thickness(24) };
        Content = new ScrollViewer { Content = stack, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        stack.Children.Add(Text("MIDI / CONTROL", 24));
        stack.Children.Add(Text("Connect your gear. Teach WindowMix which controls to use.", 13));
        stack.Children.Add(Text("1   CONNECT AN INPUT", 12, 20));
        var connection = new WrapPanel { Margin = new Thickness(0, 8, 0, 8) };
        connection.Children.Add(ports);
        connection.Children.Add(Button("Refresh", RefreshPorts));
        connection.Children.Add(Button("Connect", () => { if (ports.SelectedItem is MidiPort port) controller.Connect(port); }));
        connection.Children.Add(Button("Disconnect", () => { if (ports.SelectedItem is MidiPort port) controller.Disconnect(port.Key); }));
        stack.Children.Add(connection); stack.Children.Add(connected);
        stack.Children.Add(Text("You can connect several inputs. After unplugging/reconnecting gear, use Refresh and Connect again.", 12));
        stack.Children.Add(Text("2   CHOOSE HOW YOUR NEXT CONTROL WORKS", 12, 20));
        modes.Items.Add("Absolute fader / knob (default)");
        modes.Items.Add("Relative encoder: two's complement");
        modes.Items.Add("Relative encoder: binary offset"); modes.SelectedIndex = 0;
        var options = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 8, 0, 6) };
        options.Children.Add(modes); options.Children.Add(invert); stack.Children.Add(options);
        stack.Children.Add(Text("Options apply when you Learn a level or crossfader. Buttons trigger once per press. Re-learn to change an assignment.", 12));
        stack.Children.Add(Text("3   CLICK LEARN, THEN MOVE ONE HARDWARE CONTROL", 12, 20));
        foreach (var target in Enum.GetValues<MidiTarget>())
        {
            var row = new Grid { Margin = new Thickness(0, 7, 0, 0) };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(130) });
            row.ColumnDefinitions.Add(new ColumnDefinition());
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(92) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(68) });
            var label = Text(TargetName(target), 13); label.VerticalAlignment = VerticalAlignment.Center; row.Children.Add(label);
            var mapping = Text("Unassigned", 12); mapping.VerticalAlignment = VerticalAlignment.Center; Grid.SetColumn(mapping, 1); row.Children.Add(mapping);
            var learn = Button("Learn", () => controller.BeginLearn(target, (MidiValueMode)modes.SelectedIndex, invert.IsChecked == true));
            Grid.SetColumn(learn, 2); row.Children.Add(learn);
            var clear = Button("Clear", () => controller.Clear(target)); Grid.SetColumn(clear, 3); row.Children.Add(clear);
            rows[target] = (mapping, learn); stack.Children.Add(row);
        }
        var cancel = Button("Cancel learning", controller.CancelLearn); cancel.HorizontalAlignment = HorizontalAlignment.Left; cancel.Margin = new Thickness(0, 14, 0, 10); stack.Children.Add(cancel);
        stack.Children.Add(status); monitor.Margin = new Thickness(0, 8, 0, 0); stack.Children.Add(monitor);
        stack.Children.Add(Text("Standard MIDI CC, note buttons, and pitch bend. HID-only controls, scratching, jog-wheel playback, transport, LED feedback, SysEx, NRPN, and paired 14-bit CC are not supported.", 12, 18));
        controller.Changed += OnChanged;
        refreshTimer.Tick += (_, _) => { if (dirty) { Render(); dirty = false; } }; refreshTimer.Start();
        Closed += (_, _) => { refreshTimer.Stop(); controller.Changed -= OnChanged; controller.CancelLearn(); };
        RefreshPorts(); Render();
    }
    private void OnChanged() => dirty = true;
    private void RefreshPorts()
    {
        try
        {
            var selected = (ports.SelectedItem as MidiPort)?.Key;
            var found = MidiDevices.Enumerate();
            // Dispose stale driver handles before allowing reconnection.
            foreach (var key in controller.Devices.ConnectedKeys.ToArray())
                if (!found.Any(p => p.Key == key)) controller.Disconnect(key);
            ports.ItemsSource = found;
            ports.SelectedItem = found.FirstOrDefault(p => p.Key == selected) ?? found.FirstOrDefault();
            if (found.Count == 0) controller.SetStatus("No MIDI inputs found. Connect a controller, install its driver if required, then Refresh.");
            Render();
        }
        catch (Exception ex) { controller.SetStatus("Could not list MIDI inputs: " + ex.Message); }
    }
    private void Render()
    {
        status.Text = controller.Status; monitor.Text = "INPUT MONITOR   " + controller.LastMessage;
        var connectedPorts = (ports.ItemsSource as IEnumerable<MidiPort> ?? []).Where(p => controller.Devices.ConnectedKeys.Contains(p.Key)).Select(p => p.Name);
        connected.Text = controller.Devices.ConnectedKeys.Count == 0 ? "No inputs connected." : "Connected: " + string.Join(" · ", connectedPorts);
        foreach (var (target, row) in rows)
        {
            var binding = controller.Engine.Bindings.FirstOrDefault(b => b.Target == target);
            row.Label.Text = binding == null ? "Unassigned" : $"{binding.Kind} {binding.Number} · ch {binding.Channel}" + (binding.Mode != MidiValueMode.Absolute ? $" · {binding.Mode}" : "") + (binding.Invert ? " · reversed" : "");
            row.Label.ToolTip = binding?.Device;
            row.Learn.Content = controller.Engine.LearnTarget == target ? "Listening…" : "Learn";
        }
    }
    private static TextBlock Text(string text, double size, double top = 0) => new() { Text = text, FontSize = size, TextWrapping = TextWrapping.Wrap, Foreground = new SolidColorBrush(Color.FromRgb(183, 197, 217)), Margin = new Thickness(0, top, 0, 3) };
    private static Button Button(string text, Action action)
    {
        var result = new Button { Content = text }; result.Click += (_, _) => action(); return result;
    }
    public static string TargetName(MidiTarget target) => target switch
    {
        MidiTarget.Crossfader => "Crossfader", MidiTarget.LevelA => "Deck A level", MidiTarget.LevelB => "Deck B level",
        MidiTarget.Master => "Master level", MidiTarget.MuteA => "Deck A mute", MidiTarget.MuteB => "Deck B mute",
        MidiTarget.FadeToA => "Switch to A", MidiTarget.FadeToB => "Switch to B", MidiTarget.AutoFade => "Auto fade / stop",
        MidiTarget.SpeedA => "Deck A speed", MidiTarget.SpeedB => "Deck B speed", MidiTarget.TapA => "Tap BPM A", MidiTarget.TapB => "Tap BPM B",
        MidiTarget.SyncA => "Sync A to B", MidiTarget.SyncB => "Sync B to A", MidiTarget.NudgeBackA => "Nudge A back", MidiTarget.NudgeForwardA => "Nudge A forward",
        MidiTarget.NudgeBackB => "Nudge B back", MidiTarget.NudgeForwardB => "Nudge B forward", MidiTarget.ResetSpeedA => "Reset A speed", MidiTarget.ResetSpeedB => "Reset B speed", _ => target.ToString()
    };
}
