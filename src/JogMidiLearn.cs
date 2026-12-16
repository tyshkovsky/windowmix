namespace WindowMix;

// Input only. Kept separate from saved mixer targets until Integration assigns IDs.
// Feed parsed signals on the UI thread, after filtering disconnected ports.
internal sealed class JogMidiLearn(ILocalDeckTransport deck)
{
    internal enum Control { Wheel, Touch }
    internal readonly record struct Address(string Device, int Channel, MidiMessageKind Kind, int Number);
    internal readonly record struct Mapping(Address Source, MidiValueMode Mode, bool Invert);

    internal Mapping? Wheel { get; private set; }
    internal Mapping? Touch { get; private set; }
    internal Control? Learning { get; private set; }
    private MidiValueMode mode;
    private bool invert;
    private bool down;

    internal void Begin(Control control, MidiValueMode encoder = MidiValueMode.RelativeTwosComplement, bool reverse = false)
    {
        if (control == Control.Wheel && encoder is not (MidiValueMode.RelativeTwosComplement or MidiValueMode.RelativeBinaryOffset))
            throw new ArgumentOutOfRangeException(nameof(encoder));
        ResetInput();
        Learning = control;
        mode = encoder;
        invert = reverse;
    }

    internal void ResetInput()
    {
        Learning = null;
        down = false;
        deck.Release(JogSource.Midi);
    }

    internal bool Process(MidiSignal signal, double ticksPerTurn)
    {
        if (!signal.IsValid() || signal.Kind == MidiMessageKind.PitchBend) return false;
        var address = new Address(signal.Device, signal.Channel, signal.Kind, signal.Number);
        var pressed = !signal.IsRelease && signal.Value != 0;
        if (Learning is { } target)
        {
            if (target == Control.Wheel)
            {
                if (signal.Kind != MidiMessageKind.ControlChange || Delta(signal.Value, mode) == 0 ||
                    Touch?.Source == address) return false;
                Wheel = new(address, mode, invert);
            }
            else
            {
                if (!pressed || Wheel?.Source == address) return false;
                Touch = new(address, MidiValueMode.Absolute, false);
                down = true; // Consume repeated note-on until the learning gesture ends.
            }
            Learning = null;
            return true;
        }

        if (Touch?.Source == address)
        {
            if (pressed && !down) deck.Grab(JogSource.Midi);
            if (!pressed) deck.Release(JogSource.Midi);
            down = pressed;
            return true;
        }
        if (Wheel is not { } wheel || wheel.Source != address ||
            !double.IsFinite(ticksPerTurn) || ticksPerTurn <= 0) return false;
        int ticks = Delta(signal.Value, wheel.Mode);
        if (ticks != 0) deck.Turn(JogSource.Midi, (wheel.Invert ? -ticks : ticks) / ticksPerTurn);
        return true;
    }

    private static int Delta(int value, MidiValueMode encoder) =>
        encoder == MidiValueMode.RelativeBinaryOffset ? value - 64 : value < 64 ? value : value - 128;
}
