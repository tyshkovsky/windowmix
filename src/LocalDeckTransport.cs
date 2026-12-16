namespace WindowMix;

internal enum JogSource { Mouse, Midi, Waveform }

internal readonly record struct DeckPosition(double Seconds, double Duration, bool Playing, JogSource? Held)
{
    public double Fraction => Duration > 0 ? Seconds / Duration : 0;
    public double Angle => Seconds % 1.8 * 200;
}

// UI-thread contract. All positions are in source seconds, independent of tempo.
internal interface ILocalDeckTransport
{
    DeckPosition Position { get; }
    ReadOnlyMemory<float> Peaks { get; }
    bool CanScratch { get; }
    void Seek(double seconds);
    void SetPlaying(bool playing);
    bool Grab(JogSource source);
    void Turn(JogSource source, double revolutions);
    void Release(JogSource source);
}

internal sealed class LocalDeckTransport : ILocalDeckTransport
{
    public DeckPosition Position { get; private set; }
    public ReadOnlyMemory<float> Peaks { get; internal set; }
    public bool CanScratch { get; internal set; }
    internal long Revision { get; private set; }
    internal bool Pending { get; private set; }
    private bool resume;

    internal void Reset()
    {
        Revision++;
        Pending = resume = false;
        Position = default;
        Peaks = default;
        CanScratch = false;
    }

    // Ignore a sample taken before a newer pointer gesture or navigation.
    internal void Observe(long revision, double seconds, double duration, bool playing)
    {
        if (revision != Revision || !double.IsFinite(seconds) || !double.IsFinite(duration) || duration <= 0) return;
        Pending = false;
        if (Position.Held == null)
            Position = new(Math.Clamp(seconds, 0, duration), duration, playing, null);
    }

    private void Change(DeckPosition value)
    {
        Position = value;
        Revision++;
        Pending = true;
    }

    public void Seek(double seconds)
    {
        if (!double.IsFinite(seconds) || Position.Duration <= 0) return;
        Change(Position with { Seconds = Math.Clamp(seconds, 0, Position.Duration) });
    }

    public void SetPlaying(bool playing)
    {
        if (Position.Duration <= 0) return;
        if (Position.Held != null) { resume = playing; return; }
        if (playing && Position.Seconds >= Position.Duration) Seek(0);
        Change(Position with { Playing = playing });
    }

    public bool Grab(JogSource source)
    {
        if (Position.Duration <= 0 || Position.Held != null) return false;
        resume = Position.Playing;
        Change(Position with { Playing = false, Held = source });
        return true;
    }

    public void Turn(JogSource source, double revolutions)
    {
        if (Position.Held == source || source == JogSource.Midi && Position.Held == null)
            Seek(Position.Seconds + 1.8 * revolutions);
    }

    public void Release(JogSource source)
    {
        if (Position.Held != source) return;
        Change(Position with { Held = null, Playing = resume && Position.Seconds < Position.Duration });
    }

    internal static double Revolutions(double fromRadians, double toRadians) =>
        Math.IEEERemainder(toRadians - fromRadians, Math.Tau) / Math.Tau;
}
