namespace WindowMix;

// Append targets: existing saved numeric mappings must retain their identities.
public enum MidiTarget { Crossfader, LevelA, LevelB, Master, MuteA, MuteB, FadeToA, FadeToB, AutoFade, SpeedA, SpeedB, TapA, TapB, SyncA, SyncB, NudgeBackA, NudgeForwardA, NudgeBackB, NudgeForwardB, ResetSpeedA, ResetSpeedB }
public enum MidiValueMode { Absolute, RelativeTwosComplement, RelativeBinaryOffset }
public enum MidiMessageKind { ControlChange, Note, PitchBend }

public sealed record MidiBinding
{
    public MidiTarget Target { get; init; }
    public string Device { get; init; } = "";
    public int Channel { get; init; } = 1;
    public MidiMessageKind Kind { get; init; }
    public int Number { get; init; }
    public bool Invert { get; init; }
    public MidiValueMode Mode { get; init; }

    public bool IsValid() => Enum.IsDefined(Target) && Enum.IsDefined(Kind) && Enum.IsDefined(Mode)
        && !string.IsNullOrWhiteSpace(Device) && Device.Length <= 512
        && Channel is >= 1 and <= 16
        && (Kind == MidiMessageKind.PitchBend ? Number == 0 : Number is >= 0 and <= 127)
        && (MidiMapEngine.IsContinuous(Target) ? Kind != MidiMessageKind.Note : Kind != MidiMessageKind.PitchBend)
        && (Mode == MidiValueMode.Absolute || (Kind == MidiMessageKind.ControlChange && MidiMapEngine.IsContinuous(Target)));
}

public sealed record MidiSignal(string Device, MidiMessageKind Kind, int Channel, int Number, int Value, int Maximum, bool IsRelease)
{
    // WinMM short messages pack status, data1, data2 into successive bytes.
    public static MidiSignal? Parse(string device, int raw)
    {
        var status = raw & 255;
        var data1 = (raw >> 8) & 255;
        var data2 = (raw >> 16) & 255;
        if (string.IsNullOrWhiteSpace(device) || status < 0x80 || data1 > 127 || data2 > 127) return null;
        var channel = (status & 15) + 1;
        return (status & 0xF0) switch
        {
            0x80 => new(device, MidiMessageKind.Note, channel, data1, data2, 127, true),
            0x90 => new(device, MidiMessageKind.Note, channel, data1, data2, 127, data2 == 0),
            0xB0 => new(device, MidiMessageKind.ControlChange, channel, data1, data2, 127, false),
            0xE0 => new(device, MidiMessageKind.PitchBend, channel, 0, data1 | (data2 << 7), 16383, false),
            _ => null
        };
    }

    public bool IsValid() => !string.IsNullOrWhiteSpace(Device) && Device.Length <= 512 && Enum.IsDefined(Kind)
        && Channel is >= 1 and <= 16 && Value >= 0 && Value <= Maximum
        && (Kind == MidiMessageKind.PitchBend ? Number == 0 && Maximum == 16383 : Number is >= 0 and <= 127 && Maximum == 127);
}

public sealed record MidiAction(MidiTarget Target, double Value, bool IsRelative);

public sealed class MidiMapEngine
{
    private readonly Dictionary<(string Device, int Channel, MidiMessageKind Kind, int Number), bool> pressed = [];
    public List<MidiBinding> Bindings { get; } = [];
    public MidiTarget? LearnTarget { get; set; }
    public string? LearnDevice { get; set; }
    public MidiValueMode LearnMode { get; set; }
    public bool LearnInvert { get; set; }

    public static bool IsContinuous(MidiTarget target) => target is MidiTarget.Crossfader or MidiTarget.LevelA or MidiTarget.LevelB or MidiTarget.Master or MidiTarget.SpeedA or MidiTarget.SpeedB;
    public static bool IsValidBinding(MidiBinding? binding) => binding?.IsValid() == true;

    public List<MidiAction> Process(MidiSignal signal)
    {
        var actions = new List<MidiAction>();
        if (!signal.IsValid()) return actions;
        var key = (signal.Device, signal.Channel, signal.Kind, signal.Number);
        var down = !signal.IsRelease && signal.Value > 0;
        var wasDown = pressed.GetValueOrDefault(key);
        pressed[key] = down;

        if (LearnTarget is { } target)
        {
            // Learning is a non-performing mode: even existing bindings remain still.
            if (LearnDevice != null && !string.Equals(LearnDevice, signal.Device, StringComparison.Ordinal)) return actions;
            if (IsContinuous(target))
            {
                if (signal.Kind == MidiMessageKind.Note) return actions;
                if (LearnMode != MidiValueMode.Absolute && (signal.Kind != MidiMessageKind.ControlChange || RelativeDelta(signal.Value, LearnMode) == 0)) return actions;
            }
            else if (!down || signal.Kind == MidiMessageKind.PitchBend) return actions;

            var binding = new MidiBinding
            {
                Target = target, Device = signal.Device, Channel = signal.Channel, Kind = signal.Kind,
                Number = signal.Number, Invert = LearnInvert,
                Mode = IsContinuous(target) ? LearnMode : MidiValueMode.Absolute
            };
            if (!binding.IsValid()) return actions;
            AddBinding(binding);
            // Consume the learning gesture and any repeated note-on until release.
            pressed[key] = down;
            CancelLearn();
            return actions;
        }

        foreach (var binding in Bindings)
        {
            if (!binding.IsValid() || binding.Device != signal.Device || binding.Channel != signal.Channel || binding.Kind != signal.Kind || binding.Number != signal.Number) continue;
            if (!IsContinuous(binding.Target))
            {
                if (down && !wasDown) actions.Add(new(binding.Target, 1, false));
                continue;
            }
            if (binding.Mode != MidiValueMode.Absolute)
            {
                var delta = RelativeDelta(signal.Value, binding.Mode) / 127d;
                if (delta != 0) actions.Add(new(binding.Target, binding.Invert ? -delta : delta, true));
            }
            else
            {
                var value = signal.Value / (double)signal.Maximum;
                actions.Add(new(binding.Target, binding.Invert ? 1 - value : value, false));
            }
        }
        return actions;
    }

    public void CancelLearn() { LearnTarget = null; LearnDevice = null; }
    public void Remove(MidiTarget target) { Bindings.RemoveAll(binding => binding.Target == target); ResetInputState(); }
    public void ResetInputState() => pressed.Clear();

    public void ReplaceBindings(IEnumerable<MidiBinding> bindings)
    {
        var snapshot = bindings.ToArray();
        Bindings.Clear(); ResetInputState(); CancelLearn();
        foreach (var binding in snapshot)
            if (binding != null && binding.IsValid()) AddBinding(binding);
    }

    private void AddBinding(MidiBinding binding)
    {
        Bindings.RemoveAll(old => old.Target == binding.Target ||
            (old.Device == binding.Device && old.Channel == binding.Channel && old.Kind == binding.Kind && old.Number == binding.Number));
        Bindings.Add(binding);
    }

    private static int RelativeDelta(int value, MidiValueMode mode) => mode switch
    {
        MidiValueMode.RelativeTwosComplement => value < 64 ? value : value - 128,
        MidiValueMode.RelativeBinaryOffset => value - 64,
        _ => 0
    };
}
