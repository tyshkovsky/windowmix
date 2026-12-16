using System.Diagnostics;
using System.Runtime.InteropServices;
using NAudio.CoreAudioApi;
using NAudio.CoreAudioApi.Interfaces;

namespace WindowMix;

/// <summary>
/// Reads only the selected browser's audio-session meters. Nothing is written to disk or
/// transmitted. A process-loopback PCM backend is opt-in on Windows build 20348+.
/// Separate browser process IDs are essential for separate decks.
/// </summary>
public sealed class DeckTempoCapture : IDisposable
{
    private readonly object gate = new();
    private readonly TempoDetector detector = new();
    private readonly ManualResetEvent stop = new(false);
    private Thread? worker;
    private int stopClosed;
    private volatile bool disposed, running;
    private bool sawAudio, hasSessionMeter;
    private bool usePeakMeters = true;
    private uint rootProcessId;
    private HashSet<uint> processIds = [];
    private string status = "Tempo analysis not started";
    public static double ClockSeconds => Stopwatch.GetTimestamp() / (double)Stopwatch.Frequency;
    public bool IsRunning => running;
    public bool SupportsBeatPhase => !usePeakMeters && running;
    public string Status { get { lock (gate) return status; } }
    public TempoEstimate Snapshot { get { lock (gate) return detector.Snapshot; } }
    public double Peak { get { lock (gate) return detector.Peak; } }
    public bool SawAudio { get { lock (gate) return sawAudio; } }
    public bool HasSessionMeter { get { lock (gate) return hasSessionMeter; } }
    public void Reset()
    {
        lock (gate)
        {
            detector.Reset();
            sawAudio = false;
        }
    }
    public void SetProcessIds(IEnumerable<uint> ids)
    {
        var updated = ids.Where(id => id > 0).ToHashSet();
        lock (gate)
        {
            if (rootProcessId != 0) updated.Add(rootProcessId);
            if (!processIds.SetEquals(updated)) processIds = updated;
        }
    }
    public Task<bool> StartAsync(uint browserProcessId, bool preferNativeLoopback = false)
    {
        if (disposed) throw new ObjectDisposedException(nameof(DeckTempoCapture));
        if (worker != null) throw new InvalidOperationException("Capture has already been started.");
        if (browserProcessId == 0) throw new ArgumentOutOfRangeException(nameof(browserProcessId));
        usePeakMeters = !preferNativeLoopback || !OperatingSystem.IsWindowsVersionAtLeast(10, 0, 20348);
        lock (gate)
        {
            rootProcessId = browserProcessId;
            processIds.Add(browserProcessId);
        }
        var started = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        worker = new Thread(() => { if (usePeakMeters) RunMeters(started); else Run(browserProcessId, started); }) { IsBackground = true, Name = "WindowMix deck tempo" };
        worker.SetApartmentState(ApartmentState.MTA); worker.Start(); return started.Task;
    }
    private sealed record SessionMeter(uint ProcessId, AudioSessionControl Session, AudioMeterInformation Meter);

    private void RunMeters(TaskCompletionSource<bool> started)
    {
        var com = CoInitializeEx(IntPtr.Zero, 0);
        var sessions = new List<SessionMeter>();
        var devices = new List<MMDevice>();
        MMDeviceEnumerator? enumerator = null;
        var timerResolution = timeBeginPeriod(1) == 0;
        try
        {
            enumerator = new MMDeviceEnumerator();
            var discoverAt = 0d;
            var nextSample = ClockSeconds;
            var lastAudible = double.NegativeInfinity;
            var lastMeterAt = double.NegativeInfinity;
            var queriedAllEndpoints = false;
            HashSet<uint>? lastIds = null;
            running = true;
            started.TrySetResult(true);
            while (!disposed)
            {
                var now = ClockSeconds;
                HashSet<uint> ids;
                lock (gate) ids = processIds;
                var idsChanged = !ReferenceEquals(ids,lastIds);
                var invalidSession = idsChanged && sessions.Any(session => !ids.Contains(session.ProcessId));
                var shouldSearch = now >= discoverAt || idsChanged && sessions.Count == 0;
                lastIds = ids;
                if (invalidSession || shouldSearch && (sessions.Count == 0 || now - lastAudible > 1.25))
                {
                    // Retry other outputs if the previously matched default
                    // device never produced audio (e.g. per-app output routing).
                    var useAll = sessions.Count > 0 && !queriedAllEndpoints && !invalidSession;
                    ReleaseMeters(sessions,devices);
                    queriedAllEndpoints = FindMeters(enumerator,ids,sessions,devices,useAll);
                    discoverAt = ClockSeconds + (queriedAllEndpoints ? .7 : .55);
                }
                float peak = 0;
                var validMeters = 0;
                foreach (var session in sessions)
                {
                    try
                    {
                        var value = session.Meter.MasterPeakValue;
                        if (!float.IsFinite(value)) continue;
                        peak = Math.Max(peak, value);
                        validMeters++;
                    }
                    catch (Exception ex) when (ex is COMException or InvalidComObjectException) { }
                }
                now = ClockSeconds;
                if (peak >= .00004f) lastAudible = now;
                else if (validMeters == 0) lastAudible = double.NegativeInfinity;
                lock (gate)
                {
                    hasSessionMeter = validMeters != 0;
                    if (hasSessionMeter) lastMeterAt = now;
                    else if (now - lastMeterAt > .25 && double.IsFinite(lastMeterAt))
                    {
                        detector.Reset();
                        lastMeterAt = double.NegativeInfinity;
                    }
                    // A meter reports the preceding device period. Timing is deliberately not
                    // advertised as a precise beat grid, even when BPM confidence is high.
                    sawAudio |= peak >= .00004f;
                    if (sawAudio && hasSessionMeter) detector.AddPeak(peak, now - .01);
                    status = !hasSessionMeter ? "Waiting for this deck's Windows audio session"
                        : !sawAudio ? "The deck's audio session is silent"
                        : detector.Snapshot.HasTempo ? "Estimated from this deck's level meter; timing is approximate"
                        : "Listening for a steady beat; Tap BPM also works";
                }
                // Poll faster than the typical 10 ms meter window so scheduling
                // jitter does not skip an entire window containing a short hit.
                const double sampleInterval = .005;
                nextSample += sampleInterval;
                var clock = ClockSeconds;
                if (nextSample < clock) nextSample = clock + sampleInterval;
                var milliseconds = (int)Math.Max(1, Math.Ceiling((nextSample - clock) * 1000));
                if (stop.WaitOne(milliseconds)) break;
            }
        }
        catch (Exception ex) { lock (gate) { status = "Automatic BPM unavailable: " + ex.Message + " Use Tap BPM."; detector.Reset(); } started.TrySetResult(false); }
        finally
        {
            running = false;
            ReleaseMeters(sessions,devices);
            DisposeMeterResource(enumerator);
            lock (gate) hasSessionMeter = false;
            if (timerResolution) timeEndPeriod(1);
            if (com >= 0) CoUninitialize(); started.TrySetResult(false);
            CloseStopHandle();
        }
    }

