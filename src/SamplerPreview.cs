using NAudio.CoreAudioApi;
using NAudio.Wave;

namespace WindowMix;

internal interface ISamplerPreview : IDisposable
{
    event EventHandler<StoppedEventArgs>? PlaybackStopped;
    double PositionFrames { get; }
    void Play();
}

internal sealed class SamplerPreview : ISamplerPreview
{
    private readonly WasapiOut device;
    private readonly RawSourceWaveStream stream;
    private readonly int frameCount;
    private readonly int sourceSampleRate;
    private double lastPosition;
    private bool disposed;

    internal SamplerPreview(SamplerRender rendered)
    {
        frameCount = rendered.Range.FrameCount;
        var wave = rendered.Wave;
        sourceSampleRate = wave.SampleRate;
        stream = new RawSourceWaveStream(wave.OpenPcmStream(rendered.Range),
            new WaveFormat(wave.SampleRate, SampleWave.BitsPerSample, wave.Channels));
        try
        {
            device = new WasapiOut(AudioClientShareMode.Shared, true, 80);
            try { device.Init(stream); }
            catch { device.Dispose(); throw; }
            device.PlaybackStopped += OnPlaybackStopped;
        }
        catch
        {
            stream.Dispose();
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
            lastPosition = Math.Clamp(renderedFrames, lastPosition, frameCount);
            return lastPosition;
        }
    }

    public void Play() => device.Play();

    private void OnPlaybackStopped(object? sender, StoppedEventArgs e)
    {
        if (disposed) return;
        if (e.Exception is null) lastPosition = frameCount;
        PlaybackStopped?.Invoke(this, e);
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        device.PlaybackStopped -= OnPlaybackStopped;
        try { device.Dispose(); }
        finally { stream.Dispose(); }
    }
}
