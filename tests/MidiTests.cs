using System.Text.Json;
using WindowMix;

static class MidiTests
{
    static int checks;
    static void Check(bool success, string description) { checks++; if (!success) throw new Exception("MIDI: " + description); }
    static void Near(double a, double b, string description) => Check(Math.Abs(a - b) < .0000001, description);
    static MidiSignal Signal(int status, int number, int value, string device = "controller") => MidiSignal.Parse(device, status | number << 8 | value << 16)!;
    static MidiBinding Binding(MidiTarget target, MidiMessageKind kind = MidiMessageKind.ControlChange, int number = 1, MidiValueMode mode = MidiValueMode.Absolute, bool invert = false) =>
        new() { Target = target, Device = "controller", Channel = 1, Kind = kind, Number = number, Mode = mode, Invert = invert };

    public static void Run()
    {
        var noteOff = Signal(0x80, 60, 127);
        Check(noteOff.IsRelease, "note-off with nonzero release velocity");
        Check(Signal(0x90, 60, 0).IsRelease, "zero-velocity note-on is release");
        Check(Signal(0xBF, 127, 127).Channel == 16, "MIDI channel 16");
        Check(Signal(0xE0, 0, 64).Value == 8192, "pitch bend assembles both bytes");
        Check(Signal(0xE0, 127, 127).Value == 16383, "pitch bend maximum");
        Check(MidiSignal.Parse("controller", 0xF8) == null, "clock is ignored");
        Check(MidiSignal.Parse("controller", 0xFF01B0) == null, "invalid data byte is ignored");

        var engine = new MidiMapEngine { LearnTarget = MidiTarget.Crossfader, LearnDevice = "controller" };
        Check(engine.Process(Signal(0xB0, 7, 64, "other")).Count == 0 && engine.LearnTarget != null, "learning filters device");
        engine.Process(Signal(0x90, 60, 100));
        Check(engine.Bindings.Count == 0, "notes cannot learn a continuous control");
        Check(engine.Process(Signal(0xB0, 7, 0)).Count == 0, "learning consumes gesture at zero");
        Check(engine.LearnTarget == null && engine.Bindings.Single().Number == 7, "CC is learned");
        Near(engine.Process(Signal(0xB0, 7, 127)).Single().Value, 1, "absolute CC maximum");
        Near(engine.Process(Signal(0xB0, 7, 0)).Single().Value, 0, "absolute CC zero");
        Check(engine.Process(Signal(0xB1, 7, 127)).Count == 0, "mapping filters channel");
        Check(engine.Process(Signal(0xB0, 7, 127, "other")).Count == 0, "mapping filters device");

        engine.LearnTarget = MidiTarget.MuteA;
        engine.Process(Signal(0x90, 60, 0));
        Check(engine.LearnTarget != null, "button learn ignores release");
        engine.Process(Signal(0x90, 60, 100));
        Check(engine.Process(Signal(0x90, 60, 127)).Count == 0, "learning does not arm repeated held note");
        Check(engine.Process(noteOff).Count == 0, "release does not trigger mute");
        Check(engine.Process(Signal(0x90, 60, 100)).Single().Target == MidiTarget.MuteA, "next press triggers mute");
        Check(engine.Process(Signal(0x90, 60, 100)).Count == 0, "held note does not retrigger");
        engine.Process(Signal(0x90, 60, 0));
        Check(engine.Process(Signal(0x90, 60, 1)).Count == 1, "zero-velocity release rearms button");

        engine.LearnTarget = MidiTarget.Master;
        engine.Process(Signal(0xB0, 7, 32));
        Check(engine.Bindings.All(b => b.Target != MidiTarget.Crossfader), "reused MIDI source replaces conflicting binding");
        engine.LearnTarget = MidiTarget.Master;
        engine.Process(Signal(0xB0, 8, 32));
        Check(engine.Bindings.Count(b => b.Target == MidiTarget.Master) == 1 && engine.Bindings.Single(b => b.Target == MidiTarget.Master).Number == 8, "relearn target replaces old source");

        engine.ReplaceBindings([Binding(MidiTarget.Crossfader, MidiMessageKind.PitchBend, 0, invert: true)]);
        Near(engine.Process(Signal(0xE0, 0, 0)).Single().Value, 1, "inverted pitch low");
        Near(engine.Process(Signal(0xE0, 127, 127)).Single().Value, 0, "inverted pitch high");
        engine.ReplaceBindings([Binding(MidiTarget.LevelA, mode: MidiValueMode.RelativeTwosComplement)]);
        Check(engine.Process(Signal(0xB0, 1, 0)).Count == 0, "two's complement neutral");
        var plus = engine.Process(Signal(0xB0, 1, 1)).Single();
        Check(plus.IsRelative, "relative mode is marked");
        Near(plus.Value, 1d / 127, "two's complement positive");
        Near(engine.Process(Signal(0xB0, 1, 127)).Single().Value, -1d / 127, "two's complement negative");
        engine.ReplaceBindings([Binding(MidiTarget.LevelB, mode: MidiValueMode.RelativeBinaryOffset, invert: true)]);
        Check(engine.Process(Signal(0xB0, 1, 64)).Count == 0, "binary offset neutral");
        Near(engine.Process(Signal(0xB0, 1, 65)).Single().Value, -1d / 127, "inverted binary positive");
        Near(engine.Process(Signal(0xB0, 1, 63)).Single().Value, 1d / 127, "inverted binary negative");
        engine.ReplaceBindings([Binding(MidiTarget.AutoFade)]);
        Check(engine.Process(Signal(0xB0, 1, 127)).Count == 1, "CC button press");
        Check(engine.Process(Signal(0xB0, 1, 127)).Count == 0, "CC button held");
        Check(engine.Process(Signal(0xB0, 1, 0)).Count == 0, "CC button release");
        Check(engine.Process(Signal(0xB0, 1, 1)).Count == 1, "CC button accepts low positive press");
        engine.ResetInputState();
        Check(engine.Process(Signal(0xB0, 1, 1)).Count == 1, "reconnect resets held state");

        var valid = Binding(MidiTarget.Master);
        engine.ReplaceBindings([valid with { Channel = 0 }, valid with { Channel = 17 }, valid with { Number = 128 }, valid with { Target = (MidiTarget)999 }, valid with { Mode = (MidiValueMode)999 }, valid with { Device = "" }, valid with { Kind = MidiMessageKind.Note }, valid]);
        Check(engine.Bindings.Count == 1 && engine.Bindings[0] == valid, "invalid persisted bindings rejected");
        var json = JsonSerializer.Serialize(engine.Bindings);
        engine.ReplaceBindings(JsonSerializer.Deserialize<List<MidiBinding>>(json)!);
        Check(engine.Bindings.Single() == valid, "JSON round trip");
        engine.Remove(MidiTarget.Master);
        Check(engine.Process(Signal(0xB0, 1, 127)).Count == 0, "remove unmaps target");
        engine.LearnTarget = MidiTarget.Master; engine.CancelLearn();
        Check(engine.LearnTarget == null && engine.LearnDevice == null, "cancel learning");
        Console.WriteLine($"PASS: {checks} MIDI mapping checks (parsing, learning, routing, buttons, relative encoders, validation and persistence).");
    }
}
