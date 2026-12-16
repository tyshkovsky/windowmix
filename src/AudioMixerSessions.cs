using System.Runtime.InteropServices;
using NAudio.CoreAudioApi;

namespace WindowMix;

internal sealed record AudioMixerSnapshot(
    IReadOnlyList<int> SessionCounts,
    float[][] Volumes,
    IReadOnlyList<string> Diagnostics,
    string? Error)
{
    public static AudioMixerSnapshot Empty { get; } = new([0, 0], [[], []], [], null);
}

// All instances and operations stay on the mixer worker's MTA thread.
internal sealed class AudioMixerSessions : IDisposable
{
    private sealed record Entry(AudioSessionControl Session, int Deck);
    private List<Entry> entries = [];
    private List<MMDevice> devices = [];
    private MMDeviceEnumerator? enumerator;
    private string[] diagnostics = [];
    private string? discoveryError;

    public void Discover(IReadOnlySet<uint>[] pids, string? processError, Action applyPendingGains)
    {
        var nextEntries = new List<Entry>();
        var nextDevices = new List<MMDevice>();
        var notes = new List<string> { $"A processes: {string.Join(',', pids[0])}; B processes: {string.Join(',', pids[1])}" };
        discoveryError = processError;
        try
        {
            enumerator ??= new MMDeviceEnumerator();
            foreach (var device in enumerator.EnumerateAudioEndPoints(DataFlow.Render, DeviceState.Active))
            {
                nextDevices.Add(device);
                applyPendingGains();
                try
                {
                    var sessions = device.AudioSessionManager.Sessions;
                    var count = sessions.Count;
                    notes.Add($"Device {device.FriendlyName}: {count} sessions");
                    for (var index = 0; index < count; index++)
                    {
                        Collect(sessions[index], pids, nextEntries);
                        applyPendingGains();
                    }
                }
                catch (Exception ex)
                {
                    // A device can disappear during enumeration. Continue
                    // connecting the other render endpoints.
                    notes.Add("An audio endpoint changed during discovery: " + ex.Message);
                }
            }

            Release(entries, devices);
            entries = nextEntries;
            devices = nextDevices;
            notes.Add($"Matched deck sessions: {entries.Count}");
        }
        catch (Exception ex)
        {
            Release(nextEntries, nextDevices);
            discoveryError ??= "Audio connection: " + ex.Message;
        }
        diagnostics = notes.ToArray();
    }

    private static void Collect(AudioSessionControl session, IReadOnlySet<uint>[] pids, List<Entry> found)
    {
        var matched = false;
        try
        {
            var pid = session.GetProcessID;
            var deck = pids[0].Contains(pid) ? 0 : pids[1].Contains(pid) ? 1 : -1;
            if (deck < 0 || session.SimpleAudioVolume == null) return;
            found.Add(new Entry(session, deck));
            matched = true;
        }
        finally
        {
            if (!matched) DisposeSafely(session);
        }
    }

    public AudioMixerSnapshot Apply(float a, float b)
    {
        var volumesA = new List<float>();
        var volumesB = new List<float>();
        var error = discoveryError;
        foreach (var entry in entries)
        {
            try
            {
                var volume = entry.Session.SimpleAudioVolume;
                volume.Volume = entry.Deck == 0 ? a : b;
                (entry.Deck == 0 ? volumesA : volumesB).Add(volume.Volume);
            }
            catch (Exception ex) { error ??= "Audio device changed; reconnecting: " + ex.Message; }
        }
        return new([volumesA.Count, volumesB.Count], [volumesA.ToArray(), volumesB.ToArray()], diagnostics, error);
    }

    internal StereoLevel? ReadLevel(int deck)
    {
        double left=0,right=0;
        bool found=false;
        foreach (var entry in entries)
        {
            if (entry.Deck!=deck) continue;
            try
            {
                var levels=entry.Session.AudioMeterInformation?.PeakValues;
                if (levels==null || levels.Count!=2) continue;
                float l=levels[0],r=levels[1];
                if (!float.IsFinite(l) || !float.IsFinite(r)) continue;
                left+=l*l; right+=r*r;
                found=true;
            }
            catch (Exception) { /* Session expired or does not expose per-channel peaks. */ }
        }
        // Session meters expose peaks, not RMS. Leave headroom for full-scale music.
        // Match -3 dBFS peak to the local -14 dBFS RMS reference.
        double scale=Math.Pow(10,-11/20d);
        return found ? new(Math.Sqrt(left)*scale,Math.Sqrt(right)*scale) : null;
    }

    private static void Release(List<Entry> sessionEntries, List<MMDevice> outputDevices)
    {
        foreach (var entry in sessionEntries) DisposeSafely(entry.Session);
        foreach (var device in outputDevices) DisposeSafely(device);
        sessionEntries.Clear();
        outputDevices.Clear();
    }

    private static void DisposeSafely(IDisposable? item)
    {
        try { item?.Dispose(); }
        catch (Exception ex) when (ex is COMException or InvalidComObjectException) { }
    }

    public void Dispose()
    {
        Release(entries, devices);
        DisposeSafely(enumerator);
    }
}
