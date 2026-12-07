using System.IO;
using System.Text.Json;
using System.Windows.Threading;

namespace WindowMix;

/// <summary>Marshals driver callbacks to WPF and persists mappings, never MIDI traffic.</summary>
public sealed class MidiController : IDisposable
{
    public MidiDevices Devices { get; } = new();
    public MidiMapEngine Engine { get; } = new();
    public string Status { get; private set; } = "Connect a MIDI input, then choose Learn beside a control.";
    public string LastMessage { get; private set; } = "No MIDI messages received yet.";
    public event Action<MidiAction>? ActionReceived;
    public event Action? Changed;
    private readonly Dispatcher dispatcher;
    private readonly string settingsPath;
    private bool disposed;

    public MidiController(Dispatcher dispatcher, string settingsPath)
    {
        this.dispatcher = dispatcher;
        this.settingsPath = settingsPath;
        Load();
        Devices.MessageReceived += (device, raw, token) => Dispatch(() => Receive(device, raw, token));
        Devices.Error += error => Dispatch(() => SetStatus(error));
    }
    private void Dispatch(Action callback)
    {
        if (!disposed && !dispatcher.HasShutdownStarted)
            dispatcher.BeginInvoke(() => { if (!disposed) callback(); });
    }
    private void Receive(string device, int raw, long token)
    {
        // A message queued before Disconnect must not change controls afterward.
        if (!Devices.IsConnectionCurrent(device, token)) return;
        var signal = MidiSignal.Parse(device, raw);
        if (signal == null) return;
        LastMessage = $"{signal.Kind} · channel {signal.Channel} · control {signal.Number} · value {signal.Value}";
        var learning = Engine.LearnTarget;
        foreach (var action in Engine.Process(signal)) ActionReceived?.Invoke(action);
        if (learning != null && Engine.LearnTarget == null)
        {
            Save();
            if (!Status.StartsWith("Could not save")) Status = $"Mapped {MidiSetupWindow.TargetName(learning.Value)}. Move or press it again to control the mixer.";
        }
        Changed?.Invoke();
    }
    public void BeginLearn(MidiTarget target, MidiValueMode mode, bool invert)
    {
        if (Devices.ConnectedKeys.Count == 0) { SetStatus("Connect a MIDI input first."); return; }
        Engine.LearnTarget = target; Engine.LearnDevice = null; Engine.LearnMode = mode; Engine.LearnInvert = invert;
        SetStatus($"Learning {MidiSetupWindow.TargetName(target)} — move one knob/fader or press one button. Learning does not move the mixer.");
    }
    public void CancelLearn() { Engine.CancelLearn(); SetStatus("Learning cancelled."); }
    public void Clear(MidiTarget target) { Engine.CancelLearn(); Engine.Remove(target); Save(); Changed?.Invoke(); }
    public void Connect(MidiPort port)
    {
        try
        {
            // Explicit Connect also recovers a same-name port unplugged/replugged between refreshes.
            Devices.Disconnect(port.Key); Engine.CancelLearn(); Engine.ResetInputState();
            Devices.Connect(port); SetStatus($"Connected: {port.Name}. Choose Learn, then move a hardware control.");
        }
        catch (Exception ex) { SetStatus($"Could not open {port.Name}: {ex.Message}. Close other apps using this MIDI port and retry."); }
    }
    public void Disconnect(string key)
    {
        try { Devices.Disconnect(key); Engine.CancelLearn(); Engine.ResetInputState(); SetStatus("Input disconnected. Saved mappings are kept."); }
        catch (Exception ex) { SetStatus("Disconnect failed: " + ex.Message); }
    }
    public void SetStatus(string status) { Status = status; Changed?.Invoke(); }
    private void Load()
    {
        if (!File.Exists(settingsPath)) return;
        try
        {
            var bindings = JsonSerializer.Deserialize<List<MidiBinding>>(File.ReadAllText(settingsPath)) ?? [];
            Engine.ReplaceBindings(bindings);
            Status = $"Loaded {Engine.Bindings.Count} mappings. Connect your controller to use them.";
        }
        catch (Exception ex) { Status = "Could not load MIDI mappings: " + ex.Message + ". The file will only be replaced when you edit a mapping."; }
    }
    private void Save()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(settingsPath)!);
            var temporary = settingsPath + ".tmp";
            File.WriteAllText(temporary, JsonSerializer.Serialize(Engine.Bindings, new JsonSerializerOptions { WriteIndented = true }));
            File.Move(temporary, settingsPath, true);
            Status = "MIDI mappings saved.";
        }
        catch (Exception ex) { Status = "Could not save MIDI mappings: " + ex.Message + ". Current mappings work until you close the app."; }
    }
    public void Dispose() { disposed = true; Devices.Dispose(); }
}
