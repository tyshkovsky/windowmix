using System.Diagnostics;
using System.Runtime.InteropServices;

namespace WindowMix;

// The process-only WASAPI path is shared by tempo analysis and sample recording.
internal static class ProcessLoopback
{
    internal const int SampleRate = 44100;
    internal const int Channels = 2;
    internal const int BlockAlign = Channels * sizeof(short);
    internal static double ClockSeconds => Stopwatch.GetTimestamp() / (double)Stopwatch.Frequency;
    internal delegate void PacketHandler(ReadOnlySpan<short> samples, int frames, double time, bool discontinuity);

    internal static void Read(uint pid, WaitHandle stop, Action started, PacketHandler handlePacket)
    {
        IAudioClient? client = null;
        IAudioCaptureClient? capture = null;
        var com = CoInitializeEx(IntPtr.Zero, 0);
        using var sampleReady = new AutoResetEvent(false);
        try
        {
            Check(com);
            if (stop.WaitOne(0)) return;

            var completion = new ActivationCompletion(pid);
            IActivateAudioInterfaceAsyncOperation? operation = null;
            try
            {
                var iid = typeof(IAudioClient).GUID;
                var hr = ActivateAudioInterfaceAsync("VAD\\Process_Loopback", ref iid, completion.Parameters, completion, out operation);
                if (hr < 0)
                {
                    completion.ReleaseParameters();
                    Check(hr);
                }
                var waitForActivation = new[] { stop, ((IAsyncResult)completion.Result.Task).AsyncWaitHandle };
                var result = WaitHandle.WaitAny(waitForActivation, TimeSpan.FromSeconds(8));
                if (result != 1)
                {
                    completion.Abandon();
                    if (result == 0) return;
                    throw new TimeoutException("Windows did not start process audio capture.");
                }
                client = completion.Result.Task.GetAwaiter().GetResult();
            }
            finally
            {
                if (operation != null) Marshal.ReleaseComObject(operation);
                GC.KeepAlive(completion);
            }

            // Same PCM format and auto-conversion used by Microsoft's ApplicationLoopback sample.
            const int loopbackWithEventAndConversion = 0x00020000 | 0x00040000 | unchecked((int)0x80000000);
            var format = new WaveFormat { Tag = 1, Channels = Channels, SampleRate = SampleRate,
                AverageBytes = SampleRate * BlockAlign, Align = BlockAlign, Bits = 16 };
            Check(client.Initialize(0, loopbackWithEventAndConversion, 0, 0, ref format, IntPtr.Zero));
            Check(client.SetEventHandle(sampleReady.SafeWaitHandle.DangerousGetHandle()));
            var captureId = typeof(IAudioCaptureClient).GUID;
            Check(client.GetService(ref captureId, out var service));
            capture = (IAudioCaptureClient)service;
            Check(client.Start());
            started();

            var waitHandles = new[] { stop, sampleReady };
            var samples = new short[8192];
            while (WaitHandle.WaitAny(waitHandles, 500) != 0)
            {
                Check(capture.GetNextPacketSize(out var available));
                while (available > 0 && !stop.WaitOne(0))
                {
                    Check(capture.GetBuffer(out var data, out var frames, out var flags, out _, out var qpc));
                    if (frames == 0) break;
                    try
                    {
                        var frameCount = checked((int)frames);
                        var time = (flags & 4) == 0 && qpc > 0
                            ? qpc / 10_000_000d : ClockSeconds - frameCount / (double)SampleRate;
                        var discontinuity = (flags & 1) != 0;
                        if ((flags & 2) != 0 || data == IntPtr.Zero)
                            handlePacket(ReadOnlySpan<short>.Empty, frameCount, time, discontinuity);
                        else
                        {
                            var length = checked(frameCount * Channels);
                            if (length > samples.Length) samples = new short[length];
                            Marshal.Copy(data, samples, 0, length);
                            handlePacket(samples.AsSpan(0, length), frameCount, time, discontinuity);
                        }
                    }
                    finally { Check(capture.ReleaseBuffer(frames)); }
                    Check(capture.GetNextPacketSize(out available));
                }
            }
        }
        finally
        {
            try { client?.Stop(); }
            finally
            {
                if (capture != null) Marshal.ReleaseComObject(capture);
                if (client != null) Marshal.ReleaseComObject(client);
                if (com >= 0) CoUninitialize();
            }
        }
    }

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
