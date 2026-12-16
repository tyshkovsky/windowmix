using NAudio.CoreAudioApi;
using NAudio.Wave;
using System.Runtime.InteropServices;

namespace WindowMix;

internal sealed record OutputEndpoint(string Id, string Name);

// No endpoint or session volume writes. The capture client has no render path.
internal class WindowsOutput
{
    internal virtual OutputEndpoint Default()
    {
        if (Environment.GetCommandLineArgs().Contains("--no-audio-device"))
            throw new InvalidOperationException("Hardware disabled for this run.");
        using var devices = new MMDeviceEnumerator();
        using var device = devices.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
        return new(device.ID,device.FriendlyName);
    }

    protected static void CheckEndpoint(OutputEndpoint requested, string id)
    {
        if (requested.Id != id)
            throw new InvalidOperationException("Default playback device changed. Refresh Windows Output and confirm again.");
    }

    internal virtual void Read(OutputEndpoint requested, WaitHandle stop, Action ready, ProcessLoopback.PacketHandler packet)
    {
        if (Environment.GetCommandLineArgs().Contains("--no-audio-device"))
            throw new InvalidOperationException("Hardware disabled for this run.");
        using var devices = new MMDeviceEnumerator();
        using var device = devices.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
        CheckEndpoint(requested,device.ID);
        using var client = device.AudioClient;
        // Let the shared engine convert the endpoint mix (often float 48 kHz)
        // to the sampler's stereo format. Never fall back to a microphone.
        const int rate = ProcessLoopback.SampleRate;
        client.Initialize(AudioClientShareMode.Shared, AudioClientStreamFlags.Loopback |
            AudioClientStreamFlags.AutoConvertPcm | AudioClientStreamFlags.SrcDefaultQuality,
            1_000_000,0,new WaveFormat(rate,16,2),Guid.Empty);
        var capture = client.AudioCaptureClient;
        var samples = new short[client.BufferSize*2];
        if (stop.WaitOne(0)) return;
        client.Start();
        try
        {
            ready();
            long checkAt = 0;
            while (!stop.WaitOne(5))
            {
                if (Environment.TickCount64 >= checkAt)
                {
                    using var current = devices.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
                    CheckEndpoint(requested,current.ID);
                    if (device.State != DeviceState.Active) throw new InvalidOperationException("Playback device unavailable.");
                    checkAt = Environment.TickCount64 + 250;
                }
                while (!stop.WaitOne(0) && capture.GetNextPacketSize() > 0)
                {
                    var pointer = capture.GetBuffer(out var frames,out var flags,out _,out var qpc);
                    if (frames == 0) break;
                    try
                    {
                        var time = qpc > 0 && (flags & AudioClientBufferFlags.TimestampError) == 0
                            ? qpc/10_000_000d : ProcessLoopback.ClockSeconds - frames/(double)rate;
                        var span = samples.AsSpan(0,frames*2);
                        if ((flags & AudioClientBufferFlags.Silent) != 0 || pointer == IntPtr.Zero) span.Clear();
                        else Marshal.Copy(pointer,samples,0,span.Length);
                        packet(span,frames,time,(flags & AudioClientBufferFlags.DataDiscontinuity) != 0);
                    }
                    finally { capture.ReleaseBuffer(frames); }
                }
            }
        }
        finally { client.Stop(); }
    }
}

internal sealed class OutputSession(WindowsOutput input, OutputEndpoint endpoint)
{
    private int peak;
    internal double TakeLevel() => Interlocked.Exchange(ref peak,0)/32768d;

    internal void Read(uint unused,WaitHandle stop,Action ready,ProcessLoopback.PacketHandler packet)
    {
        input.Read(endpoint,stop,ready,(pcm,frames,time,gap) =>
        {
            int value = 0;
            foreach (var sample in pcm) value = Math.Max(value,Math.Abs((int)sample));
            if (value > Volatile.Read(ref peak)) Interlocked.Exchange(ref peak,value);
            packet(pcm,frames,time,gap);
        });
        if (!stop.WaitOne(0)) throw new InvalidOperationException("Windows Output disconnected.");
    }
}