    private static bool FindMeters(MMDeviceEnumerator enumerator, IReadOnlySet<uint> ids,
        List<SessionMeter> meters, List<MMDevice> devices, bool allEndpoints)
    {
        string? defaultId = null;
        try
        {
            var device = enumerator.GetDefaultAudioEndpoint(DataFlow.Render,Role.Multimedia);
            devices.Add(device);
            defaultId = device.ID;
            CollectMeters(device,ids,meters);
        }
        catch (Exception ex) when (ex is COMException or InvalidComObjectException) { }
        if (meters.Count > 0 && !allEndpoints) return false;
        try
        {
            foreach (var device in enumerator.EnumerateAudioEndPoints(DataFlow.Render,DeviceState.Active))
            {
                devices.Add(device);
                try
                {
                    if (!StringComparer.OrdinalIgnoreCase.Equals(device.ID,defaultId))
                        CollectMeters(device,ids,meters);
                }
                catch (Exception ex) when (ex is COMException or InvalidComObjectException) { }
            }
        }
        catch (Exception ex) when (ex is COMException or InvalidComObjectException) { }
        return true;
    }

    private static void CollectMeters(MMDevice device, IReadOnlySet<uint> ids, List<SessionMeter> meters)
    {
        var sessions = device.AudioSessionManager.Sessions;
        var count = sessions.Count;
        for (var i = 0; i < count; i++)
        {
            AudioSessionControl? session = null;
            try
            {
                session = sessions[i];
                var pid = session.GetProcessID;
                if (!ids.Contains(pid) || session.State != AudioSessionState.AudioSessionStateActive
                    || session.AudioMeterInformation is not { } meter) continue;
                meters.Add(new SessionMeter(pid,session,meter));
                session = null; // Ownership moves to ReleaseMeters.
            }
            catch (Exception ex) when (ex is COMException or InvalidComObjectException) { }
            finally { DisposeMeterResource(session); }
        }
    }

    private static void ReleaseMeters(List<SessionMeter> meters, List<MMDevice> devices)
    {
        foreach (var session in meters) DisposeMeterResource(session.Session);
        foreach (var device in devices) DisposeMeterResource(device);
        meters.Clear();
        devices.Clear();
    }

    private static void DisposeMeterResource(IDisposable? resource)
    {
        try { resource?.Dispose(); }
        catch (Exception ex) when (ex is COMException or InvalidComObjectException) { }
    }
    private void Run(uint pid, TaskCompletionSource<bool> started)
    {
        try
        {
            lock (gate) status = "Starting deck tempo analysis...";
            ProcessLoopback.Read(pid, stop, () =>
            {
                running = true;
                lock (gate) status = "Listening for a steady beat...";
                started.TrySetResult(true);
            }, (samples, frames, time, discontinuity) =>
            {
                lock (gate)
                {
                    // A discontinuity invalidates any phase history.
                    if (discontinuity) detector.Reset();
                    if (samples.IsEmpty) detector.AddSilence(frames, time);
                    else detector.AddPcm16(samples, ProcessLoopback.Channels, time);
                    sawAudio |= detector.Peak >= .00004;
                    status = detector.Snapshot.HasTempo ? "Estimated from this deck's audio" : "Listening for a steady beat; Tap BPM also works";
                }
            });
        }
        catch (Exception ex)
        {
            lock (gate) { status = "Automatic BPM unavailable: " + ex.GetBaseException().Message + " Use Tap BPM or enter BPM."; detector.Reset(); }
        }
        finally
        {
            running = false;
            started.TrySetResult(false);
            CloseStopHandle();
        }
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        try { stop.Set(); } catch (ObjectDisposedException) { }
        if (worker == null) CloseStopHandle();
        // Never block the UI while COM finishes an activation or a capture callback.
    }
    private void CloseStopHandle() { if (Interlocked.Exchange(ref stopClosed, 1) == 0) stop.Dispose(); }
    [DllImport("ole32.dll")] private static extern int CoInitializeEx(IntPtr reserved, uint flags);
    [DllImport("ole32.dll")] private static extern void CoUninitialize();
    [DllImport("winmm.dll")] private static extern uint timeBeginPeriod(uint period);
    [DllImport("winmm.dll")] private static extern uint timeEndPeriod(uint period);
}
