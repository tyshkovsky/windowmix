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
        IAudioClient? client = null; IAudioCaptureClient? capture = null;
        var com = CoInitializeEx(IntPtr.Zero, 0); // Keep every buffer Get/Release on this MTA thread.
        using var sampleReady = new AutoResetEvent(false);
        try
        {
            lock (gate) status = "Starting deck tempo analysis...";
            var completion = new ActivationCompletion(pid);
            IActivateAudioInterfaceAsyncOperation? operation = null;
            try
            {
                var iid = typeof(IAudioClient).GUID;
                var hr = ActivateAudioInterfaceAsync("VAD\\Process_Loopback", ref iid, completion.Parameters, completion, out operation);
                if (hr < 0) { completion.ReleaseParameters(); Marshal.ThrowExceptionForHR(hr); }
                if (!completion.Result.Task.Wait(TimeSpan.FromSeconds(10)))
                {
                    completion.Abandon(); throw new TimeoutException("Windows did not start process audio capture.");
                }
                client = completion.Result.Task.GetAwaiter().GetResult();
            }
            finally { if (operation != null) Marshal.ReleaseComObject(operation); GC.KeepAlive(completion); }
            if (disposed) { started.TrySetResult(false); return; }
            // Same supported PCM format and auto-conversion used by Microsoft's ApplicationLoopback sample.
            var format = new WaveFormat { Tag = 1, Channels = 2, SampleRate = 44100, AverageBytes = 176400, Align = 4, Bits = 16 };
            Check(client.Initialize(0, 0x00020000 | 0x00040000 | unchecked((int)0x80000000), 0, 0, ref format, IntPtr.Zero));
            Check(client.SetEventHandle(sampleReady.SafeWaitHandle.DangerousGetHandle()));
            var captureId = typeof(IAudioCaptureClient).GUID;
            Check(client.GetService(ref captureId, out var service)); capture = (IAudioCaptureClient)service;
            Check(client.Start()); running = true;
            lock (gate) status = "Listening for a steady beat...";
            started.TrySetResult(true);
            var waitHandles = new WaitHandle[] { stop, sampleReady };
            var samples = new short[8192];
            while (!disposed && WaitHandle.WaitAny(waitHandles, 500) != 0)
            {
                Check(capture.GetNextPacketSize(out var available));
                while (available > 0 && !disposed)
                {
                    Check(capture.GetBuffer(out var data, out var frames, out var flags, out _, out var qpc));
                    if (frames == 0) break;
                    try
                    {
                        var length = checked((int)frames * 2);
                        if (length > samples.Length) samples = new short[length];
                        var time = (flags & 4) == 0 && qpc > 0 ? qpc / 10_000_000d : ClockSeconds - frames / 44100d;
                        lock (gate)
                        {
                            // A discontinuity invalidates any phase history.
                            if ((flags & 1) != 0) detector.Reset();
                            if ((flags & 2) != 0 || data == IntPtr.Zero) detector.AddSilence((int)frames, time);
                            else
                            {
                                Marshal.Copy(data, samples, 0, length);
                                detector.AddPcm16(samples.AsSpan(0, length), 2, time);
                            }
                            sawAudio |= detector.Peak >= .00004;
                            status = detector.Snapshot.HasTempo ? "Estimated from this deck's audio" : "Listening for a steady beat; Tap BPM also works";
                        }
                    }
                    finally { Check(capture.ReleaseBuffer(frames)); }
                    Check(capture.GetNextPacketSize(out available));
                }
            }
        }
        catch (Exception ex)
        {
            lock (gate) { status = "Automatic BPM unavailable: " + ex.GetBaseException().Message + " Use Tap BPM or enter BPM."; detector.Reset(); }
            started.TrySetResult(false);
        }
        finally
        {
            running = false;
            if (client != null) { try { client.Stop(); } catch { } }
            if (capture != null) Marshal.ReleaseComObject(capture);
            if (client != null) Marshal.ReleaseComObject(client);
            if (com >= 0) CoUninitialize();
            started.TrySetResult(false);
            // Dispose only from the capture thread, after WaitAny has finished using the handle.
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
    private static void Check(int hr) { if (hr < 0) Marshal.ThrowExceptionForHR(hr); }

    // The callback owns its unmanaged parameters until Windows actually completes activation,
    // including the late-callback case after a timeout. No stack pointers outlive a P/Invoke.
    [ComVisible(true), ClassInterface(ClassInterfaceType.None)]
    private sealed class ActivationCompletion : IActivateAudioInterfaceCompletionHandler, IAgileObject
    {
        private IntPtr blob, parameters;
        public IntPtr Parameters => parameters;
        public TaskCompletionSource<IAudioClient> Result { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public ActivationCompletion(uint pid)
        {
            blob = Marshal.AllocCoTaskMem(12);
            Marshal.WriteInt32(blob, 0, 1); Marshal.WriteInt32(blob, 4, unchecked((int)pid)); Marshal.WriteInt32(blob, 8, 0);
            var value = new PropVariant { Type = 65, Data = new Blob { Size = 12, Pointer = blob } }; // VT_BLOB
            parameters = Marshal.AllocCoTaskMem(Marshal.SizeOf<PropVariant>()); Marshal.StructureToPtr(value, parameters, false);
        }
        public void Abandon()
        {
            if (!Result.TrySetCanceled() && Result.Task.IsCompletedSuccessfully) Marshal.ReleaseComObject(Result.Task.Result);
        }
        public void ReleaseParameters()
        {
            var p = Interlocked.Exchange(ref parameters, IntPtr.Zero); if (p != IntPtr.Zero) Marshal.FreeCoTaskMem(p);
            p = Interlocked.Exchange(ref blob, IntPtr.Zero); if (p != IntPtr.Zero) Marshal.FreeCoTaskMem(p);
        }
        public int ActivateCompleted(IActivateAudioInterfaceAsyncOperation operation)
        {
            object? activated = null;
            try
            {
                Check(operation.GetActivateResult(out var result, out activated)); Check(result);
                var client = (IAudioClient)activated; activated = null;
                if (!Result.TrySetResult(client)) Marshal.ReleaseComObject(client);
            }
            catch (Exception ex) { if (activated != null) Marshal.ReleaseComObject(activated); Result.TrySetException(ex); }
            finally { ReleaseParameters(); }
            return 0;
        }
    }
    [StructLayout(LayoutKind.Sequential)] private struct Blob { public uint Size; public IntPtr Pointer; }
    [StructLayout(LayoutKind.Sequential)] private struct PropVariant { public ushort Type, Reserved1, Reserved2, Reserved3; public Blob Data; }
    [StructLayout(LayoutKind.Sequential, Pack = 2)] private struct WaveFormat
    { public ushort Tag, Channels; public uint SampleRate, AverageBytes; public ushort Align, Bits, Extra; }
    [DllImport("Mmdevapi.dll", ExactSpelling = true, CharSet = CharSet.Unicode)]
    private static extern int ActivateAudioInterfaceAsync(string deviceInterfacePath, ref Guid riid, IntPtr activationParams,
        IActivateAudioInterfaceCompletionHandler completionHandler, out IActivateAudioInterfaceAsyncOperation operation);
    [DllImport("ole32.dll")] private static extern int CoInitializeEx(IntPtr reserved, uint flags);
    [DllImport("ole32.dll")] private static extern void CoUninitialize();
    [DllImport("winmm.dll")] private static extern uint timeBeginPeriod(uint period);
    [DllImport("winmm.dll")] private static extern uint timeEndPeriod(uint period);
    [ComImport, Guid("94EA2B94-E9CC-49E0-C0FF-EE64CA8F5B90"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)] private interface IAgileObject { }
    [ComImport, Guid("41D949AB-9862-444A-80F6-C261334DA5EB"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IActivateAudioInterfaceCompletionHandler { [PreserveSig] int ActivateCompleted(IActivateAudioInterfaceAsyncOperation operation); }
    [ComImport, Guid("72A22D78-CDE4-431D-B8CC-843A71199B6D"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IActivateAudioInterfaceAsyncOperation { [PreserveSig] int GetActivateResult(out int result, [MarshalAs(UnmanagedType.IUnknown)] out object activated); }
    [ComImport, Guid("1CB9AD4C-DBFA-4C32-B178-C2F568A703B2"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioClient
    {
        [PreserveSig] int Initialize(int share, int flags, long duration, long periodicity, ref WaveFormat format, IntPtr session);
        [PreserveSig] int GetBufferSize(out uint frames);
        [PreserveSig] int GetStreamLatency(out long latency);
        [PreserveSig] int GetCurrentPadding(out uint frames);
        [PreserveSig] int IsFormatSupported(int share, IntPtr format, out IntPtr closest);
        [PreserveSig] int GetMixFormat(out IntPtr format);
        [PreserveSig] int GetDevicePeriod(out long normal, out long minimum);
        [PreserveSig] int Start();
        [PreserveSig] int Stop();
        [PreserveSig] int Reset();
        [PreserveSig] int SetEventHandle(IntPtr handle);
        [PreserveSig] int GetService(ref Guid iid, [MarshalAs(UnmanagedType.IUnknown)] out object service);
    }
    [ComImport, Guid("C8ADBD64-E71E-48A0-A4DE-185C395CD317"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioCaptureClient
    {
        [PreserveSig] int GetBuffer(out IntPtr data, out uint frames, out uint flags, out ulong position, out ulong qpc);
        [PreserveSig] int ReleaseBuffer(uint frames);
        [PreserveSig] int GetNextPacketSize(out uint frames);
    }
}
