using System.IO;
using NAudio.CoreAudioApi;
using NAudio.Wave;

namespace WindowMix;

internal interface ISamplerPreview : IDisposable
{
    event EventHandler<StoppedEventArgs>? PlaybackStopped;
    double PositionFrames { get; }
    void Play();
}

internal readonly record struct SamplerPreviewSpan(SampleRange Range, int Offset, int OutputFrames)
{
    internal int FrameCount => OutputFrames - Offset;

    internal static SamplerPreviewSpan Create(SampleRange range, double speed, double start)
    {
        var frames = StemDsp.OutputFrames(range.FrameCount, speed);
        var offset = (int)Math.Clamp(Math.Round((start - range.StartFrame) * frames / range.FrameCount), 0, frames - 1);
        return new SamplerPreviewSpan(range, offset, frames);
    }

    internal double SourceFrame(double position) =>
        Range.StartFrame + Range.FrameCount * Math.Clamp((Offset + position) / OutputFrames, 0, 1);
}

internal readonly record struct SamplerPreviewTimeline(SamplerPreviewSpan Intro, SamplerPreviewSpan Repeat)
{
    internal (SampleRange Range, double Frame) Locate(double framesPlayed, bool atAudioEnd)
    {
        if (framesPlayed < Intro.FrameCount || framesPlayed == Intro.FrameCount && atAudioEnd)
            return (Intro.Range, Intro.SourceFrame(framesPlayed));

        var inRepeats = framesPlayed - Intro.FrameCount;
        var position = inRepeats % Repeat.FrameCount;
        if (atAudioEnd && position == 0) position = Repeat.FrameCount;
        return (Repeat.Range, Repeat.SourceFrame(position));
    }
}

// Keep a single WASAPI stream. Fill a device buffer through the splice without
// waiting for a stop event or routing the audio through a second output device.
internal sealed class SamplerPreviewSource : IWaveProvider, IDisposable
{
    private readonly IWaveProvider intro;
    private readonly SamplerGain? rawGain;
    internal void SetRawGain(double db) => rawGain?.Set(db);
    private readonly IWaveProvider repeat;
    private readonly Action rewindRepeat;
    private readonly int repeatFrames;
    private IWaveProvider current;
    private int remaining;
    private long framesRead;
    private bool loop;
    private bool ended;
    private bool disposed;

    internal SamplerPreviewSource(SamplerRender first, SamplerRender repeated, bool loop, double gainDb = 0)
    {
        rawGain = new SamplerGain(first.Wave.SampleRate,first.Wave.Channels,gainDb);
        var firstStream = OpenRaw(first);
        RawSourceWaveStream repeatStream;
        try { repeatStream = first == repeated ? firstStream : OpenRaw(repeated); }
        catch { firstStream.Dispose(); throw; }
        intro = current = firstStream;
        repeat = repeatStream;
        rewindRepeat = () => repeatStream.Position = 0;
        remaining = first.Range.FrameCount;
        repeatFrames = repeated.Range.FrameCount;
        this.loop = loop;
    }

    internal SamplerPreviewSource(StemMixSource first, StemMixSource? repeated, bool loop)
    {
        if (repeated is not null) repeated.FollowRoutingFrom(first);
        var repeatedMix = repeated ?? first;
        intro = current = first;
        repeat = repeatedMix;
        rewindRepeat = repeatedMix.Rewind;
        remaining = first.FrameCount;
        repeatFrames = repeatedMix.FrameCount;
        this.loop = loop;
    }

    public WaveFormat WaveFormat => intro.WaveFormat;
    internal long FramesRead => Interlocked.Read(ref framesRead);
    internal bool Loop { get => Volatile.Read(ref loop); set => Volatile.Write(ref loop, value); }
    internal double GateReductionDb(int index) => Volatile.Read(ref current) is StemMixSource stems
        ? stems.GateReductionDb(index) : 0;

    public int Read(byte[] buffer, int offset, int count)
    {
        if (ended) return 0;
        var align = WaveFormat.BlockAlign;
        var requested = count - count % align;
        var written = 0;
        while (written < requested)
        {
            if (remaining == 0)
            {
                if (!Loop)
                {
                    // When EOF has been handed to the device, a late toggle is for the next audition.
                    ended = true;
                    break;
                }
                rewindRepeat();
                Volatile.Write(ref current, repeat);
                remaining = repeatFrames;
            }

            var read = current.Read(buffer, offset + written, Math.Min(requested - written, remaining * align));
            if (read <= 0 || read % align != 0)
                throw new InvalidDataException("The preview ended before its selected range.");
            remaining -= read / align;
            written += read;
        }
        rawGain?.Process(buffer.AsSpan(offset,written));
        Interlocked.Add(ref framesRead, written / align);
        return written;
    }

    internal static RawSourceWaveStream OpenRaw(SamplerRender rendered) => new(
        rendered.Wave.OpenPcmStream(rendered.Range),
        new WaveFormat(rendered.Wave.SampleRate, SampleWave.BitsPerSample, rendered.Wave.Channels));

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        try { ((IDisposable)intro).Dispose(); }
        finally { if (!ReferenceEquals(repeat, intro)) ((IDisposable)repeat).Dispose(); }
    }
}

internal sealed class SamplerPreview : ISamplerPreview
{
    private readonly WasapiOut device;
    private readonly IDisposable source;
    private readonly Func<double> framesAvailable;
    private readonly int sourceSampleRate;
    private double lastPosition;
    private bool disposed;

    internal SamplerPreview(SamplerRender rendered) : this(SamplerPreviewSource.OpenRaw(rendered),
        () => rendered.Range.FrameCount) { }

    internal SamplerPreview(SamplerPreviewSource source) : this(source, () => source.FramesRead) { }

    private SamplerPreview(IWaveProvider provider, Func<double> framesAvailable)
    {
        this.framesAvailable = framesAvailable;
        sourceSampleRate = provider.WaveFormat.SampleRate;
        source = (IDisposable)provider;
        try
        {
            device = new WasapiOut(AudioClientShareMode.Shared, true, 80);
            try { device.Init(provider); }
            catch { device.Dispose(); throw; }
            device.PlaybackStopped += OnPlaybackStopped;
        }
        catch
        {
            source.Dispose();
            throw;
        }
    }

    public event EventHandler<StoppedEventArgs>? PlaybackStopped;

    public double PositionFrames
    {
        get
        {
            if (disposed || device.PlaybackState == PlaybackState.Stopped) return lastPosition;
            // WASAPI reports the consumed audio, while the source stream can be a
            // buffer ahead. NAudio exposes that device clock in output-format bytes.
            var renderedFrames = device.GetPosition() * (double)sourceSampleRate /
                device.OutputWaveFormat.AverageBytesPerSecond;
            lastPosition = Math.Clamp(renderedFrames, lastPosition, Math.Max(lastPosition, framesAvailable()));
            return lastPosition;
        }
    }

    public void Play() => device.Play();

    private void OnPlaybackStopped(object? sender, StoppedEventArgs e)
    {
        if (disposed) return;
        if (e.Exception is null) lastPosition = framesAvailable();
        PlaybackStopped?.Invoke(this, e);
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        device.PlaybackStopped -= OnPlaybackStopped;
        try { device.Dispose(); }
        finally { source.Dispose(); }
    }
}
